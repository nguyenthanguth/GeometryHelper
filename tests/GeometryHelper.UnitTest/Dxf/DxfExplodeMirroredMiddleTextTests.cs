using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A TEXT held by its middle exploded out of a mirrored INSERT: AutoCAD 2021 works its first point out about the second
    /// mirrored, not where the mirror takes it. "HELLO" 5 high of the test's font is inked from 0 to 23.333.
    /// </summary>
    public class DxfExplodeMirroredMiddleTextTests
    {
        private static byte[] Unifont()
        {
            var letters = new SortedDictionary<int, byte[]> { { ' ', new byte[] { 2, 0x60, 0 } } };

            for (char c = 'A'; c <= 'Z'; c++)
            {
                letters.Add(c, new byte[] { 1, 0x64, 0x40, 2, 0x6C, 0x20, 0 });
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

        [Theory]
        // Mirrored, the second point at -50 and the first half the ink to its left.
        [InlineData(-1, -61.6667)]
        [InlineData(1, 38.3333)]
        public void ItsFirstPointStandsAboutItsSecond(double scale, double x)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-fonts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "txt.shx"), Unifont());
                var db = new DxfDatabase("AC1032") { FontSearchPath = folder };
                var block = new DxfBlockTableRecord { Name = "B" };
                db.BlockTable.Add(block);
                var text = new DxfDBText
                {
                    TextString = "HELLO",
                    Height = 5,
                    HorizontalMode = DxfTextHorizontalMode.TextMid,
                };
                block.AppendEntity(text);
                text.AlignmentPoint = new GeoPoint3(50, 20, 0);
                var insert = new DxfBlockReference(GeoPoint3.Origin, block)
                {
                    ScaleFactors = new GeoVector3(scale, 1, 1),
                };
                db.ModelSpace.AppendEntity(insert);

                DxfDBText piece = insert.Explode().OfType<DxfDBText>().Single();

                Assert.Equal(x, piece.Position.X, 3);
                Assert.Equal(50 * scale, piece.AlignmentPoint.X, 3);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
