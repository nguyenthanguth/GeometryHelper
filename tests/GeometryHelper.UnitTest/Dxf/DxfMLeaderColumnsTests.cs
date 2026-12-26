using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The columns (groups 173, 293, 142 to 144, 294) and the mask (292, 291, 91, 141, 92) of the words a MULTILEADER keeps in
    /// its context data, as AutoCAD 2021 writes and explodes them (check g10): two static columns 30 wide with a gutter of 5 are
    /// an MTEXT 65 wide.
    /// </summary>
    public class DxfMLeaderColumnsTests
    {
        private static DxfMText Words()
        {
            var words = new DxfMText
            {
                Contents = "one two three",
                TextHeight = 4,
                Location = new GeoPoint3(20, 10, 0),
            };
            words.Height = 24;
            words.SetStaticColumns(30, 5, 2);
            return words;
        }

        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");
            var styles = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", styles);
            styles.SetAt("Standard", new DxfMLeaderStyle());
            return db;
        }

        private static DxfMLeader Made(DxfDatabase db, DxfMText words)
        {
            var leader = new DxfMLeader { MText = words };
            leader.AddLeaderLine(new GeoPoint3(0, 0, 0));
            db.ModelSpace.AppendEntity(leader);
            return leader;
        }

        private static DxfDatabase Reopened(DxfDatabase db)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, "AC1032");
                stream.Position = 0;
                return DxfDatabase.Open(stream);
            }
        }

        [Fact]
        public void StaticColumnsSet_AreReadAndExploded()
        {
            var db = Drawing();
            Made(db, Words());

            DxfMLeader leader = Reopened(db).ModelSpace.OfType<DxfMLeader>().Single();

            foreach (DxfMText words in new[] { leader.MText, leader.Explode().OfType<DxfMText>().Single() })
            {
                Assert.Equal(DxfColumnType.StaticColumns, words.ColumnType);
                Assert.Equal(2, words.ColumnCount);
                Assert.Equal(30.0, words.ColumnWidth);
                Assert.Equal(5.0, words.ColumnGutterWidth);
                Assert.Equal(65.0, words.Width);
                Assert.Equal(24.0, words.Height);
                Assert.False(words.ColumnFlowReversed);
            }
        }

        [Fact]
        public void DynamicColumnsOfTheirOwnHeights_KeepThem()
        {
            var words = new DxfMText { Contents = "one two three", TextHeight = 4 };
            words.SetDynamicColumns(30, 5, false);
            words.ColumnCount = 2;
            words.SetColumnHeight(0, 24);
            words.SetColumnHeight(1, 0);
            words.ColumnFlowReversed = true;
            var db = Drawing();
            Made(db, words);

            DxfMText read = Reopened(db).ModelSpace.OfType<DxfMLeader>().Single().MText;

            Assert.Equal(DxfColumnType.DynamicColumns, read.ColumnType);
            Assert.False(read.ColumnAutoHeight);
            Assert.True(read.ColumnFlowReversed);
            Assert.Equal(2, read.ColumnCount);
            Assert.Equal(24.0, read.GetColumnHeight(0));
            Assert.Equal(0.0, read.GetColumnHeight(1));
        }

        [Fact]
        public void TheColumnsOfOtherWords_TakeThemOut()
        {
            var db = Drawing();
            DxfMLeader leader = Made(db, Words());

            leader.MText = new DxfMText { Contents = "plain", TextHeight = 4 };

            Assert.Equal(DxfColumnType.NoColumns, leader.MText.ColumnType);
        }

        [Fact]
        public void TheWordsReadAndSetAgain_ChangeNothing()
        {
            var db = Drawing();
            DxfMText words = Words();
            words.BackgroundFill = true;
            words.BackgroundFillColor = DxfColor.OfIndex(1);
            words.BackgroundScaleFactor = 1.8;
            DxfMLeader leader = Made(db, words);
            string before = string.Join(
                "|",
                leader.Item.File.TailOf(leader.Item, 0).Select(g => g.TypeCode + " " + g.Value)
            );

            leader.MText = leader.MText;

            Assert.Equal(
                before,
                string.Join("|", leader.Item.File.TailOf(leader.Item, 0).Select(g => g.TypeCode + " " + g.Value))
            );
        }

        [Fact]
        public void AMaskSet_IsReadAndExploded()
        {
            var db = Drawing();
            var words = new DxfMText { Contents = "abc", TextHeight = 4 };
            words.BackgroundFill = true;
            words.BackgroundFillColor = DxfColor.OfIndex(1);
            words.BackgroundScaleFactor = 1.8;
            DxfMLeader leader = Made(db, words);

            foreach (DxfMText read in new[] { leader.MText, leader.Explode().OfType<DxfMText>().Single() })
            {
                Assert.True(read.BackgroundFill);
                Assert.False(read.UseBackgroundColor);
                Assert.Equal(1.8, read.BackgroundScaleFactor);
                Assert.Equal(1, read.BackgroundFillColor.ColorIndex);
            }

            leader.MText = new DxfMText { Contents = "abc", TextHeight = 4 };

            Assert.False(leader.MText.BackgroundFill);
        }
    }
}
