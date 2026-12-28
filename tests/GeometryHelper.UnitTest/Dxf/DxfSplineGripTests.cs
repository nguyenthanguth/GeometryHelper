using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The grips and stretch points of a SPLINE as AutoCAD 2021 gave them (accoreconsole, a .NET probe calling GetGripPoints,
    /// MoveGripPointsAt, GetStretchPoints and MoveStretchPointsAt, G50 of 29 December 2026): of a periodic spline of control
    /// points the points of one period, four for the cubic of the knots 0, 30, 45, 55 and 80, which stays periodic when one is
    /// moved; of a spline of fit points its fit points.
    /// </summary>
    public class DxfSplineGripTests
    {
        private static GeoPoint3 P3(double x, double y) => new GeoPoint3(x, y, 0);

        private static readonly GeoPoint3[] Period = { P3(0, 0), P3(10, 0), P3(15, 8), P3(10, 16) };

        private static readonly double[] PeriodKnots = { 0, 30, 45, 55, 80 };

        private static DxfDatabase PeriodicDrawing(GeoPoint3[] period, double[] weights) =>
            DxfDatabase.Parse(
                DxfSplinePeriodicFormTests.Drawing(weights == null ? 2051 : 2055, 3, PeriodKnots, period, weights)
            );

        private static DxfSpline Periodic(GeoPoint3[] period, double[] weights = null) =>
            ByHandle<DxfSpline>(PeriodicDrawing(period, weights), "F00");

        private static DxfSpline PeriodicFit()
        {
            var drawing = new DxfDatabase("AC1032");
            var spline = new DxfSpline(
                1,
                false,
                false,
                false,
                new[] { P3(0, 0), P3(30, 0) },
                new[] { 0.0, 0, 1, 1 },
                null,
                1E-10,
                1E-10
            );
            drawing.ModelSpace.AppendEntity(spline);
            spline.FitData = new DxfFitData(new[] { P3(0, 0), P3(30, 0), P3(30, 15), P3(20, 15), P3(8, 22) }, 3, 0.0)
            {
                Periodic = true,
            };
            return spline;
        }

        private static DxfDatabase DwgRoundTrip(DxfDatabase drawing)
        {
            using (var stream = new System.IO.MemoryStream())
            {
                DwgWriter.Write(drawing, stream, "AC1032");
                stream.Position = 0;
                return DwgReader.Open(stream);
            }
        }

        private static void Near(IReadOnlyList<GeoPoint3> expected, IReadOnlyList<GeoPoint3> actual)
        {
            Assert.Equal(expected.Count, actual.Count);

            for (int i = 0; i < expected.Count; i++)
            {
                Assert.True(
                    expected[i].DistanceTo(actual[i]) < 1E-9,
                    "Point " + i + " is " + actual[i] + ", not " + expected[i] + "."
                );
            }
        }

        [Fact]
        public void APeriodicSplineOfControlPoints_HasThePointsOfOnePeriodForGrips()
        {
            DxfSpline spline = Periodic(Period);

            Near(Period, spline.GetGripPoints());
            Near(Period, spline.GetStretchPoints());
            Assert.Equal(7, spline.ControlPoints.Count);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(2, false)]
        [InlineData(3, false)]
        [InlineData(0, true)]
        [InlineData(3, true)]
        public void AGripOfAPeriodicSplineMoved_LeavesItPeriodic_WithTheOtherPointsAndItsKnots(int index, bool rational)
        {
            double[] weights = rational ? new[] { 1.0, 2.0, 1.0, 0.5 } : null;
            DxfDatabase drawing = PeriodicDrawing(Period, weights);
            DxfSpline spline = ByHandle<DxfSpline>(drawing, "F00");
            var moved = (GeoPoint3[])Period.Clone();
            moved[index] = P3(moved[index].X, moved[index].Y + 5);
            DxfNurbsData expected = Periodic(moved, weights).NurbsData;

            spline.MoveGripPointsAt(new[] { index, index }, new GeoVector3(0, 5, 0));

            Assert.True(spline.IsPeriodic);
            Assert.True(spline.Closed);
            Near(moved, spline.GetGripPoints());
            Near(expected.GetControlPoints().ToList(), spline.ControlPoints);
            Assert.Equal(expected.GetKnots().ToList(), spline.Knots);
            Assert.Equal(expected.GetWeights().ToList(), spline.Weights);

            // Saved and read again as AutoCAD reads a DXF and a DWG, it is periodic with the same grips.
            foreach (DxfDatabase saved in new[] { DxfDatabase.Parse(drawing.ToText()), DwgRoundTrip(drawing) })
            {
                DxfSpline read = ByHandle<DxfSpline>(saved, "F00");
                Assert.True(read.IsPeriodic);
                Near(moved, read.GetGripPoints());
            }
        }

        [Fact]
        public void StretchPointsMoved_AllOfThem_MoveThePeriodicSpline_WhichStaysPeriodic()
        {
            DxfSpline spline = Periodic(Period);

            spline.MoveStretchPointsAt(new[] { 0, 1, 2, 3 }, new GeoVector3(3, 4, 0));

            Assert.True(spline.IsPeriodic);
            Near(Period.Select(p => P3(p.X + 3, p.Y + 4)).ToArray(), spline.GetStretchPoints());
        }

        [Fact]
        public void GripsOfASplineOfFitPoints_AreItsFitPoints_AndTheSeamOfAPeriodicOneMovesOnce()
        {
            DxfSpline spline = PeriodicFit();
            Near(spline.FitPoints, spline.GetGripPoints());

            spline.MoveGripPointsAt(new[] { 0, 5 }, new GeoVector3(0, 5, 0));

            Assert.True(spline.IsPeriodic);
            Near(new[] { P3(0, 5), P3(30, 0), P3(30, 15), P3(20, 15), P3(8, 22), P3(0, 5) }, spline.GetGripPoints());
        }

        [Fact]
        public void GripsOfAnOpenSpline_AreItsControlPoints_AndMoveThemAsSetControlPointAt()
        {
            DxfSpline Open() =>
                new DxfSpline(3, false, false, false, Period, new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 }, null, 1E-10, 1E-10);
            DxfSpline spline = Open();
            DxfSpline other = Open();
            Near(Period, spline.GetGripPoints());

            spline.MoveGripPointsAt(new[] { 1 }, new GeoVector3(0, 5, 0));
            other.SetControlPointAt(1, P3(10, 5));

            Near(other.ControlPoints, spline.ControlPoints);
        }

        [Fact]
        public void APeriodicSplineOfADrawingSavedWithoutItsSkippedHandles_IsWrittenPeriodic_AndTheDrawingIsNotChanged()
        {
            // Read back as a state of the drawing, its record stands clamped as it was read, not written anew since.
            DxfDatabase drawing = DxfDatabase.ParseState(PeriodicDrawing(Period, null).File.ToText());
            drawing.File.SetSkippedHandles(new HashSet<ulong> { 0xE0001UL });
            string before = drawing.File.ToText();
            var saved = new System.IO.MemoryStream();

            drawing.Save(saved);

            saved.Position = 0;
            DxfSpline read = ByHandle<DxfSpline>(DxfDatabase.Open(saved), "F00");
            Assert.True(read.IsPeriodic);
            Near(Period, read.GetGripPoints());
            Assert.Equal(before, drawing.File.ToText());
        }

        [Fact]
        public void AGripThatIsNot_IsRefused_AndNothingIsMoved()
        {
            DxfSpline spline = Periodic(Period);

            Assert.Throws<ArgumentNullException>(() => spline.MoveGripPointsAt(null, default));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                spline.MoveGripPointsAt(new[] { 0, 4 }, new GeoVector3(1, 0, 0))
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                spline.MoveStretchPointsAt(new[] { -1 }, new GeoVector3(1, 0, 0))
            );
            Assert.Throws<ArgumentException>(() =>
                spline.MoveGripPointsAt(new[] { 0 }, new GeoVector3(double.NaN, 0, 0))
            );
            Near(Period, spline.GetGripPoints());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(5)]
        public void TheSeamOfAPeriodicSplineOfFitPointsMoved_IsOneFitPointStill(int index)
        {
            DxfSpline spline = PeriodicFit();

            spline.SetFitPointAt(index, P3(0, 5));

            Assert.True(spline.IsPeriodic);
            Near(new[] { P3(0, 5), P3(30, 0), P3(30, 15), P3(20, 15), P3(8, 22), P3(0, 5) }, spline.FitPoints);
        }
    }
}
