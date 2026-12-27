using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfDatabase.Audit(bool, IProgress{double}, CancellationToken)"/> tells how far it is and can be stopped: a
    /// stopped audit leaves the drawing byte for byte as it was, and one that ends gives the report and the drawing that
    /// <see cref="DxfDatabase.Audit(bool)"/> gives.
    /// </summary>
    public class DxfDatabaseAuditStopTests
    {
        private const int Lines = 3000;

        // 3000 lines, and, where faulty: a handle given to two lines, an x that is no number, a y that is not finite, lines on a
        // layer no table lists and a dictionary entry that points at no record. Without the handle only the entities are wrong.
        private static byte[] Drawing(bool faulty, bool handles = true)
        {
            var database = new DxfDatabase("AC1027");

            for (int i = 0; i < Lines; i++)
            {
                database.ModelSpace.AppendEntity(
                    new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 10 + (i % 7), 0))
                );
            }

            var saved = new MemoryStream();
            database.Save(saved);

            if (!faulty)
            {
                return saved.ToArray();
            }

            var text = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n").Split('\n').ToList();
            int entities = text.IndexOf("ENTITIES");
            var at = new List<int>();

            for (int i = entities + 1; i + 1 < text.Count && text[i + 1] != "ENDSEC"; i += 2)
            {
                if (text[i].Trim() == "0" && text[i + 1] == "LINE")
                {
                    at.Add(i);
                }
            }

            int Value(int line, int code)
            {
                for (int i = at[line] + 2; ; i += 2)
                {
                    if (text[i].Trim() == code.ToString())
                    {
                        return i + 1;
                    }
                }
            }

            if (handles)
            {
                text[Value(2000, 5)] = text[Value(100, 5)];
                text[Value(2000, 10)] = "4abc";
            }

            text[Value(200, 10)] = "12.5abc";
            text[Value(1500, 20)] = "1e999";
            text[Value(2500, 8)] = "NOLAYER";
            text[Value(2999, 8)] = "NOLAYER";

            // An entry of the named object dictionary, before the record that follows it.
            int root = text.IndexOf("DICTIONARY", text.IndexOf("OBJECTS"));

            while (text[root + 1].Trim() != "0")
            {
                root += 2;
            }

            text.InsertRange(root + 1, new[] { "  3", "BROKEN", "350", "FFFFFF" });
            return Encoding.UTF8.GetBytes(string.Join("\r\n", text));
        }

        private static DxfDatabase Open(byte[] file) => DxfDatabase.Open(new MemoryStream(file, false));

        private static byte[] Saved(DxfDatabase database)
        {
            var saved = new MemoryStream();
            database.Save(saved);
            return saved.ToArray();
        }

        private static string[] Said(DxfRepairReport report) =>
            report.Repairs.Select(r => $"{r.Kind}|{r.Message}|{r.Handle}|{r.IsFixed}|{r.Action}").ToArray();

        // Told on the thread of the call, so that a stop asked in it is asked at that share.
        private sealed class Told : IProgress<double>
        {
            private readonly Action<int> _then;

            public Told(Action<int> then = null) => _then = then;

            public List<double> Shares { get; } = new List<double>();

            public void Report(double value)
            {
                Shares.Add(value);
                _then?.Invoke(Shares.Count);
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void AnAuditThatEndsReportsAndFixesAsTheAuditWithoutProgressDoes(bool faulty, bool fix)
        {
            byte[] file = Drawing(faulty);
            DxfDatabase plain = Open(file);
            DxfDatabase watched = Open(file);
            var told = new Told();

            DxfRepairReport expected = plain.Audit(fix);
            DxfRepairReport report = watched.Audit(fix, told, new CancellationTokenSource().Token);

            Assert.Equal(Said(expected), Said(report));
            Assert.Equal(Saved(plain), Saved(watched));
            Assert.Equal(faulty, report.Count >= 5);
            Assert.True(told.Shares.Count > 10);
            Assert.Equal(1.0, told.Shares[told.Shares.Count - 1]);
            Assert.True(told.Shares.Zip(told.Shares.Skip(1), (a, b) => b > a).All(more => more));
            Assert.True(told.Shares[0] >= 0.0);
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, true)]
        [InlineData(true, true, false)]
        public void AnAuditStoppedAtAnyShareLeavesTheDrawingAsItWas(bool faulty, bool fix, bool handles)
        {
            byte[] file = Drawing(faulty, handles);
            var whole = new Told();
            DxfDatabase ended = Open(file);
            DxfRepairReport expected = ended.Audit(fix, whole, CancellationToken.None);
            byte[] before = Saved(Open(file));
            DxfDatabase database = Open(file);
            int stopped = 0;

            // Stopped as each share is told in turn, on the one drawing, as long as it stops.
            for (int share = 1; share <= whole.Shares.Count; share++)
            {
                var source = new CancellationTokenSource();
                int at = share;
                DxfRepairReport report;

                try
                {
                    report = database.Audit(
                        fix,
                        new Told(n =>
                        {
                            if (n == at)
                            {
                                source.Cancel();
                            }
                        }),
                        source.Token
                    );
                }
                catch (OperationCanceledException)
                {
                    stopped++;
                    Assert.Equal(before, Saved(database));
                    continue;
                }

                // Too late to be stopped: the audit is whole.
                Assert.Equal(Said(expected), Said(report));
                Assert.Equal(Saved(ended), Saved(database));
                break;
            }

            Assert.True(stopped > whole.Shares.Count / 2, $"{stopped} of {whole.Shares.Count}");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnAuditAskedToStopBeforeItStartsTellsNothingAndChangesNothing(bool fix)
        {
            DxfDatabase database = Open(Drawing(true));
            byte[] before = Saved(database);
            var told = new Told();

            Assert.Throws<OperationCanceledException>(() => database.Audit(fix, told, new CancellationToken(true)));

            Assert.Empty(told.Shares);
            Assert.Equal(before, Saved(database));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARecoveryGivesTheSameDrawingAndReportToldOfItsProgress(bool faulty)
        {
            byte[] file = Drawing(faulty);
            var told = new Told();

            DxfDatabase plain = DxfDatabase.Recover(new MemoryStream(file, false), out DxfRepairReport expected);
            DxfDatabase watched = DxfDatabase.Recover(
                new MemoryStream(file, false),
                told,
                new CancellationTokenSource().Token,
                out DxfRepairReport report
            );

            Assert.Equal(Said(expected), Said(report));
            Assert.Equal(Saved(plain), Saved(watched));
            Assert.True(told.Shares.Count > 10);
            Assert.Equal(1.0, told.Shares[told.Shares.Count - 1]);
            Assert.True(told.Shares.Zip(told.Shares.Skip(1), (a, b) => b > a).All(more => more));
        }

        [Fact]
        public void ARecoveryStoppedAtAnyShareGivesNoDrawing()
        {
            byte[] file = Drawing(true);
            var whole = new Told();
            DxfDatabase.Recover(new MemoryStream(file, false), whole, CancellationToken.None, out _);

            // Every share but the last, after which there is nothing left to stop.
            for (int share = 1; share < whole.Shares.Count; share++)
            {
                var source = new CancellationTokenSource();
                int at = share;
                DxfDatabase database = null;
                DxfRepairReport report = null;

                Assert.Throws<OperationCanceledException>(() =>
                    database = DxfDatabase.Recover(
                        new MemoryStream(file, false),
                        new Told(n =>
                        {
                            if (n == at)
                            {
                                source.Cancel();
                            }
                        }),
                        source.Token,
                        out report
                    )
                );

                Assert.Null(database);
                Assert.Null(report);
            }
        }

        [Fact]
        public void ARecoveryOfAPathStopsAndTellsAsOneOfAStreamDoes()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dxf");
            File.WriteAllBytes(path, Drawing(true));

            try
            {
                Assert.Throws<OperationCanceledException>(() =>
                    DxfDatabase.Recover(path, null, new CancellationToken(true), out _)
                );
                var told = new Told();
                DxfDatabase database = DxfDatabase.Recover(path, told, default, out DxfRepairReport report);
                Assert.Equal(1.0, told.Shares[told.Shares.Count - 1]);
                Assert.True(report.Count >= 5);
                Assert.Equal(Lines - 1, database.ModelSpace.Count);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void ACallbackThatThrowsAtAnyShareLeavesTheDrawingAsItWasOrWhollyAudited(bool faulty, bool fix)
        {
            byte[] file = Drawing(faulty);
            var whole = new Told();
            DxfDatabase ended = Open(file);
            ended.Audit(fix, whole, CancellationToken.None);
            byte[] before = Saved(Open(file));
            byte[] after = Saved(ended);

            for (int share = 1; share <= whole.Shares.Count; share++)
            {
                DxfDatabase database = Open(file);
                var thrown = new InvalidDataException("the callback");
                int at = share;
                var told = new Told(n =>
                {
                    if (n == at)
                    {
                        throw thrown;
                    }
                });

                Exception caught = Record.Exception(() => database.Audit(fix, told, CancellationToken.None));

                Assert.Same(thrown, caught);
                Assert.Equal(at, told.Shares.Count);
                byte[] now = Saved(database);
                Assert.True(now.SequenceEqual(before) || now.SequenceEqual(after), $"half fixed at share {at}");
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACallbackThatThrowsGivesNoRecoveredDrawingButItsOwnException(bool faulty)
        {
            byte[] file = Drawing(faulty);
            var whole = new Told();
            DxfDatabase.Recover(new MemoryStream(file, false), whole, CancellationToken.None, out _);

            for (int share = 1; share <= whole.Shares.Count; share++)
            {
                var thrown = new InvalidDataException("the callback");
                int at = share;
                var told = new Told(n =>
                {
                    if (n == at)
                    {
                        throw thrown;
                    }
                });

                Exception caught = Record.Exception(() =>
                    DxfDatabase.Recover(new MemoryStream(file, false), told, CancellationToken.None, out _)
                );

                Assert.Same(thrown, caught);
                Assert.Equal(at, told.Shares.Count);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void NothingIsToldOnceACallbackHasAskedForAStopThatIsHeard(bool recovery)
        {
            byte[] file = Drawing(true);
            var whole = new Told();

            if (recovery)
            {
                DxfDatabase.Recover(new MemoryStream(file, false), whole, CancellationToken.None, out _);
            }
            else
            {
                Open(file).Audit(false, whole, CancellationToken.None);
            }

            for (int share = 1; share < whole.Shares.Count; share++)
            {
                var source = new CancellationTokenSource();
                int at = share;
                var told = new Told(n =>
                {
                    if (n == at)
                    {
                        source.Cancel();
                    }
                });

                Exception caught = Record.Exception(() =>
                {
                    if (recovery)
                    {
                        DxfDatabase.Recover(new MemoryStream(file, false), told, source.Token, out _);
                    }
                    else
                    {
                        Open(file).Audit(false, told, source.Token);
                    }
                });

                Assert.True(caught == null || caught is OperationCanceledException);
                Assert.True(told.Shares.Count == at || (caught == null && told.Shares.Last() == 1.0), $"share {at}");
            }
        }

        // The named object dictionary with no handle is not found by one, and its dangling entry must still be said.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnAuditOfADrawingWhoseNamedDictionaryHasNoHandleSaysItsBrokenEntries(bool fix)
        {
            var text = Encoding.UTF8.GetString(Drawing(true)).Replace("\r\n", "\n").Split('\n').ToList();
            int root = text.IndexOf("DICTIONARY", text.IndexOf("OBJECTS"));

            while (text[root + 1].Trim() != "5")
            {
                root += 2;
            }

            text.RemoveRange(root + 1, 2);

            // A dangling entry in the dictionary after it, which has a handle.
            int next = text.IndexOf("DICTIONARY", root + 1);

            while (text[next + 1].Trim() != "0")
            {
                next += 2;
            }

            text.InsertRange(next + 1, new[] { "  3", "BROKEN", "350", "FFFFFF" });
            DxfDatabase database = Open(Encoding.UTF8.GetBytes(string.Join("\r\n", text)));

            DxfRepairReport report = database.Audit(fix);

            Assert.Contains(report.Repairs, r => r.Kind == DxfRepairKind.BrokenDictionaryEntry);
        }

        // 100 000 blocks take 1 s to read and to list: the token is looked at as they are, counted here, not timed.
        [Fact]
        public void TheBlocksOfADrawingBeingOpenedAreReadLookingAtTheToken()
        {
            var made = new DxfDatabase("AC1027");

            for (int i = 0; i < 3000; i++)
            {
                made.BlockTable.Add(new DxfBlockTableRecord { Name = "B" + i });
            }

            byte[] file = Saved(made);
            var source = new CancellationTokenSource();

            DxfDatabase database = DxfDatabase.Open(file, file.Length, source.Token);

            Assert.True(database.File.BlockLooks >= 3, $"{database.File.BlockLooks} looks");
        }

        // Taking 150 000 entries out of one dictionary takes 13 s: a recovery looks at the token at each, counted here.
        [Fact]
        public void ARecoveryLooksAtTheTokenAtEveryBrokenEntryItTakesOut()
        {
            var text = Encoding
                .UTF8.GetString(Saved(new DxfDatabase("AC1027")))
                .Replace("\r\n", "\n")
                .Split('\n')
                .ToList();
            int root = text.IndexOf("DICTIONARY", text.IndexOf("OBJECTS"));

            while (text[root + 1].Trim() != "0")
            {
                root += 2;
            }

            var broken = new List<string>();

            for (int i = 0; i < 5000; i++)
            {
                broken.AddRange(new[] { "  3", "BROKEN" + i, "350", "FFFFFF" });
            }

            text.InsertRange(root + 1, broken);
            DxfDatabase database = Open(Encoding.UTF8.GetBytes(string.Join("\r\n", text)));
            var steps = ProgressSteps.Of(null, new CancellationTokenSource().Token);
            var repairs = new List<DxfRepair>();

            database.AuditObjects(true, repairs, steps);

            Assert.Equal(5000, repairs.Count);
            Assert.True(steps.Looks >= 5000, $"{steps.Looks} looks");
        }
    }
}
