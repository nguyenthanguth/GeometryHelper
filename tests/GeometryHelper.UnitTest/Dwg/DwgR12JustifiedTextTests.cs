using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A justified TEXT of a DXF of R12 whose first point (10) is its second (11), as an exporter writes one: AutoCAD 2021
    /// works the first point out on opening the DXF and takes it as it stands from a DWG, so a DWG of such a drawing is
    /// written with the text placed about its second point, where the fonts measure it. The font is written by the test: a
    /// capital inked 4 by 6 that moves the pen 6, so that "HELLO" 5 high is inked from 0 to 23.333.
    /// </summary>
    public class DwgR12JustifiedTextTests
    {
        private static readonly byte[] Capital = { 1, 0x64, 0x40, 2, 0x6C, 0x20, 0 };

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

        [Theory]
        [InlineData(1, 0, 38.3333, 20)]
        [InlineData(2, 0, 26.6667, 20)]
        [InlineData(1, 2, 38.3333, 17.5)]
        [InlineData(0, 0, 50, 20)]
        public void ItsFirstPointIsWorkedOutInTheDwg(int across, int up, double x, double y)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-fonts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "txt.shx"), Unifont());
                DxfDatabase db = DxfDatabase.Parse(
                    "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n"
                        + "0\nTEXT\n8\n0\n10\n50\n20\n20\n40\n5\n1\nHELLO\n72\n"
                        + across
                        + "\n11\n50\n21\n20\n73\n"
                        + up
                        + "\n0\nENDSEC\n0\nEOF\n"
                );
                db.FontSearchPath = folder;

                DxfDatabase read = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, "AC1032")));
                DxfDBText text = read.ModelSpace.OfType<DxfDBText>().Single();

                Assert.Equal(x, text.Position.X, 3);
                Assert.Equal(y, text.Position.Y, 3);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
