using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Blocks and dimension styles renamed together, as binding an external reference renames them: the file written is the one
    /// renaming them one by one gives, byte for byte, but the file is walked once for them all, not once for each.
    /// </summary>
    public class DxfRenameManyTests
    {
        private static readonly string[] Drawings =
        {
            DxfDimensionDrawings.R12,
            DxfDimensionDrawings.R2000,
            DxfDimensionDrawings.R2018,
        };

        /// <summary>
        /// A drawing of dimensions with two blocks of its own, GH_A (a circle) and GH_B (a line and an INSERT of GH_A), each
        /// inserted in model space, the first of them the arrow of the header; styles kept for kinds of dimension of GH_DIM
        /// (GH_DIM$0, GH_DIM$2) and of GH_EMPTY (GH_EMPTY$0), the dimensions drawn in them turn about, and GH_DIM current.
        /// </summary>
        private static string Drawing(string text)
        {
            DxfDatabase db = DxfDatabase.Parse(text);
            var a = new DxfBlockTableRecord { Name = "GH_A" };
            db.BlockTable.Add(a);
            a.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 5));
            var b = new DxfBlockTableRecord { Name = "GH_B" };
            db.BlockTable.Add(b);
            b.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            b.AppendEntity(new DxfBlockReference(new GeoPoint3(3, 3, 0), a));
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(100, 0, 0), b));
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(200, 0, 0), a));
            db.Dimblk = a;

            foreach (string name in new[] { "GH_DIM$0", "GH_DIM$2", "GH_EMPTY$0" })
            {
                db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = name });
            }

            string[] drawn = { "GH_DIM", "GH_DIM$0", "GH_DIM$2", "GH_EMPTY$0" };
            int i = 0;

            foreach (DxfDimension dimension in db.ModelSpace.OfType<DxfDimension>())
            {
                dimension.DimensionStyleName = drawn[i++ % drawn.Length];
            }

            db.Dimstyle = "GH_DIM";
            return db.ToText();
        }

        private static List<DxfBlockTableRecord> Named(DxfDatabase db) =>
            db
                .BlockTable.Where(block =>
                    !block.IsLayout
                    && !block.IsAnonymous
                    && !block.Name.StartsWith("*", StringComparison.Ordinal)
                    && !block.IsFromExternalReference
                    && !block.IsDependent
                )
                .ToList();

        private static List<DxfDimStyleTableRecord> Styles(DxfDatabase db) =>
            db.DimStyleTable.Where(style => !style.IsDependent && style.Name.Length > 0).ToList();

        [Fact]
        public void BlocksRenamedTogether_LeaveTheFileAsRenamedOneByOne_WithEveryReferenceToThem()
        {
            foreach (string source in Drawings)
            {
                string text = Drawing(source);
                DxfDatabase one = DxfDatabase.Parse(text);
                DxfDatabase together = DxfDatabase.Parse(text);
                List<DxfBlockTableRecord> blocks = Named(one);
                List<DxfBlockTableRecord> same = Named(together);
                Assert.Contains(blocks, block => block.Name == "GH_B");
                Assert.True(blocks.Count >= 2);
                var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                foreach (DxfBlockTableRecord block in blocks)
                {
                    renamed[block.Name] = "x$0$" + block.Name;
                }

                foreach (DxfBlockTableRecord block in blocks)
                {
                    block.Name = renamed[block.Name];
                }

                DxfBlockTableRecord.Rename(together.File, same, renamed);

                Assert.Equal(one.ToText(), together.ToText());
                Assert.True(together.BlockTable.Has("x$0$GH_B"));
                Assert.False(together.BlockTable.Has("GH_B"));
                Assert.Equal("x$0$GH_A", together.BlockTable["x$0$GH_B"].OfType<DxfBlockReference>().Single().Name);
                Assert.Equal(
                    new[] { "x$0$GH_B", "x$0$GH_A" },
                    together.ModelSpace.OfType<DxfBlockReference>().Select(insert => insert.Name)
                );
                Assert.Equal("x$0$GH_A", together.Dimblk.Name);
                Assert.True(together.Audit(false).Count == one.Audit(false).Count);
            }
        }

        [Fact]
        public void SomeBlocksRenamedTogether_LeaveTheOthersAndTheirReferencesAlone()
        {
            foreach (string source in Drawings)
            {
                string text = Drawing(source);
                DxfDatabase one = DxfDatabase.Parse(text);
                DxfDatabase together = DxfDatabase.Parse(text);
                var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    { "gh_b", "x$3$GH_B" },
                };

                one.BlockTable["GH_B"].Name = "x$3$GH_B";
                DxfBlockTableRecord.Rename(together.File, new[] { together.BlockTable["GH_B"] }, renamed);

                Assert.Equal(one.ToText(), together.ToText());
                Assert.True(together.BlockTable.Has("GH_A"));
                Assert.Equal("GH_A", together.BlockTable["x$3$GH_B"].OfType<DxfBlockReference>().Single().Name);
            }
        }

        [Fact]
        public void DimensionStylesRenamedTogether_LeaveTheFileAsRenamedOneByOne_TheStylesOfKindsOfDimensionWithTheirs()
        {
            foreach (string source in Drawings)
            {
                string text = Drawing(source);

                foreach (
                    Dictionary<string, string> renamed in new[]
                    {
                        Bound(DxfDatabase.Parse(text), "x", 0),
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            { "GH_DIM", "x$1$GH_DIM" },
                            { "GH_DIM$0", "x$0$GH_DIM$0" },
                            { "GH_EMPTY", "x$2$GH_EMPTY" },
                        },
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "GH_EMPTY", "x$0$E" } },
                    }
                )
                {
                    DxfDatabase one = DxfDatabase.Parse(text);
                    DxfDatabase together = DxfDatabase.Parse(text);

                    foreach (DxfDimStyleTableRecord style in Styles(one))
                    {
                        if (renamed.TryGetValue(style.Name, out string to))
                        {
                            style.Name = to;
                        }
                    }

                    DxfDimStyleTableRecord.Rename(together.File, Styles(together), renamed);

                    Assert.Equal(one.ToText(), together.ToText());
                    Assert.Equal(one.Dimstyle, together.Dimstyle);
                    Assert.NotEqual(
                        DxfDatabase.Parse(text).ModelSpace.OfType<DxfDimension>().Select(d => d.DimensionStyleName),
                        together.ModelSpace.OfType<DxfDimension>().Select(d => d.DimensionStyleName)
                    );
                    Assert.Equal(
                        one.ModelSpace.OfType<DxfDimension>().Select(dimension => dimension.DimensionStyleName),
                        together.ModelSpace.OfType<DxfDimension>().Select(dimension => dimension.DimensionStyleName)
                    );
                }
            }
        }

        [Fact]
        public void DimensionStylesRenamed_WithTheStyleOfAKindOfDimensionBeforeItsStyle_AreRenamedAsOneByOneRenamesThem()
        {
            // GH$0 comes first, so it is renamed by its own name before GH is, and GH, given another number, takes none with it.
            var built = new DxfDatabase("AC1027");
            built.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "GH$0" });
            built.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "GH" });
            built.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "GH$2" });
            built.Dimstyle = "GH$0";
            string text = built.ToText();
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "GH$0", "x$0$GH$0" },
                { "GH", "x$1$GH" },
                { "GH$2", "x$0$GH$2" },
            };
            DxfDatabase one = DxfDatabase.Parse(text);
            DxfDatabase together = DxfDatabase.Parse(text);

            foreach (DxfDimStyleTableRecord style in Styles(one))
            {
                if (renamed.TryGetValue(style.Name, out string to))
                {
                    style.Name = to;
                }
            }

            DxfDimStyleTableRecord.Rename(together.File, Styles(together), renamed);

            Assert.Equal(one.ToText(), together.ToText());
            Assert.Equal("x$0$GH$0", together.Dimstyle);
            Assert.Equal(
                new[] { "Standard", "ISO-25", "x$0$GH$0", "x$1$GH", "x$1$GH$2" },
                together.DimStyleTable.Select(style => style.Name)
            );
        }

        [Fact]
        public void DimensionStylesRenamedToANameTheTableHas_AreRefusedAsOneByOneRenamesThemAndNothingMore()
        {
            string text = Drawing(DxfDimensionDrawings.R2018);
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "GH_EMPTY", "x$0$GH_EMPTY" },
                { "GH_DIM", "gh_empty$0" },
            };
            DxfDatabase one = DxfDatabase.Parse(text);
            DxfDatabase together = DxfDatabase.Parse(text);

            Assert.Throws<ArgumentException>(() =>
            {
                foreach (DxfDimStyleTableRecord style in Styles(one))
                {
                    if (renamed.TryGetValue(style.Name, out string to))
                    {
                        style.Name = to;
                    }
                }
            });
            Assert.Throws<ArgumentException>(() =>
                DxfDimStyleTableRecord.Rename(together.File, Styles(together), renamed)
            );

            Assert.Equal(one.ToText(), together.ToText());
        }

        private static Dictionary<string, string> Bound(DxfDatabase db, string prefix, int number)
        {
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (DxfDimStyleTableRecord style in Styles(db))
            {
                renamed[style.Name] = prefix + "$" + number.ToString(CultureInfo.InvariantCulture) + "$" + style.Name;
            }

            return renamed;
        }
    }
}
