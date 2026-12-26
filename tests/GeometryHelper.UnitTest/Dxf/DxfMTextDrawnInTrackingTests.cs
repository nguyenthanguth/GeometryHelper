using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A letter of an SHX font drawn in by <c>\T</c> before a letter of another spread, as AutoCAD 2021 measures it: its
    /// console gave these widths in txt.shx 100 high, whose capitals are inked 66.67 and move the pen 100, as the unifont
    /// built here does.
    /// </summary>
    public class DxfMTextDrawnInTrackingTests
    {
        private const double Ink = 400.0 / 6.0;

        [Theory]
        [InlineData(@"AB{\T0.8;CD}EF", 480.0)]
        [InlineData(@"AB{\T0.8;C}EF", 400.0)]
        [InlineData(@"A{\T0.8;B}C{\T0.8;D}E", 400.0)]
        [InlineData(@"AB\T0.9;CD\T0.8;EF", 470.0)]
        [InlineData(@"\T0.75;A\T0.8;B\T0.9;C\T1;D", 300.0)]
        [InlineData(@"\T2;AB{\T0.8;CD}EF", 780.0)]
        [InlineData(@"\T0.8;ABCDEF", 400.0)]
        [InlineData(@"AB{\T2;CD}EF", 700.0)]
        public void ALineIsAsWideAsAutoCadMeasuresIt(string contents, double beforeTheLast)
        {
            byte[] capital = { 0, 1, 0x64, 0x40, 2, 0x6C, 0x20, 0 };
            var bytes = new List<byte>(Encoding.ASCII.GetBytes("AutoCAD-86 unifont 1.0\r\n\u001A"));
            byte[] header = Encoding.ASCII.GetBytes("GH TEST").Concat(new byte[] { 0, 6, 2, 2, 0, 0, 0 }).ToArray();
            const string letters = "?ABCDEF";
            bytes.AddRange(BitConverter.GetBytes((uint)(letters.Length + 1)));
            bytes.AddRange(BitConverter.GetBytes((ushort)header.Length));
            bytes.AddRange(header);

            foreach (char c in letters)
            {
                bytes.AddRange(BitConverter.GetBytes((ushort)c));
                bytes.AddRange(BitConverter.GetBytes((ushort)capital.Length));
                bytes.AddRange(capital);
            }

            string folder = Path.Combine(Path.GetTempPath(), "gh-fonts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "txt.shx"), bytes.ToArray());
                var database = new DxfDatabase("AC1032") { FontSearchPath = folder };
                var mtext = new DxfMText { Contents = contents, TextHeight = 100 };
                database.ModelSpace.AppendEntity(mtext);

                Assert.Equal(beforeTheLast + Ink, mtext.ActualWidth, 6);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
