using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The order of a space after <see cref="DxfDatabase.UneraseObjects(IEnumerable{DxfEntity})"/>: AutoCAD keeps an erased
    /// entity where it stands, so that whatever was erased, saved or read in between, and in whatever order it comes back,
    /// the space is in the order it would be in had nothing been erased.
    /// </summary>
    public class DxfUneraseOrderTests
    {
        private static DxfLine Line(int i) =>
            new DxfLine(new GeoPoint3(i * 20, 0, 0), new GeoPoint3((i * 20) + 10, 0, 0));

        private static byte[] Bytes(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return stream.ToArray();
        }

        private static DxfDatabase Open(byte[] bytes) => DxfDatabase.Open(new MemoryStream(bytes));

        private static DxfBlockTableRecord Space(DxfDatabase db, string where) =>
            where == "paper" ? db.PaperSpace
            : where == "block" ? db.BlockTable["B"]
            : db.ModelSpace;

        private static string Order(DxfBlockTableRecord space) =>
            string.Join(",", space.Cast<DxfEntity>().Select(e => e.Handle));

        private static DxfDatabase Drawing(string where, bool opened, int count)
        {
            var db = new DxfDatabase("AC1032");

            if (where == "block")
            {
                db.BlockTable.Add(new DxfBlockTableRecord { Name = "B" });
            }

            for (int i = 0; i < count; i++)
            {
                Space(db, where).AppendEntity(Line(i));
            }

            return opened ? Open(Bytes(db)) : db;
        }

        // What is done between the two erasures: nothing, the file saved, or the space read.
        private static void Between(DxfDatabase db, string where, string between)
        {
            if (between == "save")
            {
                Bytes(db);
            }
            else if (between == "read")
            {
                Assert.NotNull(Order(Space(db, where)));
            }
        }

        public static IEnumerable<object[]> Cases() =>
            from space in new[] { "model", "paper", "block" }
            from opened in new[] { false, true }
            from between in new[] { "nothing", "save", "read" }
            select new object[] { space, opened, between };

        [Theory]
        [MemberData(nameof(Cases))]
        public void TwoErasedOneAfterTheOther_ComeBackInTheirOrder(string where, bool opened, string between)
        {
            foreach (int[] erased in new[] { new[] { 0, 1 }, new[] { 1, 0 }, new[] { 0, 2 }, new[] { 2, 1 } })
            {
                foreach (bool reversed in new[] { false, true })
                {
                    foreach (bool together in new[] { false, true })
                    {
                        DxfDatabase db = Drawing(where, opened, 3);
                        List<DxfEntity> all = Space(db, where).Cast<DxfEntity>().ToList();
                        string whole = Order(Space(db, where));

                        all[erased[0]].Erase();
                        Between(db, where, between);
                        all[erased[1]].Erase();
                        Between(db, where, between);

                        DxfEntity[] back = erased.Select(i => all[i]).ToArray();

                        if (reversed)
                        {
                            Array.Reverse(back);
                        }

                        if (together)
                        {
                            db.UneraseObjects(back);
                        }
                        else
                        {
                            db.UneraseObjects(new[] { back[0] });
                            Between(db, where, between);
                            db.UneraseObjects(new[] { back[1] });
                        }

                        Assert.Equal(whole, Order(Space(db, where)));
                        Assert.Equal(whole, Order(Space(Open(Bytes(db)), where)));
                    }
                }
            }
        }

        /// <summary>A life of one space: what it holds in AutoCAD's order, the erased among them.</summary>
        private sealed class Life
        {
            private readonly Random _random;
            private readonly string _where;
            private readonly List<string> _log = new List<string>();
            private DxfDatabase _db;
            private List<DxfEntity> _all;
            private readonly Stack<State> _undo = new Stack<State>();
            private readonly Stack<State> _redo = new Stack<State>();
            private int _made;

            private sealed class State
            {
                internal byte[] Bytes;
                internal DxfDatabase From;
            }

            internal Life(int seed)
            {
                _random = new Random(seed);
                _where = new[] { "model", "paper", "block" }[seed % 3];
                _db = Drawing(_where, false, 0);
                int count = 2 + _random.Next(5);

                for (int i = 0; i < count; i++)
                {
                    Append();
                }

                if (_random.Next(2) == 0)
                {
                    Move();
                }

                if (_random.Next(2) == 0)
                {
                    _db = Open(Bytes(_db));
                }

                _all = Space(_db, _where).Cast<DxfEntity>().ToList();
            }

            private void Append()
            {
                DxfEntity made;

                if (_random.Next(4) == 0)
                {
                    if (!_db.BlockTable.Has("T"))
                    {
                        var block = new DxfBlockTableRecord { Name = "T" };
                        _db.BlockTable.Add(block);
                        _db.BlockTable["T"]
                            .AppendEntity(
                                new DxfAttributeDefinition
                                {
                                    Tag = "N",
                                    TextString = "n",
                                    Height = 2.5,
                                }
                            );
                    }

                    var reference = new DxfBlockReference(new GeoPoint3(_made * 20, 50, 0), _db.BlockTable["T"]);
                    Space(_db, _where).AppendEntity(reference);
                    reference.AttributeCollection.AppendAttribute(
                        new DxfAttributeReference
                        {
                            Tag = "N",
                            TextString = "w" + _made,
                            Height = 2.5,
                        }
                    );
                    made = reference;
                }
                else
                {
                    made = Line(_made);
                    Space(_db, _where).AppendEntity(made);
                }

                _made++;
                _all?.Add(made);
            }

            // Moved to another block and back, an entity is last; so is one cloned in from another drawing.
            private void Reorder()
            {
                List<DxfEntity> present = Present();

                if (_random.Next(2) == 0 && present.Count > 0)
                {
                    DxfEntity moved = present[_random.Next(present.Count)];

                    if (!_db.BlockTable.Has("O"))
                    {
                        _db.BlockTable.Add(new DxfBlockTableRecord { Name = "O" });
                    }

                    Note("move " + moved.Handle);
                    _db.BlockTable["O"].AssumeOwnershipOf(new[] { moved });
                    Space(_db, _where).AssumeOwnershipOf(new[] { moved });
                    _all.Remove(moved);
                    _all.Add(moved);
                }
                else
                {
                    var other = new DxfDatabase("AC1032");
                    other.ModelSpace.AppendEntity(Line(_made++));
                    Note("clone");
                    _all.AddRange(
                        other.WblockCloneObjects(other.ModelSpace.Cast<DxfEntity>().ToList(), Space(_db, _where))
                    );
                }
            }

            // The draw order table of the space, where nothing is erased yet: it must be what it was at the end.
            private void Move()
            {
                List<DxfEntity> held = Space(_db, _where).Cast<DxfEntity>().ToList();
                DxfDrawOrderTable table = Space(_db, _where).CreateDrawOrderTable();
                DxfEntity[] some = held.Where(_ => _random.Next(3) == 0).ToArray();

                if (some.Length > 0)
                {
                    table.MoveToBottom(some);
                }
            }

            private List<DxfEntity> Present() => _all.Where(e => !e.IsErased).ToList();

            private string Expected() => string.Join(",", Present().Select(e => e.Handle));

            private void Note(string what)
            {
                _log.Add(what + " [" + Expected() + "]");
            }

            private void Check()
            {
                Assert.True(
                    Expected() == Order(Space(_db, _where)),
                    _where + ": " + Order(Space(_db, _where)) + " after " + string.Join("; ", _log)
                );
            }

            private void Back(DxfEntity[] back)
            {
                if (back.Length > 0)
                {
                    _db.UneraseObjects(back);
                }
            }

            private void Restore(Stack<State> from, Stack<State> to)
            {
                if (from.Count == 0)
                {
                    return;
                }

                to.Push(Snapshot());
                State state = from.Pop();
                _db = Open(state.Bytes);
                _db.CarryUnread(state.From);
                _all = Space(_db, _where).Cast<DxfEntity>().ToList();
            }

            private State Snapshot()
            {
                var stream = new MemoryStream();
                _db.SaveState(stream);
                return new State { Bytes = stream.ToArray(), From = _db };
            }

            internal void Run(int steps, bool reorder = false)
            {
                for (int step = 0; step < steps; step++)
                {
                    int what = _random.Next(100);

                    if (reorder && _random.Next(6) == 0)
                    {
                        Reorder();
                        Check();
                    }

                    if (what < 30)
                    {
                        List<DxfEntity> present = Present();

                        if (present.Count > 0)
                        {
                            DxfEntity gone = present[_random.Next(present.Count)];
                            Note("erase " + gone.Handle);
                            gone.Erase();
                        }
                    }
                    else if (what < 45)
                    {
                        Note("save");
                        Order(Space(Open(Bytes(_db)), _where));
                    }
                    else if (what < 55)
                    {
                        Note("read");
                        Order(Space(_db, _where));
                    }
                    else if (what < 65)
                    {
                        Note("append");
                        Append();
                    }
                    else if (what < 88)
                    {
                        DxfEntity[] back = _all.Where(e => e.IsErased && _random.Next(2) == 0)
                            .OrderBy(_ => _random.Next())
                            .ToArray();
                        Note("unerase " + string.Join(" ", back.Select(e => e.Handle)));
                        Back(back);
                    }
                    else if (what < 92)
                    {
                        Note("state");
                        _undo.Push(Snapshot());
                        _redo.Clear();
                    }
                    else if (what < 96)
                    {
                        Note("U");
                        Restore(_undo, _redo);
                    }
                    else
                    {
                        Note("REDO");
                        Restore(_redo, _undo);
                    }

                    Check();
                }

                foreach (DxfEntity entity in _all.Where(e => e.IsErased).OrderBy(_ => _random.Next()).ToList())
                {
                    Note("unerase " + entity.Handle);
                    Back(new[] { entity });
                    Check();
                }

                DxfDatabase read = Open(Bytes(_db));
                Assert.Equal(Expected(), Order(Space(read, _where)));
                Assert.Equal(0, read.Audit(false).Count);
            }

            // The draw order as it is drawn now and as the saved file draws it.
            internal (string Now, string Read) DrawOrder()
            {
                string Drawn(DxfDatabase db) =>
                    Space(db, _where).DrawOrderTable == null
                        ? string.Empty
                        : string.Join(",", Space(db, _where).DrawOrderTable.GetFullDrawOrder().Select(e => e.Handle));

                return (Drawn(_db), Drawn(Open(Bytes(_db))));
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(100)]
        [InlineData(200)]
        [InlineData(300)]
        [InlineData(400)]
        public void RandomLives_LeaveTheSpaceAsIfNothingHadBeenErased(int from)
        {
            for (int seed = from; seed < from + 100; seed++)
            {
                var life = new Life(seed);
                life.Run(25);
                (string now, string read) = life.DrawOrder();
                Assert.Equal(now, read);
            }
        }

        [Theory]
        [InlineData(1000)]
        [InlineData(1500)]
        public void RandomLivesWithMovesAndClones_LeaveTheSpaceAsIfNothingHadBeenErased(int from)
        {
            for (int seed = from; seed < from + 500; seed++)
            {
                new Life(seed).Run(30, reorder: true);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ErasedMembersOfADrawOrderTable_ComeBackWhereTheyWereDrawn(bool opened)
        {
            DxfDatabase db = Drawing("model", false, 5);
            List<DxfEntity> made = db.ModelSpace.Cast<DxfEntity>().ToList();
            db.ModelSpace.CreateDrawOrderTable().MoveToBottom(new[] { made[3], made[1] });

            if (opened)
            {
                db = Open(Bytes(db));
            }

            List<DxfEntity> all = db.ModelSpace.Cast<DxfEntity>().ToList();
            string Drawn() => string.Join(",", db.ModelSpace.DrawOrderTable.GetFullDrawOrder().Select(e => e.Handle));
            string drawn = Drawn();
            string held = Order(db.ModelSpace);

            all[1].Erase();
            Bytes(db);
            all[3].Erase();
            Bytes(db);
            all[0].Erase();
            db.UneraseObjects(new[] { all[1] });
            Bytes(db);
            db.UneraseObjects(new[] { all[0], all[3] });

            Assert.Equal(held, Order(db.ModelSpace));
            Assert.Equal(drawn, Drawn());
        }
    }
}
