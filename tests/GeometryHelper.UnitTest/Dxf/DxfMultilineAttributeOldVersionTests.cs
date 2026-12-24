using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A multiline attribute saved as R2000 or R2010 where the drawing's fonts measure its words: each line a text left on its
    /// baseline where its letters stand, as AutoCAD 2021 saves one. Written held by their middle, AutoCAD read the attribute
    /// half its width to the right: at 303.408 for 293.605.
    /// </summary>
    public class DxfMultilineAttributeOldVersionTests
    {
        /// <summary>A capital as txt.shx draws one: the pen down from the origin up 6 and along 4, lifted, down 6 and along 2.</summary>
        private static readonly byte[] Capital = { 1, 0x64, 0x40, 2, 0x6C, 0x20, 0 };

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1024")]
        public void ALineHeldInTheMiddle_IsWrittenLeftOnItsBaseline_WhereItsLettersStand(string version)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-fonts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "txt.shx"), Unifont());
                var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                var block = new DxfBlockTableRecord { Name = "B" };
                db.BlockTable.Add(block);
                var definition = new DxfAttributeDefinition
                {
                    Tag = "M",
                    Position = new GeoPoint3(50, 20, 0),
                    Height = 6,
                };
                block.AppendEntity(definition);
                definition.MTextAttributeDefinition = new DxfMText
                {
                    Contents = "AB\\PCD",
                    Location = new GeoPoint3(50, 20, 0),
                    TextHeight = 6,
                    Attachment = DxfAttachmentPoint.TopCenter,
                };

                string[] records = Records(Saved(db, version))
                    .Where(r => r.StartsWith("  0\nATTDEF\n", StringComparison.Ordinal))
                    .ToArray();

                Assert.Equal(2, records.Length);

                foreach (string record in records)
                {
                    // Two capitals are inked over ten: the advance of the first, six, and the four of the second.
                    Assert.Equal(45.0, double.Parse(First(record, 10), CultureInfo.InvariantCulture), 9);
                    Assert.Null(First(record, 72));
                    Assert.Null(First(record, 11));
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void AnAttributeOfOneLineLockedInPlace_SavedAsR2000_KeepsItsLock()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            block.AppendEntity(
                new DxfAttributeDefinition
                {
                    Tag = "M",
                    Height = 6,
                    TextString = "x",
                    LockPositionInBlock = true,
                }
            );

            string record = Records(Saved(db, "AC1015"))
                .Single(r => r.StartsWith("  0\nATTDEF\n", StringComparison.Ordinal));

            string[] lines = record.Split('\n').Select(l => l.Trim()).ToArray();
            Assert.Contains("1001 AcDbAttr 1070 0 1070 1", string.Join(" ", lines), StringComparison.Ordinal);
        }

        /// <summary>
        /// AutoCAD 2021 reads the lock an attribute of R2000 or R2004 keeps in the extended data of AcDbAttr and writes it as the
        /// 280 after the tag from R2007: read as free, its own drawing of R2000 lost every lock saved here as R2018.
        /// </summary>
        [Theory]
        [InlineData("AC1015", false)]
        [InlineData("AC1018", false)]
        [InlineData("AC1015", true)]
        [InlineData("AC1018", true)]
        public void TheLockOfAnOlderDrawing_IsRead_AndKeptInALaterOne(string version, bool several)
        {
            foreach (bool locked in new[] { true, false })
            {
                string old = Saved(Defined(locked, several ? "one\\Ptwo" : null), version);
                DxfDatabase read = DxfDatabase.Parse(old);
                Assert.Equal(locked, Definition(read).LockPositionInBlock);

                string dxf = Saved(read, "AC1032");
                string dwg = Encoding.UTF8.GetString(DwgReader.ToDxf(DwgWriter.ToDwg(old, "AC1032")));

                foreach (string later in new[] { dxf, dwg.Replace("\r\n", "\n") })
                {
                    Assert.Equal(locked, Definition(DxfDatabase.Parse(later)).LockPositionInBlock);
                    Assert.Equal(several, Definition(DxfDatabase.Parse(later)).IsMTextAttributeDefinition);
                    string record = Records(later)
                        .Single(r => r.TrimStart().StartsWith("0\nATTDEF\n", StringComparison.Ordinal));
                    Assert.DoesNotContain("AcDbAttr\n", record, StringComparison.Ordinal);
                }
            }
        }

        /// <summary>
        /// AutoCAD 2021 takes the width factor of an attribute of several lines from the text's 41 and opens its words with the
        /// same; with no 41 it takes the \W out of the words, which are then drawn half as wide.
        /// </summary>
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void TheWidthFactorTheWordsOpenWith_IsThatOfTheText(string version)
        {
            string saved = Saved(DxfDatabase.Parse(Saved(Defined(false, "\\W2.0000;one\\Ptwo"), version)), "AC1032");

            string record = Records(saved).Single(r => r.StartsWith("  0\nATTDEF\n", StringComparison.Ordinal));
            Assert.Equal(2.0, double.Parse(First(record, 41) ?? "1", CultureInfo.InvariantCulture), 9);
            Assert.Contains("  1\n\\W2.0000;one\\Ptwo\n", record, StringComparison.Ordinal);
        }

        [Fact]
        public void WordsGivenWithNoWidthFactor_TakeThatOfTheTextOut()
        {
            DxfDatabase db = Defined(false, "\\W2.0000;one");
            DxfAttributeDefinition definition = Definition(db);
            Assert.Equal(2.0, definition.WidthFactor, 9);

            definition.MTextAttributeDefinition = new DxfMText { Contents = "two" };

            Assert.Equal(1.0, definition.WidthFactor, 9);
        }

        /// <summary>An INSERT stretched to twice its width, as AutoCAD 2021 writes its attribute: 41 of 2, the words opening with it.</summary>
        [Fact]
        public void StretchedOrGivenOtherWords_TheWordsOpenWithTheWidthFactorOfTheText()
        {
            DxfDatabase db = Defined(false, "one\\Ptwo");
            DxfAttributeDefinition definition = Definition(db);

            definition.TransformBy(GeoTransform3.Scaling(2, 1, 1));
            Assert.Equal(2.0, definition.WidthFactor, 9);
            Assert.Equal("\\W2.0000;one\\Ptwo", definition.MTextAttributeDefinition.Contents);

            definition.TextString = "three";
            Assert.Equal("\\W2.0000;three", definition.MTextAttributeDefinition.Contents);

            definition.WidthFactor = 0.5;
            Assert.Equal("\\W0.5000;three", definition.MTextAttributeDefinition.Contents);

            definition.TransformBy(GeoTransform3.Scaling(2, 1, 1));
            Assert.Equal(1.0, definition.WidthFactor, 9);
            Assert.Equal("three", definition.MTextAttributeDefinition.Contents);
        }

        /// <summary>With no fonts a centred line keeps its justification, and AutoCAD 2021 reads the attribute off by its width: the save says so.</summary>
        [Theory]
        [InlineData(DxfAttachmentPoint.TopCenter, true)]
        [InlineData(DxfAttachmentPoint.BottomRight, true)]
        [InlineData(DxfAttachmentPoint.TopLeft, false)]
        public void WithNoFonts_AnAttributeNotMeasured_IsSaid_AndKeepsItsWidthFactor(DxfAttachmentPoint held, bool told)
        {
            DxfDatabase db = Defined(false, "\\W2.0000;one\\Ptwo");
            DxfMText lines = Definition(db).MTextAttributeDefinition;
            lines.Attachment = held;
            Definition(db).MTextAttributeDefinition = lines;
            var stream = new MemoryStream();

            IReadOnlyList<string> said = db.Save(stream, "AC1024");

            Assert.Equal(told, said.Any(s => s.Contains("FontSearchPath") && s.Contains("ATTDEF 1")));
            string first = Records(Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n"))
                .First(r => r.StartsWith("  0\nATTDEF\n", StringComparison.Ordinal));
            Assert.Equal(2.0, double.Parse(First(first, 41) ?? "1", CultureInfo.InvariantCulture), 9);
        }

        // A block B with an attribute definition M, of the words given where there are any, else of one line.
        private static DxfDatabase Defined(bool locked, string words)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var definition = new DxfAttributeDefinition
            {
                Tag = "M",
                Height = 6,
                TextString = "x",
                LockPositionInBlock = locked,
            };
            block.AppendEntity(definition);

            if (words != null)
            {
                definition.MTextAttributeDefinition = new DxfMText { Contents = words, TextHeight = 6 };
            }

            return db;
        }

        private static DxfAttributeDefinition Definition(DxfDatabase db) =>
            db.BlockTable["B"].OfType<DxfAttributeDefinition>().Single();

        private static string Saved(DxfDatabase db, string version)
        {
            var stream = new MemoryStream();
            db.Save(stream, version);
            return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
        }

        private static string First(string record, int code)
        {
            string[] lines = record.Split('\n');

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == code.ToString(CultureInfo.InvariantCulture))
                {
                    return lines[i + 1];
                }
            }

            return null;
        }

        private static byte[] Unifont()
        {
            var letters = new SortedDictionary<int, byte[]> { { ' ', new byte[] { 2, 0x60, 0 } } };

            for (char c = 'A'; c <= 'Z'; c++)
            {
                letters.Add(c, Capital);
            }

            var bytes = new List<byte>(Encoding.ASCII.GetBytes("AutoCAD-86 unifont 1.0\r\n\u001A"));
            byte[] header = Encoding.ASCII.GetBytes("GH TEST").Concat(new byte[] { 0, 6, 2, 2, 0, 0, 0 }).ToArray();
            bytes.AddRange(BitConverter.GetBytes((uint)(letters.Count + 1)));
            bytes.AddRange(BitConverter.GetBytes((ushort)header.Length));
            bytes.AddRange(header);

            foreach (KeyValuePair<int, byte[]> letter in letters)
            {
                byte[] record = new byte[] { 0 }
                    .Concat(letter.Value)
                    .ToArray();
                bytes.AddRange(BitConverter.GetBytes((ushort)letter.Key));
                bytes.AddRange(BitConverter.GetBytes((ushort)record.Length));
                bytes.AddRange(record);
            }

            return bytes.ToArray();
        }
    }
}
