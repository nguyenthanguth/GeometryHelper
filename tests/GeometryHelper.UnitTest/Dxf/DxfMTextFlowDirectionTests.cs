using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The flow direction (group 72) of an MTEXT, as AutoCAD 2021 answered in the ghsp2 runs of 20 December 2026 (accoreconsole,
    /// entget): an MTEXT of a record without the group, as a file or entmake gives it, was read as 5 (by the style), and the
    /// MTEXT of a LEADER or QLEADER is saved 72 1.
    /// </summary>
    public class DxfMTextFlowDirectionTests
    {
        private static string[] Values72(DxfMText mtext) =>
            mtext.Item.Groups.Where(g => g.TypeCode == 72).Select(g => g.Value.Trim()).ToArray();

        private static string Record(DxfMText mtext) =>
            string.Join("|", mtext.Item.Groups.Select(g => g.TypeCode + "=" + g.Value));

        [Fact]
        public void AnMTextWithNoGroup72_IsReadByStyle_AsAutoCADReadsIt()
        {
            var mtext = new DxfMText();

            Assert.Empty(Values72(mtext));
            Assert.Equal(DxfFlowDirection.ByStyle, mtext.FlowDirection);
        }

        [Fact]
        public void LeftToRightSetOnAnMTextWithNoGroup72_IsWritten()
        {
            // AutoCAD writes 72 1 on the MTEXT of a LEADER; the record had none and was read as 5.
            var mtext = new DxfMText();

            mtext.FlowDirection = DxfFlowDirection.LeftToRight;

            Assert.Equal(new[] { "1" }, Values72(mtext));
            Assert.Equal(DxfFlowDirection.LeftToRight, mtext.FlowDirection);
        }

        [Fact]
        public void ByStyleSetOnAnMTextWithNoGroup72_WritesNothing()
        {
            var mtext = new DxfMText();
            string before = Record(mtext);

            mtext.FlowDirection = DxfFlowDirection.ByStyle;

            Assert.Equal(before, Record(mtext));
            Assert.Empty(Values72(mtext));
        }

        [Fact]
        public void LeftToRightSetTwice_WritesTheGroupOnce_AndLeavesItAlone()
        {
            var mtext = new DxfMText();
            mtext.FlowDirection = DxfFlowDirection.LeftToRight;
            string before = Record(mtext);

            mtext.FlowDirection = DxfFlowDirection.LeftToRight;

            Assert.Equal(before, Record(mtext));
        }

        [Fact]
        public void ADirectionSetAfterTheGroupIsWritten_ChangesIt()
        {
            var mtext = new DxfMText();
            mtext.FlowDirection = DxfFlowDirection.LeftToRight;

            mtext.FlowDirection = DxfFlowDirection.ByStyle;

            Assert.Equal(new[] { "5" }, Values72(mtext));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void TheDirectionOfAnMTextWithoutTheGroup_AndOfOneWithLeftToRight_SurvivesADwg(string version)
        {
            // The DWG writer gave a missing group 72 the value 1 where AutoCAD reads it as 5: an MTEXT set to ByStyle, which
            // writes no group, came back left to right.
            var db = new DxfDatabase(version);
            var byStyle = new DxfMText { Contents = "by style", TextHeight = 2.5 };
            var leftToRight = new DxfMText { Contents = "left to right", TextHeight = 2.5 };
            db.ModelSpace.AppendEntity(byStyle);
            db.ModelSpace.AppendEntity(leftToRight);
            byStyle.FlowDirection = DxfFlowDirection.ByStyle;
            leftToRight.FlowDirection = DxfFlowDirection.LeftToRight;
            Assert.Empty(Values72(byStyle));

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfDatabase after = DwgReader.Open(stream);

            Dictionary<string, DxfMText> read = after.ModelSpace.OfType<DxfMText>().ToDictionary(m => m.Text);
            Assert.Equal(DxfFlowDirection.ByStyle, read["by style"].FlowDirection);
            Assert.Equal(DxfFlowDirection.LeftToRight, read["left to right"].FlowDirection);
        }

        [Fact]
        public void ADirectionOutOfRangeSetOnAnMTextWithoutTheGroup_IsRefused()
        {
            var mtext = new DxfMText();

            Assert.Throws<System.ArgumentOutOfRangeException>(() => mtext.FlowDirection = (DxfFlowDirection)7);
            Assert.Empty(Values72(mtext));
        }
    }
}
