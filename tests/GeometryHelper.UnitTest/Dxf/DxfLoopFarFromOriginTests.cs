using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The areas of loops at site coordinates, seven and ten kilometres out: a loop whose curves end a little apart has the area
    /// it has at the origin, as AutoCAD 2021 gives it, not one wrong by the gap times the distance from (0, 0).
    /// </summary>
    public class DxfLoopFarFromOriginTests
    {
        private static readonly Tolerance Tolerance = new Tolerance(1E-3, 1E-5);

        private static GeoPoint3 At(double far, double x, double y, double z) =>
            new GeoPoint3(far + x, far * 0.7 + y, z);

        // A box 30.3 by 20.2 with a half circle on its right, the last side ending off the first one's start by the gap.
        private static DxfCurve[] Slot(double far, double gap, double z) =>
            new DxfCurve[]
            {
                new DxfLine(At(far, 0.0, 0.0, z), At(far, 30.3, 0.0, z)),
                new DxfArc(At(far, 30.3, 10.1, z), 10.1, 1.5 * Math.PI, 0.5 * Math.PI),
                new DxfLine(At(far, 30.3, 20.2, z), At(far, 0.0, 20.2, z)),
                new DxfLine(At(far, 0.0, 20.2, z), At(far, gap * 0.6, gap * 0.8, z)),
            };

        // Half an ellipse of radii 15.2 and 7.6 on its diameter, which ends off the ellipse by the gap.
        private static DxfCurve[] Half(double far, double gap, double z) =>
            new DxfCurve[]
            {
                new DxfEllipse(
                    At(far, 15.2, 0.3, z),
                    GeoVector3.ZAxis,
                    new GeoVector3(15.2, 0.0, 0.0),
                    0.5,
                    0.0,
                    Math.PI
                ),
                new DxfLine(At(far, 0.0, 0.3, z), At(far, 30.4 + gap * 0.6, 0.3 + gap * 0.8, z)),
            };

        // Within a millionth of a square millimetre, what the coordinates at 1e7, good to 0.000000002, allow.
        private static void Same(double here, double there) => Assert.InRange(there, here - 1E-6, here + 1E-6);

        private static IEnumerable<object> Edges(IEnumerable<DxfCurve> curves) =>
            curves.Select(c => c is DxfLine l ? (object)new GeoLine3(l.StartPoint, l.EndPoint) : c.GetGeCurve());

        private static double Hatched(IEnumerable<DxfCurve> curves)
        {
            var database = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            database.ModelSpace.AppendEntity(hatch);
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
            hatch.AppendLoop(new DxfHatchLoop(DxfHatchLoopTypes.External, Edges(curves)));
            return hatch.Area;
        }

        [Theory]
        [InlineData(1E5, 1E-6)]
        [InlineData(1E6, 9E-4)]
        [InlineData(1E7, 0.0)]
        [InlineData(1E7, 1E-6)]
        [InlineData(1E7, 9E-4)]
        public void ARegionOfLinesAndArcsFarOut_HasTheAreaItHasAtTheOrigin(double far, double gap)
        {
            double there = DxfRegionShape.Create(Slot(far, gap, 0.0), null, Tolerance).Area;
            double here = DxfRegionShape.Create(Slot(0.0, gap, 0.0), null, Tolerance).Area;

            Same(here, there);
            Assert.InRange(there, 772.28, 772.31);
        }

        [Theory]
        [InlineData(1E5, 9E-4)]
        [InlineData(1E7, 0.0)]
        [InlineData(1E7, 1E-6)]
        public void ARegionOfAnEllipseAndALineFarOut_HasTheAreaItHasAtTheOrigin(double far, double gap)
        {
            double there = DxfRegionShape.Create(Half(far, gap, 0.0), null, Tolerance).Area;
            double here = DxfRegionShape.Create(Half(0.0, gap, 0.0), null, Tolerance).Area;

            Same(here, there);
            // The gap itself moves the area by 0.011 at most here.
            Assert.InRange(there, 181.44, 181.47);
        }

        // The normal of the loop was taken from the sum about (0, 0) too: at the height 5000, ends 0.000001 apart tipped it
        // over, and the curves were refused as not lying in one plane.
        [Theory]
        [InlineData(0.0, 1E-6)]
        [InlineData(0.0, 9E-4)]
        [InlineData(1E7, 1E-6)]
        public void CurvesWithEndsApartAtAHeight_MakeARegion(double far, double gap)
        {
            DxfRegionShape slot = DxfRegionShape.Create(Slot(far, gap, 5000.0), null, Tolerance);
            DxfRegionShape half = DxfRegionShape.Create(Half(far, gap, 5000.0), null, Tolerance);

            Assert.InRange(slot.Area, 772.28, 772.31);
            Assert.InRange(half.Area, 181.44, 181.47);
        }

        // A sliver of 0.1 square units, tilted, 9 000 out, where the sum is still taken about (0, 0): ends 0.0000000008 apart
        // tipped its normal by 0.00006, and it was refused as not lying in one plane. A boolean cuts such slivers out.
        [Fact]
        public void ASliverTiltedNineThousandOut_WithEndsAHairApart_MakesARegion()
        {
            double height = 0.05;
            double radius = (1.5 * 1.5 + height * height) / (2.0 * height);
            double from = Math.Atan2(radius - height, 1.5);
            var curves = new DxfCurve[]
            {
                new DxfArc(new GeoPoint3(0.0, height - radius, 0.0), radius, from, Math.PI - from),
                new DxfLine(new GeoPoint3(-1.5, 0.0, 0.0), new GeoPoint3(1.5, 8E-10, 0.0)),
            };
            var tilt = GeoTransform3.RotationAxis(new GeoVector3(1.0, 1.0, 0.0), 0.7);
            var away = GeoTransform3.Translation(new GeoVector3(9000.0, -6300.0, 2000.0));

            foreach (DxfCurve curve in curves)
            {
                curve.TransformBy(tilt);
                curve.TransformBy(away);
            }

            DxfRegionShape sliver = DxfRegionShape.Create(curves, null, Tolerance);

            // Two thirds of the chord times the height, and a fifth of a thousandth for the bow of the arc.
            Assert.InRange(sliver.Area, 0.10001, 0.10003);
        }

        // AutoCAD 2021 gives the HATCH of these edges 772.296927 at the origin and at 1e7 alike.
        [Theory]
        [InlineData(0.0, 1E-6)]
        [InlineData(1E5, 1E-6)]
        [InlineData(1E7, 0.0)]
        [InlineData(1E7, 1E-6)]
        [InlineData(1E7, 9E-4)]
        public void AHatchOfEdgesFarOut_HasTheAreaItHasAtTheOrigin(double far, double gap)
        {
            Same(Hatched(Slot(0.0, gap, 0.0)), Hatched(Slot(far, gap, 0.0)));
            Same(Hatched(Half(0.0, gap, 0.0)), Hatched(Half(far, gap, 0.0)));
            Assert.InRange(Hatched(Slot(far, gap, 0.0)), 772.28, 772.31);
        }

        // A closed spline cut in no way, a circle's quarter as a spline and the chords back, at 1e7.
        [Fact]
        public void AHatchOfASplineAndLinesFarOut_HasTheAreaItHasAtTheOrigin()
        {
            object[] Loop(double far) =>
                new object[]
                {
                    new GeoSpline3(
                        3,
                        new[]
                        {
                            At(far, 0.0, 0.0, 0.0),
                            At(far, 3.3, 8.8, 0.0),
                            At(far, 17.7, 11.1, 0.0),
                            At(far, 30.3, 0.0, 0.0),
                        },
                        new[] { 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0, 1.0 },
                        null
                    ),
                    new GeoLine3(At(far, 30.3, 0.0, 0.0), At(far, 0.0, 0.0, 0.0)),
                };

            double Area(double far)
            {
                var database = new DxfDatabase("AC1032");
                var hatch = new DxfHatch();
                database.ModelSpace.AppendEntity(hatch);
                hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
                hatch.AppendLoop(new DxfHatchLoop(DxfHatchLoopTypes.External, Loop(far)));
                return hatch.Area;
            }

            Same(Area(0.0), Area(1E7));
        }

        [Fact]
        public void AHatchOfAPolylineFarOut_HasTheAreaItHasAtTheOrigin()
        {
            double Area(double far)
            {
                var database = new DxfDatabase("AC1032");
                var hatch = new DxfHatch();
                database.ModelSpace.AppendEntity(hatch);
                hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
                hatch.AppendLoop(
                    DxfHatchLoopTypes.External,
                    new[]
                    {
                        new GeoPoint2(far + 0.1, far * 0.7 + 0.2),
                        new GeoPoint2(far + 30.3, far * 0.7 + 0.7),
                        new GeoPoint2(far + 30.9, far * 0.7 + 20.2),
                        new GeoPoint2(far + 11.1, far * 0.7 + 27.7),
                        new GeoPoint2(far + 0.3, far * 0.7 + 20.9),
                    },
                    new[] { 0.0, 0.3, 0.0, 0.0, 0.0 }
                );
                return hatch.Area;
            }

            Same(Area(0.0), Area(1E7));
        }
    }
}
