using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The values a table of R2000 or R2004 keeps under its round trip (ACAD_ROUNDTRIP_PRE2007_TABLE), given back to its cells
    /// on the way to R2007 and later where their words are still those the value showed, as AutoCAD 2021 gives them (check g10).
    /// </summary>
    public class DxfTableOldValuesTests
    {
        private static string Saved(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                stream.Position = 0;
                return new StreamReader(stream).ReadToEnd();
            }
        }

        private static DxfDatabase Numbers(string version)
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 4, 2, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetValue(2, 0, 12.5);
            table.SetValue(2, 1, 42);
            table.SetTextString(3, 0, "abc");
            return DxfDatabase.Parse(Saved(db, version));
        }

        private static object ValueAt(DxfDatabase db, int row, int column) =>
            db.ModelSpace.OfType<DxfTable>().Single().GetValue(row, column, 0);

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void TheNumbersOfAnOldTable_ComeBack(string version)
        {
            DxfDatabase db = DxfDatabase.Parse(Saved(Numbers(version), "AC1032"));

            Assert.Equal(12.5, ValueAt(db, 2, 0));
            Assert.Equal(42, ValueAt(db, 2, 1));
            Assert.Equal("abc", ValueAt(db, 3, 0));
        }

        [Fact]
        public void TheWordsOfACellChangedSince_StayWords()
        {
            string old = Saved(Numbers("AC1018"), "AC1018");
            int table = old.IndexOf("ACAD_TABLE", System.StringComparison.Ordinal);
            int at = old.IndexOf("12.500000", table, System.StringComparison.Ordinal);
            DxfDatabase db = DxfDatabase.Parse(old.Substring(0, at) + "99" + old.Substring(at + "12.500000".Length));

            db = DxfDatabase.Parse(Saved(db, "AC1032"));

            Assert.Equal("99", ValueAt(db, 2, 0));
            Assert.Equal(42, ValueAt(db, 2, 1));
        }
    }
}
