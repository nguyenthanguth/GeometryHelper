using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A spline through fit points names, from R2013, how its points are given their parameters: the chord, its square root or
    /// one step each. The DWG reader keeps that kind, as the flag 64 or 128 of group 70 AutoCAD writes for it in DXF, so the
    /// curve read is the curve written and not the one of the chord.
    /// </summary>
    public class DwgFitSplineKindTests
    {
        [Theory]
        [InlineData("AC1027", DxfKnotParameterizationEnum.SqrtChord)]
        [InlineData("AC1027", DxfKnotParameterizationEnum.Uniform)]
        [InlineData("AC1032", DxfKnotParameterizationEnum.SqrtChord)]
        [InlineData("AC1032", DxfKnotParameterizationEnum.Uniform)]
        [InlineData("AC1032", DxfKnotParameterizationEnum.Chord)]
        public void AFitSplineOfAnyKnotKind_ComesBackFromDwgAsTheSameCurve(
            string version,
            DxfKnotParameterizationEnum kind
        )
        {
            // Five points 100 mm across, for which the three kinds give curves up to 20 mm apart.
            var db = new DxfDatabase("AC1032");
            var spline = new DxfSpline();
            db.ModelSpace.AppendEntity(spline);
            spline.FitData = new DxfFitData(
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(40, 1, 0),
                    new GeoPoint3(50, 30, 0),
                    new GeoPoint3(10, 25, 0),
                    new GeoPoint3(100, 0, 0),
                },
                3,
                0.0
            )
            {
                KnotParam = kind,
            };

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfSpline back = DwgReader.Open(stream).ModelSpace.OfType<DxfSpline>().Single();

            Assert.Equal(kind, back.FitData.KnotParam);
            Assert.Equal(spline.StartParam, back.StartParam, 6);
            Assert.Equal(spline.EndParam, back.EndParam, 6);

            var tolerance = new Tolerance(1E-6, 1E-6);

            for (int i = 0; i <= 20; i++)
            {
                double fraction = i / 20.0;
                GeoPoint3 expected = spline.GetPointAtParameter(
                    spline.StartParam + (spline.EndParam - spline.StartParam) * fraction
                );
                GeoPoint3 actual = back.GetPointAtParameter(
                    back.StartParam + (back.EndParam - back.StartParam) * fraction
                );
                Assert.True(expected.IsEqualTo(actual, tolerance), "the curve differs at " + fraction);
            }
        }
    }
}
