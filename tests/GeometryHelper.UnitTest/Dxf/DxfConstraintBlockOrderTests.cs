using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The dimension of a dimensional constraint (a DIMENSION on the layer <c>*ADSK_CONSTRAINTS</c>) in a block, naming a block
    /// written after it: AutoCAD 2021 discards such a file, "Invalid Block Name: *D1", so the named block is saved first.
    /// Any other entity may name a block written later, and nothing is moved for it.
    /// </summary>
    public class DxfConstraintBlockOrderTests
    {
        private const string Layer = "*ADSK_CONSTRAINTS";

        // PLATE, then the block *D1 of the picture of a dimension in PLATE, on the layer given.
        private static DxfDatabase Plate(string layer)
        {
            var db = new DxfDatabase("AC1032");
            var plate = new DxfBlockTableRecord { Name = "PLATE" };
            db.BlockTable.Add(plate);
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 20, 0), new GeoPoint3(100, 20, 0)));

            // A layer of a name with * is AutoCAD's own and is not added by a caller: added as DIMS, renamed in the text.
            string own = layer == Layer ? "DIMS" : layer;

            if (own != "0")
            {
                db.LayerTable.Add(new DxfLayerTableRecord { Name = own });
            }

            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(50, 20, 0),
                string.Empty,
                null
            )
            {
                DimBlock = picture,
                Layer = own,
            };
            plate.AppendEntity(dimension);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), plate));
            return own == layer ? db : DxfDatabase.Parse(db.ToText().Replace("DIMS", layer));
        }

        // The names of the BLOCKs of a saved drawing, in the order of the file.
        private static List<string> Blocks(byte[] saved)
        {
            var names = new List<string>();

            foreach (string record in Records(System.Text.Encoding.UTF8.GetString(saved)))
            {
                if (record.StartsWith("  0\nBLOCK\n", StringComparison.Ordinal))
                {
                    string[] lines = record.Split('\n');

                    for (int i = 0; i + 1 < lines.Length; i += 2)
                    {
                        if (lines[i].Trim() == "2")
                        {
                            names.Add(lines[i + 1]);
                            break;
                        }
                    }
                }
            }

            return names;
        }

        private static byte[] SavedAs(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                return stream.ToArray();
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void TheBlockOfAConstraintDimension_IsSavedBeforeTheBlockThatHoldsIt(string version)
        {
            DxfDatabase db = Plate(Layer);
            string before = db.ToText();

            byte[] saved = SavedAs(db, version);

            Assert.Equal(new[] { "*Model_Space", "*Paper_Space", "*D1", "PLATE" }, Blocks(saved));
            Assert.Equal(2, Opened(saved).BlockTable["PLATE"].Count() + Opened(saved).BlockTable["*D1"].Count());
            // The drawing in the memory stays as it is.
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AFileThatHasTheBlockAfter_IsMendedWhenItIsSavedAgainUnchanged()
        {
            string text = Plate(Layer).ToText();
            DxfDatabase read = DxfDatabase.Parse(text);

            Assert.Equal(new[] { "*Model_Space", "*Paper_Space", "*D1", "PLATE" }, Blocks(Saved(read)));
        }

        /// <summary>
        /// ONE names THREE and THREE names TWO, which is between them: moved before ONE, THREE has to take TWO along. FOUR and
        /// FIVE name each other, which no order serves: both are written, once.
        /// </summary>
        [Fact]
        public void ABlockMovedForward_TakesTheBlocksItNamesAlong()
        {
            var db = new DxfDatabase("AC1032");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "DIMS" });
            string[] names = { "ONE", "TWO", "THREE", "FOUR", "FIVE" };
            var blocks = names.Select(name => new DxfBlockTableRecord { Name = name }).ToList();
            blocks.ForEach(block => db.BlockTable.Add(block));

            foreach ((int from, int to) in new[] { (0, 2), (2, 1), (3, 4), (4, 3) })
            {
                blocks[from]
                    .AppendEntity(
                        new DxfRotatedDimension(
                            0.0,
                            new GeoPoint3(0, 0, 0),
                            new GeoPoint3(100, 0, 0),
                            new GeoPoint3(50, 20, 0),
                            string.Empty,
                            null
                        )
                        {
                            DimBlock = blocks[to],
                            Layer = "DIMS",
                        }
                    );
            }

            DxfDatabase read = DxfDatabase.Parse(db.ToText().Replace("DIMS", Layer));

            Assert.Equal(
                new[] { "*Model_Space", "*Paper_Space", "TWO", "THREE", "ONE", "FIVE", "FOUR" },
                Blocks(Saved(read))
            );
        }

        /// <summary>Each of 10 000 blocks names the next: written last to first, with no overflow of the stack.</summary>
        [Fact]
        public void AChainOfTenThousandBlocks_IsPutInOrder()
        {
            const int count = 10000;
            string text = Plate(Layer).ToText().Replace("\r\n", "\n");
            string[] records = Records(text).ToArray();
            string dimension = records.Single(r => r.StartsWith("  0\nDIMENSION\n", StringComparison.Ordinal));
            string end = records.First(r => r.StartsWith("  0\nENDBLK\n", StringComparison.Ordinal));
            var chain = new System.Text.StringBuilder();

            for (int i = 0; i < count; i++)
            {
                chain.Append(
                    "  0\nBLOCK\n  8\n0\n  2\nCHAIN"
                        + i
                        + "\n 70\n0\n 10\n0.0\n 20\n0.0\n 30\n0.0\n  3\nCHAIN"
                        + i
                        + "\n"
                );
                chain.Append(dimension.Replace("*D1", "CHAIN" + (i + 1)));
                chain.Append(end);
            }

            int at = text.IndexOf(
                "  0\nENDSEC\n",
                text.IndexOf("  2\nBLOCKS\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            DxfFile ordered = DxfFile.Parse(text.Insert(at, chain.ToString())).ConstraintBlocksFirst();

            Assert.Equal(
                Enumerable.Range(0, count).Reverse().Select(i => "CHAIN" + i),
                Blocks(System.Text.Encoding.UTF8.GetBytes(ordered.ToText()))
                    .Where(n => n.StartsWith("CHAIN", StringComparison.Ordinal))
            );
        }

        [Theory]
        [InlineData("0")]
        [InlineData("DIMS")]
        public void AnyOtherDimensionNamingALaterBlock_LeavesTheOrderAndTheBytes(string layer)
        {
            DxfDatabase db = Plate(layer);
            byte[] saved = Saved(db);

            Assert.Equal(new[] { "*Model_Space", "*Paper_Space", "PLATE", "*D1" }, Blocks(saved));
            Assert.Equal(saved, Saved(Opened(saved)));
        }
    }
}
