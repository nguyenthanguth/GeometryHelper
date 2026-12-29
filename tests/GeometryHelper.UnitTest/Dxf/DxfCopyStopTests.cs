using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The long copies, WblockCloneObjects, both Inserts, CloneWithConstraints and BindXref, given a token and a progress: heard while the copies are made and
    /// checked, the drawing copied into left as it was, and no more once it is being written.
    /// </summary>
    public class DxfCopyStopTests
    {
        private static DxfDatabase Lines(int count)
        {
            var db = new DxfDatabase("AC1032");

            for (int i = 0; i < count; i++)
            {
                db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 10, 0)));
            }

            return db;
        }

        // What a caller is told, at once, on the thread of the call; the token stopped at the first share past a mark.
        private sealed class Told : IProgress<double>
        {
            private readonly CancellationTokenSource _source;
            private readonly double _stopAt;

            internal Told(CancellationTokenSource source, double stopAt)
            {
                _source = source;
                _stopAt = stopAt;
            }

            internal List<double> Shares { get; } = new List<double>();

            public void Report(double value)
            {
                Shares.Add(value);

                if (value >= _stopAt)
                {
                    _source?.Cancel();
                }
            }
        }

        private static string Saved(DxfDatabase db) => db.ToText();

        public enum Copy
        {
            Wblock,
            Insert,
            InsertMoved,
            InsertAsBlock,
            Constrained,
            Bind,
        }

        // The drawing copied into: three lines, and for a bind the external reference X too.
        private static DxfDatabase Into(Copy copy)
        {
            DxfDatabase into = Lines(3);

            if (copy == Copy.Bind)
            {
                into.AttachXref("x.dxf", "X");
            }

            return into;
        }

        private static void Run(Copy copy, DxfDatabase from, DxfDatabase into, Told told, CancellationToken stop)
        {
            switch (copy)
            {
                case Copy.Wblock:
                    from.WblockCloneObjects(from.ModelSpace, into.ModelSpace, told, stop);
                    break;
                case Copy.Insert:
                    into.Insert(GeoTransform3.Identity, from, true, told, stop);
                    break;
                case Copy.InsertMoved:
                    into.Insert(GeoTransform3.Translation(new GeoVector3(5, 6, 0)), from, true, told, stop);
                    break;
                case Copy.Constrained:
                    from.CloneWithConstraints(
                        from.ModelSpace,
                        into.ModelSpace,
                        GeoTransform3.Translation(new GeoVector3(5, 6, 0)),
                        false,
                        told,
                        stop,
                        out _
                    );
                    break;
                case Copy.Bind:
                    into.BindXref(into.BlockTable["X"], from, false, told, stop);
                    break;
                default:
                    into.Insert("PART", from, true, told, stop);
                    break;
            }
        }

        [Theory]
        [InlineData(Copy.Wblock)]
        [InlineData(Copy.Insert)]
        [InlineData(Copy.InsertMoved)]
        [InlineData(Copy.InsertAsBlock)]
        [InlineData(Copy.Constrained)]
        [InlineData(Copy.Bind)]
        public void StoppedWhileTheCopiesAreChecked_LeavesTheDrawingAsItWas_AndItCanBeCopiedIntoAfter(Copy copy)
        {
            DxfDatabase from = Lines(5000);
            DxfDatabase into = Into(copy);
            string before = Saved(into);
            var source = new CancellationTokenSource();
            var told = new Told(source, 0.05);

            Assert.Throws<OperationCanceledException>(() => Run(copy, from, into, told, source.Token));

            Assert.Equal(before, Saved(into));
            Assert.True(told.Shares.Last() < 0.5, "Told " + told.Shares.Last() + " after the stop.");

            Run(copy, from, into, null, CancellationToken.None);
            DxfDatabase plain = Into(copy);
            Run(copy, from, plain, null, CancellationToken.None);
            Assert.Equal(plain.ModelSpace.Count(), into.ModelSpace.Count());
        }

        [Theory]
        [InlineData(Copy.Wblock)]
        [InlineData(Copy.Insert)]
        [InlineData(Copy.InsertMoved)]
        [InlineData(Copy.InsertAsBlock)]
        [InlineData(Copy.Constrained)]
        [InlineData(Copy.Bind)]
        public void ATokenStoppedAlready_IsHeardAtOnce(Copy copy)
        {
            DxfDatabase from = Lines(10);
            DxfDatabase into = Into(copy);
            string before = Saved(into);

            Assert.Throws<OperationCanceledException>(() => Run(copy, from, into, null, new CancellationToken(true)));

            Assert.Equal(before, Saved(into));
        }

        [Theory]
        [InlineData(Copy.Wblock)]
        [InlineData(Copy.Insert)]
        [InlineData(Copy.InsertMoved)]
        [InlineData(Copy.InsertAsBlock)]
        [InlineData(Copy.Constrained)]
        [InlineData(Copy.Bind)]
        public void StoppedOnceTheDrawingIsWritten_IsNotGivenUp_AndTheSharesToldGoUpToOne(Copy copy)
        {
            DxfDatabase from = Lines(5000);
            DxfDatabase into = Into(copy);
            var source = new CancellationTokenSource();
            var told = new Told(source, 0.7);

            Run(copy, from, into, told, source.Token);

            Assert.True(source.IsCancellationRequested);
            Assert.Equal(1.0, told.Shares.Last());
            Assert.Equal(told.Shares.OrderBy(s => s), told.Shares);
            DxfDatabase plain = Into(copy);
            Run(copy, from, plain, null, CancellationToken.None);
            Assert.Equal(plain.ModelSpace.Count(), into.ModelSpace.Count());
            Assert.Equal(plain.BlockTable.Count(), into.BlockTable.Count());
        }

        private sealed class Thrown : IProgress<double>
        {
            public void Report(double value) => throw new FormatException("the caller's");
        }

        [Fact]
        public void WhatTheProgressThrowsBeforeAnythingIsWritten_ComesOut_AndNothingIsWritten()
        {
            DxfDatabase from = Lines(5000);
            DxfDatabase into = Lines(3);
            string before = Saved(into);

            Assert.Throws<FormatException>(() =>
                from.WblockCloneObjects(from.ModelSpace, into.ModelSpace, new Thrown(), CancellationToken.None)
            );

            Assert.Equal(before, Saved(into));
        }
    }
}
