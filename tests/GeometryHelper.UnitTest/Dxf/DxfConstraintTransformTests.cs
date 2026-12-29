using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The nodes of the constraints on entities moved by <c>TransformBy</c>. The sample is AutoCAD 2021's drawing of lines, a
    /// circle, an arc and a polyline under parallel, tangent, perpendicular, coincident, distance and radius constraints, and
    /// what it wrote after MOVE, ROTATE and MIRROR of all of it. A node left where it was made AutoCAD move the lines back to
    /// where they had been (of a DWG turned or mirrored, on the next change).
    /// </summary>
    public class DxfConstraintTransformTests
    {
        public static TheoryData<string> Operations => new TheoryData<string> { "move", "rot", "mirror" };

        private static GeoTransform3 Transform(string name) =>
            name == "move" ? GeoTransform3.Translation(new GeoVector3(7, 12, 0))
            : name == "rot" ? GeoTransform3.RotationZ(Math.PI / 6)
            : GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(150, 0, 0), new GeoVector3(1, 0, 0)));

        [Theory]
        [MemberData(nameof(Operations))]
        public void EveryEntityTransformed_TheNodesAreAsAutoCadWritesThem(string name)
        {
            DxfDatabase drawing = Sample("moved-base");

            foreach (DxfEntity entity in drawing.ModelSpace.ToList())
            {
                entity.TransformBy(Transform(name));
            }

            Same(Graph(Sample("moved-" + name)), Graph(drawing));
        }

        [Fact]
        public void OneEntityMoved_ItsNodesAloneGoWithIt()
        {
            DxfDatabase drawing = Sample("moved-base");
            List<string> before = Said(Graph(drawing));
            DxfEntity circle = drawing.ModelSpace.Single(e => e is DxfCircle);

            circle.TransformBy(Transform("move"));

            List<string> after = Said(Graph(drawing));
            int changed = Assert.Single(Enumerable.Range(0, before.Count), i => before[i] != after[i]);
            Assert.StartsWith("AcConstrainedCircle 47 17 0 ", after[changed]);
        }

        [Fact]
        public void CopiedToBeMovedAndThenMoved_TheNodesOfTheCopiesGoThereOnce()
        {
            DxfDatabase drawing = Sample("moved-base");
            var other = new DxfDatabase("AC1032");
            GeoTransform3 move = Transform("move");

            IReadOnlyList<DxfEntity> made = drawing.CloneWithConstraints(
                drawing.ModelSpace.ToList(),
                other.ModelSpace,
                move,
                out IReadOnlyList<DxfEntity> brought
            );

            foreach (DxfEntity entity in made.Concat(brought).Where(e => e.Handle != null))
            {
                entity.TransformBy(move);
            }

            AssertCircleAt(Graph(other), 47, 17);
            other.ModelSpace.Single(e => e is DxfCircle).TransformBy(move);
            AssertCircleAt(Graph(other), 54, 29);
        }

        [Fact]
        public void Inserted_TheNodesGoThereOnce()
        {
            var other = new DxfDatabase("AC1032");

            other.Insert(Transform("move"), Sample("moved-base"), true);

            AssertCircleAt(Graph(other), 47, 17);
        }

        // A node holds the world point of its entity where the group lies in the world plane, as these do.
        private static void AssertCircleAt(DxfConstraintGraph graph, double x, double y)
        {
            DxfConstraintGraph.Node circle = Assert.Single(graph.Nodes, n => n.Class == "AcConstrainedCircle");
            double[] at = circle.Fields.Where(f => f.Key == 10 || f.Key == 20).Select(f => Number(f.Value)).ToArray();
            GeoPoint3[] plane = graph.Plane;
            var world =
                plane[0]
                + new GeoVector3(plane[1].X, plane[1].Y, plane[1].Z) * at[0]
                + new GeoVector3(plane[2].X, plane[2].Y, plane[2].Z) * at[1];
            Assert.Equal(x, world.X, 6);
            Assert.Equal(y, world.Y, 6);
        }

        private static void Same(DxfConstraintGraph expected, DxfConstraintGraph actual) =>
            Assert.Equal(Said(expected), Said(actual));

        // Each node as its class and the numbers of its points and reals, to 1e-4.
        private static List<string> Said(DxfConstraintGraph graph) =>
            graph
                .Nodes.Select(n =>
                    n.Class
                    + " "
                    + string.Join(
                        " ",
                        n.Fields.Where(f =>
                                f.Key == 10
                                || f.Key == 20
                                || f.Key == 30
                                || f.Key == 11
                                || f.Key == 21
                                || f.Key == 31
                                || f.Key == 40
                            )
                            .Select(f => (Math.Round(Number(f.Value), 4) + 0.0).ToString(CultureInfo.InvariantCulture))
                    )
                )
                .ToList();

        private static double Number(string value) => Numbers.Parse(value);

        private static DxfConstraintGraph Graph(DxfDatabase drawing)
        {
            string[] lines = drawing.ToText().Replace("\r", string.Empty).Split('\n');
            int at = Enumerable
                .Range(0, lines.Length - 3)
                .Single(i =>
                    lines[i].Trim() == "0" && lines[i + 1] == "ACDBASSOC2DCONSTRAINTGROUP" && lines[i + 2].Trim() == "5"
                );
            DxfConstraintGraph graph = DxfConstraintGraph.Read(
                drawing.File.TailOf(drawing.File.ObjectItem(lines[at + 3].Trim()), 0)
            );
            Assert.NotNull(graph);
            return graph;
        }

        private static DxfDatabase Sample(string name)
        {
            System.Reflection.Assembly assembly = typeof(DxfConstraintTransformTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints." + name + "-2018.dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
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
