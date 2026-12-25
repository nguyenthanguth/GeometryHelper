using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The picture of a table drawn again (<see cref="DxfTable.RecomputeTableBlock"/>) against the one AutoCAD 2021 drew, in
    /// DWG files of R2018 it made: picture_dbl-colour and picture_dbl-inner, double lines of cells; picture_linetype,
    /// linetypes of the grid; picture_margins, margins of single cells; picture_cellstyle, the built-in cell styles of single
    /// cells and of a row; picture_styled, the double lines, linetypes and margins a table style gives; picture_rowstyles,
    /// those of a style for rows given _HEADER, _DATA and _TITLE away from their places.
    /// </summary>
    public class DwgTablePictureAsAutoCadTests
    {
        [Theory]
        [InlineData("picture_dbl-colour_AC1032")]
        [InlineData("picture_dbl-inner_AC1032")]
        [InlineData("picture_linetype_AC1032")]
        [InlineData("picture_margins_AC1032")]
        [InlineData("picture_cellstyle_AC1032")]
        [InlineData("picture_styled_AC1032")]
        [InlineData("picture_rowstyles_AC1032")]
        public void ATableDrawnAgainHasTheLinesAndWordsAutoCadDrew(string name)
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(name), false));
            DxfTable[] tables = database.ModelSpace.OfType<DxfTable>().ToArray();
            Assert.NotEmpty(tables);

            foreach (DxfTable table in tables)
            {
                List<string> drawnByAutoCad = Picture(table);

                table.RecomputeTableBlock();

                Assert.Equal(drawnByAutoCad, Picture(table));
            }
        }

        [Fact]
        public void ADxfOfADwgListsItsStyleOfACellStyleMapForRecomposing()
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("picture_styled_AC1032"), false));
            DxfTable table = database.ModelSpace.OfType<DxfTable>().Single();
            var listed = (DxfXrecord)database.NamedObjectsDictionary.GetAt("ACDB_RECOMPOSE_DATA");

            // AutoCAD 2021 reads no map of a style that is not listed: 11 lines for the 28 of picture_styled.
            Assert.Contains(listed.Data, value =>
                value.TypeCode == 330
                && string.Equals(value.Value, table.TableStyle.Handle, StringComparison.OrdinalIgnoreCase)
            );
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ADwgSavedAgainKeepsTheLinesAndMarginsOfItsTableStyle(string version)
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("picture_styled_AC1032"), false));
            List<string> drawnByAutoCad = Picture(database.ModelSpace.OfType<DxfTable>().Single());
            var saved = new MemoryStream();
            DwgWriter.Write(database, saved, version);

            DxfTable again = DwgReader
                .Open(new MemoryStream(saved.ToArray(), false))
                .ModelSpace.OfType<DxfTable>()
                .Single();
            again.RecomputeTableBlock();

            Assert.Equal(drawnByAutoCad, Picture(again));
        }

        [Fact]
        public void ATurnedWordLongerThanItsCellIsHighIsLaidAsTheLinesItBreaksInto()
        {
            var database = new DxfDatabase("AC1027");
            database.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            database.TextStyleTable["Standard"].FileName = "arial.ttf";
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 2, 10.0, 30.0);
            database.ModelSpace.AppendEntity(table);
            string[] words = { "ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFGHIJKL", "AB" };

            for (int column = 0; column < 2; column++)
            {
                table.SetTextHeight(2, column, 2.0);
                table.SetTextString(2, column, words[column]);
                table.SetTextRotation(2, column, DxfRotationAngle.Degrees090);
            }

            table.RecomputeTableBlock();

            // Turned a quarter the lines of a word stand side by side, so a word of several stands further left of the middle
            // of its column, 15 or 45, than a word of one.
            DxfMText[] drawn = table.BlockTableRecord.OfType<DxfMText>().ToArray();
            double longer = 15.0 - drawn.Single(t => t.Contents == words[0]).Location.X;
            double shorter = 45.0 - drawn.Single(t => t.Contents == words[1]).Location.X;
            Assert.True(longer > shorter + 1.0, $"{longer} {shorter}");
        }

        // Each LINE and MTEXT of the table's block as one line of text, sorted: its points to 0.0001, look and words.
        private static List<string> Picture(DxfTable table)
        {
            var parts = new List<string>();

            foreach (DxfEntity entity in table.BlockTableRecord)
            {
                if (entity is DxfLine line)
                {
                    string from = Point(line.StartPoint);
                    string to = Point(line.EndPoint);
                    bool ordered = string.CompareOrdinal(from, to) <= 0;
                    parts.Add(
                        $"LINE {(ordered ? from : to)} {(ordered ? to : from)} {line.Color.ColorIndex} "
                            + $"{(int)line.LineWeight} {line.Linetype} {line.Layer}"
                    );
                }
                else if (entity is DxfMText text)
                {
                    parts.Add(
                        $"MTEXT {Point(text.Location)} {Number(text.TextHeight)} {Number(text.Width)} "
                            + $"{(int)text.Attachment} {text.Contents}"
                    );
                }
            }

            parts.Sort(StringComparer.Ordinal);
            return parts;
        }

        private static string Point(GeoPoint3 point) => Number(point.X) + "," + Number(point.Y);

        private static string Number(double value) =>
            (Math.Round(value, 4) + 0.0).ToString(CultureInfo.InvariantCulture);
    }
}
