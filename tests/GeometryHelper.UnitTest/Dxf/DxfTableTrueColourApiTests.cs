using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The true colours and colours of books of a table's cells and lines and of its style's kinds of row, read and set through
    /// the API and drawn by <c>RecomputeTableBlock</c>, as AutoCAD 2021 writes and draws those set by its own setters.
    /// </summary>
    public class DxfTableTrueColourApiTests
    {
        private static readonly DxfColor Ink = DxfColor.FromRgb(10, 120, 130);
        private static readonly DxfColor Fill = DxfColor.FromRgb(200, 30, 90);
        private static readonly DxfColor Edge = DxfColor.FromRgb(40, 50, 60);
        private static readonly DxfColor Row = DxfColor.FromRgb(44, 55, 66);
        private static readonly DxfColor Book = DxfColor.OfRgb(205 << 16 | 186 << 8 | 136, "RAL CLASSIC$RAL 1000");

        private static DxfDatabase Database(string version)
        {
            var db = new DxfDatabase(version);
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            var table = new DxfTable(GeoPoint3.Origin, 4, 3, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);

            for (int r = 0; r < 4; r++)
            {
                for (int c = 0; c < 3; c++)
                {
                    table.SetTextString(r, c, "r" + r + "c" + c);
                }
            }

            return db;
        }

        private static DxfTable Table(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Single();

        private static DxfDatabase Read(DxfDatabase db, string way)
        {
            if (way == "dxf")
            {
                return DxfDatabase.Parse(db.ToText());
            }

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, db.Version);
            return DxfDatabase.Open(new MemoryStream(DwgReader.ToDxf(stream.ToArray())));
        }

        private static void Colour(DxfTable table)
        {
            table.SetContentColor(2, 0, Ink);
            table.SetContentColor(3, 1, Book);
            table.SetBackgroundColor(2, 1, Fill);
            table.SetGridColor(3, 0, DxfGridLineType.HorizontalBottom, Edge);
            table.SetGridColor(Row, DxfGridLineType.VerticalLeft, DxfRowType.DataRow);
        }

        [Theory]
        [InlineData("AC1018", "dxf")]
        [InlineData("AC1021", "dxf")]
        [InlineData("AC1021", "dwg")]
        [InlineData("AC1024", "dwg")]
        [InlineData("AC1032", "dxf")]
        [InlineData("AC1032", "dwg")]
        public void TheTrueColoursSetOfCellsAndLines_AreReadBack(string version, string way)
        {
            DxfDatabase db = Database(version);
            Colour(Table(db));

            foreach (DxfDatabase read in new[] { db, Read(db, way) })
            {
                DxfTable table = Table(read);
                Assert.Equal(Ink, table.ContentColor(2, 0));
                Assert.Equal(Book, table.ContentColor(3, 1));
                Assert.Equal(Fill, table.BackgroundColor(2, 1));
                Assert.Equal(Edge, table.GetGridColor(3, 0, DxfGridLineType.HorizontalBottom));
                Assert.Equal(Row, table.GridColor(DxfGridLineType.VerticalLeft, DxfRowType.DataRow));
            }
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void TheTableIsDrawn_InItsTrueColours(string version)
        {
            DxfDatabase db = Database(version);
            Colour(Table(db));

            Table(db).RecomputeTableBlock();

            List<DxfEntity> drawn = Table(db).BlockTableRecord.ToList();
            List<DxfColor> words = drawn.OfType<DxfMText>().Select(m => m.Color).ToList();
            Assert.Contains(Ink, words);
            Assert.Contains(Book, words);
            Assert.Contains(Fill, drawn.OfType<DxfSolid>().Select(s => s.Color));
            List<DxfColor> lines = drawn.OfType<DxfLine>().Select(l => l.Color).ToList();
            Assert.Contains(Edge, lines);
            Assert.Contains(Row, lines);
        }

        [Theory]
        [InlineData("AC1021", "dxf")]
        [InlineData("AC1032", "dxf")]
        [InlineData("AC1032", "dwg")]
        public void TheTrueColoursOfAStyle_AreSetReadAndDrawn(string version, string way)
        {
            DxfDatabase db = Database(version);
            var style = (DxfTableStyle)Table(db).TableStyle;
            style.AddCellStyle("Notes", "Data");

            style.SetColor(Ink, DxfRowType.HeaderRow);
            style.SetBackgroundColor(Fill, DxfRowType.HeaderRow);
            style.SetBackgroundColorNone(false, DxfRowType.HeaderRow);
            style.SetGridColor(Edge, DxfGridLineType.VerticalLeft, DxfRowType.HeaderRow);

            foreach (DxfDatabase read in new[] { db, Read(db, way) })
            {
                var found = (DxfTableStyle)read.TableStyleDictionary.GetAt("Standard");
                Assert.Equal(Ink, found.Color(DxfRowType.HeaderRow));
                Assert.Equal(Fill, found.BackgroundColor(DxfRowType.HeaderRow));
                Assert.Equal(Edge, found.GridColor(DxfGridLineType.VerticalLeft, DxfRowType.HeaderRow));
                DxfCellStyleLook look = found.GetCellStyleLook("_HEADER");
                Assert.Equal(Ink, look.ContentColor);
                Assert.Equal(Fill, look.BackgroundColor);
            }

            Table(db).RecomputeTableBlock();

            List<DxfEntity> drawn = Table(db).BlockTableRecord.ToList();
            Assert.Contains(Ink, drawn.OfType<DxfMText>().Select(m => m.Color));
            Assert.Contains(Fill, drawn.OfType<DxfSolid>().Select(s => s.Color));
            Assert.Contains(Edge, drawn.OfType<DxfLine>().Select(l => l.Color));
        }

        [Fact]
        public void AnIndexSetOverATrueColour_TakesItOut()
        {
            DxfDatabase db = Database("AC1032");
            DxfTable table = Table(db);
            Colour(table);

            table.SetContentColor(3, 1, DxfColor.OfIndex(3));
            table.SetGridColor(3, 0, DxfGridLineType.HorizontalBottom, DxfColor.OfIndex(4));
            table.SetGridColor(DxfColor.OfIndex(5), DxfGridLineType.VerticalLeft, DxfRowType.DataRow);

            DxfTable read = Table(Read(db, "dxf"));
            Assert.Equal(DxfColor.OfIndex(3), read.ContentColor(3, 1));
            Assert.Equal(DxfColor.OfIndex(4), read.GetGridColor(3, 0, DxfGridLineType.HorizontalBottom));
            Assert.Equal(DxfColor.OfIndex(5), read.GridColor(DxfGridLineType.VerticalLeft, DxfRowType.DataRow));
        }

        [Fact]
        public void ADrawingOfR2000_TakesNoTrueColourOfATable()
        {
            DxfDatabase db = Database("AC1015");
            DxfTable table = Table(db);
            string was = db.ToText();

            Assert.Throws<InvalidOperationException>(() => table.SetContentColor(2, 0, Ink));
            Assert.Throws<InvalidOperationException>(() => table.SetBackgroundColor(2, 1, Fill));
            Assert.Throws<InvalidOperationException>(() =>
                table.SetGridColor(3, 0, DxfGridLineType.HorizontalBottom, Edge)
            );
            Assert.Throws<InvalidOperationException>(() =>
                table.SetGridColor(Row, DxfGridLineType.VerticalLeft, DxfRowType.DataRow)
            );
            Assert.Throws<InvalidOperationException>(() =>
                ((DxfTableStyle)table.TableStyle).SetColor(Ink, DxfRowType.HeaderRow)
            );
            Assert.Equal(was, db.ToText());
        }
    }
}
