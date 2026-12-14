using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfDatabase.UneraseObjects"/> after the review: the caches of a GROUP read again, what was purged since,
    /// the journal bounded, pointers at what is gone not written again, the records of two erased entities put back in either
    /// order, and the place in the block (AutoCAD 2021, accoreconsole: LINEs 155, 156, 157, 155 erased and OOPS, are 155, 156,
    /// 157 again in the order of <c>entnext</c>).
    /// </summary>
    public class DxfUneraseRound2Tests
    {
        private static DxfLine Line(double y) => new DxfLine(new GeoPoint3(0, y, 0), new GeoPoint3(10, y, 0));

        private static List<string> Order(DxfDatabase db) => db.ModelSpace.Select(e => e.Handle).ToList();

        private static List<string> OrderInText(string text) =>
            Records(text).Where(r => r.StartsWith("  0\nLINE\n", StringComparison.Ordinal)).Select(HandleOf).ToList();

        [Fact]
        public void AGroupReadBeforeAnUnerase_IsReadAgainAfterIt_WhateverIsErasedNext()
        {
            var db = new DxfDatabase("AC1027");
            DxfLine a = Line(0);
            DxfLine b = Line(5);
            DxfLine c = Line(10);
            db.ModelSpace.AppendEntity(a);
            db.ModelSpace.AppendEntity(b);
            db.ModelSpace.AppendEntity(c);
            var group = new DxfGroup("bc", false);
            db.GroupDictionary.SetAt("G", group);
            group.Append(new DxfEntity[] { b, c });
            db.ToText();

            a.Erase();
            Assert.Equal(2, group.NumEntities);
            db.UneraseObjects(new DxfEntity[] { a });
            c.Erase();

            Assert.Equal(1, group.NumEntities);
            Assert.Equal(new[] { b.Handle }, group.GetAllEntityIds().Select(e => e.Handle));
            group.Append(a);
            Assert.Equal(2, group.NumEntities);
        }

        [Fact]
        public void AnInsertOfABlockPurgedSinceItWasErased_IsRefused_NamingTheBlock_AndNothingIsChanged()
        {
            var db = new DxfDatabase("AC1027");
            var block = new DxfBlockTableRecord { Name = "GH_NUT" };
            db.BlockTable.Add(block);
            block.AppendEntity(Line(0));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            db.ToText();

            insert.Erase();
            block.Erase();
            db.ToText();

            string refusal = db.UneraseRefusal(insert);
            Assert.Contains("GH_NUT", refusal);
            ArgumentException thrown = Assert.Throws<ArgumentException>(() =>
                db.UneraseObjects(new DxfEntity[] { insert })
            );
            Assert.Contains("GH_NUT", thrown.Message);
            Assert.True(insert.IsErased);
            Assert.Empty(db.ModelSpace);
        }

        [Fact]
        public void ALineOnALayerPurgedSinceItWasErased_IsRefused_NamingTheLayer()
        {
            var db = new DxfDatabase("AC1027");
            var layer = new DxfLayerTableRecord { Name = "GH_STEEL" };
            db.LayerTable.Add(layer);
            DxfLine line = Line(0);
            line.Layer = "GH_STEEL";
            db.ModelSpace.AppendEntity(line);

            line.Erase();
            layer.Erase();

            Assert.Contains("GH_STEEL", db.UneraseRefusal(line));
            Assert.Throws<ArgumentException>(() => db.UneraseObjects(new DxfEntity[] { line }));
            Assert.True(line.IsErased);
        }

        [Fact]
        public void WhatIsKeptToBringEntitiesBack_IsOnlyThatOfEntitiesErased_AndForgetUneraseBoundsIt()
        {
            var db = new DxfDatabase("AC1027");
            var group = new DxfGroup("all", false);
            db.GroupDictionary.SetAt("ALL", group);
            var lines = new List<DxfLine>();

            for (int i = 0; i < 40; i++)
            {
                DxfLine line = Line(i);
                db.ModelSpace.AppendEntity(line);
                lines.Add(line);
            }

            group.Append(lines);

            for (int i = 0; i < 20; i++)
            {
                lines[i].CreateExtensionDictionary();
                lines[i].ExtensionDictionary.SetAt("GH", new DxfXrecord());
            }

            db.ToText();

            // A group erased takes its entry out of every member's reactors, which is not an entity erased: nothing is kept.
            var other = new DxfGroup("other", false);
            db.GroupDictionary.SetAt("OTHER", other);
            other.Append(lines[39]);
            db.ToText();
            other.Erase();
            db.ToText();
            Assert.Equal(0, db.UnerasePending);

            foreach (DxfLine line in lines.Take(20))
            {
                line.Erase();
            }

            db.ToText();
            int kept = db.UnerasePending;
            Assert.True(
                kept >= 40,
                kept + " kept for 20 entities erased, each in a group with a dictionary and an XRECORD."
            );

            db.ForgetUnerase(lines.Take(5));
            int fewer = db.UnerasePending;
            Assert.InRange(fewer, 1, kept / 3);

            db.ForgetUnerase(null);
            Assert.Equal(0, db.UnerasePending);

            // Brought back after all of it was let go, an entity has its handle and its place, and nothing else.
            db.UneraseObjects(new DxfEntity[] { lines[0] });
            Assert.False(lines[0].IsErased);
            Assert.Equal(lines[0].Handle, Order(db)[0]);
            Assert.Null(lines[0].ExtensionDictionary);
        }

        [Fact]
        public void AnEntityErasedWhoseGroupWasDeletedSince_ComesBackWithNoPointerAtTheGroup()
        {
            var db = new DxfDatabase("AC1027");
            DxfLine line = Line(0);
            DxfLine other = Line(5);
            db.ModelSpace.AppendEntity(line);
            db.ModelSpace.AppendEntity(other);
            var group = new DxfGroup("g", false);
            db.GroupDictionary.SetAt("G", group);
            group.Append(new DxfEntity[] { line, other });
            string groupHandle = group.Handle;
            Assert.Contains(groupHandle, line.GetPersistentReactorIds());
            db.ToText();

            line.Erase();
            db.ToText();
            group.Erase();
            db.ToText();
            db.UneraseObjects(new DxfEntity[] { line });

            Assert.DoesNotContain(groupHandle, line.GetPersistentReactorIds());
            string text = db.ToText();
            Assert.DoesNotContain(groupHandle, Records(text).Single(r => HandleOf(r) == line.Handle));
            Assert.Equal(2, db.ModelSpace.Count());
        }

        [Fact]
        public void ABoundaryAndItsHatchErasedTogether_ComeBackInEitherOrder_TheHatchInTheReactorsOfItsBoundary()
        {
            foreach (bool hatchFirst in new[] { true, false })
            {
                DxfDatabase db = DxfDatabase.Parse(DxfHatchLeaderDrawings.R2018);
                var hatch = ByHandle<DxfHatch>(db, "AC");
                var boundary = ByHandle<DxfPolyline>(db, "AB");
                string before = db.ToText();

                hatch.Erase();
                db.ToText();
                boundary.Erase();
                db.ToText();

                db.UneraseObjects(new DxfEntity[] { hatchFirst ? hatch : boundary });
                db.ToText();
                db.UneraseObjects(new DxfEntity[] { hatchFirst ? boundary : hatch });

                Assert.Contains("AC", boundary.GetPersistentReactorIds());
                Assert.True(hatch.Associative);
                Differ(before, db.ToText(), out List<string> gone, out List<string> come);
                Assert.Empty(gone);
                Assert.Empty(come);
            }
        }

        [Fact]
        public void AnEntityBack_StandsWhereItStood_InADrawingMadeInCodeAndInOneRead()
        {
            foreach (bool read in new[] { false, true })
            {
                var made = new DxfDatabase("AC1027");

                for (int i = 0; i < 5; i++)
                {
                    made.ModelSpace.AppendEntity(Line(i * 5));
                }

                DxfDatabase db = read ? DxfDatabase.Parse(made.ToText()) : made;
                List<string> order = Order(db);
                string text = db.ToText();
                List<DxfEntity> lines = db.ModelSpace.ToList();

                // The first, one in the middle, the last, and two beside each other, each alone and then together.
                foreach (
                    int[] erased in new[]
                    {
                        new[] { 0 },
                        new[] { 2 },
                        new[] { 4 },
                        new[] { 1, 2 },
                        new[] { 0, 1, 2, 3, 4 },
                    }
                )
                {
                    foreach (int at in erased)
                    {
                        lines[at].Erase();
                    }

                    db.ToText();
                    db.UneraseObjects(erased.Reverse().Select(at => lines[at]).ToList());

                    Assert.Equal(order, Order(db));
                    Assert.Equal(OrderInText(text), OrderInText(db.ToText()));
                }

                Differ(text, db.ToText(), out List<string> gone, out List<string> come);
                Assert.Empty(gone);
                Assert.Empty(come);
            }
        }

        [Fact]
        public void AnEntityBack_AfterOthersWereAddedAndErased_StandsBeforeThoseAddedAfterIt()
        {
            var db = new DxfDatabase("AC1027");
            DxfLine first = Line(0);
            DxfLine second = Line(5);
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            db.ToText();

            first.Erase();
            DxfLine third = Line(10);
            db.ModelSpace.AppendEntity(third);
            db.ToText();
            db.UneraseObjects(new DxfEntity[] { first });

            Assert.Equal(new[] { first.Handle, second.Handle, third.Handle }, Order(db));
        }

        [Fact]
        public void TwoEntitiesBroughtBackByTwoCalls_StandInTheirPlaces_InEitherOrder_MadeInCodeAndRead()
        {
            foreach (bool read in new[] { false, true })
            {
                foreach (bool aFirst in new[] { true, false })
                {
                    var made = new DxfDatabase("AC1027");

                    for (int i = 0; i < 3; i++)
                    {
                        made.ModelSpace.AppendEntity(Line(i * 5));
                    }

                    DxfDatabase db = read ? DxfDatabase.Parse(made.ToText()) : made;
                    List<DxfEntity> lines = db.ModelSpace.ToList();
                    List<string> order = Order(db);
                    string text = db.ToText();

                    lines[0].Erase();
                    lines[1].Erase();
                    db.ToText();
                    db.UneraseObjects(new[] { lines[aFirst ? 0 : 1] });
                    db.ToText();
                    db.UneraseObjects(new[] { lines[aFirst ? 1 : 0] });

                    Assert.Equal(order, Order(db));
                    Assert.Equal(OrderInText(text), OrderInText(db.ToText()));
                }
            }
        }

        [Fact]
        public void AnInsertWhoseAttributeNamesATextStylePurgedSince_IsRefused()
        {
            var db = new DxfDatabase("AC1027");
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "GH_STYLE", FileName = "txt" });
            var block = new DxfBlockTableRecord { Name = "GH_TAG" };
            db.BlockTable.Add(block);
            block.AppendEntity(Line(0));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference
            {
                Tag = "T1",
                TextString = "x",
                TextStyleName = "GH_STYLE",
            };
            insert.AttributeCollection.AppendAttribute(attribute);
            db.ToText();

            insert.Erase();
            db.TextStyleTable["GH_STYLE"].Erase();

            Assert.Contains("GH_STYLE", db.UneraseRefusal(insert));
            Assert.Throws<ArgumentException>(() => db.UneraseObjects(new DxfEntity[] { insert }));
        }

        [Fact]
        public void EightyThousandLinesAddedInCodeAndErased_ComeBackInLinearTime()
        {
            SpeedGuard.AssertWithin(
                4.0,
                () =>
                {
                    var db = new DxfDatabase("AC1027");
                    var lines = new List<DxfEntity>();

                    for (int i = 0; i < 80000; i++)
                    {
                        DxfLine line = Line(i);
                        db.ModelSpace.AppendEntity(line);
                        lines.Add(line);
                    }

                    db.ToText();

                    foreach (DxfEntity line in lines)
                    {
                        line.Erase();
                    }

                    db.ToText();
                    return new KeyValuePair<DxfDatabase, List<DxfEntity>>(db, lines);
                },
                state =>
                {
                    state.Key.UneraseObjects(state.Value);
                    Assert.Equal(80000, state.Key.ModelSpace.Count());
                },
                attempts: 2
            );
        }

        [Fact]
        public void TheFirstAndTheOnlyEntityOfABlockMadeInCode_ComeBackToIt_AndAreThereWhenTheDrawingIsRead()
        {
            foreach (int count in new[] { 1, 2, 3 })
            {
                var db = new DxfDatabase("AC1027");
                var other = new DxfBlockTableRecord { Name = "GH_OTHER" };
                db.BlockTable.Add(other);
                other.AppendEntity(Line(99));
                var block = new DxfBlockTableRecord { Name = "GH_B" };
                db.BlockTable.Add(block);

                for (int i = 0; i < count; i++)
                {
                    block.AppendEntity(Line(i * 5));
                }

                var after = new DxfBlockTableRecord { Name = "GH_AFTER" };
                db.BlockTable.Add(after);
                after.AppendEntity(Line(77));
                List<string> handles = block.Select(e => e.Handle).ToList();
                string before = db.ToText();
                DxfEntity first = block.First();

                first.Erase();
                db.ToText();
                db.UneraseObjects(new[] { first });

                Assert.Equal(handles, block.Select(e => e.Handle).ToList());
                string text = db.ToText();
                DxfDatabase read = DxfDatabase.Parse(text);
                Assert.Equal(handles, read.BlockTable["GH_B"].Select(e => e.Handle).ToList());
                Assert.Single(read.BlockTable["GH_OTHER"]);
                Assert.Single(read.BlockTable["GH_AFTER"]);
                Differ(before, text, out List<string> gone, out List<string> come);
                Assert.Empty(gone);
                Assert.Empty(come);
            }
        }
    }
}
