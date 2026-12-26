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
    /// Properties set on many INSERTs of one dynamic block: the time of one set does not grow with the INSERTs there are, and
    /// each INSERT keeps an anonymous block of its own where another would be changed with it.
    /// </summary>
    public class DxfDynamicBlockInsertSpeedTests
    {
        /// <summary>A rectangle 100 by 50 held level and upright, Width on it, or one linear parameter on it.</summary>
        private static DxfDatabase Drawing(bool constrained, int inserts)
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

            if (constrained)
            {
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
            }
            else
            {
                block.AddLinearParameter(
                    "Width",
                    string.Empty,
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(100, 0, 0),
                    -20,
                    null
                );
            }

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

        private static double Width(DxfBlockReference insert) =>
            insert.BlockTableRecord.OfType<DxfPolyline>().Single().GetPoint2dAt(1).X;

        [Fact]
        public void PropertiesSetAgainOnThousandsOfInserts_TakeSeconds()
        {
            // Each set read every block of the drawing: 4 000 INSERTs took 26 s the second time, 2.2 s since.
            SpeedGuard.AssertWithin(
                10.0,
                () =>
                {
                    DxfDatabase db = Drawing(false, 4000);
                    Inserts(db).ForEach(insert => Set(insert, 150));
                    return db;
                },
                db => Inserts(db).ForEach(insert => Set(insert, 170))
            );
        }

        /// <summary>
        /// The memory a set takes among 400 INSERTs, over that among 100: a measure of the work done that a busy machine does
        /// not change. It was 1.8 for the linear parameter and 2.1 for the constrained block where each set read every block
        /// and every link of a chain; 1.1 and 1.3 since.
        /// </summary>
        [Theory]
        [InlineData(false, 1.4)]
        [InlineData(true, 1.6)]
        public void ASetAmongFourTimesTheInserts_TakesLittleMore(bool constrained, double most)
        {
            AppDomain.MonitoringIsEnabled = true;

            double Bytes(int count)
            {
                DxfDatabase db = Drawing(constrained, count);
                List<DxfBlockReference> all = Inserts(db);
                all.ForEach(insert => Set(insert, 150));
                Set(all[0], 160);
                long before = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
                all.Take(40).Concat(all.Skip(count - 40)).ToList().ForEach(insert => Set(insert, 170));
                return AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - before;
            }

            Bytes(50);
            Assert.InRange(Bytes(400) / Bytes(100), 0.5, most);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SetsOnManyInserts_ReadTheTableOfApplicationsOnce(bool constrained)
        {
            // Each block copied read it, and every BLOCK_RECORD on the way: 8 000 INSERTs, 32 000 000 records.
            DxfDatabase db = Drawing(constrained, 50);
            Inserts(db).ForEach(insert => Set(insert, 150));
            Inserts(db).ForEach(insert => Set(insert, 170));

            Assert.InRange(db.File.ApplicationReadings, 1, 2);
        }

        [Fact]
        public void TheExtentsAfterAConstrainedWidthSetTwice_ReachTheWidestInsert()
        {
            // Each set read a variable of the header, which placed the INSERT set before by the box its block had before it
            // was written anew: the extents ended at 29 850, the last INSERT at 29 870.
            DxfDatabase db = Drawing(true, 100);
            Inserts(db).ForEach(insert => Set(insert, 150));
            Inserts(db).ForEach(insert => Set(insert, 170));

            Assert.Equal(29870.0, db.Extmax.X, 6);
        }

        [Fact]
        public void PropertiesSetOnThousandsOfInsertsOfAConstrainedBlock_TakeSeconds()
        {
            // Each set placed the INSERT set before, and each placing read model space over: 2 000 INSERTs took 19 s, 4 s since.
            SpeedGuard.AssertWithin(
                12.0,
                () => Drawing(true, 2000),
                db => Inserts(db).ForEach(insert => Set(insert, 150))
            );
        }

        [Theory]
        [InlineData(false, 100)]
        [InlineData(true, 100)]
        [InlineData(true, 2)]
        public void TheExtentsReadBetweenTwoSets_StillReachTheWidestInsert(bool constrained, int inserts)
        {
            DxfDatabase db = Drawing(constrained, inserts);
            Inserts(db).ForEach(insert => Set(insert, 150));
            double first = db.Extmax.X;
            Inserts(db).ForEach(insert => Set(insert, 170));

            double wanted = Inserts(db).Max(insert => insert.GeometricExtents.Max.X);
            Assert.True(Math.Abs(wanted - db.Extmax.X) < 1e-6, first + " then " + db.Extmax.X + " for " + wanted);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnInsertWhoseAnonymousBlockACopyShares_IsGivenOneOfItsOwn(bool constrained)
        {
            DxfDatabase db = Drawing(constrained, 1);
            DxfBlockReference first = Inserts(db)[0];
            Set(first, 150);
            Set(first, 160);
            string alone = first.BlockTableRecord.Name;
            var copy = (DxfBlockReference)first.Clone();
            db.ModelSpace.AppendEntity(copy);

            Set(first, 170);

            Assert.NotEqual(alone, first.BlockTableRecord.Name);
            Assert.Equal(alone, copy.BlockTableRecord.Name);

            if (constrained)
            {
                Assert.Equal(170, Width(first), 9);
                Assert.Equal(160, Width(copy), 9);
            }

            // Alone again on its block, each keeps it at the next set.
            string own = first.BlockTableRecord.Name;
            Set(first, 180);
            Set(copy, 190);
            Assert.Equal(own, first.BlockTableRecord.Name);
            Assert.Equal(alone, copy.BlockTableRecord.Name);
        }

        [Fact]
        public void AParameterATenBillionthOffItsVariable_SolvesNothingAgain()
        {
            DxfDatabase db = Drawing(true, 0);
            DxfBlockTableRecord block = db.BlockTable["R"];
            DxfPolyline rectangle = block.OfType<DxfPolyline>().Single();
            var mark = new DxfCircle(new GeoPoint3(20, 80, 0), new GeoVector3(0, 0, 1), 5);
            block.AppendEntity(mark);
            DxfBlockFlipParameter hand = block.AddFlipParameter(
                "Hand",
                null,
                new GeoPoint3(0, -10, 0),
                new GeoPoint3(0, 60, 0)
            );
            block.AddFlipAction(hand, new[] { mark });

            // The end of Width's parameter held as 100.000000001 where its variable holds 100, as AutoCAD's sample blocks
            // hold 6.0000000001 and 6.
            string text = db.ToText();
            var record = new Regex(
                "(BLOCKHORIZONTALCONSTRAINTPARAMETER(?:(?!\r?\n  0\r?\n)[\\s\\S])*?\r?\n1011\r?\n)100(?:\\.0)?(\r?\n)"
            );
            Assert.Matches(record, text);
            db = DxfDatabase.Parse(record.Replace(text, "${1}100.000000001${2}"));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["R"]);
            db.ModelSpace.AppendEntity(insert);

            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Hand").Value = (short)1;

            // The mark is flipped and the rectangle is as it was, to the bit: nothing was solved to 100.000000001.
            Assert.Equal(100.0, Width(insert));
            Assert.Equal(-20.0, insert.BlockTableRecord.OfType<DxfCircle>().Single().Center.X, 9);
        }
    }
}
