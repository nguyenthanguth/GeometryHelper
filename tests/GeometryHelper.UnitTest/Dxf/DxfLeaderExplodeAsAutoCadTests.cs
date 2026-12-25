using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The arrowhead and the line of an exploded LEADER and the mask of an exploded MLEADER's words, as AutoCAD 2021's
    /// EXPLODE gave them.
    /// </summary>
    public class DxfLeaderExplodeAsAutoCadTests
    {
        // A leader along X from the origin, its first segment of the length given, with an arrow of 2.5.
        private static IReadOnlyList<DxfEntity> Exploded(double first, string arrow)
        {
            var database = new DxfDatabase("AC1032");
            var leader = new DxfLeader();
            leader.AppendVertex(new GeoPoint3(0, 0, 0));
            leader.AppendVertex(new GeoPoint3(first, 0, 0));
            leader.AppendVertex(new GeoPoint3(first, 20, 0));
            database.ModelSpace.AppendEntity(leader);
            leader.Dimasz = 2.5;
            leader.Dimscale = 1.0;

            if (arrow != null)
            {
                var block = new DxfBlockTableRecord { Name = arrow };
                database.BlockTable.Add(block);
                leader.Dimldrblk = block;
            }

            return leader.Explode();
        }

        private static GeoPoint3 LineStart(IReadOnlyList<DxfEntity> parts) =>
            parts.OfType<DxfPolyline>().Single().GetPoint3dAt(0);

        // The exploded words of a multileader whose context holds the values given for its mask.
        private static DxfMText Words(string fill, string window, string colour, string scale)
        {
            var database = new DxfDatabase("AC1032");
            var styles = new DxfDBDictionary();
            database.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", styles);
            styles.SetAt("Standard", new DxfMLeaderStyle());
            var mleader = new DxfMLeader
            {
                MText = new DxfMText
                {
                    Contents = "HI",
                    Location = new GeoPoint3(30, 30, 0),
                    TextHeight = 4.0,
                },
            };
            mleader.AddLeaderLine(new GeoPoint3(10, 10, 0));
            database.ModelSpace.AppendEntity(mleader);

            var wanted = new Dictionary<int, string>
            {
                [292] = fill,
                [291] = window,
                [91] = colour,
                [141] = scale,
            };
            string[] lines = database.ToText().Replace("\r\n", "\n").Split('\n');
            int at = System.Array.IndexOf(lines, "CONTEXT_DATA{") + 1;

            for (; at + 1 < lines.Length && wanted.Count > 0; at += 2)
            {
                if (int.TryParse(lines[at].Trim(), out int code) && wanted.TryGetValue(code, out string value))
                {
                    lines[at + 1] = value;
                    wanted.Remove(code);
                }
            }

            Assert.Empty(wanted);
            DxfDatabase read = DxfDatabase.Parse(string.Join("\n", lines));
            DxfMLeader made = read.ModelSpace.OfType<DxfMLeader>().Single();
            return made.Explode().OfType<DxfMText>().Single();
        }

        [Fact]
        public void TheWordsOfAMultileader_KeepItsFill_WithItsColourAndScale()
        {
            // 91 as AutoCAD packs a colour: 0xC3000001 is colour 1 of the index, 0xC2004000 the true colour 0, 64, 0.
            DxfMText red = Words("1", "0", "-1023410175", "2.0");
            Assert.True(red.BackgroundFill);
            Assert.False(red.UseBackgroundColor);
            Assert.Equal(1, red.BackgroundFillColor.ColorIndex);
            Assert.Equal(2.0, red.BackgroundScaleFactor, 9);

            DxfMText green = Words("1", "0", "-1040171008", "1.5");
            Assert.Equal(64, green.BackgroundFillColor.Green);
            Assert.Equal(0, green.BackgroundFillColor.Red);

            DxfMText window = Words("0", "1", "-1023410175", "1.5");
            Assert.False(window.BackgroundFill);
            Assert.True(window.UseBackgroundColor);
            Assert.Null(window.BackgroundFillColor);

            DxfMText none = Words("0", "0", "-1023410175", "1.5");
            Assert.False(none.BackgroundFill);
            Assert.False(none.UseBackgroundColor);
        }

        [Theory]
        [InlineData(4.9, 1)]
        // Short of two arrows by a ten-thousandth: AutoCAD 2021 drew none at 4.999, 4.9995 and 4.9999.
        [InlineData(4.999, 1)]
        [InlineData(4.9999, 1)]
        [InlineData(5.0, 2)]
        [InlineData(10.0, 2)]
        public void AnArrowIsDrawn_OnAFirstSegmentOfTwoArrowsOrMore(double first, int kinds)
        {
            IReadOnlyList<DxfEntity> parts = Exploded(first, null);

            Assert.Equal(kinds == 2 ? 1 : 0, parts.OfType<DxfSolid>().Count());
            Assert.Equal(kinds == 2 ? 2.5 : 0.0, LineStart(parts).X, 9);
        }

        [Theory]
        [InlineData("_ArchTick", 0.0)]
        [InlineData("_Oblique", 0.0)]
        [InlineData("_DotSmall", 0.0)]
        [InlineData("_Small", 0.0)]
        [InlineData("_Integral", 0.0)]
        [InlineData("_None", 0.0)]
        [InlineData("_Dot", 2.5)]
        [InlineData("_Open", 2.5)]
        [InlineData("MYARROW", 2.5)]
        public void TheLineReachesThePoint_UnderAMarkAcrossIt(string arrow, double start)
        {
            IReadOnlyList<DxfEntity> parts = Exploded(10.0, arrow);

            Assert.Single(parts.OfType<DxfBlockReference>());
            Assert.Equal(start, LineStart(parts).X, 9);
        }
    }
}
