using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    // Parameters measured from their middle, as AutoCAD 2021 set the same blocks.
    public class DxfBlockMiddleParameterTests
    {
        private static DxfBlockReference Inserted(Action<DxfBlockTableRecord, DxfEntity[]> make)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "BAR", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(30, 20, 0), new GeoPoint3(60, 20, 0));
            block.AppendEntity(line);
            make(block, new DxfEntity[] { line });
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        private static DxfBlockLinearParameter Width(DxfBlockTableRecord block) =>
            block.AddLinearParameter("Width", null, new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0), -20, null);

        private static DxfBlockPolarParameter Reach(DxfBlockTableRecord block) =>
            block.AddPolarParameter(
                "Reach",
                null,
                "Turn",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null,
                null
            );

        private static void Middle(DxfBlockTableRecord block) =>
            DxfBlockAuthoring.SetBaseLocation(DxfBlockAuthoring.Elements(block).First(e => e.IsParameter), true);

        private static void Set(DxfBlockReference insert, string name, double value) =>
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == name).Value = value;

        // The lines drawn as "x1 y1 x2 y2", from the left.
        private static string Drawn(DxfBlockReference insert) =>
            string.Join(
                "; ",
                (insert.AnonymousBlockTableRecord ?? insert.BlockTableRecord)
                    .OfType<DxfLine>()
                    .Where(l => l.Visible)
                    .OrderBy(l => l.StartPoint.X)
                    .ThenBy(l => l.StartPoint.Y)
                    .Select(l =>
                        string.Join(
                            " ",
                            new[] { l.StartPoint.X, l.StartPoint.Y, l.EndPoint.X, l.EndPoint.Y }.Select(v =>
                                Math.Round(v, 3).ToString(System.Globalization.CultureInfo.InvariantCulture)
                            )
                        )
                    )
            );

        private static DxfBlockReference Reopened(DxfBlockReference insert)
        {
            using (var stream = new MemoryStream())
            {
                string handle = insert.Handle;
                insert.Item.File.Database.Save(stream);
                stream.Position = 0;
                return DxfDatabase.Open(stream).ModelSpace.OfType<DxfBlockReference>().First(r => r.Handle == handle);
            }
        }

        [Fact]
        public void AScaleOfALinearMeasuredFromItsMiddleScalesWhatIsDrawnAboutWhereTheBasePointGoes()
        {
            DxfBlockReference insert = Inserted(
                (block, line) =>
                {
                    block.AddScaleAction(Width(block), line);
                    Middle(block);
                }
            );

            Set(insert, "Width", 140);
            Assert.Equal("50 28 92 28", Drawn(insert));
            Set(insert, "Width", 60);
            Assert.Equal("32.857 12 50.857 12", Drawn(insert));
            insert = Reopened(insert);
            Set(insert, "Width", 100);
            Assert.Equal("54.762 20 84.762 20", Drawn(insert));
        }

        // AutoCAD 2021 (check df4b): a circle at (30, -10) under a Size of 20 measured from its middle, from (0, 10) to
        // (0, -10), stands at (30, -11.67) with Size 20 again after 30.
        [Fact]
        public void ASizeSetBackLeavesACircleWhereTheScalesFromItsMiddlePutIt()
        {
            DxfBlockReference insert = Inserted(
                (block, _) =>
                {
                    var dot = new DxfCircle(new GeoPoint3(30, -10, 0), GeoVector3.ZAxis, 1);
                    block.AppendEntity(dot);
                    block.AddScaleAction(
                        block.AddLinearParameter(
                            "Size",
                            null,
                            new GeoPoint3(0, 10, 0),
                            new GeoPoint3(0, -10, 0),
                            -10,
                            null
                        ),
                        new DxfEntity[] { dot }
                    );
                    Middle(block);
                }
            );

            Set(insert, "Size", 30);
            Set(insert, "Size", 20);

            GeoPoint3 center = insert.AnonymousBlockTableRecord.OfType<DxfCircle>().Single().Center;
            Assert.Equal(30.0, center.X, 3);
            Assert.Equal(-11.667, center.Y, 3);
        }

        [Fact]
        public void AnArrayOfALinearMeasuredFromItsMiddleGoesBackByHalfOfTheGrowth()
        {
            DxfBlockReference insert = Inserted(
                (block, line) =>
                {
                    block.AddArrayAction(Width(block), line, 40);
                    Middle(block);
                }
            );

            Set(insert, "Width", 140);
            Assert.Equal("10 20 40 20; 50 20 80 20; 90 20 120 20", Drawn(insert));
            Set(insert, "Width", 60);
            Assert.Equal("50 20 80 20", Drawn(insert));
            insert = Reopened(insert);
            Set(insert, "Width", 100);
            Assert.Equal("30 20 60 20; 70 20 100 20", Drawn(insert));
        }

        // AutoCAD 2021: the copies of a flipped array go back over the line, the other way than the values give them, and the
        // block saved and opened again is set on as before.
        [Fact]
        public void AFlippedArrayOfALinearMeasuredFromItsMiddleIsSetAgainOnceSavedAndOpened()
        {
            DxfBlockReference insert = Inserted(
                (block, line) =>
                {
                    block.AddArrayAction(Width(block), line, 50);
                    DxfBlockFlipParameter hand = block.AddFlipParameter(
                        "Hand",
                        null,
                        new GeoPoint3(10, -30, 0),
                        new GeoPoint3(10, 30, 0)
                    );
                    block.AddFlipAction(hand, line);
                    Middle(block);
                }
            );

            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Hand").Value = (short)1;
            Set(insert, "Width", 140);
            Assert.Equal("-40 20 -70 20; 10 20 -20 20", Drawn(insert));
            insert = Reopened(insert);
            Set(insert, "Width", 60);
            Assert.Equal("-30 20 -60 20", Drawn(insert));
        }

        [Fact]
        public void APolarParameterMeasuredFromItsMiddleIsSetAsOneMeasuredFromItsStart()
        {
            DxfBlockReference insert = Inserted(
                (block, line) =>
                {
                    block.AddMoveAction(Reach(block), line);
                    Middle(block);
                }
            );

            Set(insert, "Reach", 140);
            Assert.Equal("70 20 100 20", Drawn(insert));
            Set(insert, "Turn", 0.5);
            Assert.Equal("52.862 87.12 82.862 87.12", Drawn(insert));
        }

        [Fact]
        public void TheGripOfAPolarParameterMeasuredFromItsMiddleIsRefusedByName()
        {
            DxfBlockReference insert = Inserted(
                (block, line) =>
                {
                    block.AddMoveAction(Reach(block), line);
                    Middle(block);
                }
            );

            var refused = Assert.Throws<NotSupportedException>(() =>
                insert
                    .DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Reach")
                    .MoveEndPoint(new GeoPoint3(140, 0, 0))
            );

            Assert.Contains("measured from its middle", refused.Message);
            Assert.Equal("30 20 60 20", Drawn(insert));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AScaleOfAPolarParameterScalesByItsDistanceAndNotByItsAngle(bool midpoint)
        {
            DxfBlockReference insert = Inserted(
                (block, line) =>
                {
                    block.AddScaleAction(Reach(block), line);

                    if (midpoint)
                    {
                        Middle(block);
                    }
                }
            );

            Assert.False(insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Reach").ReadOnly);
            Set(insert, "Reach", 140);
            Assert.Equal("42 28 84 28", Drawn(insert));
            Set(insert, "Turn", 0.5);
            Assert.Equal("42 28 84 28", Drawn(insert));
            Set(insert, "Reach", 60);
            Assert.Equal("18 12 36 12", Drawn(insert));
        }

        // AutoCAD 2021: two scales of a polar parameter on one line, the first about (20, 10), the second about the base
        // point, do not commute, and each set scales what the set before left: a line set to 140 and then 60 stands at
        // (13.641, 8.62), where the block's own values give (15.6, 9.6).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoScalesOfAPolarParameterOnOneLineScaleWhatTheSetBeforeLeft(bool midpoint)
        {
            DxfBlockReference insert = Inserted(
                (block, line) =>
                {
                    DxfBlockPolarParameter reach = Reach(block);
                    block.AddScaleAction(reach, line);
                    DxfBlockAuthoring.SetIndependentBasePoint(
                        DxfBlockAuthoring.Elements(block).Last(e => e.Kind == DxfBlockElementKind.Scale),
                        new GeoPoint3(20, 10, 0)
                    );
                    block.AddScaleAction(reach, line);

                    if (midpoint)
                    {
                        Middle(block);
                    }
                }
            );

            Set(insert, "Reach", 140);
            Assert.Equal("47.6 33.6 106.4 33.6", Drawn(insert));
            Set(insert, "Reach", 60);
            Assert.Equal("13.641 8.62 24.441 8.62", Drawn(insert));
            insert = Reopened(insert);
            Set(insert, "Reach", 200);
            Assert.Equal("-3.991 18.005 116.009 18.005", Drawn(insert));
        }

        // AutoCAD 2021: an array of one line beside a scale of another, both of a linear measured from its middle: the scaled
        // line goes on from where the set before left it, in the drawing open and in one saved and opened again.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AScaleBesideAnArrayScalesWhatTheSetBeforeLeft(bool reopened)
        {
            DxfBlockReference insert = Inserted(
                (block, line) =>
                {
                    var above = new DxfLine(new GeoPoint3(30, 40, 0), new GeoPoint3(60, 40, 0));
                    block.AppendEntity(above);
                    DxfBlockLinearParameter width = Width(block);
                    block.AddArrayAction(width, line, 50);
                    block.AddScaleAction(width, new DxfEntity[] { above });
                    Middle(block);
                }
            );

            Set(insert, "Width", 140);
            Assert.Equal("10 20 40 20; 50 56 92 56; 60 20 90 20", Drawn(insert));

            if (reopened)
            {
                insert = Reopened(insert);
            }

            Set(insert, "Width", 60);
            Assert.Equal("32.857 24 50.857 24; 50 20 80 20", Drawn(insert));
            Set(insert, "Width", 200);
            Assert.Equal("-20 20 10 20; 30 20 60 20; 80 20 110 20; 130 20 160 20; 226.19 80 286.19 80", Drawn(insert));
        }
    }
}
