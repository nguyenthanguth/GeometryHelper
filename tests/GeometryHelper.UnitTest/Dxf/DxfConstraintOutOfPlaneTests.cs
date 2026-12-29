using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// The constraints of entities that <c>TransformBy</c> takes out of the plane of their group, and the group kept as read
    /// where a transformation is refused. The sample is AutoCAD 2021's: two tied lines with a distance constraint on the
    /// first, two concentric circles with a radius constraint, and a polyline under horizontal and vertical. After a MOVE in z
    /// of the first line, of one circle and of the polyline, AutoCAD keeps the second line with its vertical, then loses the
    /// circles, then the whole group.
    /// </summary>
    public class DxfConstraintOutOfPlaneTests
    {
        private static readonly GeoTransform3 Up = GeoTransform3.Translation(new GeoVector3(0, 0, 5));
        private static readonly GeoTransform3 Aside = GeoTransform3.Translation(new GeoVector3(7, 12, 0));

        // What AutoCAD 2021 leaves after each MOVE: geometry dependencies, variables, dimensions, constraints.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MovedInZ_TheConstraintsGoAsAtAutoCadsMove(bool dwg)
        {
            DxfDatabase drawing = Sample();
            Assert.Equal("6 2 2 Distance:1 RadiusDiameter:1 Vertical:1 Horizontal:1", Left(drawing));

            Lines(drawing)[0].TransformBy(Up);
            Assert.Equal("4 1 1 Distance:0 RadiusDiameter:1 Vertical:1 Horizontal:1", Left(Reread(drawing, dwg)));

            drawing.ModelSpace.OfType<DxfCircle>().First().TransformBy(Up);
            Assert.Equal("2 0 0 Distance:0 RadiusDiameter:0 Vertical:1 Horizontal:1", Left(Reread(drawing, dwg)));

            drawing.ModelSpace.Single(e => e is DxfPolyline).TransformBy(Up);
            Lines(drawing)[1].TransformBy(Up);
            Assert.Equal("0 0 0 Distance:0 RadiusDiameter:0 Vertical:0 Horizontal:0", Left(Reread(drawing, dwg)));
        }

        [Fact]
        public void MovedThereAndBack_TheConstraintsStayGone()
        {
            DxfDatabase drawing = Sample();

            foreach (DxfEntity entity in Geometry(drawing))
            {
                entity.TransformBy(Up);
                entity.TransformBy(GeoTransform3.Translation(new GeoVector3(0, 0, -5)));
            }

            Assert.StartsWith("0 0 0 ", Left(Reread(drawing, false)));
        }

        [Fact]
        public void TiltedAboutItself_ALineKeepsItsConstraintsAndACircleLosesThem()
        {
            DxfDatabase drawing = Sample();

            // The first line runs along X at y = 0: it stays in the plane.
            Lines(drawing)[0].TransformBy(GeoTransform3.RotationX(Math.PI / 6));
            Assert.StartsWith("6 2 2 ", Left(Reread(drawing, false)));

            // About a line through its centre: the centre stays in the plane, the circle does not.
            var circle = drawing.ModelSpace.OfType<DxfCircle>().First();
            var centre = new GeoVector3(circle.Center.X, circle.Center.Y, circle.Center.Z);
            circle.TransformBy(GeoTransform3.Translation(new GeoVector3(-centre.X, -centre.Y, -centre.Z)));
            circle.TransformBy(GeoTransform3.RotationX(Math.PI / 6));
            circle.TransformBy(GeoTransform3.Translation(centre));
            Assert.StartsWith("4 ", Left(Reread(drawing, false)));
        }

        [Fact]
        public void ScaledUnevenly_TheGroupIsLeftAsItIs()
        {
            DxfDatabase drawing = Sample();
            string before = Left(drawing);

            foreach (DxfLine line in Lines(drawing))
            {
                line.TransformBy(GeoTransform3.Scaling(2, 1, 1));
            }

            Assert.Equal(before, Left(Reread(drawing, false)));
        }

        [Fact]
        public void InTheScopeOfASolver_NothingIsCut()
        {
            DxfDatabase drawing = Sample();
            string before = Left(drawing);

            using (drawing.KeepConstraintNodes())
            {
                foreach (DxfEntity entity in Geometry(drawing))
                {
                    entity.TransformBy(Up);
                }
            }

            Assert.Equal(before, Left(Reread(drawing, false)));
        }

        // Not yet saved: the group still holds the constraints of what left, a copy takes none of them.
        [Fact]
        public void CopiedAfterTheMove_TheCopiesHaveNoConstraint()
        {
            DxfDatabase drawing = Sample();
            var other = new DxfDatabase("AC1032");

            foreach (DxfEntity entity in Geometry(drawing))
            {
                entity.TransformBy(Up);
            }

            drawing.CloneWithConstraints(Geometry(drawing), other.ModelSpace, Aside, out _);

            Assert.Null(Group(other));
        }

        // The group read for a move that was refused is read again where its record has been written since.
        [Fact]
        public void TheGroupWrittenAfterARefusedMove_IsNotOverwrittenByTheNextMove()
        {
            DxfDatabase drawing = Sample();
            List<DxfLine> lines = Lines(drawing);
            lines[0].TransformBy(GeoTransform3.Scaling(2, 1, 1));

            DxfItem group = Group(drawing);
            var tail = drawing
                .File.TailOf(group, 0)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            int flags = tail.FindIndex(g => g.Key == 70);
            tail[flags] = new KeyValuePair<int, string>(70, "3");
            drawing.File.ReplaceTail(group, 0, tail);
            lines[1].TransformBy(Aside);

            Assert.Equal("3", drawing.File.TailOf(group, 0)[flags].Value.Trim());
        }

        private static List<DxfLine> Lines(DxfDatabase drawing) =>
            drawing.ModelSpace.OfType<DxfLine>().Where(l => l.Layer == "0").ToList();

        // The entities under constraints and the free ones, without the dimensions of the constraints.
        private static List<DxfEntity> Geometry(DxfDatabase drawing) =>
            drawing.ModelSpace.Where(e => !(e is DxfDimension)).ToList();

        private static DxfDatabase Reread(DxfDatabase drawing, bool dwg)
        {
            var stream = new MemoryStream();

            if (dwg)
            {
                DwgWriter.Write(drawing, stream);
                stream.Position = 0;
                return DwgReader.Open(stream);
            }

            drawing.Save(stream);
            stream.Position = 0;
            return DxfDatabase.Open(stream);
        }

        private static string[] TextOf(DxfDatabase drawing) => drawing.ToText().Replace("\r", string.Empty).Split('\n');

        // The drawing's constraint group; null where it has none.
        private static DxfItem Group(DxfDatabase drawing)
        {
            string[] lines = TextOf(drawing);

            for (int i = 1; i + 2 < lines.Length; i++)
            {
                if (
                    lines[i] == "ACDBASSOC2DCONSTRAINTGROUP"
                    && lines[i - 1].Trim() == "0"
                    && lines[i + 1].Trim() == "5"
                )
                {
                    return drawing.File.ObjectItem(lines[i + 2].Trim());
                }
            }

            return null;
        }

        private static string Left(DxfDatabase drawing)
        {
            string[] lines = TextOf(drawing);
            DxfItem group = Group(drawing);
            List<string> classes =
                group == null
                    ? new List<string>()
                    : drawing.File.TailOf(group, 0).Where(g => g.TypeCode == 1).Select(g => g.Value.Trim()).ToList();

            // The records of a type: its name stands after a group 0.
            int Records(string type) =>
                Enumerable.Range(1, lines.Length - 1).Count(i => lines[i] == type && lines[i - 1].Trim() == "0");

            int Of(string kind) => classes.Count(c => c == "Ac" + kind + "Constraint");

            return Records("ACDBASSOCGEOMDEPENDENCY")
                + " "
                + Records("ACDBASSOCVARIABLE")
                + " "
                + Records("DIMENSION")
                + " Distance:"
                + Of("Distance")
                + " RadiusDiameter:"
                + Of("RadiusDiameter")
                + " Vertical:"
                + Of("Vertical")
                + " Horizontal:"
                + Of("Horizontal");
        }

        private static DxfDatabase Sample()
        {
            System.Reflection.Assembly assembly = typeof(DxfConstraintOutOfPlaneTests).Assembly;
            string name = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints.plane-base-2018.dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(name))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }
    }
}
