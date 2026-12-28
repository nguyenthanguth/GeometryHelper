using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The planar flag of a spline, as AutoCAD 2021 answered in the ghsp2 runs of 20 December 2026 (accoreconsole, its SPLINE
    /// command and SPLINEDIT, read back with entget): a spline whose points lie in one plane is saved with the flag 8 of group 70
    /// and the normal of the plane (210), one on a line with the flag 16 too, and the flags go when an edit takes the points out
    /// of the plane. A plane is taken within 1E-10: a fourth point 1E-10 off the plane of three was flat, 2E-10 not.
    /// </summary>
    public class DxfSplinePlanarTests
    {
        private static GeoPoint3 P3(double x, double y, double z) => new GeoPoint3(x, y, z);

        private static readonly GeoPoint3[] Zigzag = { P3(0, -20, 0), P3(10, -10, 0), P3(20, -20, 0), P3(30, -10, 0) };

        private static readonly double[] Clamped = { 0, 0, 0, 0, 1, 1, 1, 1 };

        private static int Flags(DxfSpline spline) =>
            int.Parse(spline.Item.Groups.First(g => g.TypeCode == 70).Value.Trim(), CultureInfo.InvariantCulture);

        private static bool HasNormal(DxfSpline spline) =>
            spline.Item.Groups.Any(g => g.TypeCode == 210 || g.TypeCode == 220 || g.TypeCode == 230);

        private static double[] Normal(DxfSpline spline)
        {
            double Of(int code) =>
                double.Parse(
                    spline.Item.Groups.First(g => g.TypeCode == code).Value.Trim(),
                    CultureInfo.InvariantCulture
                );

            return new[] { Of(210), Of(220), Of(230) };
        }

        private static DxfSpline Fitted(params GeoPoint3[] points) =>
            new DxfSpline { FitData = new DxfFitData(points, 3, 1E-10) };

        private static DxfSpline Controlled(params GeoPoint3[] points) =>
            new DxfSpline(3, false, false, false, points, Clamped, null, 1E-10, 1E-10);

        private static void AssertNormal(double x, double y, double z, DxfSpline spline)
        {
            double[] n = Normal(spline);
            Assert.Equal(x, n[0], 6);
            Assert.Equal(y, n[1], 6);
            Assert.Equal(z, n[2], 6);
        }

        [Fact]
        public void AFitSplineThroughFourPointsOfTheFloor_IsSavedPlanarWithItsNormal()
        {
            // AutoCAD: SPLINE 0,-20 10,-10 20,-20 30,-10 saved 70 1064 and the normal (0, 0, 1); the library saved 1056.
            DxfSpline spline = Fitted(Zigzag);

            Assert.Equal(1064, Flags(spline));
            Assert.True(spline.IsPlanar);
            AssertNormal(0, 0, 1, spline);
        }

        [Fact]
        public void AFitSplineThroughPointsInAPlaneOffTheFloor_KeepsThePlanesNormal()
        {
            // AutoCAD: the same four points at a height of 5 give 1064 and (0, 0, 1); through (0, 0), (10, 0, 10), (20, 0, 0)
            // and (30, 0, 10), in the wall of Y, 1064 and (0, 1, 0).
            DxfSpline high = Fitted(P3(0, 0, 5), P3(10, 10, 5), P3(20, 0, 5), P3(30, 10, 5));
            DxfSpline wall = Fitted(P3(0, 0, 0), P3(10, 0, 10), P3(20, 0, 0), P3(30, 0, 10));

            Assert.Equal(1064, Flags(high));
            AssertNormal(0, 0, 1, high);
            Assert.Equal(1064, Flags(wall));
            AssertNormal(0, 1, 0, wall);
        }

        [Fact]
        public void AFitSplineThroughPointsInATiltedPlane_GivesTheNormalOfThePlane()
        {
            // The plane z = x / 2, its normal along (1, 0, -2); AutoCAD gave (0.4472, 0, -0.8944), a side the library does not
            // follow, since it turns with the order of the points.
            DxfSpline spline = Fitted(P3(0, 0, 0), P3(10, 10, 5), P3(20, 0, 10), P3(30, 10, 15));

            Assert.Equal(1064, Flags(spline));
            double[] n = Normal(spline);
            Assert.Equal(1.0, Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]), 9);
            Assert.Equal(0.0, n[0] * 2.0 + n[2] * 1.0, 9);
            Assert.Equal(0.0, n[1], 9);
        }

        [Fact]
        public void AFitSplineThroughPointsNotInOnePlane_IsNotPlanar()
        {
            // AutoCAD: through (0, 0, 0), (10, 10, 5), (20, 0, 0) and (30, 10, 10) it saved 70 1056 and no normal.
            DxfSpline spline = Fitted(P3(0, 0, 0), P3(10, 10, 5), P3(20, 0, 0), P3(30, 10, 10));

            Assert.Equal(1056, Flags(spline));
            Assert.False(spline.IsPlanar);
            Assert.False(HasNormal(spline));
        }

        [Fact]
        public void APointOneTenthOfANanometreOffThePlane_IsInIt_AndTwoTenthsAreNot()
        {
            // AutoCAD: a fourth point 1E-10 above the floor still gave 1064, 2E-10 gave 1056; the library takes 5E-11 and 5E-10.
            DxfSpline within = Fitted(P3(0, 0, 0), P3(10, 10, 0), P3(20, 0, 0), P3(30, 10, 5E-11));
            DxfSpline past = Fitted(P3(0, 0, 0), P3(10, 10, 0), P3(20, 0, 0), P3(30, 10, 5E-10));

            Assert.Equal(1064, Flags(within));
            Assert.Equal(1056, Flags(past));
            Assert.False(HasNormal(past));
        }

        [Fact]
        public void AFitSplineThroughPointsOnALine_IsPlanarAndLinear_WithAutoCADsNormal()
        {
            // AutoCAD: 70 1080 (8 and 16); the normal (0, 0, 1) for a level line, (1, 0, 0) for a plumb one, and for the line
            // along (1, 1, 1) the vertical plane through it, (-0.7071, 0.7071, 0).
            DxfSpline level = Fitted(P3(0, 0, 0), P3(10, 0, 0), P3(20, 0, 0), P3(30, 0, 0));
            DxfSpline plumb = Fitted(P3(0, 0, 0), P3(0, 0, 10), P3(0, 0, 20), P3(0, 0, 30));
            DxfSpline slant = Fitted(P3(0, 0, 0), P3(10, 10, 10), P3(20, 20, 20), P3(30, 30, 30));

            Assert.Equal(1080, Flags(level));
            AssertNormal(0, 0, 1, level);
            Assert.Equal(1080, Flags(plumb));
            AssertNormal(1, 0, 0, plumb);
            Assert.Equal(1080, Flags(slant));
            AssertNormal(-Math.Sqrt(0.5), Math.Sqrt(0.5), 0, slant);
        }

        [Fact]
        public void ASplineOfControlPoints_IsFlaggedAsAutoCADFlagsIt()
        {
            // AutoCAD (SPLINE, method CV): 70 8 for control vertices in a plane, 0 for four of no plane, 24 for four on a line.
            DxfSpline flat = Controlled(P3(0, 0, 0), P3(10, 10, 0), P3(20, 0, 0), P3(30, 10, 0));
            DxfSpline bent = Controlled(P3(0, 0, 0), P3(10, 10, 5), P3(20, 0, 0), P3(30, 10, 10));
            DxfSpline line = Controlled(P3(0, 0, 0), P3(10, 0, 0), P3(20, 0, 0), P3(30, 0, 0));

            Assert.Equal(8, Flags(flat));
            AssertNormal(0, 0, 1, flat);
            Assert.Equal(0, Flags(bent));
            Assert.False(HasNormal(bent));
            Assert.Equal(24, Flags(line));
        }

        [Fact]
        public void AControlPointMovedWithinThePlane_KeepsTheFlag_AndOutOfItTakesFlagAndNormalOut()
        {
            // AutoCAD's SPLINEDIT, Move vertex: (10, 10) to (10, 5) stayed 70 8, to (10, 5, 7) gave 70 0 and no normal.
            DxfSpline spline = Controlled(P3(0, 0, 0), P3(10, 10, 0), P3(20, 0, 0), P3(30, 10, 0));

            spline.SetControlPointAt(1, P3(10, 5, 0));
            Assert.Equal(8, Flags(spline));
            AssertNormal(0, 0, 1, spline);

            spline.SetControlPointAt(1, P3(10, 5, 7));
            Assert.Equal(0, Flags(spline));
            Assert.False(HasNormal(spline));

            spline.SetControlPointAt(1, P3(10, 5, 0));
            Assert.Equal(8, Flags(spline));
            AssertNormal(0, 0, 1, spline);
        }

        [Fact]
        public void AFitPointMovedWithinThePlane_KeepsTheFlag_AndOutOfItTakesFlagAndNormalOut()
        {
            // AutoCAD's SPLINEDIT, Fit data, Move: (10, -10) to (10, -8) stayed 1064, to (10, -8, 6) gave 1056 and no normal.
            DxfSpline spline = Fitted(Zigzag);

            spline.SetFitPointAt(1, P3(10, -8, 0));
            Assert.Equal(1064, Flags(spline));

            spline.SetFitPointAt(1, P3(10, -8, 6));
            Assert.Equal(1056, Flags(spline));
            Assert.False(HasNormal(spline));
        }

        [Fact]
        public void APurgedFitSpline_KeepsTheFlagAndTheNormal()
        {
            // AutoCAD's SPLINEDIT, Fit data, Purge, took 1064 to 70 8 and kept the normal.
            DxfSpline spline = Fitted(Zigzag);

            spline.PurgeFitData();

            Assert.Equal(8, Flags(spline));
            AssertNormal(0, 0, 1, spline);
        }

        [Fact]
        public void AFileSplineOfFlatPointsSaved1056_IsNotRewrittenUntilItsPointsAreEdited()
        {
            DxfDatabase db = DxfDatabase.Parse(FileWith(1056, false));
            DxfSpline spline = ByHandle<DxfSpline>(db, "F00");
            string before = db.ToString();

            Assert.Equal(1056, Flags(spline));
            Assert.False(spline.IsPlanar);

            spline.SetFitPointAt(1, spline.GetFitPointAt(1));
            Assert.Equal(before, db.ToString());

            spline.SetFitPointAt(1, P3(10, -8, 0));
            Assert.Equal(1064, Flags(spline));
            AssertNormal(0, 0, 1, spline);
        }

        [Fact]
        public void AFileSplineOfAFlippedNormal_KeepsItWhileThePointsLieSquareToIt()
        {
            DxfDatabase db = DxfDatabase.Parse(FileWith(1064, true));
            DxfSpline spline = ByHandle<DxfSpline>(db, "F00");

            spline.SetFitPointAt(1, P3(10, -8, 0));

            Assert.Equal(1064, Flags(spline));
            AssertNormal(0, 0, -1, spline);
        }

        private static GeoPoint3 OffsetStart(DxfSpline spline) =>
            ((DxfSpline)spline.GetOffsetCurves(5.0)[0]).NurbsData.GetControlPoints()[0];

        [Fact]
        public void ASplineInAPlaneOf45Degrees_IsOffsetToTheSideItWasBeforeItCarriedANormal()
        {
            // The plane x = z, its normal along (1, 0, -1): the two parts of it are equal and the library turns it to the side
            // z is above nought on, as it does for the offset of a spline of no flag. Offset 5 starts at (0, -5, 0).
            DxfSpline spline = Controlled(P3(0, 0, 0), P3(10, 0, 10), P3(20, 5, 20), P3(0, 10, 0));

            Assert.Equal(8, Flags(spline));
            AssertNormal(-Math.Sqrt(0.5), 0, Math.Sqrt(0.5), spline);
            GeoPoint3 start = OffsetStart(spline);
            Assert.Equal(0.0, start.X, 9);
            Assert.Equal(-5.0, start.Y, 9);
            Assert.Equal(0.0, start.Z, 9);
        }

        [Fact]
        public void ASplineWhoseNormalIsUnitOnlyToTheLastDigits_IsOffsetByTheNormalDividedByItsLength_AsAFilesWasAlways()
        {
            // The normal of this tilted plane, (-0.7071067811865475, 0, 0.7071067811865475), is 1 less 2E-16 long: read back from
            // a file (here its own text), its offset divides it by its length, and starts at Y -4.8911598804451843, where the
            // normal undivided gave ...852. The offset of a spline of no normal at all started at ...852.
            DxfSpline made = Controlled(P3(0, 0, 0), P3(10, 3, 10), P3(20, 5, 20), P3(7, 10, 7));
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(made);
            var read = db.ModelSpace.OfType<DxfSpline>().Single();
            DxfSpline file = DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfSpline>().Single();

            foreach (DxfSpline spline in new[] { read, file })
            {
                GeoPoint3 start = OffsetStart(spline);

                Assert.Equal(0.73367398206677781, start.X);
                Assert.Equal(-4.8911598804451843, start.Y);
                Assert.Equal(0.73367398206677781, start.Z);
            }
        }

        [Fact]
        public void AZigzagOfNoNetArea_InAWallOrATiltedPlane_IsOffsetInItsPlane_WhereItThrewBeforeItCarriedANormal()
        {
            // The sum round (0, 0, 0), (10, 0, 10), (20, 0, 0), (30, 0, 10) has no area, so no plane was told and the offset
            // threw "does not lie in one plane"; so did the z = x / 2 zigzag. They carry their plane's normal now and offset in it.
            DxfSpline wall = Controlled(P3(0, 0, 0), P3(10, 0, 10), P3(20, 0, 0), P3(30, 0, 10));
            DxfSpline tilted = Controlled(P3(0, 0, 0), P3(10, 10, 5), P3(20, 0, 10), P3(30, 10, 15));

            GeoPoint3 inWall = OffsetStart(wall);
            Assert.Equal(-3.5355339059327378, inWall.X, 9);
            Assert.Equal(0.0, inWall.Y, 9);
            Assert.Equal(3.5355339059327378, inWall.Z, 9);

            GeoPoint3 inTilt = OffsetStart(tilted);
            Assert.Equal(2.98142396999972, inTilt.X, 9);
            Assert.Equal(-3.72677996249965, inTilt.Y, 9);
            Assert.Equal(1.49071198499986, inTilt.Z, 9);
        }

        [Fact]
        public void AControlPointMovedOntoTheLineOfTheOthers_MakesTheSplineStraight_AsAFreshOneIs()
        {
            // (0, 0), (10, 0), (20, 5), (30, 0) with the third moved to (20, 0): all four on a line, 70 24 as a spline made of
            // them is, not the 8 it had.
            DxfSpline spline = Controlled(P3(0, 0, 0), P3(10, 0, 0), P3(20, 5, 0), P3(30, 0, 0));
            Assert.Equal(8, Flags(spline));

            spline.SetControlPointAt(2, P3(20, 0, 0));

            Assert.Equal(Flags(Controlled(P3(0, 0, 0), P3(10, 0, 0), P3(20, 0, 0), P3(30, 0, 0))), Flags(spline));
            Assert.Equal(24, Flags(spline));
        }

        [Fact]
        public void ControlPointsMovedTwentyTimesByAFewTenthsOfTheSlack_EndWithTheFlagsAndNormalOfASplineMadeOfThem()
        {
            // The first two points move alternately, each time 0.9E-10 higher above the floor than the last, so that the plane
            // through the first three tilts by a little each time. Settled from all the points at the last move, as a fresh
            // spline is, the flags and the normal are those of one made of the points they end at, not the stale (0, 0, 1).
            DxfSpline spline = Controlled(P3(0, 0, 0), P3(10, 10, 0), P3(20, 0, 0), P3(30, 10, 0));

            for (int i = 1; i <= 20; i++)
            {
                spline.SetControlPointAt(i % 2, P3(i % 2 == 0 ? 0 : 10, i % 2 == 0 ? 0 : 10, i * 0.9E-10));
            }

            DxfSpline fresh = Controlled(spline.ControlPoints.ToArray());
            Assert.Equal(Flags(fresh), Flags(spline));
            double[] want = Normal(fresh);
            double[] have = Normal(spline);

            for (int axis = 0; axis < 3; axis++)
            {
                Assert.Equal(want[axis], have[axis], 14);
            }
        }

        [Fact]
        public void APlaneAMillionFromTheOrigin_IsTakenWithinTheSameTenthOfANanometre()
        {
            // AutoCAD (ghsp2, the tilted z = x / 2 and the floor, each shifted by 1E6 in X, Y and Z): flat for exact points,
            // not for a fourth point 1E-9 off the plane, so the slack is not relative to the size of the coordinates.
            DxfSpline flat = Controlled(
                P3(1E6, 1E6, 1E6),
                P3(1E6 + 10, 1E6 + 10, 1E6 + 5),
                P3(1E6 + 20, 1E6, 1E6 + 10),
                P3(1E6 + 30, 1E6 + 10, 1E6 + 15)
            );
            DxfSpline off = Controlled(
                P3(1E6, 1E6, 1E6),
                P3(1E6 + 10, 1E6 + 10, 1E6 + 5),
                P3(1E6 + 20, 1E6, 1E6 + 10),
                P3(1E6 + 30, 1E6 + 10, 1E6 + 15 + 1E-8)
            );

            Assert.Equal(8, Flags(flat));
            Assert.Equal(0, Flags(off));
            Assert.False(HasNormal(off));
        }

        [Fact]
        public void AStraightSplineOnASlope_IsOffsetInThePlaneNearestTheFloor_ThoughItsNormalIsAutoCADsVerticalOne()
        {
            // From (0, 0, 0) to (30, 0, 15): the flags 8 and 16, the normal AutoCAD wrote for such a line, (0, 1, 0); offset 5
            // starts at (0, -5, 0), the plane through the line nearest the floor, as before the normal was written.
            var line = new DxfSpline(
                1,
                false,
                false,
                false,
                new[] { P3(0, 0, 0), P3(30, 0, 15) },
                new[] { 0.0, 0, 1, 1 },
                null,
                1E-10,
                1E-10
            );
            DxfSpline fitted = Fitted(P3(0, 0, 0), P3(10, 0, 5), P3(20, 0, 10), P3(30, 0, 15));

            Assert.Equal(24, Flags(line));
            AssertNormal(0, 1, 0, line);
            Assert.Equal(1080, Flags(fitted));

            foreach (DxfSpline spline in new[] { line, fitted })
            {
                GeoPoint3 start = OffsetStart(spline);
                Assert.Equal(0.0, start.X, 9);
                Assert.Equal(-5.0, start.Y, 9);
                Assert.Equal(0.0, start.Z, 9);
            }
        }

        [Fact]
        public void AZigzagInAWall_IsFlatByTheThreePointsOfItsPlane_WhereTheSumRoundItIsNought()
        {
            // The sum round (0, 0), (10, 10), (20, 0), (30, 10) has no area, so no normal: the plane is taken through the first
            // point, the farthest from it and the farthest from their line, here in the wall of X and Z.
            DxfSpline spline = Controlled(P3(0, 0, 0), P3(10, 0, 10), P3(20, 0, 0), P3(30, 0, 10));

            Assert.Equal(8, Flags(spline));
            AssertNormal(0, 1, 0, spline);
        }

        [Fact]
        public void ASplineOfNoPlane_FlattenedByAScaleOfNoHeight_IsFlaggedPlanarWithTheNormalOfTheFloor()
        {
            // AutoCAD settles the flags when it writes: control points scaled (1, 1, 0) lie on the floor and are saved 70 8 with
            // the normal (0, 0, 1), where the library kept the 0 of the points they were.
            DxfSpline bent = Controlled(P3(0, 0, 0), P3(10, 10, 5), P3(20, 0, 0), P3(30, 10, 10));
            DxfSpline fitted = Fitted(P3(0, 0, 0), P3(10, 10, 5), P3(20, 0, 0), P3(30, 10, 10));

            Assert.Equal(0, Flags(bent));
            Assert.Equal(1056, Flags(fitted));

            bent.TransformBy(GeoTransform3.Scaling(1, 1, 0));
            fitted.TransformBy(GeoTransform3.Scaling(1, 1, 0));

            Assert.Equal(8, Flags(bent));
            Assert.True(bent.IsPlanar);
            AssertNormal(0, 0, 1, bent);
            Assert.Equal(1064, Flags(fitted));
            AssertNormal(0, 0, 1, fitted);
        }

        [Fact]
        public void ASplineFlattenedOntoALine_IsFlaggedPlanarAndLinear_WithAutoCADsNormal()
        {
            // The same points scaled (1, 0, 0) lie on the X axis: 70 24 as four control vertices on a line are saved, the
            // normal (0, 0, 1) of a level line.
            DxfSpline bent = Controlled(P3(0, 0, 0), P3(10, 10, 5), P3(20, 0, 0), P3(30, 10, 10));

            bent.TransformBy(GeoTransform3.Scaling(1, 0, 0));

            Assert.Equal(24, Flags(bent));
            AssertNormal(0, 0, 1, bent);
        }

        [Fact]
        public void APlanarSplineStretchedAlongOneAxis_KeepsItsFlagAndLeavesItsNormalSquareToItsPlane()
        {
            // The plane z = x / 2 stretched 3 times along X is z = x / 6, its normal along (1, 0, -6) and not the turned old one.
            DxfSpline spline = Controlled(P3(0, 0, 0), P3(10, 10, 5), P3(20, 0, 10), P3(30, 10, 15));

            spline.TransformBy(GeoTransform3.Scaling(3, 1, 1));

            Assert.Equal(8, Flags(spline));
            double[] n = Normal(spline);
            Assert.Equal(1.0, Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]), 9);
            Assert.Equal(0.0, n[0] * 6.0 + n[2] * 1.0, 9);
            Assert.Equal(0.0, n[1], 9);
        }

        [Fact]
        public void ASplineFlattenedToAPoint_LosesItsPlane_WithoutAThrow()
        {
            DxfSpline spline = Controlled(P3(0, 0, 0), P3(10, 10, 0), P3(20, 0, 0), P3(30, 10, 0));

            spline.TransformBy(GeoTransform3.Scaling(0, 0, 0));

            Assert.Equal(0, Flags(spline));
            Assert.False(HasNormal(spline));
        }

        [Fact]
        public void ASplineTurnedOrScaledAlike_KeepsTheFlagsItsRecordHad()
        {
            // A rigid or uniform transformation leaves the flags as the record has them, as before: a file spline of flat points
            // saved 1056 stays 1056 and gets no normal, until a non-uniform one settles it.
            DxfDatabase db = DxfDatabase.Parse(FileWith(1056, false));
            DxfSpline spline = ByHandle<DxfSpline>(db, "F00");

            spline.TransformBy(GeoTransform3.RotationZ(Math.PI / 6));
            spline.TransformBy(GeoTransform3.Scaling(2));

            Assert.Equal(1056, Flags(spline));
            Assert.False(HasNormal(spline));
        }

        [Fact]
        public void AKnotInsertedInASplineOfFlatPointsSaved0_SettlesItsFlagAndNormal()
        {
            // The points are flat and the record says 70 0: its new control points are settled as AutoCAD settles them at
            // write time, so the knot makes it 70 8 with the normal (0, 0, 1). Opened as a DXF it is 70 8 already, as
            // AutoCAD reads it (G48), so the record is taken as it stands.
            DxfDatabase db = DxfDatabase.AsWritten(DxfFile.Parse(ControlFileWith(0)));
            DxfSpline spline = ByHandle<DxfSpline>(db, "F00");

            Assert.Equal(0, Flags(spline));

            spline.InsertKnot(0.5);

            Assert.Equal(5, spline.NumControlPoints);
            Assert.Equal(8, Flags(spline));
            AssertNormal(0, 0, 1, spline);
        }

        [Fact]
        public void ADegreeRaisedInASplineOfFlatPointsSaved0_SettlesItsFlagAndNormal()
        {
            DxfDatabase db = DxfDatabase.Parse(ControlFileWith(0));
            DxfSpline spline = ByHandle<DxfSpline>(db, "F00");

            spline.ElevateDegree(4);

            Assert.Equal(8, Flags(spline));
            AssertNormal(0, 0, 1, spline);
        }

        [Fact]
        public void AKnotInsertedInASplineSaved8WithItsNormal_KeepsThemToTheBit()
        {
            DxfDatabase db = DxfDatabase.Parse(ControlFileWith(8));
            DxfSpline spline = ByHandle<DxfSpline>(db, "F00");

            spline.InsertKnot(0.5);

            Assert.Equal(8, Flags(spline));
            AssertNormal(0, 0, 1, spline);
        }

        /// <summary>The R2018 file of ezdxf holding a spline F00 of fit points alone, the zigzag, of the flags, its normal flipped where asked.</summary>
        private static string FileWith(int flags, bool flipped)
        {
            string G(int code, string value) =>
                code.ToString(CultureInfo.InvariantCulture).PadLeft(3) + "\n" + value + "\n";

            string record =
                G(0, "SPLINE")
                + G(5, "F00")
                + G(330, "17")
                + G(100, "AcDbEntity")
                + G(8, "0")
                + G(100, "AcDbSpline")
                + (flags == 1064 ? G(210, "0.0") + G(220, "0.0") + G(230, flipped ? "-1.0" : "1.0") : string.Empty)
                + G(70, flags.ToString(CultureInfo.InvariantCulture))
                + G(71, "3")
                + G(74, Zigzag.Length.ToString(CultureInfo.InvariantCulture))
                + G(42, "0.0000000001")
                + G(43, "0.0000000001")
                + G(44, "0.0000000001")
                + string.Concat(
                    Zigzag.Select(p =>
                        G(11, p.X.ToString("R", CultureInfo.InvariantCulture))
                        + G(21, p.Y.ToString("R", CultureInfo.InvariantCulture))
                        + G(31, p.Z.ToString("R", CultureInfo.InvariantCulture))
                    )
                );

            return DxfFileEzdxfDrawings
                .R2018.Replace("\r\n", "\n")
                .Replace("$HANDSEED\n  5\nA1\n", "$HANDSEED\n  5\nF01\n")
                .Replace(
                    "  0\nENDSEC\n  0\nSECTION\n  2\nOBJECTS\n",
                    record + "  0\nENDSEC\n  0\nSECTION\n  2\nOBJECTS\n"
                );
        }

        /// <summary>The R2018 file of ezdxf holding a spline F00 of four control points of the floor (the zigzag) and no fit points, of the flags, the normal given where flag 8 is.</summary>
        private static string ControlFileWith(int flags)
        {
            string G(int code, string value) =>
                code.ToString(CultureInfo.InvariantCulture).PadLeft(3) + "\n" + value + "\n";

            string record =
                G(0, "SPLINE")
                + G(5, "F00")
                + G(330, "17")
                + G(100, "AcDbEntity")
                + G(8, "0")
                + G(100, "AcDbSpline")
                + ((flags & 8) != 0 ? G(210, "0.0") + G(220, "0.0") + G(230, "1.0") : string.Empty)
                + G(70, flags.ToString(CultureInfo.InvariantCulture))
                + G(71, "3")
                + G(72, Clamped.Length.ToString(CultureInfo.InvariantCulture))
                + G(73, Zigzag.Length.ToString(CultureInfo.InvariantCulture))
                + G(74, "0")
                + G(42, "0.0000000001")
                + G(43, "0.0000000001")
                + string.Concat(Clamped.Select(k => G(40, k.ToString("R", CultureInfo.InvariantCulture))))
                + string.Concat(
                    Zigzag.Select(p =>
                        G(10, p.X.ToString("R", CultureInfo.InvariantCulture))
                        + G(20, p.Y.ToString("R", CultureInfo.InvariantCulture))
                        + G(30, p.Z.ToString("R", CultureInfo.InvariantCulture))
                    )
                );

            return DxfFileEzdxfDrawings
                .R2018.Replace("\r\n", "\n")
                .Replace("$HANDSEED\n  5\nA1\n", "$HANDSEED\n  5\nF01\n")
                .Replace(
                    "  0\nENDSEC\n  0\nSECTION\n  2\nOBJECTS\n",
                    record + "  0\nENDSEC\n  0\nSECTION\n  2\nOBJECTS\n"
                );
        }
    }
}
