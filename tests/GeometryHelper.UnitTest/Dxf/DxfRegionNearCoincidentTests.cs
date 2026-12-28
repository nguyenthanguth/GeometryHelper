using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Booleans of regions that all but coincide: wedges whose corners stand a half thousandth apart, and circles, ellipses and
    /// wedges thousands of kilometres across that lie a few thousandths from one another. Each was refused before; the areas
    /// add up as those of AutoCAD 2021 do.
    /// </summary>
    public class DxfRegionNearCoincidentTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static GeoPoint3 P(double x, double y, double z = 0.0) => new GeoPoint3(x, y, z);

        private static DxfRegionShape Make(params DxfCurve[] curves) => DxfRegionShape.Create(curves, null, Tol);

        private static DxfRegionShape Triangle(GeoPoint3 a, GeoPoint3 b, GeoPoint3 c) =>
            Make(new DxfLine(a, b), new DxfLine(b, c), new DxfLine(c, a));

        private static DxfRegionShape Circle(GeoPoint3 centre, GeoVector3 normal, double radius) =>
            Make(new DxfCircle(centre, normal, radius));

        private static double Area(DxfRegionShape shape) => shape?.Area ?? 0.0;

        // A + B = union + common, A = common + (A less B), B = common + (B less A), within what the tolerance allows along the
        // outlines.
        private static void TheAreasAddUp(DxfRegionShape a, DxfRegionShape b)
        {
            DxfRegionShape union = DxfRegionShape.Unite(new[] { a, b }, Tol);
            DxfRegionShape common = DxfRegionShape.Intersect(new[] { a, b }, Tol);
            DxfRegionShape left = DxfRegionShape.Subtract(new[] { a }, new[] { b }, Tol);
            DxfRegionShape right = DxfRegionShape.Subtract(new[] { b }, new[] { a }, Tol);
            double limit = Tol.EqualPoint * (a.Perimeter + b.Perimeter) + 1E-11 * (a.Area + b.Area);

            Assert.InRange(a.Area + b.Area - Area(union) - Area(common), -limit, limit);
            Assert.InRange(a.Area - Area(common) - Area(left), -limit, limit);
            Assert.InRange(b.Area - Area(common) - Area(right), -limit, limit);
        }

        // Each line starts where the one before it ends, to the last bit: AutoCAD 2021 takes a region's area from its lines, and
        // lost 7 units of 53 000 000 to ends 0.00045 apart.
        private static void TheLinesJoin(DxfRegionShape shape)
        {
            foreach (DxfRegionLoop loop in shape.Loops)
            {
                for (int i = 0; i < loop.Curves.Count; i++)
                {
                    DxfCurve next = loop.Curves[(i + 1) % loop.Curves.Count];
                    Assert.InRange(loop.Curves[i].EndPoint.DistanceTo(next.StartPoint), 0.0, 1E-9);
                }
            }
        }

        [Fact]
        public void AWedgeLessOneWhoseCornerStandsAHalfThousandthFromItsOwn_IsTwoTriangles()
        {
            DxfRegionShape a = Triangle(
                P(0, 0),
                P(-40339.224849216131, 23707.631374324392),
                P(-6016.0949138578617, -46401.631962722167)
            );
            DxfRegionShape b = Triangle(
                P(0.00044907208660044888, 0.0002198505424972132),
                P(-14300.201126718042, 13290.572817562355),
                P(1726.6083692833772, -19446.179615097561)
            );

            DxfRegionShape rest = DxfRegionShape.Subtract(new[] { b }, new[] { a }, Tol);

            Assert.Equal(2, rest.Loops.Count);
            // AutoCAD 2021: 127 568 341.8037 less the 74 104 144.495 they share.
            Assert.Equal(53464197.31, rest.Area, 0);
            TheLinesJoin(rest);
            TheAreasAddUp(a, b);
        }

        [Fact]
        public void AWedgeAndItselfMovedAHalfThousandth_AreUnited()
        {
            DxfRegionShape a = Triangle(
                P(-910, -220, 520),
                P(-437.3912516179974, -1068.8516785376453, 230.07766384245872),
                P(-1294.6648038198055, 164.97140593241514, 1375.4491028244274)
            );
            DxfRegionShape b = Triangle(
                P(-909.99994031293784, -220.0003148329404, 520.00038381984609),
                P(-437.39119193093529, -1068.8519933705857, 230.07804766230481),
                P(-1294.6647441327432, 164.97109109947473, 1375.4494866442735)
            );

            DxfRegionShape union = DxfRegionShape.Unite(new[] { a, b }, Tol);

            // AutoCAD 2021: 347 950.1949614.
            Assert.Equal(347950.19496, union.Area, 4);
            TheLinesJoin(union);
            TheAreasAddUp(a, b);
        }

        [Fact]
        public void ACircleAndOneInsideItTwoThousandthsOffItsEdge_FiveThousandKilometresAcross_AreCombined()
        {
            DxfRegionShape a = Circle(P(-5797721.5437670378, 412271.65578201524), GeoVector3.ZAxis, 5812361.2256312566);
            DxfRegionShape b = Circle(P(-2973374.3341664523, 211434.4317423132), GeoVector3.ZAxis, 2980882.3254336054);

            // As AutoCAD 2021: the union is the outer circle and the common part the inner one.
            Assert.Equal(a.Area, DxfRegionShape.Unite(new[] { a, b }, Tol).Area, a.Area * 1E-9);
            Assert.Equal(b.Area, DxfRegionShape.Intersect(new[] { a, b }, Tol).Area, b.Area * 1E-9);
            TheAreasAddUp(a, b);
        }

        [Fact]
        public void ACircleAndAnEllipseAroundItThatAllButTouch_ThousandsOfKilometresAcross_AreCombined()
        {
            var normal = new GeoVector3(-0.19181523220065916, 0.1960534047772324, -0.96164961351370681);
            DxfRegionShape a = Circle(
                P(-1655034.329577948, -2097227.451190792, -97406.212019131839),
                normal,
                2673311.1334840362
            );
            DxfRegionShape b = Make(
                new DxfEllipse(
                    P(-3232186.7239897861, -4096898.2110599792, -190496.67542482575),
                    normal,
                    new GeoVector3(-4723216.9364196993, 3646760.7079911167, 1685587.7482030671),
                    0.84212772741081543,
                    0.0,
                    2.0 * System.Math.PI
                )
            );

            TheAreasAddUp(a, b);
        }

        [Fact]
        public void AWedgeAndACircleThatPassByOneAnother_FiveThousandKilometresAcross_AreCombined()
        {
            DxfRegionShape a = Triangle(
                P(0.0010017269595947792, 0.001116486945029363),
                P(-5042606.3876959821, 27657.986925069708),
                P(572290.76794700045, -5010102.5361159723)
            );
            DxfRegionShape b = Circle(P(4691676.7280769208, 5229165.2600773815), GeoVector3.ZAxis, 7025382.5418303637);

            TheAreasAddUp(a, b);
        }

        [Fact]
        public void AWedgeAndACircleTheNotchOfWhichIsAThousandthWide_FiveThousandKilometresAcross_AreCombined()
        {
            DxfRegionShape a = Triangle(
                P(-0.00066038215792637114, 0.00035552131510291975),
                P(2135542.7441048417, -9233834.0029148757),
                P(8883973.46345816, 3301401.0216659554)
            );
            DxfRegionShape b = Circle(P(-4674299.2479828438, 2516441.42089728), GeoVector3.ZAxis, 5308629.8507678453);

            TheAreasAddUp(a, b);
        }

        [Fact]
        public void AWedgeAndAnEllipseThatPassByOneAnother_FiveThousandKilometresAcross_AreCombined()
        {
            DxfRegionShape a = Triangle(
                P(-0.00073817701913537917, -0.00013264497133478559),
                P(4306092.9110400239, -3650772.6168111097),
                P(2765714.3224191479, 4921524.2704809029)
            );
            DxfRegionShape b = Make(
                new DxfEllipse(
                    P(-5685175.3230708512, -1021584.116294011),
                    GeoVector3.ZAxis,
                    new GeoVector3(1153137.8625955069, -6417279.6111092754, 0),
                    0.88591672302499269,
                    0.0,
                    2.0 * System.Math.PI
                )
            );

            TheAreasAddUp(a, b);
        }
    }
}
