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

        // AutoCAD 2021: STRETCH of every point of a periodic spline of fit points moves it whole, its grips of every point do not.
        [Fact]
        public void EveryStretchPointOfAPeriodicSplineOfFitPointsMoved_MovesItWhole_AndItStaysPeriodic()
        {
            DxfSpline spline = PeriodicFit();
            GeoPoint3[] moved = spline.FitPoints.Select(p => P3(p.X + 3, p.Y + 4)).ToArray();

            spline.MoveStretchPointsAt(new[] { 0, 1, 2, 3, 4, 5 }, new GeoVector3(3, 4, 0));

            Assert.True(spline.IsPeriodic);
            Near(moved, spline.GetStretchPoints());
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

        /// <summary>
        /// The fit points after an edit of <see cref="PeriodicFit"/> and the control points AutoCAD 2021 then had (accoreconsole,
        /// one console for each, review of G50): the spline is no longer periodic, a closed spline of fit points with the
        /// derivative of the periodic curve at its seam as its two tangents, the same curve where only points moved.
        /// </summary>
        [Theory]
        [InlineData(
            "set 1",
            "0,0 30,5 30,15 20,15 8,22 0,0",
            "0,0 4.53636,-9.73232 31.063911,-5.670938 32.297993,18.38069 17.550729,11.634269 5.508156,31.50017 -3.491619,7.490931 0,0"
        )]
        [InlineData(
            "grip 0",
            "0,5 30,0 30,15 20,15 8,22 0,0 0,5",
            "0,5 2.146267,14.547168 33.231309,-16.779564 33.666406,19.57295 17.958184,11.151121 4.161864,34.880855 0.509616,-10.175338 -0.352844,3.430455 0,5"
        )]
        [InlineData(
            "grip 5",
            "0,0 30,0 30,15 20,15 8,22 0,5 0,0",
            "0,0 2.300514,-8.764745 33.31681,-11.165185 33.672784,18.805605 17.913155,11.779419 5.814956,29.739805 0.221059,9.357569 -0.383419,1.460791 0,0"
        )]
        [InlineData(
            "set 0",
            "0,5 30,0 30,15 20,15 8,22 0,5",
            "0,5 2.831894,-6.511646 33.026389,-11.890798 33.754673,18.862717 17.756471,11.76355 6.750752,29.731192 -1.749418,12.11138 0,5"
        )]
        [InlineData(
            "set 5",
            "0,5 30,0 30,15 20,15 8,22 0,5",
            "0,5 2.831894,-6.511646 33.026389,-11.890798 33.754673,18.862717 17.756471,11.76355 6.750752,29.731192 -1.749418,12.11138 0,5"
        )]
        [InlineData(
            "remove 0",
            "30,0 30,15 20,15 8,22 30,0",
            "30,0 33.073677,2.537 33.565397,19.591498 18.497938,11.54172 -2.889649,35.018194 23.624641,-5.262195 30,0"
        )]
        [InlineData(
            "remove 5",
            "30,0 30,15 20,15 8,22 30,0",
            "30,0 33.073677,2.537 33.565397,19.591498 18.497938,11.54172 -2.889649,35.018194 23.624641,-5.262195 30,0"
        )]
        [InlineData(
            "remove 4",
            "0,0 30,0 30,15 20,15 0,0",
            "0,0 1.969677,-6.041152 33.614252,-10.880658 33.344235,17.562414 14.656054,14.81893 -1.641398,5.034294 0,0"
        )]
        [InlineData(
            "insert 0",
            "0,0 12,-6 30,0 30,15 20,15 8,22 0,0",
            "0,0 1.99546,-4.057148 13.996157,-7.301066 32.090285,-5.698477 33.909475,18.878769 17.73024,11.778149 5.404433,31.522767 -3.481745,7.079049 0,0"
        )]
        [InlineData(
            "insert 1",
            "0,0 12,-6 30,0 30,15 20,15 8,22 0,0",
            "0,0 1.99546,-4.057148 13.996157,-7.301066 32.090285,-5.698477 33.909475,18.878769 17.73024,11.778149 5.404433,31.522767 -3.481745,7.079049 0,0"
        )]
        [InlineData(
            "insert 6",
            "0,0 30,0 30,15 20,15 8,22 0,0 12,-6 0,0",
            "0,0 -5.716691,2.713489 35.102469,-13.792948 33.5432,19.094026 17.741626,11.737969 6.173621,31.337092 -11.141547,-0.52121 20.841531,-9.12764 2.556582,-1.213509 0,0"
        )]
        public void APeriodicSplineOfFitPointsEdited_IsAClosedOneNotPeriodic_AsAutoCadMakesIt(
            string edit,
            string fit,
            string points
        )
        {
            DxfSpline spline = PeriodicFit();

            Edit(spline, edit);

            Assert.False(spline.IsPeriodic);
            Assert.True(spline.Closed);
            Close(Points(fit), spline.FitPoints);
            Close(Points(points), spline.ControlPoints);
        }

        // AutoCAD's answers once the point 1 has been set at (30, 5): the tangents stay, and a point moved off the seam, or one
        // put at an end, leaves the spline open.
        [Theory]
        [InlineData(
            "set 0",
            "0,5 30,5 30,15 20,15 8,22 0,0",
            "0,5 4.474638,-4.599901 31.163064,-6.219589 32.285203,18.487875 17.555619,11.593282 5.505398,31.523285 -3.491619,7.490931 0,0",
            false
        )]
        [InlineData(
            "grip 0",
            "0,5 30,5 30,15 20,15 8,22 0,0",
            "0,5 4.474638,-4.599901 31.163064,-6.219589 32.285203,18.487875 17.555619,11.593282 5.505398,31.523285 -3.491619,7.490931 0,0",
            false
        )]
        [InlineData(
            "set 5",
            "0,0 30,5 30,15 20,15 8,22 0,5",
            "0,0 4.53636,-9.73232 31.046018,-5.691956 32.317099,18.403131 17.4652,11.533806 7.216981,30.18468 -2.80236,11.012192 0,5",
            false
        )]
        [InlineData(
            "remove 5",
            "30,5 30,15 20,15 8,22 30,5",
            "30,5 31.491546,1.800033 32.213001,21.509669 18.434794,10.784337 -2.792953,31.280114 25.853073,13.896829 30,5",
            true
        )]
        [InlineData(
            "insert 6",
            "0,0 30,5 30,15 20,15 8,22 0,0 12,-6",
            "0,0 4.53636,-9.73232 31.049812,-5.691611 32.313047,18.402763 17.48334,11.535456 5.980302,32.192482 -9.242062,-4.830045 9.998881,-1.706794 12,-6",
            false
        )]
        public void TheClosedSplineSoMade_EditedAgain_KeepsItsTangents_AsAutoCadsDoes(
            string edit,
            string fit,
            string points,
            bool closed
        )
        {
            DxfSpline spline = PeriodicFit();
            spline.SetFitPointAt(1, P3(30, 5));

            Edit(spline, edit);

            Assert.False(spline.IsPeriodic);
            Assert.Equal(closed, spline.Closed);
            Close(Points(fit), spline.FitPoints);
            Close(Points(points), spline.ControlPoints);
        }

        private static GeoPoint3[] Points(string text) =>
            text.Split(' ')
                .Select(pair => pair.Split(','))
                .Select(pair =>
                    P3(
                        double.Parse(pair[0], System.Globalization.CultureInfo.InvariantCulture),
                        double.Parse(pair[1], System.Globalization.CultureInfo.InvariantCulture)
                    )
                )
                .ToArray();

        // AutoCAD's numbers were written to six places.
        private static void Close(IReadOnlyList<GeoPoint3> expected, IReadOnlyList<GeoPoint3> actual)
        {
            Assert.Equal(expected.Count, actual.Count);

            for (int i = 0; i < expected.Count; i++)
            {
                Assert.True(
                    expected[i].DistanceTo(actual[i]) < 2E-6,
                    "Point " + i + " is " + actual[i] + ", not " + expected[i] + "."
                );
            }
        }

        private static void Edit(DxfSpline spline, string edit)
        {
            string[] said = edit.Split(' ');
            int index = int.Parse(said[1], System.Globalization.CultureInfo.InvariantCulture);
            var by = new GeoVector3(0, 5, 0);

            if (said[0] == "set")
            {
                spline.SetFitPointAt(index, spline.GetFitPointAt(index) + by);
            }
            else if (said[0] == "grip")
            {
                spline.MoveGripPointsAt(new[] { index }, by);
            }
            else if (said[0] == "remove")
            {
                spline.RemoveFitPointAt(index);
            }
            else
            {
                spline.InsertFitPointAt(index, P3(12, -6));
            }
        }
    }
}
