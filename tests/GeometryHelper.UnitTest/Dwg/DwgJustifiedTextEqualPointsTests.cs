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
    /// A justified TEXT, ATTRIB or ATTDEF of a DXF of R2000 and later at one point for both: AutoCAD 2021 works the first out
    /// on opening the DXF and takes it as it stands from a DWG, so the DWG is written with it placed about the second. The
    /// font is that of <see cref="DwgR12JustifiedTextTests"/>: "HELLO" 5 high is inked from 0 to 23.333.
    /// </summary>
    public class DwgJustifiedTextEqualPointsTests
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

        private static string Drawing(string version, string type, string subclass, double first) =>
            "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\n"
            + version
            + "\n0\nENDSEC\n0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nSTYLE\n0\nSTYLE\n5\n11\n100\nAcDbSymbolTableRecord\n100\nAcDbTextStyleTableRecord\n2\nStandard\n70\n0\n40\n0\n41\n1\n50\n0\n71\n0\n42\n2.5\n3\ntxt\n4\n\n0\nENDTAB\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n"
            + "0\n"
            + type
            + "\n5\nA1\n100\nAcDbEntity\n8\n0\n100\nAcDbText\n10\n"
            + first.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "\n20\n20\n30\n0\n40\n5\n1\nHELLO\n72\n1\n11\n50\n21\n20\n31\n0\n"
            + subclass
            + "0\nENDSEC\n0\nEOF\n";

        [Theory]
        [InlineData("AC1015", 50, 38.3333)]
        [InlineData("AC1032", 50, 38.3333)]
        // Points apart are the drawing's own, and stay.
        [InlineData("AC1032", 45, 45)]
        public void ATextAtOnePointIsPlacedInTheDwg(string version, double first, double x)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-fonts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "txt.shx"), Unifont());
                DxfDatabase db = DxfDatabase.Parse(Drawing(version, "TEXT", "100\nAcDbText\n73\n0\n", first));
                db.FontSearchPath = folder;

                DxfDatabase read = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, version)));
                DxfDBText text = read.ModelSpace.OfType<DxfDBText>().Single();

                Assert.Equal(x, text.Position.X, 3);
                Assert.Equal(20, text.Position.Y, 3);
                // The caller's drawing is not changed.
                Assert.Equal(first, db.ModelSpace.OfType<DxfDBText>().Single().Position.X, 3);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
