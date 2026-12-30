using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The splits and offsets of an erased curve: AutoCAD 2021 gives them of an erased one as of any other (probed in
    /// accoreconsole with a line, circle, arc, ellipse, xline, ray, polyline and spline).
    /// </summary>
    public class DxfErasedCurveTests
    {
        private static IEnumerable<DxfCurve> Made(DxfDatabase db)
        {
            var polyline = new DxfPolyline();
            polyline.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            polyline.AddVertexAt(1, new GeoPoint2(10, 0), 0, 0, 0);
            polyline.AddVertexAt(2, new GeoPoint2(10, 10), 0, 0, 0);
            var curves = new DxfCurve[]
            {
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)),
                new DxfCircle(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 5),
                new DxfArc(new GeoPoint3(0, 0, 0), 5, 0, 2),
                new DxfEllipse(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, new GeoVector3(10, 0, 0), 0.5, 0, 2 * Math.PI),
                new DxfXline { BasePoint = new GeoPoint3(0, 0, 0), UnitDir = GeoVector3.XAxis },
                new DxfRay { BasePoint = new GeoPoint3(0, 0, 0), UnitDir = GeoVector3.XAxis },
                polyline,
            };

            foreach (DxfCurve curve in curves)
            {
                db.ModelSpace.AppendEntity(curve);
                yield return curve;
            }
        }

        private static string Said(Func<IReadOnlyList<DxfCurve>> ask)
        {
            try
            {
                return string.Join(";", ask().Select(c => Words(c)));
            }
            catch (Exception e) when (e is InvalidOperationException || e is NotSupportedException)
            {
                return e.GetType().Name;
            }
        }

        // A piece in words: its class and the numbers that place it.
        private static string Words(DxfCurve curve)
        {
            if (curve is DxfXline xline)
            {
                return "xline " + xline.BasePoint + " " + xline.UnitDir;
            }

            if (curve is DxfRay ray)
            {
                return "ray " + ray.BasePoint + " " + ray.UnitDir;
            }

            return curve.GetType().Name
                + " "
                + curve.GetPointAtParameter(curve.StartParam)
                + " "
                + curve.GetDistanceAtParameter(curve.EndParam);
        }

        [Fact]
        public void AnErasedCurve_IsSplitAndOffsetAsBeforeItWasErased()
        {
            var db = new DxfDatabase("AC1032");

            foreach (DxfCurve curve in Made(db).ToList())
            {
                double[] at = curve is DxfCircle || curve is DxfEllipse ? new[] { 1.0, 2.0 } : new[] { 0.5 };
                var asked = new Func<IReadOnlyList<DxfCurve>>[]
                {
                    () => curve.GetSplitCurves(at),
                    () => curve.GetOffsetCurves(1),
                    () => curve.GetOffsetCurvesGivenPlaneNormal(GeoVector3.ZAxis, 1),
                };
                List<string> before = asked.Select(Said).ToList();
                curve.Erase();

                Assert.Equal(before, asked.Select(Said).ToList());
                Assert.True(curve.IsErased);
            }
        }

        [Fact]
        public void AnErasedCurve_IsStillNotCloned()
        {
            var db = new DxfDatabase("AC1032");
            DxfCurve curve = Made(db).First();
            curve.Erase();

            Assert.Throws<InvalidOperationException>(() => curve.Clone());
            Assert.Throws<InvalidOperationException>(() => curve.GetTransformedCopy(GeoTransform3.Identity));
        }
    }
}
