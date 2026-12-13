using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A DXF before R2007 is in the code page its header names. Two letters of GBK, Shift-JIS or Big5 are valid UTF-8 by
    /// chance (全 as C8 AB and 图 as CD BC are U+022B and U+037C in UTF-8), and so is the Ø± of Windows-1252 (D8 B1 is the
    /// Arabic ر), so the bytes being UTF-8 is no word of the file's: the page is, and Windows-1252 gives way to UTF-8 only
    /// where the bytes carry more than a chance.
    /// </summary>
    public class DxfCodePageOverUtf8Tests
    {
        private static string Drawing(string page, string layer)
        {
            var db = new DxfDatabase("AC1018");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "LAYERX" });
            return db.ToText().Replace("ANSI_1252", page).Replace("LAYERX", layer);
        }

        private static string LayerOf(DxfDatabase db) =>
            db.LayerTable.Select(l => l.Name).Single(n => n.StartsWith("L", System.StringComparison.Ordinal));

        private static DxfDatabase Open(byte[] bytes) => DxfDatabase.Open(new MemoryStream(bytes));

        [Theory]
        [InlineData(936, "L\u5168\u56FE")]
        [InlineData(936, "L\u56FE")]
        [InlineData(936, "L\u4E2D\u6587")]
        [InlineData(932, "L\u30C6\u30B9\u30C8")]
        [InlineData(1252, "L\u00D8\u00B1")]
        [InlineData(1252, "L\u00D72")]
        public void ATextInTheCodePageOfItsHeader_IsReadInThatPage_WhetherOrNotItsBytesAreUtf8ByChance(
            int page,
            string layer
        )
        {
            string text = Drawing("ANSI_" + page, layer);
            byte[] bytes = Encoding.GetEncoding(page).GetBytes(text);

            DxfDatabase read = Open(bytes);

            Assert.Equal(layer, LayerOf(read));
            Assert.Equal("ANSI_" + page, read.CodePage);
        }

        [Theory]
        [InlineData(936, "L\u5168\u56FE")]
        [InlineData(936, "L\u56FE")]
        [InlineData(1252, "L\u00D8\u00B1")]
        public void ATextParsedAndSavedInItsCodePage_IsReadBackAsItWas(int page, string layer)
        {
            DxfDatabase parsed = DxfDatabase.Parse(Drawing("ANSI_" + page, layer));
            var saved = new MemoryStream();
            parsed.Save(saved);

            Assert.Equal(layer, LayerOf(Open(saved.ToArray())));
        }

        [Fact]
        public void ALetterOfWindows1252WhoseBytesAreUtf8_IsSavedAsItsEscape_NotAsBytesTheNextReaderTakesForUtf8()
        {
            // Ã¼ in Windows-1252 is C3 BC, the ü of UTF-8.
            DxfDatabase parsed = DxfDatabase.Parse(Drawing("ANSI_1252", "L\u00C3\u00BC"));
            var saved = new MemoryStream();
            parsed.Save(saved);

            Assert.Equal("L\u00C3\u00BC", LayerOf(Open(saved.ToArray())));
        }

        [Theory]
        [InlineData("ANSI_1252", "L\u00FC")]
        [InlineData("ANSI_1252", "L\u0111\u01B0\u1EDDng")]
        [InlineData("ANSI_1252", "L\u0421\u0442\u0430\u043B\u044C")]
        [InlineData("ANSI_1252", "L\u0105")]
        [InlineData("ANSI_1252", "LTh\u01B0")]
        [InlineData("ANSI_1252", "LM\u01A1")]
        [InlineData("ANSI_1252", "L\u01AFu")]
        [InlineData("ANSI_1252", "L\u01B0 \u01A1")]
        [InlineData("ANSI_1252", "L\u03A612")]
        [InlineData("ANSI_1252", "L\u03BCm")]
        [InlineData("ANSI_1252", "L\u03A9")]
        [InlineData("ANSI_1252", "L\u0394")]
        public void ATextOfWindows1252InUtf8_IsStillReadAsUtf8_WhereTheBytesAreMoreThanAChance(
            string page,
            string layer
        )
        {
            byte[] bytes = new UTF8Encoding(false).GetBytes(Drawing(page, layer));

            DxfDatabase read = Open(bytes);

            Assert.Equal(layer, LayerOf(read));
            Assert.Equal("UTF-8", read.CodePage);
        }
    }
}
