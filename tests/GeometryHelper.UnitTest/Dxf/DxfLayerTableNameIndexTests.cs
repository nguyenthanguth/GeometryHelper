using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A layer found by its name in a table of 2 000 layers at no cost of the other layers, and found as it was when the
    /// table is scanned: the layer is the first of the table where two differ only in case, and the table's changes (a layer
    /// added, renamed, erased, one an entity names that was not listed, a drawing read again) are seen by the next lookup.
    /// </summary>
    public class DxfLayerTableNameIndexTests
    {
        private static string NameOf(int i) => "GH_Layer_" + i.ToString(CultureInfo.InvariantCulture);

        private static DxfDatabase Many(int count)
        {
            var db = new DxfDatabase("AC1027");

            for (int i = 0; i < count; i++)
            {
                db.LayerTable.Add(new DxfLayerTableRecord { Name = NameOf(i), ColorIndex = 1 + i % 200 });
            }

            return db;
        }

        /// <summary>The layer of a name found the slow way, by going through the table as it is enumerated.</summary>
        private static DxfLayerTableRecord Scanned(DxfDatabase db, string name) =>
            db.LayerTable.FirstOrDefault(layer =>
                string.Equals(layer.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)
            );

        private static void AssertAgrees(DxfDatabase db, IEnumerable<string> names)
        {
            foreach (string name in names)
            {
                DxfLayerTableRecord scanned = Scanned(db, name);

                Assert.Equal(scanned != null, db.LayerTable.Has(name));
                Assert.Equal(scanned != null, db.LayerTable.Has(name.ToUpperInvariant()));
                Assert.Same(scanned, db.LayerTable.Has(name) ? db.LayerTable[name] : null);
            }
        }

        [Fact]
        public void ALookupInATableOfTwoThousandLayers_DoesNotReadTheOtherLayers()
        {
            DxfDatabase db = Many(2000);

            // 100 000 lookups, half of them of a name the table has (in either case) and half of one it has not.
            SpeedGuard.AssertWithin(3.0, () =>
            {
                int found = 0;

                for (int i = 0; i < 100000; i++)
                {
                    string name = i % 2 == 0 ? NameOf(i % 2000).ToUpperInvariant() : "GH_Missing_" + i % 997;

                    if (db.LayerTable.Has(name))
                    {
                        found++;
                        Assert.Equal(NameOf(i % 2000), db.LayerTable[name].Name);
                    }
                }

                Assert.Equal(50000, found);
            });
        }

        [Fact]
        public void SixThousandLayersAdded_AreAddedAtNoCostOfTheOnesBefore()
        {
            SpeedGuard.AssertWithin(3.0, () => Many(6000));
        }

        [Fact]
        public void ALayerRenamed_IsFoundByTheNewNameAndNoLongerByTheOld()
        {
            DxfDatabase db = Many(50);
            DxfLayerTableRecord layer = db.LayerTable[NameOf(7)];
            Assert.True(db.LayerTable.Has(NameOf(7).ToLowerInvariant()));
            Assert.False(db.LayerTable.Has("GH_Renamed"));

            layer.Name = "GH_Renamed";

            Assert.False(db.LayerTable.Has(NameOf(7)));
            Assert.Same(layer, db.LayerTable["gh_renamed"]);
            Assert.Throws<KeyNotFoundException>(() => db.LayerTable[NameOf(7)]);

            // The old name is free again.
            var again = new DxfLayerTableRecord { Name = NameOf(7) };
            db.LayerTable.Add(again);
            Assert.Same(again, db.LayerTable[NameOf(7)]);
            AssertAgrees(db, Enumerable.Range(0, 50).Select(NameOf).Concat(new[] { "GH_Renamed", "nothing" }));
        }

        [Fact]
        public void ALayerErased_IsNoLongerFound_AndItsNameIsFreeToAdd()
        {
            DxfDatabase db = Many(50);
            DxfLayerTableRecord layer = db.LayerTable[NameOf(9)];
            Assert.True(db.LayerTable.Has(NameOf(9)));

            layer.Erase();

            Assert.False(db.LayerTable.Has(NameOf(9)));
            Assert.True(db.LayerTable.Has(NameOf(10)));

            var again = new DxfLayerTableRecord { Name = NameOf(9).ToLowerInvariant() };
            db.LayerTable.Add(again);
            Assert.Same(again, db.LayerTable[NameOf(9)]);

            db.LayerTable.Erase(new[] { db.LayerTable[NameOf(1)], db.LayerTable[NameOf(2)], db.LayerTable[NameOf(3)] });
            Assert.False(db.LayerTable.Has(NameOf(2)));
            Assert.True(db.LayerTable.Has(NameOf(4)));
            AssertAgrees(db, Enumerable.Range(0, 50).Select(NameOf));
        }

        [Fact]
        public void ALayerAnEntityIsSetOnThatTheTableDidNotList_IsFoundOnceItIsAdded()
        {
            DxfDatabase db = Many(30);
            Assert.False(db.LayerTable.Has("GH_Unlisted"));

            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));
            db.ModelSpace.AppendEntity(line);
            line.Layer = "GH_Unlisted";

            Assert.True(db.LayerTable.Has("gh_unlisted"));
            Assert.Equal("GH_Unlisted", db.LayerTable["GH_UNLISTED"].Name);
            AssertAgrees(db, Enumerable.Range(0, 30).Select(NameOf).Concat(new[] { "GH_Unlisted" }));
        }

        [Fact]
        public void ALayerNameWithAnExternalReferenceInIt_IsFoundAsAnyOther()
        {
            DxfDatabase db = Many(20);
            var wall = new DxfLayerTableRecord { Name = "grid|WALL" };
            wall.SetDependent(true, true);
            Assert.False(db.LayerTable.Has("grid|wall"));

            db.LayerTable.Add(wall);

            Assert.Same(wall, db.LayerTable["GRID|wall"]);
            Assert.True(db.LayerTable["grid|WALL"].IsDependent);
            AssertAgrees(db, new[] { "grid|WALL", NameOf(3), "grid" });
        }

        [Fact]
        public void ANameWithSpacesAtEitherEnd_IsFoundAsTheNameWithout()
        {
            DxfDatabase db = Many(10);

            Assert.True(db.LayerTable.Has("  " + NameOf(4).ToLowerInvariant() + " "));
            Assert.Same(db.LayerTable[NameOf(4)], db.LayerTable[" " + NameOf(4)]);
            Assert.False(db.LayerTable.Has(""));
            Assert.Throws<ArgumentNullException>(() => db.LayerTable.Has(null));
            Assert.Throws<ArgumentNullException>(() => db.LayerTable[null]);
        }

        [Fact]
        public void TwoLayersThatDifferOnlyInCase_GiveTheFirstOfTheTable()
        {
            var made = new DxfDatabase("AC1027");
            made.LayerTable.Add(new DxfLayerTableRecord { Name = "Aa" });
            made.LayerTable.Add(new DxfLayerTableRecord { Name = "Bb" });
            made.LayerTable.Add(new DxfLayerTableRecord { Name = "Cc" });
            string text = Regex.Replace(made.ToText(), @"(?m)^(\s*2\r?\n)Bb(?=\r?$)", "${1}aA");
            Assert.NotEqual(made.ToText(), text);

            DxfDatabase db = DxfDatabase.Parse(text);
            DxfLayerTableRecord[] listed = db.LayerTable.ToArray();

            Assert.Equal(
                new[] { "0", "Aa", "aA", "Cc" },
                listed.Select(layer => layer.Name).Where(n => n != "Defpoints")
            );
            Assert.Same(listed.First(l => l.Name == "Aa"), db.LayerTable["AA"]);
            Assert.Same(listed.First(l => l.Name == "Aa"), db.LayerTable["aa"]);

            // The first is erased, and the second is the one found.
            listed.First(l => l.Name == "Aa").Erase();
            Assert.Equal("aA", db.LayerTable["AA"].Name);
        }

        [Fact]
        public void ADrawingReadAgainFromItsText_FindsItsLayersAsTheOneItWasWrittenFrom()
        {
            DxfDatabase db = Many(40);
            db.LayerTable[NameOf(5)].Name = "GH_Five";
            db.LayerTable[NameOf(6)].Erase();
            Assert.True(db.LayerTable.Has("GH_Five"));

            DxfDatabase again = DxfDatabase.Parse(db.ToText());

            Assert.True(again.LayerTable.Has("gh_five"));
            Assert.False(again.LayerTable.Has(NameOf(5)));
            Assert.False(again.LayerTable.Has(NameOf(6)));
            Assert.Equal(db.LayerTable.Select(layer => layer.Name), again.LayerTable.Select(layer => layer.Name));
            AssertAgrees(again, Enumerable.Range(0, 40).Select(NameOf).Concat(new[] { "GH_Five", "0", "Defpoints" }));
        }

        [Fact]
        public void ARandomRunOfAddRenameEraseAndSetLayer_FindsWhatAScanOfTheTableFindsAfterEveryStep()
        {
            var random = new Random(20261216);
            DxfDatabase db = Many(25);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));
            db.ModelSpace.AppendEntity(line);
            var names = new List<string>();
            for (int i = 0; i < 60; i++)
            {
                names.Add("GH_Pick_" + i.ToString(CultureInfo.InvariantCulture));
            }

            names.AddRange(Enumerable.Range(0, 25).Select(NameOf));

            for (int step = 0; step < 400; step++)
            {
                string name = names[random.Next(names.Count)];

                switch (random.Next(5))
                {
                    case 0:
                        if (!db.LayerTable.Has(name))
                        {
                            db.LayerTable.Add(new DxfLayerTableRecord { Name = name });
                        }

                        break;
                    case 1:
                        if (db.LayerTable.Has(name) && name != "0")
                        {
                            DxfLayerTableRecord layer = db.LayerTable[name];
                            string to = names[random.Next(names.Count)];

                            if (!db.LayerTable.Has(to))
                            {
                                layer.Name = random.Next(2) == 0 ? to : to.ToLowerInvariant();
                            }
                        }

                        break;
                    case 2:
                        if (db.LayerTable.Has(name) && db.LayerTable[name].IsUsed == false)
                        {
                            db.LayerTable[name].Erase();
                        }

                        break;
                    case 3:
                        line.Layer = name;
                        break;
                    default:
                        if (db.LayerTable.Has(name))
                        {
                            db.LayerTable[name].ColorIndex = 1 + random.Next(200);
                        }

                        break;
                }

                AssertAgrees(db, names.Concat(new[] { "0", "Defpoints" }));
            }
        }
    }
}
