using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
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
