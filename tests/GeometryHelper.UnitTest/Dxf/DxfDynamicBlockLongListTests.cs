using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The long lists of a constrained dynamic block's many anonymous blocks, the actions of the drawing's network and the
    /// reactors of the constraint parameter: a set costs the same however long they are, and the file says what it said
    /// where they were written anew at each set.
    /// </summary>
    public class DxfDynamicBlockLongListTests
    {
        private static DxfDatabase Drawing(int inserts)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "R" };
            db.BlockTable.Add(block);
            var rectangle = new DxfPolyline { Closed = true };
            rectangle.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            rectangle.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            rectangle.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
            rectangle.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
            block.AppendEntity(rectangle);

            foreach (int side in new[] { 0, 1, 2, 3 })
            {
                block.AddGeometricConstraint(
                    side % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(rectangle, side)
                );
            }

            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.Vertex(rectangle, 0),
                DxfConstraintReference.Vertex(rectangle, 1),
                -20
            );
            db = DxfDatabase.Parse(db.ToText());

            for (int i = 0; i < inserts; i++)
            {
                db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(i * 300, 0, 0), db.BlockTable["R"]));
            }

            return db;
        }

        private static List<DxfBlockReference> Inserts(DxfDatabase db) =>
            db.ModelSpace.OfType<DxfBlockReference>().ToList();

        private static void Set(DxfBlockReference insert, double width) =>
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width").Value = width;

        /// <summary>The text of a drawing, but for its own GUIDs, times and extents, which a save between two sets keeps wider.</summary>
        private static string Text(DxfDatabase db)
        {
            string text = Regex.Replace(db.ToText(), @"\{[0-9A-F]{8}-[0-9A-F-]{27}\}", "{G}");
            text = Regex.Replace(text, @"\$EXT(MIN|MAX)(\r?\n +[123]0\r?\n[^\r\n]*){3}", "$$EXT");
            return Regex.Replace(
                text,
                @"(\$(TDCREATE|TDUCREATE|TDUPDATE|TDUUPDATE|TDINDWG|TDUSRTIMER|FINGERPRINTGUID|VERSIONGUID)\r?\n +\d+\r?\n)[^\r\n]*",
                "$1x"
            );
        }

        [Fact]
        public void ASetAmongFourTimesTheAnonymousBlocks_TakesNoMoreMemory()
        {
            // Each set wrote the network's list and the parameter's reactors anew, a handle for each anonymous block: 4 000
            // INSERTs set again took 34 s, 8 s since.
            AppDomain.MonitoringIsEnabled = true;

            double Bytes(int count)
            {
                DxfDatabase db = Drawing(count);
                List<DxfBlockReference> all = Inserts(db);
                all.ForEach(insert => Set(insert, 150));
                all.Take(10).ToList().ForEach(insert => Set(insert, 160));
                long before = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
                all.Skip(count - 80).ToList().ForEach(insert => Set(insert, 170));
                return AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - before;
            }

            Bytes(100);
            Assert.InRange(Bytes(1600) / Bytes(400), 0.5, 1.2);
        }

        [Fact]
        public void SavingBetweenTheSets_LeavesTheFileAsSavingOnceDoes()
        {
            DxfDatabase often = Drawing(80);
            DxfDatabase once = Drawing(80);

            foreach (DxfDatabase db in new[] { often, once })
            {
                Inserts(db).ForEach(insert => Set(insert, 150));

                foreach (DxfBlockReference insert in Inserts(db))
                {
                    Set(insert, 170);

                    if (db == often)
                    {
                        db.ToText();
                    }
                }

                Inserts(db).Take(5).ToList().ForEach(insert => insert.Erase());
                Inserts(db).ForEach(insert => Set(insert, 180));
            }

            Assert.Equal(Text(often), Text(once));
        }
    }
}
