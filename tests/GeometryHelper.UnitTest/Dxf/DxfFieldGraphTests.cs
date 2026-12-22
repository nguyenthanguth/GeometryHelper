using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Every walk over the fields a field holds, on FIELD objects AutoCAD does not write but a file may hold: two that name
    /// each other as children, one that names itself, one two others name, a chain 10 000 deep, and 40 levels each naming the
    /// next twice, which a walk that goes down every link visits 2 to the 40th times.
    /// </summary>
    public class DxfFieldGraphTests
    {
        private const string Slash = "\\";

        public enum Shape
        {
            Ring,
            Itself,
            Shared,
            Chain,
            Wide,
        }

        // The field of a text, its one child rewired to the graph of the shape.
        private static DxfDBText Make(Shape shape, out DxfDatabase db, int chain = 10000)
        {
            db = new DxfDatabase("AC1032");
            var text = new DxfDBText
            {
                TextString = "x",
                Position = new GeoPoint3(0, 0, 0),
                Height = 2.5,
            };
            db.ModelSpace.AppendEntity(text);
            DxfField root = text.SetField(new DxfField("a %<" + Slash + "AcExpr (1)>% b", true));
            DxfField child = root.GetChildren()[0];
            DxfItem top = child.Item;

            if (shape == Shape.Ring || shape == Shape.Itself || shape == Shape.Chain)
            {
                Rewrite(db, top, 1);
            }

            switch (shape)
            {
                case Shape.Ring:
                    DxfItem other = Add(db, child.Handle, 1);
                    Link(db, top, other);
                    Link(db, other, top);
                    break;
                case Shape.Itself:
                    Link(db, top, top);
                    break;
                case Shape.Shared:
                    Rewrite(db, top, 2);
                    DxfItem first = Add(db, child.Handle, 1);
                    DxfItem second = Add(db, child.Handle, 1);
                    DxfItem both = Add(db, first.Handle, 0);
                    Link(db, top, first, second);
                    Link(db, first, both);
                    Link(db, second, both);
                    break;
                case Shape.Chain:
                    DxfItem at = top;

                    for (int i = 1; i < chain; i++)
                    {
                        DxfItem next = Add(db, at.Handle, i < chain - 1 ? 1 : 0);
                        Link(db, at, next);
                        at = next;
                    }

                    break;
                case Shape.Wide:
                    DxfItem level = top;

                    for (int i = 1; i < 40; i++)
                    {
                        Rewrite(db, level, 2);
                        DxfItem next = Add(db, level.Handle, 0);
                        Link(db, level, next, next);
                        level = next;
                    }

                    break;
            }

            return text;
        }

        private static string Code(int children) =>
            children == 0
                ? Slash + "AcExpr (1)"
                : Slash
                    + "AcExpr ("
                    + string.Join("+", Enumerable.Range(0, children).Select(i => "%<" + Slash + "_FldIdx " + i + ">%"))
                    + ")";

        private static void Groups(DxfFile.Builder b, int children)
        {
            b.Group(100, "AcDbField");
            b.Group(1, "AcExpr");
            b.Group(2, Code(children));
            b.Group(90, children.ToString(CultureInfo.InvariantCulture));

            for (int i = 0; i < children; i++)
            {
                b.Group(360, "0");
            }

            b.Group(301, "1");
            b.Group(98, "1");
        }

        private static DxfItem Add(DxfDatabase db, string owner, int children) =>
            db.File.AddObject("FIELD", owner, b => Groups(b, children));

        // Gives a field with one child the code and the 360s of a number of children.
        private static void Rewrite(DxfDatabase db, DxfItem item, int children)
        {
            IReadOnlyList<DxfTypedValue> groups = db.File.GroupsOf(item);
            int from = 0;

            while (!(groups[from].TypeCode == 100 && groups[from].Value == "AcDbField"))
            {
                from++;
            }

            var own = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(1, "AcExpr"),
                new KeyValuePair<int, string>(2, Code(children)),
                new KeyValuePair<int, string>(90, children.ToString(CultureInfo.InvariantCulture)),
            };
            own.AddRange(Enumerable.Repeat(new KeyValuePair<int, string>(360, "0"), children));
            own.Add(new KeyValuePair<int, string>(301, "1"));
            own.Add(new KeyValuePair<int, string>(98, "1"));
            db.File.ReplaceTail(item, from + 1, own);
        }

        // Names fields in a field's 360s, in order.
        private static void Link(DxfDatabase db, DxfItem item, params DxfItem[] children)
        {
            IReadOnlyList<DxfTypedValue> groups = db.File.GroupsOf(item);
            int k = 0;

            for (int i = 0; i < groups.Count && k < children.Length; i++)
            {
                if (groups[i].TypeCode == 360)
                {
                    db.File.SetValueAt(item, i, children[k++].Handle);
                }
            }

            Assert.Equal(children.Length, k);
        }

        private static int Fields(DxfDatabase db) =>
            Records(db.ToText()).Count(r => r.TrimStart().StartsWith("0\nFIELD\n", StringComparison.Ordinal));

        private static int Count(string text, string part)
        {
            int count = 0;

            for (int at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; count++)
            {
                at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal);
            }

            return count;
        }

        private static int Drafts(DxfFieldDraft draft)
        {
            var left = new Stack<DxfFieldDraft>();
            left.Push(draft);
            int count = 0;

            while (left.Count > 0)
            {
                DxfFieldDraft at = left.Pop();
                count++;
                Assert.True(count <= 200000);
                at.Children.ForEach(left.Push);
            }

            return count;
        }

        // A walk that calls itself once a level overflows a stack of 256 KB well before 10 000 levels.
        private static void OnSmallStack(Action test)
        {
            ExceptionDispatchInfo failed = null;
            var thread = new Thread(
                () =>
                {
                    try
                    {
                        test();
                    }
                    catch (Exception exception)
                    {
                        failed = ExceptionDispatchInfo.Capture(exception);
                    }
                },
                256 * 1024
            )
            {
                IsBackground = true,
            };
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(60)), "The walk over the fields did not end within 60 s.");
            failed?.Throw();
        }

        [Theory]
        [InlineData(Shape.Ring)]
        [InlineData(Shape.Itself)]
        [InlineData(Shape.Shared)]
        [InlineData(Shape.Chain)]
        [InlineData(Shape.Wide)]
        public void TheChildrenOfAField_AreItsOwnOnesOnly(Shape shape)
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(shape, out _);

                DxfField top = text.GetField().GetChildren()[0];

                Assert.Equal(shape == Shape.Shared || shape == Shape.Wide ? 2 : 1, top.GetChildren().Length);
            });
        }

        [Theory]
        [InlineData(Shape.Ring, 3)]
        [InlineData(Shape.Itself, 2)]
        [InlineData(Shape.Shared, 5)]
        [InlineData(Shape.Chain, 10000)]
        public void TheCodesOfATextsFields_StandInTheirPlaces(Shape shape, int markers)
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(shape, out _);

                string codes = text.GetTextWithFieldCodes();

                Assert.StartsWith("a %<" + Slash + "AcExpr (", codes);
                Assert.EndsWith(")>% b", codes);
                Assert.Equal(markers, Count(codes, "%<"));
            });
        }

        [Fact]
        public void TheCodesOfFieldsNamedTwiceAtFortyLevels_EndAtSomeLength()
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(Shape.Wide, out _);

                string codes = text.GetTextWithFieldCodes();

                Assert.EndsWith(")>% b", codes);
                Assert.InRange(codes.Length, 100000, 4000000);
                Assert.Contains("_FldIdx ", codes);
            });
        }

        [Theory]
        [InlineData(Shape.Ring, 3)]
        [InlineData(Shape.Itself, 2)]
        [InlineData(Shape.Shared, 6)]
        [InlineData(Shape.Chain, 10001)]
        public void TheDraftOfAField_HoldsEveryFieldUnderIt(Shape shape, int drafts)
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(shape, out _);

                DxfFieldDraft draft = text.GetField().ToDraft();

                Assert.Equal(drafts, Drafts(draft));
            });
        }

        [Fact]
        public void TheDraftOfFieldsNamedTwiceAtFortyLevels_EndsAtSomeNumber()
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(Shape.Wide, out _);

                DxfFieldDraft draft = text.GetField().ToDraft();

                Assert.InRange(Drafts(draft), 40, 100001);
            });
        }

        [Fact]
        public void TheDraftOfLongCodesNamedTwiceAtFortyLevels_HoldsEachCodeOnce()
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(Shape.Wide, out DxfDatabase db);
                string padding = new string('1', 60000);

                // Each of the 39 levels that name the next twice has a code of 60 000 characters: a DXF of 2.35 MB.
                for (
                    DxfField at = text.GetField().GetChildren()[0];
                    at.GetChildren().Length > 0;
                    at = at.GetChildren()[0]
                )
                {
                    IReadOnlyList<DxfTypedValue> groups = db.File.GroupsOf(at.Item);
                    int code = 0;

                    while (groups[code].TypeCode != 2)
                    {
                        code++;
                    }

                    db.File.SetValueAt(at.Item, code, groups[code].Value + padding);
                }

                DxfFieldDraft draft = text.GetField().ToDraft();

                var left = new Stack<DxfFieldDraft>();
                left.Push(draft);
                var codes = new HashSet<object>();

                while (left.Count > 0)
                {
                    DxfFieldDraft at = left.Pop();
                    codes.Add(new Held(at.Code));
                    at.Children.ForEach(left.Push);
                }

                // The text's own, the 39 levels and the last field.
                Assert.Equal(41, codes.Count);
            });
        }

        // A string told apart from another of the same letters.
        private sealed class Held
        {
            private readonly string _text;

            internal Held(string text) => _text = text;

            public override bool Equals(object obj) => obj is Held other && ReferenceEquals(other._text, _text);

            public override int GetHashCode() => RuntimeHelpers.GetHashCode(_text);
        }

        [Theory]
        [InlineData(Shape.Ring, 3)]
        [InlineData(Shape.Itself, 2)]
        [InlineData(Shape.Shared, 6)]
        [InlineData(Shape.Chain, 10001)]
        public void AFieldWrittenAgainFromItsDraft_HasEveryFieldUnderIt(Shape shape, int fields)
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(shape, out DxfDatabase db);

                text.SetField("TEXT", text.GetField().ToDraft());

                Assert.Equal(fields, Drafts(text.GetField().ToDraft()));
                Assert.NotEmpty(db.ToText());
            });
        }

        [Theory]
        [InlineData(Shape.Ring, 3)]
        [InlineData(Shape.Itself, 2)]
        [InlineData(Shape.Shared, 5)]
        [InlineData(Shape.Chain, 10001)]
        [InlineData(Shape.Wide, 41)]
        public void ACopiedText_HasEachFieldUnderItOnce(Shape shape, int fields)
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(shape, out DxfDatabase db);
                var target = new DxfDatabase("AC1032");

                var copy = (DxfDBText)db.WblockCloneObjects(new DxfEntity[] { text }, target.ModelSpace).Single();

                Assert.NotNull(copy.GetField());
                Assert.Equal(fields, Fields(target));
            });
        }

        [Theory]
        [InlineData(Shape.Ring)]
        [InlineData(Shape.Itself)]
        [InlineData(Shape.Shared)]
        [InlineData(Shape.Chain)]
        [InlineData(Shape.Wide)]
        public void ARemovedField_TakesTheFieldsItOwnsWithIt(Shape shape)
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(shape, out DxfDatabase db);

                text.RemoveField();

                Assert.Null(text.GetField());
                Assert.Equal(0, Fields(db));
            });
        }

        [Theory]
        [InlineData(Shape.Ring)]
        [InlineData(Shape.Itself)]
        [InlineData(Shape.Shared)]
        [InlineData(Shape.Chain)]
        [InlineData(Shape.Wide)]
        public void AFieldItsTextStillNames_IsKeptWithItsOwnWhenATableLetsItGo(Shape shape)
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(shape, out DxfDatabase db, 5000);
                DxfField root = text.GetField();

                DxfField.Erase(db.File, new[] { root.Item });

                // The text still names its field, which keeps it and all it owns (5 000 of a chain: the time grows with
                // the square of its length).
                Assert.NotNull(text.GetField());
                Assert.NotEqual(0, Fields(db));
            });
        }

        [Theory]
        [InlineData(Shape.Ring, ".dxf")]
        [InlineData(Shape.Itself, ".dxf")]
        [InlineData(Shape.Shared, ".dxf")]
        [InlineData(Shape.Chain, ".dxf")]
        [InlineData(Shape.Wide, ".dxf")]
        [InlineData(Shape.Ring, ".dwg")]
        [InlineData(Shape.Itself, ".dwg")]
        [InlineData(Shape.Shared, ".dwg")]
        [InlineData(Shape.Chain, ".dwg")]
        [InlineData(Shape.Wide, ".dwg")]
        public void ADrawingSavedAndReadAgain_KeepsItsFields(Shape shape, string extension)
        {
            OnSmallStack(() =>
            {
                Make(shape, out DxfDatabase db);
                int fields = Fields(db);
                string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);

                try
                {
                    DxfDatabase read;

                    if (extension == ".dwg")
                    {
                        DwgWriter.Write(db, path, db.Version);
                        read = DwgReader.Open(path);
                    }
                    else
                    {
                        db.Save(path);
                        read = DxfDatabase.Open(path);
                    }

                    Assert.Equal(fields, Fields(read));
                }
                finally
                {
                    File.Delete(path);
                }
            });
        }

        [Theory]
        [InlineData(Shape.Ring, "AC1015")]
        [InlineData(Shape.Chain, "AC1015")]
        [InlineData(Shape.Chain, "AC1018")]
        [InlineData(Shape.Wide, "AC1018")]
        public void ADrawingSavedInAnOlderVersion_Ends(Shape shape, string version)
        {
            OnSmallStack(() =>
            {
                Make(shape, out DxfDatabase db);
                string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dxf");

                try
                {
                    db.Save(path, version);

                    Assert.NotNull(DxfDatabase.Open(path));
                }
                finally
                {
                    File.Delete(path);
                }
            });
        }

        [Theory]
        [InlineData(Shape.Ring)]
        [InlineData(Shape.Chain)]
        [InlineData(Shape.Wide)]
        public void AnErasedTextWithFields_IsSaved(Shape shape)
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(shape, out DxfDatabase db);

                text.Erase();

                Assert.NotNull(DxfDatabase.Parse(db.ToText()));
            });
        }

        [Theory]
        [InlineData(Shape.Ring)]
        [InlineData(Shape.Itself)]
        [InlineData(Shape.Chain)]
        [InlineData(Shape.Wide)]
        public void TheFormulaOfACellWhoseFieldHoldsFields_IsReadCopiedAndReplaced(Shape shape)
        {
            OnSmallStack(() =>
            {
                DxfDBText text = Make(shape, out DxfDatabase db);
                var table = new DxfTable(new GeoPoint3(0, 0, 0), 2, 2, 10.0, 30.0);
                db.ModelSpace.AppendEntity(table);
                table.SetFormula(1, 0, 0, "=1+2");
                DxfItem cell = db.File.ObjectItem(
                    Records(db.ToText())
                        .Where(r => r.StartsWith("  0\nFIELD\n", StringComparison.Ordinal) && r.Contains("(1+2)"))
                        .Select(HandleOf)
                        .Single()
                );
                Rewrite(db, cell, 1);
                Link(db, cell, text.GetField().Item);

                Assert.NotNull(table.GetFieldCode(1, 0, 0));
                Assert.NotNull(table.GetFormula(1, 0, 0));
                Assert.Single(db.WblockCloneObjects(new DxfEntity[] { table }, db.ModelSpace));
                table.SetFormula(1, 0, 0, "=3+4");
                Assert.Equal("=3+4", table.GetFormula(1, 0, 0));
            });
        }
    }
}
