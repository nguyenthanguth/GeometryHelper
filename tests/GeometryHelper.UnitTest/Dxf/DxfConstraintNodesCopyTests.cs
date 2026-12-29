using System;
using System.Collections.Generic;
using System.Globalization;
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
    /// Copies of a spline, a block, an xline, a ray and a smooth constraint with their constraints (the drawing
    /// <c>nodes-2018</c>, see <see cref="DxfConstraintNodesTests"/>). The copies go into the group of the originals, so every
    /// identifier a node names is renumbered: those of a spline's implicit points, of a rigid set's members, of the parts of
    /// a smooth constraint. AutoCAD 2021 moved the copies' lines with them.
    /// </summary>
    public class DxfConstraintNodesCopyTests
    {
        private static readonly GeoTransform3 Beside = GeoTransform3.Translation(new GeoVector3(0, 300, 0));

        [Fact]
        public void CopiedBesideThemselves_EveryNodeNamesTheNodesOfItsOwnCopy()
        {
            DxfDatabase drawing = Sample();
            DxfConstraintGraph before = Graph(drawing);

            drawing.CloneWithConstraints(drawing.ModelSpace.ToList(), drawing.ModelSpace, Beside, out _);

            DxfConstraintGraph after = Graph(drawing);
            Assert.Equal(2 * before.Nodes.Count, after.Nodes.Count);
            Sound(after);
            Assert.Equal(2, after.Nodes.Count(n => n.Class == "AcG2SmoothConstraint"));
            Assert.Equal(2, after.Nodes.Count(n => n.IsRigidSet));
            DwgWriter.ToDwg(drawing, "AC1032", out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);
        }

        // AutoCAD 2021 copies a block 300 along Y with 300 in the fourth column of its rigid set's matrix, and the direction
        // of an xline's node as it was.
        [Fact]
        public void CopiedBesideThemselves_TheMatrixOfTheBlockIsMovedAndTheDirectionOfTheXlineIsNot()
        {
            DxfDatabase drawing = Sample();

            drawing.CloneWithConstraints(drawing.ModelSpace.ToList(), drawing.ModelSpace, Beside, out _);

            DxfConstraintGraph after = Graph(drawing);
            List<double[]> matrices = after
                .Nodes.Where(n => n.IsRigidSet)
                .Select(n => n.Fields.Where(f => f.Key == 40).Select(f => Number(f.Value)).ToArray())
                .ToList();
            Assert.Equal(matrices[0][3], matrices[1][3], 9);
            Assert.Equal(matrices[0][7] + 300.0, matrices[1][7], 9);

            List<string> directions = after
                .Nodes.Where(n => n.Class == "AcConstrainedLine")
                .Select(n => string.Join(" ", n.Fields.Skip(5).Select(f => Math.Round(Number(f.Value), 9))))
                .ToList();
            Assert.Equal(2, directions.Count);
            Assert.Equal(directions[0], directions[1]);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void CopiedIntoAnotherDrawing_ThePathOfTheDependencyOnTheBlockNamesWhatWasBrought(bool insert)
        {
            DxfDatabase drawing = Sample();
            var other = new DxfDatabase("AC1032");

            if (insert)
            {
                other.Insert(Beside, drawing, true);
            }
            else
            {
                drawing.CloneWithConstraints(drawing.ModelSpace.ToList(), other.ModelSpace, Beside, out _);
            }

            Sound(Graph(other));
            List<string> path = Path(other);
            Assert.Equal(2, path.Count);
            Assert.Equal(other.ModelSpace.Single(e => e.DxfName == "INSERT").Handle, path[0]);
            Assert.Equal(other.BlockTable["B1"].Single().Handle, path[1]);
        }

        // The drawing has a block of the name, another one: the block inserted is that one, the line the constraint is on is
        // not in it, and the constraint is left behind and said, where it named nothing and was silently kept.
        [Fact]
        public void InsertedWhereTheBlockNameIsTaken_WhatIsTiedIntoTheBlockStaysBehindAndIsSaid()
        {
            var other = new DxfDatabase("AC1032");
            var taken = new DxfBlockTableRecord { Name = "B1" };
            other.BlockTable.Add(taken);
            taken.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 7, 0)));

            other.Insert(Beside, Sample(), true);

            Assert.Contains(other.CopyWarnings, w => w.Contains("2D constraints"));
            Assert.All(Records(other, "ACDBASSOCGEOMDEPENDENCY"), tail =>
                Assert.DoesNotContain(tail, g => g.TypeCode == 332)
            );

            foreach (DxfConstraintGraph graph in Graphs(other))
            {
                Sound(graph);
                Assert.DoesNotContain(graph.Nodes, n => n.IsRigidSet);
            }
        }

        // Every entity alone and every pair: what is copied names only nodes that are there.
        [Fact]
        public void CopiedInPart_NoNodeNamesANodeLeftBehind()
        {
            int count = Sample().ModelSpace.Count();

            for (int first = 0; first < count; first++)
            {
                for (int second = first; second < count; second++)
                {
                    DxfDatabase drawing = Sample();
                    var other = new DxfDatabase("AC1032");
                    List<DxfEntity> all = drawing.ModelSpace.ToList();
                    var some = new List<DxfEntity> { all[first] };

                    if (second != first)
                    {
                        some.Add(all[second]);
                    }

                    drawing.CloneWithConstraints(some, other.ModelSpace, Beside, out _);

                    foreach (DxfConstraintGraph graph in Graphs(other))
                    {
                        Sound(graph);
                    }

                    DwgWriter.ToDwg(other, "AC1032", out IDictionary<string, int> leftOut);
                    Assert.Empty(leftOut);
                }
            }
        }

        // Each identifier a node names is that of a node there, of the kind that is named.
        private static void Sound(DxfConstraintGraph graph)
        {
            Dictionary<int, DxfConstraintGraph.Node> nodes = graph.Nodes.ToDictionary(n => n.Id);

            foreach (DxfConstraintGraph.Node node in graph.Nodes)
            {
                Assert.All(node.Links, link => Assert.True(nodes.ContainsKey(link)));

                if (node.Holder >= 0)
                {
                    DxfConstraintGraph.Node holder = nodes[node.Holder];
                    Assert.Contains(node.Id, holder.List);
                }

                if (node.Class == "AcConstrainedSpline")
                {
                    Assert.NotEmpty(node.List);
                    Assert.All(node.List, point => Assert.Equal(node.Id, nodes[point].Owner));
                }

                if (node.IsRigidSet || node.Class == "AcG2SmoothConstraint")
                {
                    Assert.NotEmpty(node.List);
                    Assert.All(node.List, member => Assert.Equal(node.Id, nodes[member].Holder));
                }

                if (node.IsPoint)
                {
                    Assert.True(nodes.ContainsKey(node.Owner));
                }
            }
        }

        private static DxfConstraintGraph Graph(DxfDatabase drawing) => Assert.Single(Graphs(drawing));

        private static List<DxfConstraintGraph> Graphs(DxfDatabase drawing) =>
            Records(drawing, "ACDBASSOC2DCONSTRAINTGROUP")
                .Select(tail =>
                {
                    DxfConstraintGraph graph = DxfConstraintGraph.Read(tail);
                    Assert.NotNull(graph);
                    return graph;
                })
                .ToList();

        // The objects of a type the drawing holds, by their groups.
        private static IEnumerable<IReadOnlyList<DxfTypedValue>> Records(DxfDatabase drawing, string type)
        {
            string[] lines = drawing.ToText().Replace("\r", string.Empty).Split('\n');

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0" && lines[i + 1] == type && lines[i + 2].Trim() == "5")
                {
                    yield return drawing.File.TailOf(drawing.File.ObjectItem(lines[i + 3].Trim()), 0);
                }
            }
        }

        // The pointers of the path of the dependency that names what it depends on through a block.
        private static List<string> Path(DxfDatabase drawing) =>
            Records(drawing, "ACDBASSOCGEOMDEPENDENCY")
                .Single(tail => tail.Any(g => g.TypeCode == 332))
                .Where(g => g.TypeCode == 332)
                .Select(g => g.Value.Trim())
                .ToList();

        private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);

        private static DxfDatabase Sample()
        {
            System.Reflection.Assembly assembly = typeof(DxfConstraintNodesCopyTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints.nodes-2018.dxf.gz", StringComparison.Ordinal));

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
