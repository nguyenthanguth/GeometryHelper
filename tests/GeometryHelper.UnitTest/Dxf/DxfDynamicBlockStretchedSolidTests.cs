using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A stretch action moves a 3DSOLID it holds whole, as AutoCAD 2021 did with solids listed by a stretch: of boxes at x
    /// 92..98, 80..95 and 70..91 and a frame from x = 90, each went by the whole change of Width.
    /// </summary>
    public class DxfDynamicBlockStretchedSolidTests
    {
        private static DxfDatabase Drawing(double from = 92, double to = 98)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Plate" };
            db.BlockTable.Add(block);
            var corners = new[]
            {
                new GeoPoint3(from, 5, 0),
                new GeoPoint3(to, 5, 0),
                new GeoPoint3(to, 15, 0),
                new GeoPoint3(from, 15, 0),
            };
            block.AppendEntity(
                DxfUnknownEntity.CreateRegion(
                    DxfRegionShape.Create(
                        Enumerable
                            .Range(0, 4)
                            .Select(i => (DxfCurve)new DxfLine(corners[i], corners[(i + 1) % 4]))
                            .ToList(),
                        null,
                        Tolerance.Default
                    ),
                    db
                )
            );
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));

            // A solid whose data the library wrote: the face of a region named a 3DSOLID.
            db = DxfDatabase.Parse(db.ToText().Replace("\nREGION\n", "\n3DSOLID\n"));
            block = db.BlockTable["Plate"];
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -10,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(90, -5), new GeoPoint2(110, 55), block.ToList());
            db.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, block));
            return db;
        }

        [Fact]
        public void AStretchMovesASolidWhole()
        {
            DxfDatabase db = Drawing();
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 150.0;

            DxfUnknownEntity solid = insert.BlockTableRecord.OfType<DxfUnknownEntity>().Single();
            Assert.Equal("3DSOLID", solid.DxfName);
            Assert.Equal(142.0, solid.GeometricExtents.Min.X, 9);
            Assert.Equal(148.0, solid.GeometricExtents.Max.X, 9);
            Assert.Equal(5.0, solid.GeometricExtents.Min.Y, 9);

            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            Assert.Equal(
                150.0,
                (double)
                    again
                        .ModelSpace.OfType<DxfBlockReference>()
                        .Single()
                        .DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width")
                        .Value,
                9
            );
        }

        [Theory]
        // The middle of the box of each stands at x = 87.5 and 80.5, outside the frame from x = 90, which crosses it.
        [InlineData(80, 95)]
        [InlineData(70, 91)]
        public void AStretchMovesASolidTheFrameCrosses_ThoughItsMiddleStandsOutside(double from, double to)
        {
            DxfDatabase db = Drawing(from, to);
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 150.0;

            DxfUnknownEntity solid = insert.BlockTableRecord.OfType<DxfUnknownEntity>().Single();
            Assert.Equal(from + 50, solid.GeometricExtents.Min.X, 9);
            Assert.Equal(to + 50, solid.GeometricExtents.Max.X, 9);
        }

        [Fact]
        public void ASolidTheFrameDoesNotReachIsRefused()
        {
            var error = Assert.Throws<ArgumentException>(() => Drawing(60, 70));
            Assert.Contains("no point in the stretch frame", error.Message);
        }

        [Fact]
        public void ARegionIsStillNoEntityToStretch()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Plate" };
            db.BlockTable.Add(block);
            var a = new GeoPoint3(92, 5, 0);
            var b = new GeoPoint3(98, 5, 0);
            var c = new GeoPoint3(95, 15, 0);
            block.AppendEntity(
                DxfUnknownEntity.CreateRegion(
                    DxfRegionShape.Create(
                        new DxfCurve[] { new DxfLine(a, b), new DxfLine(b, c), new DxfLine(c, a) },
                        null,
                        Tolerance.Default
                    ),
                    db
                )
            );
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -10,
                null
            );

            Assert.Throws<ArgumentException>(() =>
                block.AddStretchAction(width, new GeoPoint2(90, -5), new GeoPoint2(110, 55), block.ToList())
            );
        }
    }
}
