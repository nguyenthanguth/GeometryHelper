using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// INSERTs of dynamic blocks set, copied, erased, brought back and pointed at one another's blocks in random order: the
    /// INSERT found alone on its anonymous block is alone there, each draws the width it was given, and the dependencies of the
    /// constraints on one object stay one whole chain.
    /// </summary>
    public class DxfDynamicBlockInsertIndexTests
    {
        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");

            foreach (string name in new[] { "CONSTRAINED", "LINEAR" })
            {
                var block = new DxfBlockTableRecord { Name = name };
                db.BlockTable.Add(block);
                var outline = new DxfPolyline { Closed = true };
                outline.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
                outline.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
                outline.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
                outline.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
                block.AppendEntity(outline);

                if (name == "CONSTRAINED")
                {
                    for (int side = 0; side < 4; side++)
                    {
                        block.AddGeometricConstraint(
                            side % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                            DxfConstraintReference.Segment(outline, side)
                        );
                    }

                    block.AddHorizontalConstraintParameter(
                        "Width",
                        string.Empty,
                        DxfConstraintReference.Vertex(outline, 0),
                        DxfConstraintReference.Vertex(outline, 1),
                        -20
                    );
                }
                else
                {
                    DxfBlockLinearParameter width = block.AddLinearParameter(
                        "Width",
                        string.Empty,
                        new GeoPoint3(0, 0, 0),
                        new GeoPoint3(100, 0, 0),
                        -20,
                        null
                    );
                    block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 60), new[] { outline });
                }
            }

            // A block that places INSERTs of its own.
            db.BlockTable.Add(new DxfBlockTableRecord { Name = "HOLD" });
            return db;
        }

        private static List<DxfBlockReference> Inserts(DxfDatabase db) =>
            db.BlockTable.Cast<DxfBlockTableRecord>().SelectMany(block => block.OfType<DxfBlockReference>()).ToList();

        private static double Width(DxfBlockReference insert) =>
            insert.BlockTableRecord.OfType<DxfPolyline>().Single().GetPoint2dAt(1).X;

        private static List<DxfBlockTableRecord> Unused(DxfDatabase db) =>
            db.Purge(db.BlockTable.Cast<DxfDBObject>().ToList())
                .Cast<DxfBlockTableRecord>()
                .Where(block => block.Name.StartsWith("*U", StringComparison.Ordinal))
                .ToList();

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public void InsertsChangedInAnyOrder_EachDrawItsOwnWidth(int seed)
        {
            var random = new Random(seed);
            DxfDatabase db = Drawing();
            var erased = new List<DxfBlockReference>();
            var widths = new Dictionary<string, double>();

            for (int step = 0; step < 200; step++)
            {
                List<DxfBlockReference> all = Inserts(db);
                int kind =
                    all.Count < 4 ? 0
                    : all.Count > 14 ? 6
                    : random.Next(11);
                DxfBlockReference one = all.Count == 0 ? null : all[random.Next(all.Count)];
                DxfBlockTableRecord[] spaces = { db.ModelSpace, db.PaperSpace, db.BlockTable["HOLD"] };
                DxfBlockTableRecord to = spaces[random.Next(spaces.Length)];

                void Added(DxfEntity copy) => widths[copy.Handle] = widths[one.Handle];

                switch (kind)
                {
                    case 0:
                        one = new DxfBlockReference(
                            new GeoPoint3(0, 0, 0),
                            db.BlockTable[random.Next(3) > 0 ? "CONSTRAINED" : "LINEAR"]
                        );
                        to.AppendEntity(one);
                        goto case 1;
                    case 1:
                    case 2:
                    case 3:
                        // A MINSERT is no dynamic block's to set, as to AutoCAD 2021.
                        if (one is DxfMInsertBlock)
                        {
                            break;
                        }

                        double width = 110 + 10 * random.Next(5);
                        one.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value =
                            width;
                        widths[one.Handle] = width;
                        break;
                    case 4:
                        var copied = (DxfBlockReference)one.Clone();
                        to.AppendEntity(copied);
                        Added(copied);
                        break;
                    case 5:
                        db.WblockCloneObjects(new DxfEntity[] { one }, to).ToList().ForEach(Added);
                        break;
                    case 6:
                        one.Erase();
                        erased.Add(one);
                        break;
                    case 7 when erased.Count > 0:
                        DxfBlockReference back = erased[random.Next(erased.Count)];
                        erased.Remove(back);

                        if (db.UneraseRefusal(back) == null)
                        {
                            // Its block may have been set for a copy of it since.
                            db.UneraseObjects(new DxfEntity[] { back });
                            widths[back.Handle] = Width(back);
                        }

                        break;
                    case 8:
                        DxfBlockReference other = all[random.Next(all.Count)];
                        one.BlockTableRecord = other.BlockTableRecord;
                        widths[one.Handle] = widths[other.Handle];
                        break;
                    case 9:
                        var rows = new DxfMInsertBlock(new GeoPoint3(0, 0, 0), one.BlockTableRecord, 2, 2, 300, 300);
                        to.AppendEntity(rows);
                        Added(rows);
                        break;
                    case 10:
                        List<DxfBlockTableRecord> unused = Unused(db);
                        unused.ForEach(block => block.Erase());

                        if (unused.Count > 0)
                        {
                            erased.Clear();
                        }

                        break;
                }

                foreach (DxfBlockReference insert in Inserts(db))
                {
                    Assert.Equal(widths[insert.Handle], Width(insert), 6);

                    if (random.Next(3) == 0)
                    {
                        DxfBlockTableRecord block = insert.BlockTableRecord;
                        Assert.Equal(
                            block.GetBlockReferences(true).All(placed => placed.Handle == insert.Handle),
                            block.File.PlacedOnlyBy(block, insert)
                        );
                    }
                }
            }

            AssertWholeChains(db.ToText());
        }

        [Fact]
        public void AnAnonymousBlockPurged_LeavesTheOtherChainsWhole()
        {
            DxfDatabase db = Drawing();

            for (int i = 0; i < 5; i++)
            {
                var insert = new DxfBlockReference(new GeoPoint3(i * 300, 0, 0), db.BlockTable["CONSTRAINED"]);
                db.ModelSpace.AppendEntity(insert);
                insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 110.0 + i;
            }

            // The middle one, the last one, and one more set after.
            Inserts(db)[2].Erase();
            Inserts(db)[3].Erase();
            List<DxfBlockTableRecord> unused = Unused(db);
            Assert.Equal(2, unused.Count);
            unused.ForEach(block => block.Erase());
            AssertWholeChains(db.ToText());

            Inserts(db)[0].DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 150.0;
            AssertWholeChains(db.ToText());
        }

        /// <summary>
        /// The dependencies on one object name each the one before (330) and after (330) in one chain: each named names it back,
        /// and one alone has none before.
        /// </summary>
        private static void AssertWholeChains(string text)
        {
            string[] lines = text.Replace("\r", string.Empty).Split('\n').Select(line => line.Trim()).ToArray();
            var links = new Dictionary<string, string[]>();
            string handle = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i] == "0")
                {
                    handle = null;
                }
                else if (lines[i] == "5" && handle == null)
                {
                    handle = lines[i + 1];
                }
                else if (lines[i] == "100" && lines[i + 1] == "AcDbAssocDependency" && lines[i + 17] != "0")
                {
                    links.Add(handle, new[] { lines[i + 17], lines[i + 21], lines[i + 23] });
                }
            }

            Assert.NotEmpty(links);

            foreach (KeyValuePair<string, string[]> link in links)
            {
                for (int way = 1; way <= 2; way++)
                {
                    if (link.Value[way] != "0")
                    {
                        Assert.True(
                            links.ContainsKey(link.Value[way]),
                            link.Key + " names " + link.Value[way] + ", which is gone."
                        );
                        Assert.Equal(link.Key, links[link.Value[way]][3 - way]);
                        Assert.Equal(link.Value[0], links[link.Value[way]][0]);
                    }
                }
            }

            Assert.All(links.GroupBy(link => link.Value[0]), chain =>
                Assert.Single(chain, link => link.Value[1] == "0")
            );
        }
    }
}
