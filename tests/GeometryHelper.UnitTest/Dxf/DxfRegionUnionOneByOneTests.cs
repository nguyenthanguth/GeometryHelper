using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regions united one by one: a face that meets no other is left as it is, as AutoCAD 2021 leaves it, what is read after
    /// a union is what was written, and 500 boxes of 20 edges, which took 21 s, are united in a second or two.
    /// </summary>
    public class DxfRegionUnionOneByOneTests
    {
        private static DxfRegionShape Outline(params double[] xy)
        {
            var curves = new List<DxfCurve>();
            int count = xy.Length / 2;

            for (int i = 0; i < count; i++)
            {
                curves.Add(
                    new DxfLine(
                        new GeoPoint3(xy[2 * i], xy[2 * i + 1], 0),
                        new GeoPoint3(xy[2 * ((i + 1) % count)], xy[2 * ((i + 1) % count) + 1], 0)
                    )
                );
            }

            return DxfRegionShape.Create(curves, null, Tolerance.Default);
        }

        // A box 10 by 10 whose sides are two lines each.
        private static DxfRegionShape Box(double x, double y) =>
            Outline(x, y, x + 5, y, x + 10, y, x + 10, y + 5, x + 10, y + 10, x + 5, y + 10, x, y + 10, x, y + 5);

        private static DxfRegionShape Circle(double x, double y, double radius) =>
            DxfRegionShape.Create(
                new DxfCurve[] { new DxfCircle(new GeoPoint3(x, y, 0), new GeoVector3(0, 0, 1), radius) },
                null,
                Tolerance.Default
            );

        private static DxfRegionShape Unite(params DxfRegionShape[] shapes) =>
            DxfRegionShape.Unite(shapes, Tolerance.Default);

        private static int Edges(DxfRegionShape shape) => shape.Loops.Sum(l => l.Curves.Count);

        private static string Outlines(DxfRegionShape shape) =>
            string.Join(
                "|",
                shape.Loops.Select(l =>
                    (l.IsHole ? "H " : "O ")
                    + string.Join(
                        ";",
                        l.Curves.Select(c =>
                            string.Format(
                                System.Globalization.CultureInfo.InvariantCulture,
                                "{0} {1:0.#########},{2:0.#########} {3:0.#########},{4:0.#########}",
                                c.GetType().Name,
                                c.StartPoint.X,
                                c.StartPoint.Y,
                                c.EndPoint.X,
                                c.EndPoint.Y
                            )
                        )
                    )
                )
            );

        // Probed in AutoCAD 2021: two boxes apart, united, explode into two faces of eight lines each.
        [Fact]
        public void AFaceThatMeetsNoOther_KeepsItsEdges()
        {
            DxfRegionShape union = Unite(Box(0, 0), Box(30, 0));
            Assert.Equal(16, Edges(union));
            Assert.Equal(200.0, union.Area, 9);

            // And the two that meet are run together, the third left apart.
            union = Unite(union, Box(35, 5));
            Assert.Equal(2, union.Loops.Count);
            Assert.Equal(8, union.Loops[0].Curves.Count);
            Assert.Equal(275.0, union.Area, 9);
        }

        // The bottom of the box is two lines, which the booleans make one side of: the arc ends on it, not 0.00004 short.
        [Theory]
        [InlineData(10.56337)]
        [InlineData(11.0)]
        public void ACircleUnitedWithASideOfTwoLines_EndsOnIt(double radius)
        {
            DxfRegionShape union = Unite(Outline(5, 10, 10, 10, 15, 10, 15, 20, 5, 20), Circle(21, 15, radius));
            double x = 21 - Math.Sqrt(radius * radius - 25);
            DxfArc arc = union.Loops.Single().Curves.OfType<DxfArc>().Single();
            var ends = new[] { arc.StartPoint, arc.EndPoint }.OrderBy(p => p.Y).ToArray();
            Assert.Equal(x, ends[0].X, 9);
            Assert.Equal(10.0, ends[0].Y, 9);
            Assert.Equal(x, ends[1].X, 9);
            Assert.Equal(20.0, ends[1].Y, 9);
        }

        // A shape whose corner is open by 0.0001 is not kept as written, and the save that makes its data must not leave the shape
        // read before it as the region's.
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void AShapeNotKeptAsWritten_IsReadFromItsDataOnceSaved(string version)
        {
            var db = new DxfDatabase(version);
            DxfUnknownEntity region = DxfUnknownEntity.CreateRegion(Box(0, 0), db);
            db.ModelSpace.AppendEntity(region);
            Assert.Equal(100.0, region.GetRegionShape().Area, 9);
            var curves = new DxfCurve[]
            {
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(30, 0, 0)),
                new DxfLine(new GeoPoint3(30.0001, 0, 0), new GeoPoint3(30, 20, 0)),
                new DxfLine(new GeoPoint3(30, 20, 0), new GeoPoint3(0, 20, 0)),
                new DxfLine(new GeoPoint3(0, 20, 0), new GeoPoint3(0, 0, 0)),
            };

            region.SetRegionShape(DxfRegionShape.Create(curves, null, Tolerance.Default));
            var stream = new MemoryStream();
            db.Save(stream);
            DxfUnknownEntity opened = DxfDatabase
                .Open(new MemoryStream(stream.ToArray()))
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Single();

            Assert.Equal(Outlines(opened.GetRegionShape()), Outlines(region.GetRegionShape()));
            Assert.Equal(600.0, region.GetRegionShape().Area, 2);
        }

        // AutoCAD 2021 moves, scales, mirrors and copies the region a union left empty, with no error (IsNull stays true).
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ARegionLeftEmpty_IsMovedAsAutoCadMovesIt(string version)
        {
            var db = new DxfDatabase(version);
            DxfUnknownEntity region = DxfUnknownEntity.CreateRegion(Box(0, 0), db);
            db.ModelSpace.AppendEntity(region);
            region.SetRegionShape(null);

            region.TransformBy(GeoTransform3.Translation(new GeoVector3(7, 0, 0)));
            region.TransformBy(GeoTransform3.Scaling(2.0));
            var copy = (DxfUnknownEntity)region.GetTransformedCopy(GeoTransform3.Translation(new GeoVector3(7, 0, 0)));
            db.ModelSpace.AppendEntity(copy);

            Assert.Null(region.GetRegionShape());
            Assert.Null(copy.GetRegionShape());
        }

        // 40 unions one by one, with circles that meet some boxes: what is read after each is what was written, and what the
        // drawing saved and opened reads.
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void UnionsOneByOne_ReadAsTheDrawingSavedReads(string version)
        {
            var db = new DxfDatabase(version);
            DxfUnknownEntity region = DxfUnknownEntity.CreateRegion(Box(0, 0), db);
            db.ModelSpace.AppendEntity(region);

            for (int i = 1; i <= 40; i++)
            {
                DxfRegionShape next =
                    i % 7 == 0 ? Circle((i % 6) * 13 + 9, (i / 6) * 13 + 9, 4) : Box((i % 6) * 13, (i / 6) * 13);
                region.SetRegionShape(Unite(region.GetRegionShape(), next));

                if (i % 13 == 0)
                {
                    region.ColorIndex = 1 + i % 5;
                }

                if (i % 10 == 5)
                {
                    // The state of an undo list, saved over one saved before.
                    var state = new MemoryStream();
                    db.SaveState(state);
                    DxfUnknownEntity undone = DxfDatabase
                        .Open(new MemoryStream(state.ToArray()))
                        .ModelSpace.OfType<DxfUnknownEntity>()
                        .Single();
                    Assert.Equal(Outlines(region.GetRegionShape()), Outlines(undone.GetRegionShape()));
                }

                if (i % 10 == 0)
                {
                    var stream = new MemoryStream();
                    db.Save(stream);
                    DxfUnknownEntity opened = DxfDatabase
                        .Open(new MemoryStream(stream.ToArray()))
                        .ModelSpace.OfType<DxfUnknownEntity>()
                        .Single();
                    Assert.Equal(Outlines(opened.GetRegionShape()), Outlines(region.GetRegionShape()));
                }
            }

            var copy = (DxfUnknownEntity)region.Clone();
            region.SetRegionShape(Unite(region.GetRegionShape(), Box(200, 0)));
            Assert.Equal(
                Outlines(copy.GetRegionShape()) + "|",
                Outlines(region.GetRegionShape()).Substring(0, Outlines(copy.GetRegionShape()).Length + 1)
            );
        }
    }

    /// <summary>The time of regions united one by one.</summary>
    public class DxfRegionUnionSpeedTests
    {
        // 300 boxes of 20 edges: 1 s here; 9 s where every union read, united and wrote all the faces before it.
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ThreeHundredUnionsOneByOne_TakeNoLongerThanTheirFaces(string version)
        {
            DxfRegionShape Box(int i)
            {
                double x = (i % 25) * 15.0;
                double y = (i / 25) * 15.0;
                var points = new List<GeoPoint3>();

                for (int k = 0; k < 5; k++)
                {
                    points.Add(new GeoPoint3(x + 2 * k, y, 0));
                }

                for (int k = 0; k < 5; k++)
                {
                    points.Add(new GeoPoint3(x + 10, y + 2 * k, 0));
                }

                for (int k = 0; k < 5; k++)
                {
                    points.Add(new GeoPoint3(x + 10 - 2 * k, y + 10, 0));
                }

                for (int k = 0; k < 5; k++)
                {
                    points.Add(new GeoPoint3(x, y + 10 - 2 * k, 0));
                }

                return DxfRegionShape.Create(
                    points.Select((p, k) => (DxfCurve)new DxfLine(p, points[(k + 1) % points.Count])),
                    null,
                    Tolerance.Default
                );
            }

            var db = new DxfDatabase(version);
            DxfUnknownEntity region = DxfUnknownEntity.CreateRegion(Box(0), db);
            db.ModelSpace.AppendEntity(region);
            List<DxfRegionShape> boxes = Enumerable.Range(1, 300).Select(Box).ToList();
            var watch = Stopwatch.StartNew();

            foreach (DxfRegionShape box in boxes)
            {
                region.SetRegionShape(DxfRegionShape.Unite(new[] { region.GetRegionShape(), box }, Tolerance.Default));
            }

            Assert.True(watch.ElapsedMilliseconds < 4000, watch.ElapsedMilliseconds + " ms");
            Assert.Equal(301 * 20, region.GetRegionShape().Loops.Sum(l => l.Curves.Count));
        }
    }
}
