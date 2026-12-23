using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A field of a table cell as AutoCAD 2021 keeps it: in the extension dictionary of the MTEXT that shows the cell in the
    /// table's block, the cell's 344 naming it. Drawing the table anew gives the field, with its handle, to the new MTEXT, as
    /// AutoCAD's RecomputeTableBlock does: erased with the old MTEXT, the cell showed nothing from then on.
    /// </summary>
    public class DxfTableKeptFieldsTests
    {
        /// <summary>A table of 3 rows by 2 columns whose cell (2, 0) holds a field showing A-01, held by the cell's MTEXT.</summary>
        private static DxfDatabase Drawing()
        {
            var db = new DxfDatabase("AC1032");
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));

            if (db.TableStyleDictionary == null)
            {
                db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            }

            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 2, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetTextString(0, 0, "Sheets");
            table.SetTextString(2, 1, "Frame");
            table.SetFieldCode(2, 0, 0, "%<\\AcVar Lastsavedby>%");
            table.SetFieldValue(2, 0, "A-01");
            table.RecomputeTableBlock();

            string cell = Field(db, table);
            DxfMText words = Words(table, "A-01");
            DxfField.WriteCopy(words.FieldDictionary(true), "TEXT", (DxfField)db.GetObject(cell));
            string held = words.GetField().Handle;
            string text = db.ToText().Replace("\r\n", "\n").Replace("344\n" + cell + "\n", "344\n" + held + "\n");
            return DxfDatabase.Parse(text);
        }

        private static DxfTable Table(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Single();

        private static DxfMText Words(DxfTable table, string shown) =>
            table.BlockTableRecord.OfType<DxfMText>().Single(t => t.Contents == shown);

        private static string Field(DxfDatabase db, DxfTable table) =>
            db.ToText().Replace("\r\n", "\n").Split(new[] { "\n344\n" }, System.StringSplitOptions.None)[1].Split('\n')[
                0
            ];

        private static void AssertKept(DxfDatabase db, string field)
        {
            DxfTable table = Table(db);
            Assert.Equal(field, Field(db, table));
            Assert.Equal(field, Words(table, "A-01").GetField().Handle);
            Assert.Equal("\\AcVar Lastsavedby", table.GetFieldCode(2, 0, 0));
        }

        [Fact]
        public void TheFieldOfACellsWordsGoesToTheWordsDrawnAnew()
        {
            DxfDatabase db = Drawing();
            string field = Field(db, Table(db));
            AssertKept(db, field);

            Table(db).SetTextString(0, 0, "Sheets Z");
            Table(db).RecomputeTableBlock();
            Table(db).RecomputeTableBlock();

            AssertKept(db, field);
            AssertKept(DxfDatabase.Parse(db.ToText()), field);
        }

        private static DxfDatabase Saved(DxfDatabase db, string version, bool dwg)
        {
            using (var stream = new MemoryStream())
            {
                if (dwg)
                {
                    DwgWriter.Write(db, stream, version);
                }
                else
                {
                    db.Save(stream, version);
                }

                stream.Position = 0;
                return dwg ? DwgReader.Open(stream) : DxfDatabase.Open(stream);
            }
        }

        [Theory]
        [InlineData("AC1021", false)]
        [InlineData("AC1024", false)]
        [InlineData("AC1032", false)]
        [InlineData("AC1021", true)]
        [InlineData("AC1032", true)]
        public void ATableWithAFieldStaysATableAsItGoesFromR2000(string version, bool dwg)
        {
            DxfDatabase old = Saved(Drawing(), "AC1015", dwg);
            string field = Field(old, Table(old));

            DxfDatabase db = Saved(old, version, false);

            Assert.Single(db.ModelSpace.OfType<DxfTable>());
            AssertKept(db, field);
        }

        [Fact]
        public void TheFieldStaysWithItsCellAsARowAndAColumnGoInBeforeIt()
        {
            DxfDatabase db = Drawing();
            string field = Field(db, Table(db));

            Table(db).InsertRows(1, 10.0, 1);
            Table(db).InsertColumns(0, 30.0, 1);
            Table(db).RecomputeTableBlock();

            Assert.Equal(field, Words(Table(db), "A-01").GetField().Handle);
        }
    }
}
