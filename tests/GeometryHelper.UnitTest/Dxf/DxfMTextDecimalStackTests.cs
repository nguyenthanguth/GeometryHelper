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
    /// A stack of <c>~.</c> (<c>\S+0.2~.-0.1;</c>), which DIMTALN writes, exploded as AutoCAD 2021 explodes it: two halves with
    /// no bar, the separators one over the other. The font is a unifont whose letters are capitals of txt.shx (inked 4 of 6,
    /// moving the pen 6), the point one of them.
    /// </summary>
    public class DxfMTextDecimalStackTests
    {
        private static IReadOnlyList<DxfEntity> Explode(string contents)
        {
            byte[] capital = { 0, 1, 0x64, 0x40, 2, 0x6C, 0x20, 0 };
            var bytes = new List<byte>(Encoding.ASCII.GetBytes("AutoCAD-86 unifont 1.0\r\n\u001A"));
            byte[] header = Encoding.ASCII.GetBytes("GH TEST").Concat(new byte[] { 0, 6, 2, 2, 0, 0, 0 }).ToArray();
            string letters = " .?ABCDEFJ";
            bytes.AddRange(BitConverter.GetBytes((uint)(letters.Length + 1)));
            bytes.AddRange(BitConverter.GetBytes((ushort)header.Length));
            bytes.AddRange(header);

            foreach (char c in letters)
            {
                // J is a capital whose ink begins a unit right of its pen.
                byte[] record =
                    c == ' ' ? new byte[] { 0, 2, 0x60, 0 }
                    : c == 'J' ? new byte[] { 0, 2, 0x10, 1, 0x64, 0x30, 2, 0x6C, 0x20, 0 }
                    : capital;
                bytes.AddRange(BitConverter.GetBytes((ushort)c));
                bytes.AddRange(BitConverter.GetBytes((ushort)record.Length));
                bytes.AddRange(record);
            }

            string folder = Path.Combine(Path.GetTempPath(), "gh-fonts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                File.WriteAllBytes(Path.Combine(folder, "txt.shx"), bytes.ToArray());
                var database = new DxfDatabase("AC1032") { FontSearchPath = folder };
                var mtext = new DxfMText
                {
                    Contents = contents,
                    TextHeight = 2.5,
                    Attachment = DxfAttachmentPoint.TopLeft,
                    Location = new GeoPoint3(10, 10, 0),
                };
                database.ModelSpace.AppendEntity(mtext);
                return mtext.Explode();
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        private static void At(DxfEntity piece, string words, double x, double y)
        {
            var text = Assert.IsType<DxfDBText>(piece);
            Assert.Equal(words, text.TextString);
            Assert.Equal(x, text.Position.X, 6);
            Assert.Equal(y, text.Position.Y, 6);
        }

        [Theory]
        // AB before the point of the numerator and C before that of the denominator: the denominator moves one capital (2.5).
        [InlineData("\\SAB.C~.D.E;F", "AB.C", 10.0, "D.E", 12.5)]
        // The numerator has less before its point and moves.
        [InlineData("\\SD.E~.AB.C;F", "D.E", 12.5, "AB.C", 10.0)]
        // A half with no separator stays at the left.
        [InlineData("\\SAB~.D.E;F", "AB", 10.0, "D.E", 10.0)]
        // The points stand one over the other where the two halves' ink begins apart from their pens by different amounts.
        [InlineData("\\SJ.C~.DE.F;F", "J.C", 12.5, "DE.F", 10.0)]
        // The spaces a half starts with are not measured to its point, as AutoCAD 2021 explodes it.
        [InlineData("\\S AB.C~.D.E;F", " AB.C", 10.0, "D.E", 12.5)]
        public void AStackAtTheDecimalPoint_HasThePointsOneOverTheOther_AndNoBar(
            string contents,
            string above,
            double aboveAt,
            string below,
            double belowAt
        )
        {
            IReadOnlyList<DxfEntity> pieces = Explode(contents);

            Assert.Equal(3, pieces.Count);
            At(pieces[0], above, aboveAt, 7.5);
            At(pieces[1], below, belowAt, 4.1666666666666661);
        }

        [Fact]
        public void TheLetterAfterTheStack_StandsPastTheWiderHalfWhereItStands()
        {
            // The denominator D.E moved to 12.5 reaches 19.1667, as far as AB.C: F a third of the height after.
            IReadOnlyList<DxfEntity> pieces = Explode("\\SAB.C~.D.E;F");

            At(pieces[2], "F", 20.0, 4.1666666666666661);
        }

        [Theory]
        // The separator a ~ names is no letter of the words: a slash, as for a stack of ^.
        [InlineData("\\S+0.2~;", "+0.2/")]
        [InlineData("\\S+0.2~.-0.1;", "+0.2/-0.1")]
        [InlineData("a\\S1,5~,22,125;b", "a1,5/22,125b")]
        [InlineData("\\S+0.2^-0.1;", "+0.2/-0.1")]
        // A ~ after another sign is a letter of the words.
        [InlineData("\\S1/2~3;", "1/2~3")]
        public void TheWordsOfAStack_HaveASlashBetweenItsHalves(string contents, string words)
        {
            var mtext = new DxfMText { Contents = contents };

            Assert.Equal(words, mtext.Text);
            Assert.Contains(words, mtext.ContentsRTF);
        }
    }
}
