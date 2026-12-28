using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The two forms of a periodic SPLINE in a DXF, as AutoCAD 2021 read them (accoreconsole, Database.DxfIn and DxfOut, G48 of
    /// 28 December 2026). The periodic form has N control points and N + 1 knots, one for each point of one period and one for
    /// its end, with the flag 2 of group 70: AutoCAD reads it as periodic. A record of clamped knots it reads as not periodic,
    /// its flag 2048 gone, its own periodic splines saved to a DXF among them. The flags 8 and 16 it works out anew from the
    /// points.
    /// </summary>
    public class DxfSplinePeriodicFormTests
    {
        private static string G(int code, string value) =>
            code.ToString(CultureInfo.InvariantCulture).PadLeft(3) + "\n" + value + "\n";

        private static string G(int code, double value) => G(code, value.ToString("R", CultureInfo.InvariantCulture));

        private static GeoPoint3 P3(double x, double y, double z = 0.0) => new GeoPoint3(x, y, z);

        private static readonly GeoPoint3[] Period = { P3(0, 0), P3(30, 0), P3(30, 15), P3(20, 15) };

        private static readonly double[] PeriodKnots = { 0, 30, 45, 55, 80 };

        // The clamped form AutoCAD 2021 gave the periodic cubic of the period above: its knots and its control points.
        private static readonly double[] ClampedKnots = { 0, 0, 0, 0, 30, 45, 55, 80, 80, 80, 80 };

        private static readonly GeoPoint3[] ClampedPoints =
        {
            P3(28.3766233766233, 11.22377622377622),
            P3(26.4285714285714, 15),
            P3(20, 15),
            P3(0, 0),
            P3(30, 0),
            P3(30, 8.076923076923076),
            P3(28.3766233766233, 11.22377622377622),
        };

        private static string Drawing(
            int flags,
            int degree,
            double[] knots,
            GeoPoint3[] points,
            double[] weights = null,
            GeoPoint3[] fit = null
        )
        {
            var record = new StringBuilder();
            record
                .Append(G(0, "SPLINE"))
                .Append(G(5, "F00"))
                .Append(G(330, "17"))
                .Append(G(100, "AcDbEntity"))
                .Append(G(8, "0"))
                .Append(G(100, "AcDbSpline"))
                .Append(G(70, flags.ToString(CultureInfo.InvariantCulture)))
                .Append(G(71, degree.ToString(CultureInfo.InvariantCulture)))
                .Append(G(72, knots.Length.ToString(CultureInfo.InvariantCulture)))
                .Append(G(73, points.Length.ToString(CultureInfo.InvariantCulture)))
                .Append(G(74, (fit?.Length ?? 0).ToString(CultureInfo.InvariantCulture)))
                .Append(G(42, "0.000000001"))
                .Append(G(43, "0.0000000001"));

            foreach (double knot in knots)
            {
                record.Append(G(40, knot));
            }

            for (int i = 0; i < points.Length; i++)
            {
                record.Append(G(10, points[i].X)).Append(G(20, points[i].Y)).Append(G(30, points[i].Z));

                if (weights != null)
                {
                    record.Append(G(41, weights[i]));
                }
            }

            foreach (GeoPoint3 point in fit ?? new GeoPoint3[0])
            {
                record.Append(G(11, point.X)).Append(G(21, point.Y)).Append(G(31, point.Z));
            }

            return DxfFileEzdxfDrawings
                .R2018.Replace("\r\n", "\n")
                .Replace("$HANDSEED\n  5\nA1\n", "$HANDSEED\n  5\nF01\n")
                .Replace(
                    "  0\nENDSEC\n  0\nSECTION\n  2\nOBJECTS\n",
                    record + "  0\nENDSEC\n  0\nSECTION\n  2\nOBJECTS\n"
                );
        }

        private static DxfSpline Read(string text) => ByHandle<DxfSpline>(DxfDatabase.Parse(text), "F00");

        private static int Group(DxfSpline spline, int code) =>
            int.Parse(spline.Item.Groups.First(g => g.TypeCode == code).Value.Trim(), CultureInfo.InvariantCulture);

        private static void AssertNurbs(DxfSpline spline, double[] knots, GeoPoint3[] points)
        {
            DxfNurbsData data = spline.NurbsData;
            Assert.Equal(knots.Length, data.GetKnots().Count);
            Assert.Equal(points.Length, data.GetControlPoints().Count);

            for (int i = 0; i < knots.Length; i++)
            {
                Assert.Equal(knots[i], data.GetKnots()[i], 9);
            }

            for (int i = 0; i < points.Length; i++)
            {
                Assert.True(
                    points[i].DistanceTo(data.GetControlPoints()[i]) < 1e-9,
                    $"point {i} is {data.GetControlPoints()[i]}, not {points[i]}"
                );
            }
        }

        [Theory]
        [InlineData(2059)]
        [InlineData(2051)]
        [InlineData(11)]
        [InlineData(3)]
        public void ThePeriodicForm_IsReadAsThePeriodicSplineAutoCadReads(int flags)
        {
            DxfSpline spline = Read(Drawing(flags, 3, PeriodKnots, Period));

            Assert.True(spline.IsPeriodic);
            Assert.True(spline.Closed);
            Assert.True(spline.IsPlanar);
            Assert.Equal(2059, Group(spline, 70));
            AssertNurbs(spline, ClampedKnots, ClampedPoints);
        }

        [Theory]
        [InlineData(1035)]
        [InlineData(3115)]
        public void ThePeriodicFormWithFitPointsAtTheKnots_IsReadPeriodic_With3339(int flags)
        {
            DxfSpline spline = Read(Drawing(flags, 3, PeriodKnots, Period));

            Assert.True(spline.IsPeriodic);
            Assert.Equal(3339, Group(spline, 70));
            Assert.Equal(5, spline.NumFitPoints);
        }

        [Theory]
        [InlineData(1, 5, 7)]
        [InlineData(2, 6, 9)]
        public void ThePeriodicFormOfAnotherDegree_IsReadPeriodic(int degree, int points, int knots)
        {
            // AutoCAD 2021: degree 1 through 4 points read with 5 control points and 7 knots, degree 2 of 4 points with 6 and 9.
            DxfSpline spline = Read(Drawing(2, degree, PeriodKnots, Period));

            Assert.True(spline.IsPeriodic);
            Assert.Equal(points, spline.NumControlPoints);
            Assert.Equal(knots, spline.NurbsData.GetKnots().Count);
        }

        [Fact]
        public void TheRationalPeriodicForm_KeepsItsWeights()
        {
            // AutoCAD 2021: 70 2063, 7 points, the first weight 1.251748251748251.
            DxfSpline spline = Read(Drawing(2063, 3, PeriodKnots, Period, new[] { 1.0, 2.0, 1.0, 1.0 }));

            Assert.True(spline.IsPeriodic);
            Assert.True(spline.IsRational);
            Assert.Equal(7, spline.NurbsData.GetWeights().Count);
            Assert.Equal(1.251748251748251, spline.NurbsData.GetWeights()[0], 12);
        }

        [Fact]
        public void TheFlag8OfThePeriodicForm_IsWorkedOutFromItsPoints()
        {
            GeoPoint3[] lifted = { P3(0, 0), P3(30, 0), P3(30, 15, 7), P3(20, 15) };

            Assert.Equal(2051, Group(Read(Drawing(2059, 3, PeriodKnots, lifted)), 70));
            Assert.Equal(2059, Group(Read(Drawing(2051, 3, PeriodKnots, Period)), 70));
        }

        [Theory]
        [InlineData(2057)]
        [InlineData(2049)]
        public void ThePeriodicFormWithoutTheFlag2_IsLeftAsItStands(int flags)
        {
            // AutoCAD 2021 refuses such a record (eGeneralModelingFailure).
            DxfSpline spline = Read(Drawing(flags, 3, PeriodKnots, Period));

            Assert.Equal(4, spline.NumControlPoints);
        }

        [Theory]
        [InlineData(2059, 11)]
        [InlineData(2051, 11)]
        [InlineData(2091, 11)]
        [InlineData(2315, 11)]
        [InlineData(11, 11)]
        public void AClampedRecord_IsNotPeriodic_AsAutoCadReadIt(int flags, int read)
        {
            // Its own periodic cubic AutoCAD 2021 saves to a DXF as 70 2059, clamped, and reads it back as 70 11.
            DxfSpline spline = Read(Drawing(flags, 3, ClampedKnots, ClampedPoints));

            Assert.False(spline.IsPeriodic);
            Assert.True(spline.Closed);
            Assert.Equal(read, Group(spline, 70));
            AssertNurbs(spline, ClampedKnots, ClampedPoints);
        }

        [Theory]
        [InlineData(3115)]
        [InlineData(3107)]
        [InlineData(3083)]
        [InlineData(1067)]
        [InlineData(1035)]
        public void AClampedRecordOfFitPointsAtTheKnots_IsReadAs1291(int flags)
        {
            DxfSpline spline = Read(Drawing(flags, 3, ClampedKnots, ClampedPoints));

            Assert.False(spline.IsPeriodic);
            Assert.Equal(1291, Group(spline, 70));
            Assert.Equal(5, spline.NumFitPoints);
        }

        [Fact]
        public void TheFlags8And16OfAControlPointSpline_AreWorkedOutFromItsPoints()
        {
            double[] knots = { 0, 0, 0, 0, 1, 2, 2, 2, 2 };
            GeoPoint3[] flat = { P3(0, 0), P3(10, 5), P3(20, -5), P3(30, 0), P3(40, 10) };
            GeoPoint3[] lifted = { P3(0, 0), P3(10, 5), P3(20, -5, 3), P3(30, 0), P3(40, 10) };
            GeoPoint3[] line = { P3(0, 0), P3(10, 0), P3(20, 0), P3(30, 0), P3(40, 0) };

            Assert.Equal(8, Group(Read(Drawing(0, 3, knots, flat)), 70));
            Assert.Equal(0, Group(Read(Drawing(8, 3, knots, lifted)), 70));
            Assert.Equal(24, Group(Read(Drawing(0, 3, knots, line)), 70));
        }

        [Fact]
        public void APeriodicSplineSavedToADxf_IsWrittenInThePeriodicForm_AndReadBackPeriodic()
        {
            var db = DxfDatabase.Parse(Drawing(2059, 3, PeriodKnots, Period));

            foreach (string text in new[] { Saved(db), db.ToText() })
            {
                DxfSpline written = Written(text);

                Assert.Equal(5, Group(written, 72));
                Assert.Equal(4, Group(written, 73));
                Assert.Equal(2059, Group(written, 70));
                Assert.True(Read(text).IsPeriodic);
                AssertNurbs(Read(text), ClampedKnots, ClampedPoints);
            }
        }

        [Fact]
        public void APeriodicSplineSavedToADxf_KeepsItsClampedDataInMemory()
        {
            var db = DxfDatabase.Parse(Drawing(2059, 3, PeriodKnots, Period));

            Saved(db);

            AssertNurbs(ByHandle<DxfSpline>(db, "F00"), ClampedKnots, ClampedPoints);
        }

        [Fact]
        public void ThePeriodicForm_IsReadByTheGeometryReader()
        {
            string text = Drawing(2059, 3, PeriodKnots, Period);
            string record = text.Substring(text.IndexOf("  0\nSPLINE\n  5\nF00\n", StringComparison.Ordinal));
            record = record.Substring(0, record.IndexOf("  0\nENDSEC\n", StringComparison.Ordinal));
            DxfDocument document = DxfReader.Parse(
                "  0\nSECTION\n  2\nENTITIES\n" + record + "  0\nENDSEC\n  0\nEOF\n"
            );

            // The curve of the 7 clamped points, closed.
            GeoSpline3 spline = Assert.Single(document.OfType<GeoSpline3>());
            Assert.Equal(7, spline.ControlPoints.Count);
            Assert.True(spline.IsClosed(new Tolerance(1e-3, 1e-5)));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void APeriodicSplineSavedToADwg_IsWrittenInThePeriodicForm_AndReadBackPeriodic(string version)
        {
            // AutoCAD 2021 keeps a periodic spline in a DWG by the period's points and knots, and refused to open the DWG
            // the library wrote of its own, 4 points and 5 knots not marked periodic.
            var db = DxfDatabase.Parse(Drawing(2059, 3, PeriodKnots, Period));
            var stream = new System.IO.MemoryStream();
            DwgWriter.Write(db, stream, version);

            stream.Position = 0;
            byte[] text = DwgReader.ToDxfBuffer(stream.ToArray(), out int length);
            DxfSpline written = ByHandle<DxfSpline>(DxfDatabase.AsWritten(DxfFile.Open(text, length)), "F00");
            Assert.Equal(5, Group(written, 72));
            Assert.Equal(4, Group(written, 73));

            stream.Position = 0;
            DxfSpline read = ByHandle<DxfSpline>(DwgReader.Open(stream), "F00");
            Assert.True(read.IsPeriodic);
            AssertNurbs(read, ClampedKnots, ClampedPoints);
        }

        [Fact]
        public void AStateOfTheUndoList_GivesBackThePeriodicSplineItHeld()
        {
            // OpenCAD2D keeps a step of its undo list by SaveState and reads it back from a stream: the record comes back as
            // the drawing held it, 70 3115 and periodic, not as AutoCAD reads a clamped record of a DXF.
            var db = DxfDatabase.AsWritten(DxfFile.Parse(Drawing(3115, 3, ClampedKnots, ClampedPoints)));
            var state = new System.IO.MemoryStream();
            db.SaveState(state);
            state.Position = 0;

            DxfSpline back = ByHandle<DxfSpline>(DxfDatabase.Open(state), "F00");

            Assert.True(back.IsPeriodic);
            Assert.Equal(3115, Group(back, 70));
            AssertNurbs(back, ClampedKnots, ClampedPoints);
        }

        private static string Saved(DxfDatabase db)
        {
            using (var stream = new System.IO.MemoryStream())
            {
                db.Save(stream);
                return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            }
        }

        // The record as written, read with nothing made of it.
        private static DxfSpline Written(string text) =>
            ByHandle<DxfSpline>(DxfDatabase.AsWritten(DxfFile.Parse(text)), "F00");
    }
}
