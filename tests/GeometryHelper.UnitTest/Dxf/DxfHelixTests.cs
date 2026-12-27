using System;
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
    }
}
