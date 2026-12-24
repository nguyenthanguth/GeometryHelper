using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An associative HATCH of a dynamic block follows the objects its loops follow where an action reshapes them, though the
    /// action does not take the HATCH, as AutoCAD 2021 made its loops anew: a SOLID hatch of a rectangle 100 by 50, its left
    /// edge stretched, fills 150 by 50 (measured, of a closed polyline and of four lines).
    /// </summary>
    public class DxfDynamicBlockHatchFollowTests
    {
        private static readonly GeoPoint2[] Corners =
        {
            new GeoPoint2(0, 0),
            new GeoPoint2(100, 0),
            new GeoPoint2(100, 50),
            new GeoPoint2(0, 50),
        };

        private static DxfPolyline Rectangle()
        {
            var polyline = new DxfPolyline();

            for (int i = 0; i < Corners.Length; i++)
            {
                polyline.AddVertexAt(i, Corners[i], 0, 0, 0);
            }

            polyline.Closed = true;
            return polyline;
        }

        private static List<DxfEntity> Lines() =>
            Enumerable
                .Range(0, 4)
                .Select(i =>
                    (DxfEntity)
                        new DxfLine(
                            new GeoPoint3(Corners[i].X, Corners[i].Y, 0),
                            new GeoPoint3(Corners[(i + 1) % 4].X, Corners[(i + 1) % 4].Y, 0)
                        )
                )
                .ToList();

        /// <summary>A block HS of the sources and a SOLID hatch of the loop that follows them, with an INSERT of it.</summary>
        private static DxfBlockReference Block(
            List<DxfEntity> sources,
            GeoPoint2[] loop,
            out DxfBlockTableRecord block,
            out DxfHatch hatch,
            out DxfDatabase db
        )
        {
            db = new DxfDatabase("AC1032");
            block = new DxfBlockTableRecord { Name = "HS" };
            db.BlockTable.Add(block);

            foreach (DxfEntity source in sources)
            {
                block.AppendEntity(source);
            }

            hatch = new DxfHatch();
            block.AppendEntity(hatch);
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            hatch.AppendLoop(DxfHatchLoopTypes.External, loop, null);
            hatch.SetAssociatedObjects(new[] { sources });
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        /// <summary>A parameter Width from (100, 0) to (0, 0) whose stretch takes the left edge of what is given.</summary>
        private static void StretchLeft(DxfBlockTableRecord block, IEnumerable<DxfEntity> sources)
        {
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(0, 0, 0),
                -20,
                null
            );
            block.AddStretchAction(
                width,
                new GeoPoint2(-10, -10),
                new GeoPoint2(10, 60),
                sources.Where(s => !(s is DxfLine line) || Math.Min(line.StartPoint.X, line.EndPoint.X) < 10)
            );
        }

        private static void Set(DxfBlockReference insert, string property, double value) =>
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == property).Value = value;

        private static DxfHatch HatchOf(DxfBlockReference insert) =>
            insert.BlockTableRecord.OfType<DxfHatch>().Single();

        private static void Fills(DxfHatch hatch, double left, double right, double top)
        {
            GeoAabb3 box = hatch.GeometricExtents;
            Assert.Equal(left, box.Min.X, 9);
            Assert.Equal(right, box.Max.X, 9);
            Assert.Equal(0.0, box.Min.Y, 9);
            Assert.Equal(top, box.Max.Y, 9);
            Assert.Equal((right - left) * top, hatch.Area, 6);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStretchOfTheBoundaryAlone_TakesTheHatchAlong(bool fourLines)
        {
            List<DxfEntity> sources = fourLines ? Lines() : new List<DxfEntity> { Rectangle() };
            DxfBlockReference insert = Block(
                sources,
                Corners,
                out DxfBlockTableRecord block,
                out DxfHatch hatch,
                out _
            );
            StretchLeft(block, sources);

            Set(insert, "Width", 150.0);

            DxfHatch made = HatchOf(insert);
            Fills(made, -50, 100, 50);
            Assert.True(made.Associative);
            Assert.Equal(sources.Count, made.GetAssociatedObjects().Count);
            Fills(hatch, 0, 100, 50);

            Set(insert, "Width", 60.0);
            Fills(HatchOf(insert), 40, 100, 50);
        }

        [Fact]
        public void AMoveOfTheBoundaryAlone_TakesTheHatchAlong()
        {
            var sources = new List<DxfEntity> { Rectangle() };
            DxfBlockReference insert = Block(sources, Corners, out DxfBlockTableRecord block, out _, out _);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddMoveAction(width, sources);

            Set(insert, "Width", 130.0);

            Fills(HatchOf(insert), 30, 130, 50);
        }

        [Fact]
        public void ABoundaryMovedWithItsHatch_LeavesALoopOfArcsAsMoved()
        {
            var circle = new DxfCircle { Center = new GeoPoint3(20, 20, 0), Radius = 10 };
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "HS" };
            db.BlockTable.Add(block);
            block.AppendEntity(circle);
            var hatch = new DxfHatch();
            block.AppendEntity(hatch);
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { new GeoPoint2(10, 20), new GeoPoint2(30, 20) },
                new[] { 1.0, 1.0 }
            );
            hatch.SetAssociatedObjects(new[] { new DxfEntity[] { circle } });
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddMoveAction(width, new DxfEntity[] { circle, hatch });

            Set(insert, "Width", 130.0);

            Assert.Equal(50.0, HatchOf(insert).GeometricExtents.Center.X, 6);
        }

        [Fact]
        public void ALoopThatIsNotOfItsObjectsPoints_IsRefusedByNameAndNothingChanged()
        {
            // An island picked inside the rectangle: no corner of it is one of the polyline's.
            var sources = new List<DxfEntity> { Rectangle() };
            var inside = new[]
            {
                new GeoPoint2(10, 10),
                new GeoPoint2(90, 10),
                new GeoPoint2(90, 40),
                new GeoPoint2(10, 40),
            };
            DxfBlockReference insert = Block(sources, inside, out DxfBlockTableRecord block, out _, out DxfDatabase db);
            int blocks = db.BlockTable.Count();
            StretchLeft(block, sources);

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(insert, "Width", 150.0));

            Assert.Contains("HATCH", refused.Message);
            Assert.Contains("HS", refused.Message);
            Assert.Equal("HS", insert.BlockTableRecord.Name);
            Assert.Equal(blocks, db.BlockTable.Count());
        }

        [Fact]
        public void ALoopThatLeavesOutAPointOfItsObjects_IsRefused()
        {
            // A notch at (50, 10) the loop leaves out: AutoCAD 2021 makes such a loop anew of the whole polyline, so to move
            // the loop's four corners alone would draw it wrong.
            DxfPolyline notched = Rectangle();
            notched.AddVertexAt(1, new GeoPoint2(50, 10), 0, 0, 0);
            var sources = new List<DxfEntity> { notched };
            DxfBlockReference insert = Block(sources, Corners, out DxfBlockTableRecord block, out _, out _);
            StretchLeft(block, sources);

            Assert.Throws<NotSupportedException>(() => Set(insert, "Width", 150.0));
        }
    }
}
