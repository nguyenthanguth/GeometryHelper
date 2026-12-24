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

        private static DxfBlockTableRecord Empty(out DxfBlockReference insert)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "HS" };
            db.BlockTable.Add(block);
            insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return block;
        }

        private static DxfPolyline Polyline(bool closed, params (double X, double Y, double Bulge)[] vertices)
        {
            var polyline = new DxfPolyline();

            for (int i = 0; i < vertices.Length; i++)
            {
                polyline.AddVertexAt(i, new GeoPoint2(vertices[i].X, vertices[i].Y), vertices[i].Bulge, 0, 0);
            }

            polyline.Closed = closed;
            return polyline;
        }

        private static DxfPolyline Bowed() => Polyline(true, (0, 0, 0), (100, 0, 0.5), (100, 50, 0), (0, 50, 0));

        /// <summary>A SOLID hatch of loops, each the outline of the polyline or the circle it follows.</summary>
        private static DxfHatch Fill(DxfBlockTableRecord block, params DxfEntity[] outlines)
        {
            var hatch = new DxfHatch();
            block.AppendEntity(hatch);
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");

            foreach (DxfEntity outline in outlines)
            {
                if (outline is DxfCircle circle)
                {
                    GeoPoint3 c = circle.Center;
                    hatch.AppendLoop(
                        DxfHatchLoopTypes.External,
                        new[] { new GeoPoint2(c.X - circle.Radius, c.Y), new GeoPoint2(c.X + circle.Radius, c.Y) },
                        new[] { 1.0, 1.0 }
                    );
                }
                else
                {
                    var polyline = (DxfPolyline)outline;
                    int[] all = Enumerable.Range(0, polyline.NumberOfVertices).ToArray();
                    hatch.AppendLoop(
                        DxfHatchLoopTypes.External,
                        all.Select(polyline.GetPoint2dAt).ToArray(),
                        all.Select(polyline.GetBulgeAt).ToArray()
                    );
                }
            }

            hatch.SetAssociatedObjects(outlines.Select(o => new[] { o }).ToArray());
            return hatch;
        }

        private static T In<T>(DxfBlockTableRecord block, T entity)
            where T : DxfEntity
        {
            block.AppendEntity(entity);
            return entity;
        }

        private static DxfBlockLinearParameter Width(DxfBlockTableRecord block) =>
            block.AddLinearParameter("Width", "", new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0), -20, null);

        private static void Box(DxfHatch hatch, double left, double bottom, double right, double top)
        {
            GeoAabb3 box = hatch.GeometricExtents;
            Assert.Equal(left, box.Min.X, 4);
            Assert.Equal(bottom, box.Min.Y, 4);
            Assert.Equal(right, box.Max.X, 4);
            Assert.Equal(top, box.Max.Y, 4);
        }

        // AutoCAD 2021, a move by 30 of the outer rectangle and the hatch but not of the island: 4 400 filled, the hole about
        // the island where it stands.
        [Theory]
        [InlineData(false, 4400.0)]
        [InlineData(true, 4685.8407)]
        public void AnIslandLeftBehindByTheMove_KeepsItsHole(bool round, double area)
        {
            DxfBlockTableRecord block = Empty(out DxfBlockReference insert);
            DxfPolyline outer = In(block, Rectangle());
            DxfEntity island = round
                ? new DxfCircle { Center = new GeoPoint3(50, 25, 0), Radius = 10 }
                : (DxfEntity)Polyline(true, (40, 10, 0), (60, 10, 0), (60, 40, 0), (40, 40, 0));
            In(block, island);
            DxfHatch hatch = Fill(block, outer, island);
            string hole = hatch.GetLoopAt(1).Polyline.ToString();
            var holeBox = Extents(hatch, 1);
            block.AddMoveAction(Width(block), new DxfEntity[] { outer, hatch });

            Set(insert, "Width", 130.0);

            DxfHatch made = HatchOf(insert);
            Box(made, 30, 0, 130, 50);
            Assert.Equal(area, made.Area, 4);
            Assert.Equal(hole, made.GetLoopAt(1).Polyline.ToString());
            Assert.Equal(holeBox, Extents(made, 1));
        }

        private static (double, double) Extents(DxfHatch hatch, int loop)
        {
            IReadOnlyList<GeoPoint3> vertices = ((GeoPolygonArc3)hatch.GetLoopAt(loop).Polyline).Vertices;
            return (vertices.Min(v => v.X), vertices.Max(v => v.X));
        }

        // AutoCAD 2021: a circle of 100 and its hatch moved by 30, the rectangle inside left: 30 815.93 filled.
        [Fact]
        public void ARoundOutlineMovedWithTheHatch_LeavesTheIslandBehind()
        {
            DxfBlockTableRecord block = Empty(out DxfBlockReference insert);
            DxfCircle outer = In(block, new DxfCircle { Center = new GeoPoint3(50, 25, 0), Radius = 100 });
            DxfPolyline island = In(block, Polyline(true, (40, 10, 0), (60, 10, 0), (60, 40, 0), (40, 40, 0)));
            DxfHatch hatch = Fill(block, outer, island);
            block.AddMoveAction(Width(block), new DxfEntity[] { outer, hatch });

            Set(insert, "Width", 130.0);

            DxfHatch made = HatchOf(insert);
            Box(made, -20, -75, 180, 125);
            Assert.Equal(30815.92654, made.Area, 3);
            Assert.Equal((40.0, 60.0), Extents(made, 1));
        }

        // AutoCAD 2021 left the hatch on the rectangle an action of the hatch alone did not take.
        [Fact]
        public void AHatchMovedWithoutItsBoundary_StaysOnIt()
        {
            DxfBlockTableRecord block = Empty(out DxfBlockReference insert);
            DxfPolyline outer = In(block, Rectangle());
            DxfHatch hatch = Fill(block, outer);
            block.AddMoveAction(Width(block), new DxfEntity[] { hatch });

            Set(insert, "Width", 130.0);

            Fills(HatchOf(insert), 0, 100, 50);
        }

        // AutoCAD 2021: the arc of the boundary bulges out of its mirrored picture as it did, 5 436.81 filled and not 4 563.19.
        [Fact]
        public void ABoundaryWithAnArcMirroredAlone_MirrorsTheArcOfTheLoop()
        {
            DxfBlockTableRecord block = Empty(out DxfBlockReference insert);
            DxfPolyline outer = In(block, Bowed());
            Fill(block, outer);
            block.AddFlipAction(
                block.AddFlipParameter("Hand", null, new GeoPoint3(0, 0, 0), new GeoPoint3(0, 50, 0)),
                new DxfEntity[] { outer }
            );

            Flip(insert);

            Assert.Equal(5436.8117, HatchOf(insert).Area, 4);
            Box(HatchOf(insert), -112.5, 0, 0, 50);
        }

        private static void Flip(DxfBlockReference insert) =>
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Hand").Value = (short)1;

        [Fact]
        public void AMirrorOfBothAndAStretchOfTheBoundary_KeepsTheArcOut()
        {
            DxfBlockTableRecord block = Empty(out DxfBlockReference insert);
            DxfPolyline outer = In(block, Bowed());
            DxfHatch hatch = Fill(block, outer);
            StretchLeft(block, new DxfEntity[] { outer });
            block.AddFlipAction(
                block.AddFlipParameter("Hand", null, new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)),
                new DxfEntity[] { outer, hatch }
            );

            Flip(insert);
            Set(insert, "Width", 150.0);

            Assert.Equal(7936.8117, HatchOf(insert).Area, 4);
            Box(HatchOf(insert), -50, -50, 112.5, 0);
        }

        // A half disc mirrored about its chord: its points stay, its arc goes to the other side.
        [Fact]
        public void AHalfDiscMirroredAboutItsChord_TakesTheHatchToTheOtherSide()
        {
            DxfBlockTableRecord block = Empty(out DxfBlockReference insert);
            DxfPolyline outer = In(block, Polyline(true, (0, 0, 0), (100, 0, 1)));
            Fill(block, outer);
            block.AddFlipAction(
                block.AddFlipParameter("Hand", null, new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)),
                new DxfEntity[] { outer }
            );

            Flip(insert);

            Box(HatchOf(insert), 0, -50, 100, 0);
        }

        // AutoCAD 2021 kept the height of a polyline's arc off its chord where the stretch took one end of it, as it keeps an
        // ARC's: the bulge 0.5 of the chord 100 is 0.3846 at 130, 0.8333 at 60 and 0.25 at 200.
        [Theory]
        [InlineData(130.0, 0.384615, -0.257248)]
        [InlineData(60.0, 0.833333, -0.234261)]
        [InlineData(200.0, 0.25, -0.134164)]
        public void AnArcOfAPolylineStretchedByOneEnd_KeepsItsHeight(double width, double first, double second)
        {
            DxfBlockTableRecord block = Empty(out DxfBlockReference insert);
            DxfPolyline line = In(block, Polyline(false, (0, 0, 0.5), (100, 0, -0.3), (100, 50, 0)));
            block.AddStretchAction(
                Width(block),
                new GeoPoint2(90, -10),
                new GeoPoint2(110, 10),
                new DxfEntity[] { line }
            );

            Set(insert, "Width", width);

            DxfPolyline made = insert.BlockTableRecord.OfType<DxfPolyline>().Single();
            Assert.Equal(first, made.GetBulgeAt(0), 5);
            Assert.Equal(second, made.GetBulgeAt(1), 5);
        }

        [Fact]
        public void AnArcOfAPolylineInAPolarStretch_KeepsItsHeight()
        {
            DxfBlockTableRecord block = Empty(out DxfBlockReference insert);
            DxfPolyline line = In(block, Polyline(false, (0, 0, 0.5), (100, 0, -0.3), (100, 50, 0)));
            DxfBlockPolarParameter far = block.AddPolarParameter(
                "Far",
                "",
                "Turn",
                "",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null,
                null
            );
            block.AddPolarStretchAction(
                far,
                new GeoPoint2(90, -10),
                new GeoPoint2(110, 10),
                new DxfEntity[] { line },
                new DxfEntity[0]
            );

            Set(insert, "Far", 150.0);

            DxfPolyline made = insert.BlockTableRecord.OfType<DxfPolyline>().Single();
            Assert.Equal(0.333333, made.GetBulgeAt(0), 5);
            Assert.Equal(-0.212132, made.GetBulgeAt(1), 5);
        }

        // AutoCAD 2021: 6 253.33 filled, the arc of the boundary drawn anew by the stretch of its lower end.
        [Fact]
        public void AnArcOfTheBoundaryStretchedByOneEnd_IsTheArcOfTheLoop()
        {
            DxfBlockTableRecord block = Empty(out DxfBlockReference insert);
            DxfPolyline outer = In(block, Bowed());
            Fill(block, outer);
            block.AddStretchAction(
                Width(block),
                new GeoPoint2(90, -10),
                new GeoPoint2(110, 10),
                new DxfEntity[] { outer }
            );

            Set(insert, "Width", 130.0);

            Assert.Equal(6253.3345, HatchOf(insert).Area, 4);
            Box(HatchOf(insert), 0, 0, 131.4546, 50);
        }
    }
}
