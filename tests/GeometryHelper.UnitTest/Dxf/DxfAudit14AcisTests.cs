using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfAudit14AcisTests
    {
        private static readonly Tolerance DefaultTolerance = new Tolerance(1E-3, 1E-5);

        [Fact]
        public void Audit23_TiltedAsymmetricTriangle_OriginLiesOnPlaneAndIsCoplanarWithItself()
        {
            var p0 = new GeoPoint3(10.0, 0.0, 0.0);
            var p1 = new GeoPoint3(0.0, 10.0, 0.0);
            var p2 = new GeoPoint3(0.0, 0.0, 10.0);
            var curves = new DxfCurve[] { new DxfLine(p0, p1), new DxfLine(p1, p2), new DxfLine(p2, p0) };

            DxfRegionShape shape = DxfRegionShape.Create(curves, null, DefaultTolerance);

            Assert.True(shape.IsCoplanarWith(shape, DefaultTolerance));
            DxfRegionShape united = DxfRegionShape.Unite(new[] { shape }, DefaultTolerance);
            Assert.NotNull(united);
            Assert.Equal(shape.Area, united.Area, 6);
        }

        [Fact]
        public void Audit24a_SatStraightCurveWithReversedEdge_KeepsStartToEndDirection()
        {
            string[] sat =
            {
                "20800 22 2 0          ",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
                "25.4 1e-06 1e-10 ",
                "asmheader $-1 -1 @13 226.0.0.65535 #",
                "body $-1 -1 $-1 $2 $-1 $-1 #",
                "lump $-1 -1 $-1 $-1 $3 $1 #",
                "shell $-1 -1 $-1 $-1 $-1 $4 $-1 $2 #",
                "face $-1 -1 $-1 $-1 $5 $3 $-1 $6 forward double out #",
                "loop $-1 -1 $-1 $-1 $7 $4 #",
                "plane-surface $-1 -1 $-1 10 5 0 0 0 1 1 0 0 forward_v I I I I #",
                "coedge $-1 -1 $-1 $8 $9 $-1 $10 forward $5 $-1 #",
                "coedge $-1 -1 $-1 $9 $7 $-1 $11 forward $5 $-1 #",
                "coedge $-1 -1 $-1 $7 $8 $-1 $12 forward $5 $-1 #",
                "edge $-1 -1 $-1 $13 -20 $14 0 $7 $15 reversed @7 unknown #",
                "edge $-1 -1 $-1 $14 0 $16 1.570796326794896558 $8 $17 reversed @7 unknown #",
                "edge $-1 -1 $-1 $16 0 $13 10 $9 $18 forward @7 unknown #",
                "vertex $-1 -1 $-1 $10 $19 #",
                "vertex $-1 -1 $-1 $10 $20 #",
                "straight-curve $-1 -1 $-1 20 0 0 -1 0 0 I I #",
                "vertex $-1 -1 $-1 $11 $21 #",
                "ellipse-curve $-1 -1 $-1 0 0 0 0 0 -1 20 0 0 0.5 I I #",
                "straight-curve $-1 -1 $-1 0 10 0 0 -1 0 F 0 F 10 #",
                "point $-1 -1 $-1 0 0 0 #",
                "point $-1 -1 $-1 20 0 0 #",
                "point $-1 -1 $-1 0 10 0 #",
            };

            AcisBody body = AcisReader.FromSat(sat);

            Assert.NotNull(body);
            Assert.Equal(Math.PI * 20.0 * 10.0 / 4.0, body.Area, 6);
            AcisLoop loop = Assert.Single(body.Faces[0].Loops);
            Assert.False(loop.IsHole);
            Assert.Equal(0.0, loop.Curves[0].Start.X, 9);
            Assert.Equal(20.0, loop.Curves[0].End.X, 9);
            Assert.Equal(20.0, loop.Curves[1].Start.X, 9);
            Assert.Equal(0.0, loop.Curves[1].Start.Y, 9);
            Assert.Equal(0.0, loop.Curves[1].End.X, 9);
            Assert.Equal(10.0, loop.Curves[1].End.Y, 9);
        }

        [Fact]
        public void Audit24b_R2000EllipseCurveWithReversedEdgeAndPartialBounds_ReadsCorrectArc()
        {
            string[] sat =
            {
                "400 21 1 0          ",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
                "25.4 1e-06 1e-10 ",
                "body $-1 $1 $-1 $-1 #",
                "lump $-1 $-1 $2 $0 #",
                "shell $-1 $-1 $-1 $3 $-1 $1 #",
                "face $-1 $-1 $4 $2 $-1 $5 forward double out #",
                "loop $-1 $-1 $6 $3 #",
                "plane-surface $-1 10 5 0 0 0 1 1 0 0 forward_v I I I I #",
                "coedge $-1 $7 $8 $-1 $9 forward $4 $-1 #",
                "coedge $-1 $8 $6 $-1 $10 forward $4 $-1 #",
                "coedge $-1 $6 $7 $-1 $11 forward $4 $-1 #",
                "edge $-1 $12 $13 $6 $14 forward #",
                "edge $-1 $13 $15 $7 $16 reversed #",
                "edge $-1 $15 $12 $8 $17 forward #",
                "vertex $-1 $9 $18 #",
                "vertex $-1 $9 $19 #",
                "straight-curve $-1 0 0 0 1 0 0 F 0 F 20 #",
                "vertex $-1 $10 $20 #",
                "ellipse-curve $-1 0 0 0 0 0 -1 20 0 0 0.5 F -2 F 1 #",
                "straight-curve $-1 0 10 0 0 -1 0 F 0 F 10 #",
                "point $-1 0 0 0 #",
                "point $-1 20 0 0 #",
                "point $-1 0 10 0 #",
            };

            AcisBody body = AcisReader.FromSat(sat);

            Assert.NotNull(body);
            Assert.Equal(Math.PI * 20.0 * 10.0 / 4.0, body.Area, 6);
            AcisCurve arc = body.Faces[0].Loops[0].Curves[1];
            Assert.Equal(20.0, arc.Start.X, 9);
            Assert.Equal(0.0, arc.Start.Y, 9);
            Assert.Equal(0.0, arc.End.X, 9);
            Assert.Equal(10.0, arc.End.Y, 9);
        }

        [Fact]
        public void Audit25_SabWithInt64Tag0x17_ReadsBody()
        {
            var body = AcisBody.Create(
                new[]
                {
                    AcisCurve.Line(new AcisVec(0, 0, 0), new AcisVec(10, 0, 0)),
                    AcisCurve.Line(new AcisVec(10, 0, 0), new AcisVec(10, 10, 0)),
                    AcisCurve.Line(new AcisVec(10, 10, 0), new AcisVec(0, 10, 0)),
                    AcisCurve.Line(new AcisVec(0, 10, 0), new AcisVec(0, 0, 0)),
                },
                Array.Empty<IReadOnlyList<AcisCurve>>(),
                1E-3
            );
            AcisFormat format = AcisFormat.For("AC1032");
            byte[] valid = AcisWriter.Sab(body.Records(format), format, "Fri Nov 13 08:05:36 2026");

            // Append a trailing dummy record containing tag 0x17 (int64) before End-of-ASM-data (last record).
            // Actually insert right before the final record marker by splicing before the trailing End-of-ASM-data.
            var bytes = new List<byte>(valid);
            // Append an unreferenced dummy record after End-of-ASM-data is also read by SabRecords' loop.
            bytes.Add(0x0D);
            bytes.Add(5);
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes("dummy"));
            bytes.Add(0x17);
            bytes.AddRange(BitConverter.GetBytes(42L));
            bytes.Add(0x11);

            AcisBody back = AcisReader.FromSab(bytes.ToArray());

            Assert.NotNull(back);
            Assert.Equal(100.0, back.Area, 6);
        }

        [Fact]
        public void Audit26_ThinEllipseBoolean_PreservesExactEllipseAndIntersectionWithinTolerance()
        {
            var tol = new Tolerance(1E-6, 1E-5);
            var ellipse = new DxfEllipse(
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoVector3(0.0, 0.0, 1.0),
                new GeoVector3(100.0, 0.0, 0.0),
                0.05,
                0.0,
                2.0 * Math.PI
            );
            DxfRegionShape thin = DxfRegionShape.Create(new DxfCurve[] { ellipse }, null, tol);
            // Cut vertically at x = 99.9 (near the major vertex where curvature is highest)
            var box = new DxfCurve[]
            {
                new DxfLine(new GeoPoint3(99.9, -10.0, 0.0), new GeoPoint3(110.0, -10.0, 0.0)),
                new DxfLine(new GeoPoint3(110.0, -10.0, 0.0), new GeoPoint3(110.0, 10.0, 0.0)),
                new DxfLine(new GeoPoint3(110.0, 10.0, 0.0), new GeoPoint3(99.9, 10.0, 0.0)),
                new DxfLine(new GeoPoint3(99.9, 10.0, 0.0), new GeoPoint3(99.9, -10.0, 0.0)),
            };
            DxfRegionShape clip = DxfRegionShape.Create(box, null, tol);

            DxfRegionShape cap = DxfRegionShape.Intersect(new[] { thin, clip }, tol);

            Assert.NotNull(cap);
            // Exact cap area for x >= 99.9 of (x/100)^2 + (y/5)^2 <= 1:
            // t0 = acos(0.999), area = a*b*(t0 - sin(t0)*cos(t0))
            double t0 = Math.Acos(0.999);
            double expectedArea = 100.0 * 5.0 * (t0 - Math.Sin(t0) * Math.Cos(t0));
            Assert.Equal(expectedArea, cap.Area, 5);
            Assert.Contains(cap.Loops[0].Curves, c => c is DxfEllipse);
        }

        [Fact]
        public async Task Audit29a_SabTag0x09WithNegativeLength_ReturnsNullWithoutHanging()
        {
            var bytes = new byte[31 + 5];
            Array.Copy(System.Text.Encoding.ASCII.GetBytes("ASM BinaryFile4"), 0, bytes, 0, 15);
            bytes[31] = 0x09;
            bytes[32] = 0xFB;
            bytes[33] = 0xFF;
            bytes[34] = 0xFF;
            bytes[35] = 0xFF;

            Task<AcisBody> task = Task.Run(() => AcisReader.FromSab(bytes));
            Task finished = await Task.WhenAny(task, Task.Delay(1500));
            Assert.Same(task, finished);
            Assert.Null(await task);
        }

        [Fact]
        public void Audit29b_SatLoopWithNullCoedge_ReturnsNullWithoutNullReferenceException()
        {
            string[] sat =
            {
                "20800 7 2 0          ",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
                "25.4 1e-06 1e-10 ",
                "asmheader $-1 -1 @13 226.0.0.65535 #",
                "body $-1 -1 $-1 $2 $-1 $-1 #",
                "lump $-1 -1 $-1 $-1 $3 $1 #",
                "shell $-1 -1 $-1 $-1 $-1 $4 $-1 $2 #",
                "face $-1 -1 $-1 $-1 $5 $3 $-1 $6 forward double out #",
                "loop $-1 -1 $-1 $-1 $-1 $4 #",
                "plane-surface $-1 -1 $-1 0 0 0 0 0 1 1 0 0 forward_v I I I I #",
            };

            Assert.Null(AcisReader.FromSat(sat));
        }

        [Fact]
        public async Task Audit29c_SatSelfReferencingLump_ReturnsNullWithoutHanging()
        {
            string[] sat =
            {
                "20800 3 2 0          ",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
                "25.4 1e-06 1e-10 ",
                "asmheader $-1 -1 @13 226.0.0.65535 #",
                "body $-1 -1 $-1 $2 $-1 $-1 #",
                "lump $-1 -1 $-1 $2 $-1 $1 #",
            };

            Task<AcisBody> task = Task.Run(() => AcisReader.FromSat(sat));
            Task finished = await Task.WhenAny(task, Task.Delay(1500));
            Assert.Same(task, finished);
            Assert.Null(await task);
        }

        [Fact]
        public void Audit29d_SatFaceWithNoLoops_ReturnsNull()
        {
            string[] sat =
            {
                "20800 6 2 0          ",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
                "25.4 1e-06 1e-10 ",
                "asmheader $-1 -1 @13 226.0.0.65535 #",
                "body $-1 -1 $-1 $2 $-1 $-1 #",
                "lump $-1 -1 $-1 $-1 $3 $1 #",
                "shell $-1 -1 $-1 $-1 $-1 $4 $-1 $2 #",
                "face $-1 -1 $-1 $-1 $-1 $3 $-1 $5 forward double out #",
                "plane-surface $-1 -1 $-1 0 0 0 0 0 1 1 0 0 forward_v I I I I #",
            };

            Assert.Null(AcisReader.FromSat(sat));
        }

        [Fact]
        public void Audit30_LargeDiagonalSquareWithSmallCircles_BooleanFinishesWithinSpeedGuard()
        {
            var tol = new Tolerance(1E-6, 1E-5);
            double s = 200000.0;
            var diamond = new DxfCurve[]
            {
                new DxfLine(new GeoPoint3(0.0, -s, 0.0), new GeoPoint3(s, 0.0, 0.0)),
                new DxfLine(new GeoPoint3(s, 0.0, 0.0), new GeoPoint3(0.0, s, 0.0)),
                new DxfLine(new GeoPoint3(0.0, s, 0.0), new GeoPoint3(-s, 0.0, 0.0)),
                new DxfLine(new GeoPoint3(-s, 0.0, 0.0), new GeoPoint3(0.0, -s, 0.0)),
            };
            DxfRegionShape big = DxfRegionShape.Create(diamond, null, tol);
            DxfRegionShape[] holes =
            {
                DxfRegionShape.Create(
                    new DxfCurve[] { new DxfCircle(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 10.0) },
                    null,
                    tol
                ),
                DxfRegionShape.Create(
                    new DxfCurve[]
                    {
                        new DxfCircle(new GeoPoint3(100.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 10.0),
                    },
                    null,
                    tol
                ),
                DxfRegionShape.Create(
                    new DxfCurve[]
                    {
                        new DxfCircle(new GeoPoint3(-100.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 10.0),
                    },
                    null,
                    tol
                ),
                DxfRegionShape.Create(
                    new DxfCurve[]
                    {
                        new DxfCircle(new GeoPoint3(0.0, 100.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 10.0),
                    },
                    null,
                    tol
                ),
            };

            DxfRegionShape result = null;
            SpeedGuard.AssertWithin(2.0, () => result = DxfRegionShape.Subtract(new[] { big }, holes, tol));

            Assert.NotNull(result);
            Assert.Equal(2.0 * s * s - 4.0 * Math.PI * 100.0, result.Area, 2);
        }

        [Fact]
        public void Audit72_SatHashInsideLengthPrefixedString_NegativeLength_AndTabs()
        {
            string[] withHashAndTab =
            {
                "20800 22 2 0          ",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
                "25.4 1e-06 1e-10 ",
                "asmheader\t$-1\t-1\t@5 A#B#C\t#",
                "body $-1 -1 $-1 $2 $-1 $-1 #",
                "lump $-1 -1 $-1 $-1 $3 $1 #",
                "shell $-1 -1 $-1 $-1 $-1 $4 $-1 $2 #",
                "face $-1 -1 $-1 $-1 $5 $3 $-1 $6 forward double out #",
                "loop $-1 -1 $-1 $-1 $7 $4 #",
                "plane-surface $-1 -1 $-1 5 5 0 0 0 1 1 0 0 forward_v I I I I #",
                "coedge $-1 -1 $-1 $8 $9 $-1 $10 forward $5 $-1 #",
                "coedge $-1 -1 $-1 $9 $7 $-1 $11 forward $5 $-1 #",
                "coedge $-1 -1 $-1 $7 $8 $-1 $12 forward $5 $-1 #",
                "edge $-1 -1 $-1 $13 0 $14 10 $7 $15 forward @7 unknown #",
                "edge $-1 -1 $-1 $14 0 $16 10 $8 $17 forward @7 unknown #",
                "edge $-1 -1 $-1 $16 0 $13 14.142135623730951 $9 $18 forward @7 unknown #",
                "vertex $-1 -1 $-1 $10 $19 #",
                "vertex $-1 -1 $-1 $10 $20 #",
                "straight-curve $-1 -1 $-1 0 0 0 1 0 0 F 0 F 10 #",
                "vertex $-1 -1 $-1 $11 $21 #",
                "straight-curve $-1 -1 $-1 10 0 0 0 1 0 F 0 F 10 #",
                "straight-curve $-1 -1 $-1 10 10 0 -0.7071067811865475 -0.7071067811865475 0 F 0 F 14.142135623730951 #",
                "point $-1 -1 $-1 0 0 0 #",
                "point $-1 -1 $-1 10 0 0 #",
                "point $-1 -1 $-1 10 10 0 #",
            };

            AcisBody body = AcisReader.FromSat(withHashAndTab);
            Assert.NotNull(body);
            Assert.Equal(50.0, body.Area, 6);

            string[] negativeLength =
            {
                "20800 1 2 0          ",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
                "25.4 1e-06 1e-10 ",
                "asmheader $-1 -1 @-5 hello #",
            };
            Assert.Null(AcisReader.FromSat(negativeLength));
        }

        [Fact]
        public void Audit73_FullEllipseReversedWithNonSymmetricParam_PreservesStartSeam()
        {
            AcisCurve full = AcisCurve.Ellipse(
                new AcisVec(0.0, 0.0, 0.0),
                new AcisVec(0.0, 0.0, 1.0),
                new AcisVec(10.0, 0.0, 0.0),
                0.5,
                Math.PI / 2.0,
                5.0 * Math.PI / 2.0
            );

            AcisCurve rev = full.Reversed();

            Assert.Equal(full.Start.X, rev.Start.X, 9);
            Assert.Equal(full.Start.Y, rev.Start.Y, 9);
            Assert.Equal(full.End.X, rev.End.X, 9);
            Assert.Equal(full.End.Y, rev.End.Y, 9);
        }

        [Fact]
        public void Audit75_AcisBodyMirrors_RejectsZeroScale()
        {
            Assert.Throws<NotSupportedException>(() => AcisBody.Mirrors(GeoTransform3.Scaling(0.0)));
        }

        [Fact]
        public void Audit76_NearlyFullArcInBoolean_IsNotDroppedByChordCheck()
        {
            double eps = 5E-7;
            AcisCurve almostFull = AcisCurve.Arc(
                new AcisVec(0.0, 0.0, 0.0),
                new AcisVec(0.0, 0.0, 1.0),
                new AcisVec(10.0, 0.0, 0.0),
                2.0 * Math.PI - eps
            );
            var fin1 = AcisCurve.Line(almostFull.End, new AcisVec(12.0, -1.0, 0.0));
            var fin2 = AcisCurve.Line(new AcisVec(12.0, -1.0, 0.0), new AcisVec(12.0, 1.0, 0.0));
            var fin3 = AcisCurve.Line(new AcisVec(12.0, 1.0, 0.0), almostFull.Start);
            AcisBody body = AcisBody.Create(
                new[] { almostFull, fin1, fin2, fin3 },
                Array.Empty<IReadOnlyList<AcisCurve>>(),
                1E-8
            );

            AcisBody united = AcisBoolean.Unite(new[] { body }, DefaultTolerance);

            Assert.NotNull(united);
            Assert.True(united.Area > 314.0, "Expected nearly-full circle + fin area, got " + united.Area);

            // Figure-8 hole touching itself at its start vertex must still be refused.
            var outerBox = new[]
            {
                AcisCurve.Line(new AcisVec(-20, -20, 0), new AcisVec(20, -20, 0)),
                AcisCurve.Line(new AcisVec(20, -20, 0), new AcisVec(20, 20, 0)),
                AcisCurve.Line(new AcisVec(20, 20, 0), new AcisVec(-20, 20, 0)),
                AcisCurve.Line(new AcisVec(-20, 20, 0), new AcisVec(-20, -20, 0)),
            };
            var figure8Hole = new[]
            {
                AcisCurve.Line(new AcisVec(0, 0, 0), new AcisVec(5, 0, 0)),
                AcisCurve.Line(new AcisVec(5, 0, 0), new AcisVec(5, 5, 0)),
                AcisCurve.Line(new AcisVec(5, 5, 0), new AcisVec(0, 0, 0)),
                AcisCurve.Line(new AcisVec(0, 0, 0), new AcisVec(-5, 0, 0)),
                AcisCurve.Line(new AcisVec(-5, 0, 0), new AcisVec(-5, -5, 0)),
                AcisCurve.Line(new AcisVec(-5, -5, 0), new AcisVec(0, 0, 0)),
            };
            Assert.Throws<ArgumentException>(() => AcisBody.Create(outerBox, new[] { figure8Hole }, 1E-6));

            // Arc-lobe figure-8 hole touching itself at its start vertex (arc first or arc last) must also be refused,
            // matching AutoCAD 2021 REGION (which extracts two separate loops rather than one self-touching loop).
            AcisCurve nearArc = AcisCurve.Arc(
                new AcisVec(-3, 0, 0),
                new AcisVec(0, 0, 1),
                new AcisVec(0, 0, 0),
                2.0 * Math.PI - 1E-7
            );
            AcisCurve t1 = AcisCurve.Line(new AcisVec(0, 0, 0), new AcisVec(5, 0, 0));
            AcisCurve t2 = AcisCurve.Line(new AcisVec(5, 0, 0), new AcisVec(5, 5, 0));
            AcisCurve t3 = AcisCurve.Line(new AcisVec(5, 5, 0), new AcisVec(0, 0, 0));
            Assert.Throws<ArgumentException>(() =>
                AcisBody.Create(outerBox, new[] { new[] { nearArc, t1, t2, t3 } }, 1E-6)
            );
            Assert.Throws<ArgumentException>(() =>
                AcisBody.Create(outerBox, new[] { new[] { t1, t2, t3, nearArc } }, 1E-6)
            );

            var publicBox = new DxfCurve[]
            {
                new DxfLine(new GeoPoint3(-20, -20, 0), new GeoPoint3(20, -20, 0)),
                new DxfLine(new GeoPoint3(20, -20, 0), new GeoPoint3(20, 20, 0)),
                new DxfLine(new GeoPoint3(20, 20, 0), new GeoPoint3(-20, 20, 0)),
                new DxfLine(new GeoPoint3(-20, 20, 0), new GeoPoint3(-20, -20, 0)),
            };
            var publicArcLobeHole = new DxfCurve[]
            {
                new DxfArc(new GeoPoint3(-3, 0, 0), 3.0, 0.0, 2.0 * Math.PI - 1E-7),
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 0, 0)),
                new DxfLine(new GeoPoint3(5, 0, 0), new GeoPoint3(5, 5, 0)),
                new DxfLine(new GeoPoint3(5, 5, 0), new GeoPoint3(0, 0, 0)),
            };
            Assert.Throws<ArgumentException>(() =>
                DxfRegionShape.Create(
                    publicBox,
                    new IReadOnlyList<DxfCurve>[] { publicArcLobeHole },
                    new Tolerance(1E-6, 1E-5)
                )
            );
        }

        [Fact]
        public void Audit79_SatWithNonUniformTransformWithoutShearFlag_ReturnsNull()
        {
            string[] sat =
            {
                "20800 23 2 0          ",
                "16 Autodesk AutoCAD 20 ASM 226.0.0.65535 NT 0  ",
                "25.4 1e-06 1e-10 ",
                "asmheader $-1 -1 @13 226.0.0.65535 #",
                "body $-1 -1 $-1 $2 $-1 $22 #",
                "lump $-1 -1 $-1 $-1 $3 $1 #",
                "shell $-1 -1 $-1 $-1 $-1 $4 $-1 $2 #",
                "face $-1 -1 $-1 $-1 $5 $3 $-1 $6 forward double out #",
                "loop $-1 -1 $-1 $-1 $7 $4 #",
                "plane-surface $-1 -1 $-1 5 5 0 0 0 1 1 0 0 forward_v I I I I #",
                "coedge $-1 -1 $-1 $8 $9 $-1 $10 forward $5 $-1 #",
                "coedge $-1 -1 $-1 $9 $7 $-1 $11 forward $5 $-1 #",
                "coedge $-1 -1 $-1 $7 $8 $-1 $12 forward $5 $-1 #",
                "edge $-1 -1 $-1 $13 0 $14 10 $7 $15 forward @7 unknown #",
                "edge $-1 -1 $-1 $14 0 $16 10 $8 $17 forward @7 unknown #",
                "edge $-1 -1 $-1 $16 0 $13 14.142135623730951 $9 $18 forward @7 unknown #",
                "vertex $-1 -1 $-1 $10 $19 #",
                "vertex $-1 -1 $-1 $10 $20 #",
                "straight-curve $-1 -1 $-1 0 0 0 1 0 0 F 0 F 10 #",
                "vertex $-1 -1 $-1 $11 $21 #",
                "straight-curve $-1 -1 $-1 10 0 0 0 1 0 F 0 F 10 #",
                "straight-curve $-1 -1 $-1 10 10 0 -0.7071067811865475 -0.7071067811865475 0 F 0 F 14.142135623730951 #",
                "point $-1 -1 $-1 0 0 0 #",
                "point $-1 -1 $-1 10 0 0 #",
                "point $-1 -1 $-1 10 10 0 #",
                "transform $-1 -1 2 0 0 0 1 0 0 0 1 0 0 0 1 no_rotate no_reflect no_shear #",
            };

            Assert.Null(AcisReader.FromSat(sat));
        }

        [Fact]
        public void Audit107a_ZeroAreaHole_ThrowsArgumentException()
        {
            var outer = new[]
            {
                AcisCurve.Line(new AcisVec(0, 0, 0), new AcisVec(20, 0, 0)),
                AcisCurve.Line(new AcisVec(20, 0, 0), new AcisVec(20, 20, 0)),
                AcisCurve.Line(new AcisVec(20, 20, 0), new AcisVec(0, 20, 0)),
                AcisCurve.Line(new AcisVec(0, 20, 0), new AcisVec(0, 0, 0)),
            };
            var zeroHole = new[]
            {
                AcisCurve.Line(new AcisVec(5, 5, 0), new AcisVec(10, 5, 0)),
                AcisCurve.Line(new AcisVec(10, 5, 0), new AcisVec(5, 5, 0)),
            };

            Assert.Throws<ArgumentException>(() => AcisBody.Create(outer, new[] { zeroHole }, 1E-3));
        }

        [Fact]
        public void Audit107b_SabWithNaNDouble_ReturnsNull()
        {
            var body = AcisBody.Create(
                new[]
                {
                    AcisCurve.Line(new AcisVec(0, 0, 0), new AcisVec(10, 0, 0)),
                    AcisCurve.Line(new AcisVec(10, 0, 0), new AcisVec(10, 10, 0)),
                    AcisCurve.Line(new AcisVec(10, 10, 0), new AcisVec(0, 10, 0)),
                    AcisCurve.Line(new AcisVec(0, 10, 0), new AcisVec(0, 0, 0)),
                },
                Array.Empty<IReadOnlyList<AcisCurve>>(),
                1E-3
            );
            AcisFormat format = AcisFormat.For("AC1032");
            byte[] valid = AcisWriter.Sab(body.Records(format), format, "Fri Nov 13 08:05:36 2026");

            var bytes = new List<byte>(valid);
            bytes.Add(0x0D);
            bytes.Add(5);
            bytes.AddRange(System.Text.Encoding.ASCII.GetBytes("dummy"));
            bytes.Add(0x06);
            bytes.AddRange(BitConverter.GetBytes(double.NaN));
            bytes.Add(0x11);

            Assert.Null(AcisReader.FromSab(bytes.ToArray()));
        }
    }
}
