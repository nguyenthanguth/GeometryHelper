using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The colour of an MTEXT's background set to BYBLOCK and to BYLAYER, which AutoCAD 2021 takes.</summary>
    public class DxfMTextBackgroundColorTests
    {
        [Theory]
        [InlineData("AC1018", false)]
        [InlineData("AC1018", true)]
        [InlineData("AC1027", false)]
        [InlineData("AC1027", true)]
        [InlineData("AC1032", false)]
        [InlineData("AC1032", true)]
        public void ByBlockAndByLayer_AreSetAndReadAgainFromTheDxfAndTheDwg(string version, bool byLayer)
        {
            DxfColor colour = byLayer ? DxfColor.ByLayer : DxfColor.ByBlock;
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018.Replace("AC1032", version));
            DxfMText mtext = Words(db);
            mtext.BackgroundFillColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 5);

            mtext.BackgroundFillColor = colour;

            Assert.True(mtext.BackgroundFill);
            Assert.Equal(colour, mtext.BackgroundFillColor);
            Assert.Equal(colour, Words(DxfDatabase.Parse(db.ToText())).BackgroundFillColor);
            using (var stream = new MemoryStream(DwgWriter.ToDwg(db, version), false))
            {
                Assert.Equal(colour, Words(DwgReader.Open(stream)).BackgroundFillColor);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void InR2000_TheyStandInTheExtendedData(bool byLayer)
        {
            DxfColor colour = byLayer ? DxfColor.ByLayer : DxfColor.ByBlock;
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018.Replace("AC1032", "AC1015"));
            DxfMText mtext = Words(db);

            mtext.BackgroundFillColor = colour;

            // AutoCAD 2021 writes 1071 -1056964608 for BYBLOCK and -1073741824 for BYLAYER.
            string raw = byLayer ? "-1073741824" : "-1056964608";
            Assert.Contains(mtext.GetXDataForApplication("ACAD"), g => g.TypeCode == 1071 && g.Value.Trim() == raw);
            Assert.Equal(colour, Words(DxfDatabase.Parse(db.ToText())).BackgroundFillColor);
        }

        private static DxfMText Words(DxfDatabase db) => db.ModelSpace.OfType<DxfMText>().First();
    }
}
