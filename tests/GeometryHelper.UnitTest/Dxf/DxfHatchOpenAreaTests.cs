using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A HATCH with a loop that is not closed has no area, as AutoCAD 2021 gives it none.</summary>
    public class DxfHatchOpenAreaTests
    {
        private static DxfHatch Square(DxfDatabase db)
        {
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            db.ModelSpace.AppendEntity(hatch);
            hatch.AppendLoop(
                DxfHatchLoopTypes.External | DxfHatchLoopTypes.Polyline,
                new[] { new GeoPoint2(0, 0), new GeoPoint2(20, 0), new GeoPoint2(20, 20), new GeoPoint2(0, 20) },
                null
            );
            return hatch;
        }

        [Fact]
        public void AHatchWithALooseLine_HasNoArea()
        {
            var db = new DxfDatabase("AC1032");
            DxfHatch hatch = Square(db);
            Assert.Equal(400.0, hatch.Area, 6);

            var line = new GeoLine3(new GeoPoint3(5, 5, 0), new GeoPoint3(15, 5, 0));
            hatch.AppendLoop(
                new DxfHatchLoop(DxfHatchLoopTypes.Default | DxfHatchLoopTypes.NotClosed, new object[] { line })
            );

            Assert.Throws<InvalidOperationException>(() => hatch.Area);
        }

        [Fact]
        public void AThinLoop_KeepsEveryCornerItHas()
        {
            var db = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            db.ModelSpace.AppendEntity(hatch);
            hatch.AppendLoop(
                DxfHatchLoopTypes.External | DxfHatchLoopTypes.Polyline,
                new[]
                {
                    new GeoPoint2(0, 0),
                    new GeoPoint2(100, 0),
                    new GeoPoint2(100, 0.0005),
                    new GeoPoint2(0, 0.0005),
                },
                null
            );

            var loop = (GeoPolygonArc3)hatch.GetLoopAt(0).Polyline;

            Assert.Equal(4, loop.Vertices.Count);
        }
    }
}
