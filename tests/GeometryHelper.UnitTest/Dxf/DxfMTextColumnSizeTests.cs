using System;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The width, height and box of an MTEXT in columns, against AutoCAD 2021's of the same drawing (accoreconsole).</summary>
    public class DxfMTextColumnSizeTests
    {
        private const string Words = "one two three four five six";

        private static DxfMText Added(DxfDatabase db, string words, double height)
        {
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            var text = new DxfMText
            {
                Contents = words,
                Location = new GeoPoint3(100, 200, 0),
                TextHeight = 10,
            };
            db.ModelSpace.AppendEntity(text);
            text.Height = height;
            return text;
        }

        private static void Has(DxfMText text, double width, double height)
        {
            Assert.InRange(text.ActualWidth, width - 0.001, width + 0.001);
            Assert.InRange(text.ActualHeight, height - 0.001, height + 0.001);
        }

        [Theory]
        [InlineData(Words, 40, 2, 65, 60.5048)]
        // A column of no height takes one line, the last all the rest.
        [InlineData(Words, 0, 2, 65, 77.1714)]
        // One column is as wide as its words.
        [InlineData(Words, 40, 1, 31.0164, 93.8381)]
        [InlineData(Words, 45, 3, 100, 43.8381)]
        // A column break ends a column, but in the last one.
        [InlineData("one\\Ntwo three\\Nfour five six", 60, 2, 65, 77.1714)]
        // An empty paragraph is a line of its column.
        [InlineData("gg\\P\\Pgg gg gg", 30, 3, 100, 29.6066)]
        public void AnMTextInStaticColumns_IsAsWideAsItsColumnsAndAsHighAsTheHighest(
            string words,
            double height,
            int count,
            double width,
            double high
        )
        {
            var db = new DxfDatabase("AC1032");

            DxfMText text = Added(db, words, height);
            text.SetStaticColumns(30, 5, count);
            Has(text, width, high);
        }

        [Theory]
        [InlineData(Words, 40, 100, 27.0009)]
        // All in one column.
        [InlineData(Words, 200, 31.0164, 93.8381)]
        [InlineData("one\\Ntwo three\\Nfour five six", 60, 100, 43.8381)]
        public void AnMTextInDynamicColumnsOfOneHeight_IsAsWideAsTheColumnsItsWordsFill(
            string words,
            double height,
            double width,
            double high
        )
        {
            var db = new DxfDatabase("AC1032");

            DxfMText text = Added(db, words, height);
            text.SetDynamicColumns(30, 5, true);
            Has(text, width, high);
        }

        [Theory]
        // After the columns given, one more takes the rest.
        [InlineData(30, 50, 100, 43.8381)]
        // A column of no height takes all.
        [InlineData(0, 30, 31.0164, 93.8381)]
        public void AnMTextInDynamicColumnsOfTheirOwnHeights_FillsEachToItsOwn(
            double first,
            double second,
            double width,
            double high
        )
        {
            var db = new DxfDatabase("AC1032");

            DxfMText text = Added(db, Words, 30);
            text.SetDynamicColumns(30, 5, false);
            text.ColumnCount = 2;
            text.SetColumnHeight(0, first);
            text.SetColumnHeight(1, second);
            Has(text, width, high);
        }

        [Theory]
        // In one column the empty paragraph at the end is no line, in more it is one, and can begin a column itself.
        [InlineData("s", "aa bb cc dd\\P", 100, 30, 14.4407, 60.1637)]
        [InlineData("s", "aa bb cc dd\\P\\P\\P", 100, 30, 65, 93.3333)]
        [InlineData("s", "aa bb cc\\P", 45, 30, 65, 43.497)]
        // A column break at the end begins a column.
        [InlineData("s", "aa bb cc dd\\N", 100, 30, 65, 60.1637)]
        [InlineData("m", "aa bb\\N", 30, 20, 100, 10.1637)]
        [InlineData("2", "aa bb cc dd ee\\P", 25, 0, 65, 76.6667)]
        [InlineData("2", "aa\\N\\N", 100, 0, 65, 26.6667)]
        public void TheEndOfTheWords_CountsInColumnsAsAutoCadCountsIt(
            string kind,
            string words,
            double height,
            double first,
            double width,
            double high
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfMText text = Added(db, words, height);

            if (kind == "2")
            {
                text.SetStaticColumns(30, 5, 2);
            }
            else
            {
                text.SetDynamicColumns(30, 5, kind == "s");

                if (kind == "m")
                {
                    text.ColumnCount = 2;
                    text.SetColumnHeight(0, first);
                    text.SetColumnHeight(1, 40);
                }
            }

            Has(text, width, high);
        }

        [Fact]
        public void TheBoxOfAColumnedMText_HoldsItsColumns()
        {
            var db = new DxfDatabase("AC1032");

            DxfMText text = Added(db, Words, 40);
            text.SetStaticColumns(30, 5, 2);
            GeoAabb3 box = text.GeometricExtents;
            Assert.InRange(box.Min.X, 99.999, 100.001);
            Assert.InRange(box.Max.X, 164.999, 165.001);
            Assert.InRange(box.Max.Y, 199.999, 200.001);
            Assert.InRange(box.Min.Y, 139.494, 139.496);
        }

        // AutoCAD holds columns by the highest of them, not by the height they are given: its extents of each reach 2.9 beyond.
        [Theory]
        [InlineData(40, DxfAttachmentPoint.BottomLeft, 200, 260.505)]
        [InlineData(40, DxfAttachmentPoint.MiddleLeft, 169.748, 230.252)]
        [InlineData(200, DxfAttachmentPoint.BottomLeft, 200, 293.838)]
        public void TheBoxOfAColumnedMText_IsHeldByItsHighestColumn(
            double height,
            DxfAttachmentPoint attachment,
            double bottom,
            double top
        )
        {
            var db = new DxfDatabase("AC1032");

            DxfMText text = Added(db, Words, height);
            text.SetStaticColumns(30, 5, 2);
            text.Attachment = attachment;
            GeoAabb3 box = text.GeometricExtents;
            Assert.InRange(box.Min.Y, bottom - 0.001, bottom + 0.001);
            Assert.InRange(box.Max.Y, top - 0.001, top + 0.001);
        }

        [Fact]
        public void WithNoFont_AColumnedMTextGivesTheWidthItsFileGives()
        {
            var db = new DxfDatabase("AC1032");

            var text = new DxfMText { Contents = Words, TextHeight = 10 };
            db.ModelSpace.AppendEntity(text);
            text.SetStaticColumns(30, 5, 2);
            Assert.Equal(65.0, text.ActualWidth);
        }
    }
}
