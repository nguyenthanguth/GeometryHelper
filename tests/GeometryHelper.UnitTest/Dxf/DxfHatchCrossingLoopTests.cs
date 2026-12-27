using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// HATCHes whose loops run through one another, filled by AutoCAD 2021 by the even-odd rule, and pattern lines that only
    /// touch a circle where something else meets them, measured in its console by saving as R12 and by EXPLODE.
    /// </summary>
    public class DxfHatchCrossingLoopTests
    {
        // A rectangle 269.484 by 111.361 and a triangle of 1070 square units half out of it: AutoCAD fills what lies in one
        // of the two alone, 30 144.2 in all; the two added up are 31 080, the two as one 30 612.
        [Theory]
        [InlineData(DxfHatchStyle.Normal)]
        [InlineData(DxfHatchStyle.Outer)]
        [InlineData(DxfHatchStyle.Ignore)]
        public void TwoExternalLoopsThatCross_AreFilledWhereOneOfThemLies(DxfHatchStyle style)
        {
            var hatch = new DxfHatch { HatchStyle = style };
            Loop(hatch, (0, 0), (269.484, 0), (269.484, 111.361), (0, 111.361));
            Loop(hatch, (-26.866, 100.61), (51.17, 100.61), (12.152, 128.033));

            Assert.InRange(Filled(hatch), 30144.1, 30144.3);
        }

        // Two squares 100 by 100, one 50 to the right and 50 up of the other: 15 000 square units, the 2 500 they share left out.
        [Fact]
        public void TwoSquaresThatOverlap_LeaveWhatTheyShareOpen()
        {
            var hatch = new DxfHatch();
            Loop(hatch, (0, 0), (100, 0), (100, 100), (0, 100));
            Loop(hatch, (50, 50), (150, 50), (150, 150), (50, 150));

            Assert.Equal(15000.0, Filled(hatch), 6);
        }

        // A diamond over the top side of a rectangle, running through it at its own left and right corners, so that no side
        // crosses another between its ends: AutoCAD fills 7 500 square units, the diamond's lower half left open.
        [Theory]
        [InlineData(0.0)]
        [InlineData(1E-4)]
        public void ALoopThatRunsThroughAnotherAtACorner_IsFilledByTheEvenOddRule(double off)
        {
            var hatch = new DxfHatch();
            Loop(hatch, (175, 50), (200, 100 + off), (175, 150), (150, 100 + off));
            Loop(hatch, (50, 50), (200, 50), (200, 100), (50, 100));

            Assert.Equal(7500.0, Filled(hatch), 1);
        }

        // Lines up the drawing 10 apart, a rectangle 300 by 120, loose lines across it and two loose circles of radius 50
        // resting on the line x = 180, one of them where the rectangle's bottom is: AutoCAD draws that line whole.
        [Fact]
        public void ACircleTouchingAPatternLineWhereAnEdgeGoesThrough_AddsNoCrossingOfItsOwn()
        {
            var hatch = new DxfHatch { HatchStyle = DxfHatchStyle.Ignore };
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternSpace = 10.0;
            hatch.PatternAngle = Math.PI / 2.0;
            Loop(hatch, (0, 0), (300, 0), (300, 120), (0, 120));
            const DxfHatchLoopTypes loose = DxfHatchLoopTypes.External | DxfHatchLoopTypes.NotClosed;
            hatch.AppendLoop(Edges(loose, new GeoLine3(new GeoPoint3(30, 70, 0), new GeoPoint3(270, 30, 0))));
            hatch.AppendLoop(Edges(loose, new GeoCircle3(new GeoPoint3(230, 0, 0), new GeoVector3(0, 0, 1), 50)));
            hatch.AppendLoop(Edges(loose, new GeoCircle3(new GeoPoint3(230, 30, 0), new GeoVector3(0, 0, 1), 50)));

            GeoLine2 line = Assert.Single(hatch.GetHatchLinesData(), l =>
                Math.Abs(l.StartPoint.X - 180.0) < 1E-6 && Math.Abs(l.EndPoint.X - 180.0) < 1E-6
            );
            Assert.Equal(120.0, line.StartPoint.DistanceTo(line.EndPoint), 6);
        }

        private static DxfHatchLoop Edges(DxfHatchLoopTypes flags, params object[] curves) =>
            new DxfHatchLoop(flags, curves);

        private static void Loop(DxfHatch hatch, params (double X, double Y)[] corners) =>
            hatch.AppendLoop(DxfHatchLoopTypes.External, corners.Select(c => new GeoPoint2(c.X, c.Y)).ToArray(), null);

        private static double Filled(DxfHatch hatch) =>
            hatch
                .FillSolids()
                .OfType<DxfSolid>()
                .Sum(solid =>
                {
                    GeoPoint3 a = solid.GetPointAt(0);
                    GeoPoint3 b = solid.GetPointAt(1);
                    GeoPoint3 c = solid.GetPointAt(2);
                    GeoPoint3 d = solid.GetPointAt(3);
                    return Math.Abs(
                            a.X * b.Y
                                - b.X * a.Y
                                + (b.X * d.Y - d.X * b.Y)
                                + (d.X * c.Y - c.X * d.Y)
                                + (c.X * a.Y - a.X * c.Y)
                        ) / 2.0;
                });
    }
}
