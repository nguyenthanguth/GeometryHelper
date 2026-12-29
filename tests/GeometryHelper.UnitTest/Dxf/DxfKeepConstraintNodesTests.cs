using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The switch of a caller that solves the constraints itself (<c>KeepConstraintNodes</c>): while its scope is open,
    /// <c>TransformBy</c> leaves the nodes of the drawing's constraint groups as they stand.
    /// </summary>
    public class DxfKeepConstraintNodesTests
    {
        private static readonly GeoTransform3 Move = GeoTransform3.Translation(new GeoVector3(7, 12, 0));

        [Fact]
        public void WhileTheScopeIsOpen_TheNodesStand()
        {
            DxfDatabase drawing = Sample();
            string before = Nodes(drawing);

            using (drawing.KeepConstraintNodes())
            {
                MoveAll(drawing);
                Assert.Equal(before, Nodes(drawing));
            }

            Assert.Equal(before, Nodes(drawing));
        }

        [Fact]
        public void TheScopeClosed_TheNodesGoWithTheirEntitiesAgain()
        {
            DxfDatabase drawing = Sample();
            string before = Nodes(drawing);

            using (drawing.KeepConstraintNodes()) { }
            MoveAll(drawing);

            Assert.NotEqual(before, Nodes(drawing));
        }

        [Fact]
        public void AnExceptionInTheScope_LeavesNothingOn()
        {
            DxfDatabase drawing = Sample();
            string before = Nodes(drawing);

            Assert.Throws<InvalidOperationException>(
                (Action)(
                    () =>
                    {
                        using (drawing.KeepConstraintNodes())
                        {
                            throw new InvalidOperationException("stopped");
                        }
                    }
                )
            );
            MoveAll(drawing);

            Assert.NotEqual(before, Nodes(drawing));
        }

        [Fact]
        public void AScopeInAScope_TheOuterOneHoldsOn()
        {
            DxfDatabase drawing = Sample();
            string before = Nodes(drawing);

            using (drawing.KeepConstraintNodes())
            {
                IDisposable inner = drawing.KeepConstraintNodes();
                inner.Dispose();
                inner.Dispose();
                MoveAll(drawing);
            }

            Assert.Equal(before, Nodes(drawing));
        }

        [Fact]
        public void TheScopeOfOneDrawing_HoldsNoOther()
        {
            DxfDatabase held = Sample();
            DxfDatabase other = Sample();
            string before = Nodes(other);

            using (held.KeepConstraintNodes())
            {
                MoveAll(other);
            }

            Assert.NotEqual(before, Nodes(other));
        }

        [Fact]
        public void TheScopeOfOneThread_HoldsNoOtherThreads()
        {
            DxfDatabase drawing = Sample();
            string before = Nodes(drawing);

            using (drawing.KeepConstraintNodes())
            {
                var thread = new Thread(() => MoveAll(drawing));
                thread.Start();
                thread.Join();
            }

            Assert.NotEqual(before, Nodes(drawing));
        }

        [Fact]
        public void ClosedOnAnotherThread_TheThreadThatOpenedItIsLetGo()
        {
            DxfDatabase drawing = Sample();
            string before = Nodes(drawing);

            IDisposable scope = drawing.KeepConstraintNodes();
            var thread = new Thread(scope.Dispose);
            thread.Start();
            thread.Join();
            MoveAll(drawing);

            Assert.NotEqual(before, Nodes(drawing));
        }

        [Fact]
        public void MovedBeforeTheScope_TheNodesStayWhereThatMoveTookThem()
        {
            DxfDatabase drawing = Sample();
            DxfDatabase expected = Sample();
            MoveAll(expected);
            MoveAll(drawing);

            using (drawing.KeepConstraintNodes())
            {
                MoveAll(drawing);
                Assert.Equal(Nodes(expected), Nodes(drawing));
            }
        }

        // The copies of CloneWithConstraints are to be moved by the caller: that move of them is taken as done, in a scope too.
        [Fact]
        public void CopiesMovedInTheScope_TheirNextMoveTakesTheNodes()
        {
            var other = new DxfDatabase("AC1032");
            DxfDatabase source = Sample();
            IReadOnlyList<DxfEntity> made = source.CloneWithConstraints(
                source.ModelSpace.ToList(),
                other.ModelSpace,
                Move,
                out IReadOnlyList<DxfEntity> brought
            );

            using (other.KeepConstraintNodes())
            {
                foreach (DxfEntity entity in made.Concat(brought).Where(e => e.Handle != null).ToList())
                {
                    entity.TransformBy(Move);
                }
            }

            string placed = Nodes(other);
            MoveAll(other);

            Assert.NotEqual(placed, Nodes(other));
        }

        private static void MoveAll(DxfDatabase drawing)
        {
            foreach (DxfEntity entity in drawing.ModelSpace.ToList())
            {
                entity.TransformBy(Move);
            }
        }

        // The record of the drawing's one constraint group, as it would be saved.
        private static string Nodes(DxfDatabase drawing)
        {
            string[] lines = drawing.ToText().Replace("\r", string.Empty).Split('\n');
            int at = Array.FindIndex(lines, l => l == "ACDBASSOC2DCONSTRAINTGROUP");

            while (lines[at + 1].Trim() != "5")
            {
                at = Array.FindIndex(lines, at + 1, l => l == "ACDBASSOC2DCONSTRAINTGROUP");
            }

            return string.Join(
                "|",
                drawing
                    .File.TailOf(drawing.File.ObjectItem(lines[at + 2].Trim()), 0)
                    .Select(g => g.TypeCode + ":" + g.Value)
            );
        }

        private static DxfDatabase Sample()
        {
            System.Reflection.Assembly assembly = typeof(DxfKeepConstraintNodesTests).Assembly;
            string name = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints.moved-base-2018.dxf.gz", StringComparison.Ordinal));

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
