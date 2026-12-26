using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A stretch action moves a 3DSOLID, a REGION or a surface it holds whole, as AutoCAD 2021 did with solids listed by a stretch: of boxes at x
    /// 92..98, 80..95 and 70..91 and a frame from x = 90, each went by the whole change of Width.
    /// </summary>
    public class DxfDynamicBlockStretchedSolidTests
    {
        private static DxfDatabase Drawing(double from = 92, double to = 98, string name = "3DSOLID")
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

            // A solid whose data the library wrote: the face of a region named a 3DSOLID, or left the body it is named.
            db = DxfDatabase.Parse(db.ToText().Replace("\nREGION\n", "\n" + name + "\n"));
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

        [Theory]
        // The frame holds the middle of the region's box, or only two of its corners.
        [InlineData(92, 98)]
        [InlineData(80, 95)]
        public void AStretchMovesARegionWholeAsItDoesASolid(double from, double to)
        {
            DxfDatabase db = Drawing(from, to, "REGION");
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 150.0;

            DxfUnknownEntity region = insert.BlockTableRecord.OfType<DxfUnknownEntity>().Single();
            Assert.Equal("REGION", region.DxfName);
            Assert.Equal(from + 50, region.GeometricExtents.Min.X, 9);
            Assert.Equal(to + 50, region.GeometricExtents.Max.X, 9);
            Assert.Equal(5.0, region.GeometricExtents.Min.Y, 9);
        }

        // AutoCAD 2021 moved a surface a stretch lists as it moved a solid.
        [Theory]
        [InlineData("PLANESURFACE")]
        [InlineData("SURFACE")]
        public void AStretchMovesASurfaceWhole(string name)
        {
            DxfDatabase db = Drawing(92, 98, name);
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 150.0;

            DxfUnknownEntity surface = insert.BlockTableRecord.OfType<DxfUnknownEntity>().Single();
            Assert.Equal(name, surface.DxfName);
            Assert.Equal(142.0, surface.GeometricExtents.Min.X, 9);
            Assert.Equal(148.0, surface.GeometricExtents.Max.X, 9);
        }

        // A box, a region of a square and of a circle, a plane surface and extruded surfaces of a line and a circle AutoCAD 2021
        // made, x = 40 to 50, each in a block with a stretch from x = 48 of a distance 100 set to 120: AutoCAD moved each
        // whole to 60 to 70.
        [Theory]
        [InlineData("box")]
        [InlineData("reg")]
        [InlineData("regc")]
        [InlineData("plsurf")]
        [InlineData("exsurf")]
        [InlineData("cylsurf")]
        public void AStretchMovesWhatAutoCadMadeWhereAutoCadDoes(string layer)
        {
            DxfDatabase db = Made();
            var block = new DxfBlockTableRecord { Name = "Plate" };
            db.BlockTable.Add(block);
            var body = (DxfUnknownEntity)db.ModelSpace.OfType<DxfUnknownEntity>().Single(e => e.Layer == layer).Clone();
            block.AppendEntity(body);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -30,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(48, -5), new GeoPoint2(120, 25), block.ToList());
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(insert);

            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 120.0;

            GeoAabb3 box = insert.BlockTableRecord.OfType<DxfUnknownEntity>().Single().GeometricExtents;
            Assert.Equal(60.0, box.Min.X, 6);
            Assert.Equal(70.0, box.Max.X, 6);
        }

        private static DxfDatabase Made()
        {
            var assembly = typeof(DxfDynamicBlockStretchedSolidTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Faces.stretched_2018.dxf.gz", StringComparison.Ordinal));

            using (var unpack = new GZipStream(assembly.GetManifestResourceStream(found), CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }

        // Of a BODY AutoCAD's answer is not known: no command makes one.
        [Fact]
        public void ABodyIsNoEntityToStretch()
        {
            var error = Assert.Throws<ArgumentException>(() => Drawing(92, 98, "BODY"));
            Assert.Contains("A stretch action takes", error.Message);
        }
    }
}
