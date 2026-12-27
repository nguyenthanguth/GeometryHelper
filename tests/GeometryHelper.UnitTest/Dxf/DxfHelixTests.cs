using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A HELIX: read, set, moved, stretched and written as AutoCAD 2021 does, against eight of its own saved as DXF of R2018
    /// and against what its Properties and STRETCH made of one of radii 30 and 10, 3 turns and 40 high.
    /// </summary>
    public class DxfHelixTests
    {
        private static DxfDatabase Open()
        {
            var assembly = typeof(DxfHelixTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Faces.helix_2018.dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }

        private static DxfHelix Fresh() =>
            new DxfHelix(new GeoPoint3(0, 0, 0), new GeoPoint3(30, 0, 0), new GeoVector3(0, 0, 1), 10, 3, 40.0 / 3);

        [Fact]
        public void AutoCadsHelixes_AreReadWithWhatTheyAreMadeFromAndTheirShape()
        {
            DxfHelix[] helixes = Open().ModelSpace.OfType<DxfHelix>().ToArray();

            Assert.Equal(8, helixes.Length);
            DxfHelix first = helixes.Single(h => h.AxisBasePoint.X == 0.0);
            Assert.Equal(30.0, first.BaseRadius, 9);
            Assert.Equal(10.0, first.TopRadius, 9);
            Assert.Equal(3.0, first.Turns, 9);
            Assert.Equal(40.0, first.Height, 9);
            Assert.True(first.CounterClockwise);
            Assert.Equal(DxfHelixConstraint.Turns, first.Constrain);
            Assert.True(first.GetPointAtDist(0.0).DistanceTo(new GeoPoint3(30, 0, 0)) < 1E-6);
            Assert.True(first.EndPoint.DistanceTo(new GeoPoint3(10, 0, 40)) < 1E-6);
            Assert.Single(first.GetGeometry());
            Assert.All(helixes, h => Assert.Single(h.GetGeometry()));
        }

        [Fact]
        public void AHelixWithNoData_HasNoShapeAndThrowsNothing()
        {
            DxfDatabase database = DxfDatabase.Parse("0\nSECTION\n2\nENTITIES\n0\nHELIX\n8\n0\n0\nENDSEC\n0\nEOF\n");
            DxfHelix helix = database.ModelSpace.OfType<DxfHelix>().Single();

            Assert.Empty(helix.GetGeometry());
            Assert.Equal(0.0, helix.Turns);
        }

        [Theory]
        // What is set, the constraint, and the turns and turn height after, as AutoCAD 2021's Properties leave them.
        [InlineData("turns", DxfHelixConstraint.TurnHeight, 5, 40.0 / 3)]
        [InlineData("height", DxfHelixConstraint.TurnHeight, 7.5, 40.0 / 3)]
        [InlineData("turnheight", DxfHelixConstraint.TurnHeight, 5, 8)]
        [InlineData("turns", DxfHelixConstraint.Turns, 5, 8)]
        [InlineData("height", DxfHelixConstraint.Turns, 3, 100.0 / 3)]
        [InlineData("turnheight", DxfHelixConstraint.Turns, 3, 8)]
        [InlineData("turns", DxfHelixConstraint.Height, 5, 8)]
        [InlineData("height", DxfHelixConstraint.Height, 3, 100.0 / 3)]
        [InlineData("turnheight", DxfHelixConstraint.Height, 5, 8)]
        public void ASetting_KeepsWhatTheConstraintKeeps(
            string what,
            DxfHelixConstraint constrain,
            double turns,
            double turnHeight
        )
        {
            DxfHelix helix = Fresh();
            helix.Constrain = constrain;

            if (what == "turns")
            {
                helix.Turns = 5;
            }
            else if (what == "height")
            {
                helix.Height = 100;
            }
            else
            {
                helix.TurnHeight = 8;
            }

            Assert.Equal(turns, helix.Turns, 9);
            Assert.Equal(turnHeight, helix.TurnHeight, 9);
            double angle = 2.0 * Math.PI * turns;
            var end = new GeoPoint3(10.0 * Math.Cos(angle), 10.0 * Math.Sin(angle), turns * turnHeight);
            Assert.True(helix.EndPoint.DistanceTo(end) < 1E-6);
        }

        [Fact]
        public void TheSplineMade_LiesOnTheHelix()
        {
            DxfSpline spline = Fresh().Spline;

            for (int i = 0; i <= 500; i++)
            {
                double t = 6.0 * Math.PI * i / 500.0;
                double radius = 30.0 - 20.0 * i / 500.0;
                var on = new GeoPoint3(radius * Math.Cos(t), radius * Math.Sin(t), 40.0 * i / 500.0);
                Assert.True(spline.GetClosestPointTo(on, false).DistanceTo(on) < 1E-3);
            }
        }

        [Fact]
        public void AMirrorAndAScale_WriteItAsAutoCadDoes()
        {
            DxfHelix mirrored = Fresh();
            mirrored.TransformBy(GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0, 0, 5), new GeoVector3(0, 0, 1))));
            Assert.False(mirrored.CounterClockwise);
            Assert.True(mirrored.AxisVector.IsEqualTo(new GeoVector3(0, 0, -1), Tolerance.Default));
            Assert.True(mirrored.EndPoint.DistanceTo(new GeoPoint3(10, 0, -30)) < 1E-6);

            DxfHelix scaled = Fresh();
            scaled.TransformBy(GeoTransform3.Scaling(new GeoPoint3(10, 0, 0), 2.5));
            Assert.Equal(25.0, scaled.TopRadius, 9);
            Assert.Equal(100.0 / 3, scaled.TurnHeight, 9);
            Assert.True(scaled.AxisVector.IsEqualTo(new GeoVector3(0, 0, 2.5), Tolerance.Default));
            Assert.True(scaled.StartPoint.DistanceTo(new GeoPoint3(60, 0, 0)) < 1E-9);
            Assert.True(scaled.GetPointAtDist(0.0).DistanceTo(new GeoPoint3(60, 0, 0)) < 1E-9);

            Assert.Throws<NotSupportedException>(() => Fresh().TransformBy(GeoTransform3.Scaling(1, 2, 1)));
        }

        [Theory]
        // The points of STRETCH taken, and the radii after a move of (5, 7) as AutoCAD 2021 leaves them.
        [InlineData(new[] { 0 }, 35.693137, 11.897712)]
        [InlineData(new[] { 1 }, 30, 16.552945)]
        [InlineData(new[] { 0, 1 }, 35.693137, 19.101569)]
        public void AStretch_ChangesTheRadiiAsAutoCadDoes(int[] points, double radius, double top)
        {
            DxfHelix helix = Fresh();

            helix.MoveStretchPointsAt(points, new GeoVector3(5, 7, 0));

            Assert.Equal(radius, helix.BaseRadius, 4);
            Assert.Equal(top, helix.TopRadius, 3);
            Assert.True(helix.AxisBasePoint.DistanceTo(new GeoPoint3(0, 0, 0)) < 1E-12);
        }

        [Fact]
        public void AScaleOfAHelixThatKeepsItsTurnHeight_GivesItMoreTurns()
        {
            DxfHelix helix = Fresh();
            helix.Constrain = DxfHelixConstraint.TurnHeight;

            helix.TransformBy(GeoTransform3.Scaling(new GeoPoint3(0, 0, 0), 2.5));

            Assert.Equal(7.5, helix.Turns, 9);
            Assert.Equal(40.0 / 3, helix.TurnHeight, 9);
            Assert.Equal(25.0, helix.TopRadius, 9);
            Assert.True(helix.EndPoint.DistanceTo(new GeoPoint3(-25, 0, 100)) < 1E-6);
        }

        // Radii 30 and 10, 3 turns, rising along (20, 30, 40).
        private static DxfHelix Tilted() =>
            new DxfHelix(
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(27.625674025, -3.561488962502, -11.14172029062),
                new GeoVector3(20, 30, 40),
                10,
                3,
                17.95054935712
            );

        [Fact]
        public void AStretchOfATiltedHelix_MovesItsStartInThePlaneOfTheBase()
        {
            DxfHelix helix = Tilted();
            helix.MoveStretchPointsAt(new[] { 0 }, new GeoVector3(5, 7, 0));

            Assert.True(helix.StartPoint.DistanceTo(new GeoPoint3(30.48774299, 0.23161449, -15.41758236)) < 1E-6);
            Assert.Equal(11.38838572, helix.TopRadius, 6);

            DxfHelix top = Tilted();
            top.MoveStretchPointsAt(new[] { 1 }, new GeoVector3(5, 7, 0));
            Assert.Equal(14.708071, top.TopRadius, 5);
        }

        [Fact]
        public void TheTopStretchPoint_IsTheEndOfTheHelix()
        {
            var helix = new DxfHelix(new(0, 0, 0), new(30, 0, 0), new(0, 0, 1), 10, 2.25, 40.0 / 2.25);

            Assert.True(helix.GetStretchPoints()[1].DistanceTo(new GeoPoint3(0, 10, 40)) < 1E-9);
            helix.MoveStretchPointsAt(new[] { 1 }, new GeoVector3(5, 7, 0));

            Assert.Equal(17.72004515, helix.TopRadius, 6);
        }

        [Fact]
        public void AStretchOfAHelixThatStartsOnItsAxis_MeasuresTheTopRadiusFromTheAxis()
        {
            var helix = new DxfHelix(new(0, 0, 0), new(0, 0, 0), new(0, 0, 1), 20, 3, 40.0 / 3);

            helix.MoveStretchPointsAt(new[] { 0, 1 }, new GeoVector3(5, 7, 0));

            Assert.True(helix.StartPoint.DistanceTo(new GeoPoint3(5, 7, 0)) < 1E-9);
            Assert.Equal(Math.Sqrt(74.0), helix.TopRadius, 9);
        }

        // A block of one helix at (100, 20, 5), and an INSERT of it at (7, 11, 13).
        private static DxfBlockReference Placed(GeoVector3 scale, out DxfDatabase database)
        {
            database = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            database.BlockTable.Add(block);
            block.AppendEntity(new DxfHelix(new(100, 20, 5), new(130, 20, 5), new(0, 0, 1), 10, 3, 40.0 / 3));
            var insert = new DxfBlockReference(new GeoPoint3(7, 11, 13), block) { ScaleFactors = scale };
            database.ModelSpace.AppendEntity(insert);
            return insert;
        }

        [Fact]
        public void AHelixOfABlock_IsOfTheShapeOfItsInsert()
        {
            DxfBlockReference insert = Placed(new GeoVector3(1, 1, 1), out DxfDatabase database);

            Assert.Single(insert.GetGeometry());
            Assert.Equal(137.0, insert.GeometricExtents.Max.X, 3);
            Assert.Equal(58.0, insert.GeometricExtents.Max.Z, 3);

            var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(database.ToText()));
            Assert.Single(DxfReader.Read(stream).Shapes);
        }

        [Fact]
        public void AnUnevenExplode_MovesAHelixAsItIs_AsAutoCadDoes()
        {
            DxfBlockReference insert = Placed(new GeoVector3(2, 3, 2), out _);

            DxfHelix helix = Assert.IsType<DxfHelix>(Assert.Single(insert.Explode()));

            Assert.True(helix.AxisBasePoint.DistanceTo(new GeoPoint3(207, 71, 23)) < 1E-9);
            Assert.True(helix.StartPoint.DistanceTo(new GeoPoint3(237, 71, 23)) < 1E-9);
            Assert.Equal(10.0, helix.TopRadius, 9);
            Assert.Empty(insert.LostByExplode());
        }

        [Fact]
        public void AHelixWithNoData_IsLeftOutOfADwg()
        {
            DxfDatabase database = DxfDatabase.Parse(
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1032\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nHELIX\n5\nA1\n"
                    + "100\nAcDbEntity\n8\n0\n0\nENDSEC\n0\nEOF\n"
            );
            var stream = new MemoryStream();

            DwgWriter.Write(database, stream, "AC1032");
            stream.Position = 0;

            Assert.Empty(DwgReader.Open(stream).ModelSpace.OfType<DxfHelix>());
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ADwg_KeepsAHelix(string version)
        {
            DxfDatabase database = Open();
            var stream = new MemoryStream();

            DwgWriter.Write(database, stream, version);
            stream.Position = 0;
            DxfHelix[] back = DwgReader.Open(stream).ModelSpace.OfType<DxfHelix>().ToArray();

            DxfHelix[] was = database.ModelSpace.OfType<DxfHelix>().ToArray();
            Assert.Equal(was.Length, back.Length);

            for (int i = 0; i < was.Length; i++)
            {
                Assert.Equal(was[i].Turns, back[i].Turns);
                Assert.Equal(was[i].TopRadius, back[i].TopRadius);
                Assert.Equal(was[i].CounterClockwise, back[i].CounterClockwise);
                Assert.True(was[i].EndPoint.DistanceTo(back[i].EndPoint) < 1E-9);
            }
        }

        // Radii 30 and 10, 3 turns, 40 high, on the axis z; a point of it at a number of turns.
        private static GeoPoint3 OnFresh(double turns) =>
            new GeoPoint3(
                (30.0 - 20.0 * turns / 3.0) * Math.Cos(2.0 * Math.PI * turns),
                (30.0 - 20.0 * turns / 3.0) * Math.Sin(2.0 * Math.PI * turns),
                40.0 * turns / 3.0
            );

        private static void Near(GeoPoint3 expected, GeoPoint3 actual) =>
            Assert.True(expected.DistanceTo(actual) < 1E-4, expected + " expected, " + actual);

        [Theory]
        // Cut where AutoCAD 2021's BREAKATPOINT cut: the pieces are helixes of the same turn height, the second based where
        // the axis is at the height of the cut.
        [InlineData(DxfHelixConstraint.Turns)]
        [InlineData(DxfHelixConstraint.Height)]
        public void ASplit_GivesHelixesOfTheSameTurnHeight(DxfHelixConstraint constrain)
        {
            DxfHelix helix = Fresh();
            helix.Constrain = constrain;
            helix.ColorIndex = 3;

            IReadOnlyList<DxfCurve> pieces = helix.GetSplitCurves(new[] { OnFresh(0.649245), OnFresh(1.150638) });

            Assert.Equal(3, pieces.Count);
            double[] cuts = { 0.0, 0.649245, 1.150638, 3.0 };

            for (int i = 0; i < 3; i++)
            {
                DxfHelix piece = Assert.IsType<DxfHelix>(pieces[i]);
                Assert.Equal(cuts[i + 1] - cuts[i], piece.Turns, 4);
                Assert.Equal(40.0 / 3, piece.TurnHeight, 9);
                Assert.Equal(30.0 - 20.0 * cuts[i + 1] / 3.0, piece.TopRadius, 4);
                Assert.Equal(constrain, piece.Constrain);
                Assert.Equal(3, piece.ColorIndex);
                Assert.True(piece.CounterClockwise);
                Near(new GeoPoint3(0, 0, 40.0 * cuts[i] / 3.0), piece.AxisBasePoint);
                Near(OnFresh(cuts[i]), piece.StartPoint);
                Near(OnFresh(cuts[i + 1]), piece.EndPoint);
                // The spline lies within 1.5E-5 of the radius of the true helix.
                GeoPoint3 middle = OnFresh((cuts[i] + cuts[i + 1]) / 2.0);
                Assert.True(piece.GetClosestPointTo(middle, false).DistanceTo(middle) < 1E-3);
            }

            Assert.Equal(3.0, helix.Turns, 9);
        }

        [Fact]
        public void ASplit_AtAnEndOrTwiceAtOnePlace_CutsNothingThere()
        {
            DxfHelix helix = Fresh();

            Assert.Single(helix.GetSplitCurves(new[] { helix.StartParam, helix.EndParam }));
            Assert.Equal(2, helix.GetSplitCurves(new[] { 5.0, 5.0, 5.0000001 }).Count);
            Assert.Throws<ArgumentOutOfRangeException>(() => helix.GetSplitCurves(new[] { helix.EndParam + 1.0 }));
        }

        [Fact]
        public void ASplitOfAConeToItsTip_KeepsTheWayOfEveryPiece()
        {
            var cone = new DxfHelix(new(0, 0, 0), new(30, 0, 0), new(0, 0, 1), 0, 2.25, 40.0 / 2.25);

            DxfHelix last = (DxfHelix)cone.GetSplitCurves(new[] { Math.PI })[1];

            Assert.Equal(0.0, last.TopRadius, 9);
            Assert.Equal(1.75, last.Turns, 4);
            Near(cone.EndPoint, last.EndPoint);
        }

        [Theory]
        // What AutoCAD 2021's REVERSE makes of it: based at the old top, the axis turned over, the radii swapped.
        [InlineData(40.0)]
        [InlineData(0.0)]
        public void AReversal_BasesTheHelixAtItsOldTop(double height)
        {
            DxfHelix helix = Fresh();
            helix.Height = height;
            GeoPoint3 end = helix.EndPoint;
            GeoPoint3 middle = helix.GetPointAtDist(helix.GetDistanceAtParameter(helix.EndParam) / 2.0);

            helix.ReverseCurve();

            Near(new GeoPoint3(0, 0, height), helix.AxisBasePoint);
            Near(end, helix.StartPoint);
            Near(new GeoPoint3(30, 0, 0), helix.EndPoint);
            Near(middle, helix.GetClosestPointTo(middle, false));
            Assert.True(helix.AxisVector.IsEqualTo(new GeoVector3(0, 0, -1), Tolerance.Default));
            Assert.Equal(30.0, helix.TopRadius, 9);
            Assert.Equal(10.0, helix.BaseRadius, 9);
            Assert.Equal(3.0, helix.Turns, 9);
            Assert.True(helix.CounterClockwise);
        }

        [Theory]
        // A cone to its tip starts on its axis when turned round, and is still the same curve, at the origin and off it.
        [InlineData(0.0, 0.0)]
        [InlineData(700.0, 500.0)]
        public void AReversalOfACone_IsTheSameCurve_AndTurnedBackTheSameHelix(double x, double y)
        {
            var helix = new DxfHelix(new(x, y, 0), new(x + 30, y, 0), new(0, 0, 1), 0, 2.25, 40.0 / 2.25);
            GeoPoint3 quarter = helix.GetPointAtParameter(Math.PI / 2.0);

            helix.ReverseCurve();

            Near(new GeoPoint3(x, y, 40), helix.StartPoint);
            Near(new GeoPoint3(x + 30, y, 0), helix.EndPoint);
            Near(quarter, helix.GetClosestPointTo(quarter, false));

            // Set again, the spline is made again from what the record holds: the way out of the axis is kept.
            helix.TopRadius = 30;
            Near(new GeoPoint3(x + 30, y, 0), helix.EndPoint);

            helix.ReverseCurve();
            Near(new GeoPoint3(x + 30, y, 0), helix.StartPoint);
            Near(new GeoPoint3(x, y, 40), helix.EndPoint);
        }

        [Theory]
        // What is set, the constraint, and the turns and turn height after, as AutoCAD 2021's Properties leave them.
        [InlineData("height", 0, DxfHelixConstraint.TurnHeight, 0, 40.0 / 3)]
        [InlineData("height", 0, DxfHelixConstraint.Turns, 3, 0)]
        [InlineData("height", 0, DxfHelixConstraint.Height, 3, 0)]
        [InlineData("turnheight", 0, DxfHelixConstraint.Turns, 3, 0)]
        [InlineData("turns", 0, DxfHelixConstraint.TurnHeight, 0, 40.0 / 3)]
        [InlineData("turns", 0, DxfHelixConstraint.Turns, 0, 40.0 / 3)]
        [InlineData("turns", 0, DxfHelixConstraint.Height, 0, 40.0 / 3)]
        public void ASettingOfNought_IsTakenAsAutoCadTakesIt(
            string what,
            double value,
            DxfHelixConstraint constrain,
            double turns,
            double turnHeight
        )
        {
            DxfHelix helix = Fresh();
            helix.Constrain = constrain;

            if (what == "turns")
            {
                helix.Turns = value;
            }
            else if (what == "height")
            {
                helix.Height = value;
            }
            else
            {
                helix.TurnHeight = value;
            }

            Assert.Equal(turns, helix.Turns, 9);
            Assert.Equal(turnHeight, helix.TurnHeight, 9);
        }

        [Fact]
        public void AConeTurnedRoundThatKeepsItsTurnHeight_ScaledAndTurnedAtOnce_IsAsOneAfterTheOther()
        {
            // Its start on the axis: the way out of it is turned with the rest.
            DxfHelix Cone()
            {
                var cone = new DxfHelix(new(0, 0, 0), new(30, 0, 0), new(0, 0, 1), 0, 2.25, 40.0 / 2.25);
                cone.ReverseCurve();
                cone.Constrain = DxfHelixConstraint.TurnHeight;
                return cone;
            }

            GeoTransform3 turn = GeoTransform3.RotationZ(Math.PI / 2.0);
            GeoTransform3 scale = GeoTransform3.Scaling(new GeoPoint3(0, 0, 0), 2);
            DxfHelix apart = Cone();
            apart.TransformBy(turn);
            apart.TransformBy(scale);
            DxfHelix once = Cone();

            once.TransformBy(turn.Multiply(scale));

            Near(apart.EndPoint, once.EndPoint);
        }

        [Fact]
        public void ABaseRadiusOfNought_LeavesTheSplineRunningTheSameWayRound()
        {
            var helix = new DxfHelix(new(5, 7, 0), new(5, 37, 0), new(0, 0, 1), 10, 3, 40.0 / 3);
            GeoPoint3 end = helix.EndPoint;

            helix.BaseRadius = 0;

            Near(end, helix.EndPoint);
        }

        [Theory]
        [InlineData(DxfHelixConstraint.TurnHeight)]
        [InlineData(DxfHelixConstraint.Height)]
        public void ATurnHeightOfNought_OfAFlatHelixThatKeepsItOrItsHeight_LeavesNoTurns(DxfHelixConstraint constrain)
        {
            DxfHelix helix = Fresh();
            helix.Height = 0;
            helix.Constrain = constrain;

            helix.TurnHeight = 0;

            Assert.Equal(0.0, helix.Turns);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void AHelixOfNoTurns_HasNoShape_AndIsKeptInADxfAndADwg(string version)
        {
            var database = new DxfDatabase(version);
            DxfHelix helix = Fresh();
            database.ModelSpace.AppendEntity(helix);

            helix.Turns = 0;

            Assert.Empty(helix.GetGeometry());
            Assert.Equal(0.0, helix.Area);
            Assert.Throws<InvalidOperationException>(() => helix.Explode());

            // AutoCAD 2021 does not open a DXF with the three control points it writes itself; four it opens.
            Assert.Matches(@"\n\s*73\r?\n\s*4\r?\n", database.ToText());
            Assert.Empty(
                DxfReader.Read(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(database.ToText()))).Shapes
            );
            helix.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 2, 0)));
            var stream = new MemoryStream();
            DwgWriter.Write(database, stream, version);
            stream.Position = 0;
            DxfHelix back = Assert.Single(DwgReader.Open(stream).ModelSpace.OfType<DxfHelix>());
            Assert.Equal(0.0, back.Turns);
            Assert.Equal(10.0, back.TopRadius);
            Assert.Equal(new GeoPoint3(31, 2, 0), back.StartPoint);

            // Turns given again, it has its shape.
            helix.Turns = 2;
            Near(new GeoPoint3(11, 2, 0), helix.EndPoint);
        }

        [Fact]
        public void AHelixOfNoTurns_EndsWhereItStarts_AsAutoCadsDoes()
        {
            DxfHelix helix = Fresh();

            helix.Turns = 0;

            Assert.Equal(new GeoPoint3(30, 0, 0), helix.EndPoint);
        }

        [Theory]
        [InlineData(DxfHelixConstraint.TurnHeight)]
        [InlineData(DxfHelixConstraint.Turns)]
        [InlineData(DxfHelixConstraint.Height)]
        public void AHeightBelowNought_TurnsTheAxisOver(DxfHelixConstraint constrain)
        {
            DxfHelix helix = Fresh();
            helix.Constrain = constrain;

            helix.Height = -5;

            Assert.True(helix.AxisVector.IsEqualTo(new GeoVector3(0, 0, -1), Tolerance.Default));
            Assert.Equal(5.0, helix.Height, 9);
            Assert.True(helix.CounterClockwise);
            Assert.Equal(-5.0, helix.EndPoint.Z, 9);
            Assert.Throws<ArgumentOutOfRangeException>(() => helix.TurnHeight = -1);
        }

        [Fact]
        public void TheHeightsAFlatHelixOrOneOfNoTurnsCannotTake_AreRefused()
        {
            DxfHelix flat = Fresh();
            flat.Height = 0;
            flat.Constrain = DxfHelixConstraint.TurnHeight;
            flat.Height = 0;
            Assert.Equal(0.0, flat.Turns);
            Assert.Throws<ArgumentOutOfRangeException>(() => flat.Height = 5);

            DxfHelix none = Fresh();
            none.Turns = 0;
            Assert.Throws<ArgumentOutOfRangeException>(() => none.Height = 20);
        }

        [Fact]
        public void TheAxis_IsMadeOfUnitLengthAndTheStartPutInThePlaneOfTheBase()
        {
            DxfHelix helix = Fresh();

            helix.AxisVector = new GeoVector3(2, 2, 2);

            Assert.True(helix.AxisVector.IsEqualTo(new GeoVector3(1, 1, 1).Normalize(), Tolerance.Default));
            Assert.Equal(1.0, helix.AxisVector.Length, 12);
            Near(new GeoPoint3(20, -10, -10), helix.StartPoint);
            Assert.Equal(40.0, helix.Height, 9);

            var made = new DxfHelix(new(0, 0, 0), new(30, 0, 0), new(0, 0, 7), 10, 3, 40.0 / 3);
            Assert.Equal(1.0, made.AxisVector.Length, 12);
            Assert.Throws<ArgumentException>(() => made.AxisVector = new GeoVector3(0, 0, 0));
        }

        [Fact]
        public void TheAreaOfAFlatHelix_IsThatItsSplineCloses()
        {
            DxfHelix helix = Fresh();
            Assert.Equal(0.0, helix.Area);

            helix.Height = 0;

            // The integral of half the radius squared over 3 turns: 1300 pi. AutoCAD 2021's own spline gives 4080.55.
            Assert.Equal(1300.0 * Math.PI, helix.Area, 0);
        }

        [Fact]
        public void AnExplode_GivesItsSpline()
        {
            DxfHelix helix = Fresh();
            helix.ColorIndex = 5;

            DxfSpline spline = Assert.IsType<DxfSpline>(Assert.Single(helix.Explode()));

            Assert.Equal(5, spline.ColorIndex);
            Near(helix.EndPoint, spline.EndPoint);
        }

        [Fact]
        public void ASpline_TakesAHelixAsAutoCadsJoinDoes()
        {
            var database = new DxfDatabase("AC1032");
            var spline = (DxfSpline)Fresh().Spline;
            database.ModelSpace.AppendEntity(spline);
            var on = new DxfHelix(new(0, 0, 40), new(10, 0, 40), new(0, 0, 1), 5, 1, 10);
            database.ModelSpace.AppendEntity(on);

            spline.JoinEntity(on);

            // The helix runs on by its own parameter, the angle it turns.
            Assert.Equal(8.0 * Math.PI, spline.EndParam, 6);
            Near(new GeoPoint3(5, 0, 50), spline.EndPoint);
        }

        [Fact]
        public void AnR12_LeavesAHelixOut_AsAutoCadDoes()
        {
            var database = new DxfDatabase("AC1032");
            database.ModelSpace.AppendEntity(Fresh());
            var stream = new MemoryStream();

            database.Save(stream, "AC1009");
            stream.Position = 0;

            Assert.Empty(DxfDatabase.Open(stream).ModelSpace);
        }
    }
}
