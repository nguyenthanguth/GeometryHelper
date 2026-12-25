using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A table made in code in a drawing with no table style. AutoCAD 2021 reading such a table in a DWG, which named no style,
    /// failed with an access violation in <c>entget</c>; the drawing is given Standard, as AutoCAD's has one.
    /// </summary>
    public class DwgTableOfNoStyleTests
    {
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void ATableMadeInADrawingWithNoStyle_NamesStandardInItsDwg(string version)
        {
            var db = new DxfDatabase(version);
            Assert.Null(db.TableStyleDictionary);
            var table = new DxfTable(GeoPoint3.Origin, 3, 2, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfTable read = DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single();

            Assert.Equal("Standard", table.TableStyleName);
            Assert.Equal("Standard", read.TableStyleName);
        }

        [Fact]
        public void ACurrentStyleTheDrawingLacks_GivesWayToStandard()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("GH_SCHEDULE", new DxfTableStyle());
            db.SetHeader("$CTABLESTYLE", new DxfTypedValue(2, "Gone"));
            var table = new DxfTable(GeoPoint3.Origin, 3, 2, 9.0, 30.0);

            db.ModelSpace.AppendEntity(table);

            Assert.Equal("Standard", table.TableStyleName);
            Assert.True(db.TableStyleDictionary.Contains("GH_SCHEDULE"));
        }

        // A DXF may hold a table of no style; its DWG names Standard, and the drawing it is saved from is not changed.
        [Fact]
        public void ATableOfADxfThatNamesNoStyle_NamesStandardInItsDwgAlone()
        {
            var made = new DxfDatabase("AC1032");
            made.ModelSpace.AppendEntity(new DxfTable(GeoPoint3.Origin, 3, 2, 9.0, 30.0));
            string handle = made.TableStyleDictionary["Standard"].Handle;
            string text = made.ToText().Replace("\n342\n" + handle + "\n", "\n");
            DxfDatabase db = DxfDatabase.Parse(text);
            db.NamedObjectsDictionary.Remove("ACAD_TABLESTYLE");
            Assert.Null(db.ModelSpace.OfType<DxfTable>().Single().TableStyleName);
            string before = db.ToText();

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, "AC1032");
            stream.Position = 0;

            Assert.Equal("Standard", DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single().TableStyleName);
            Assert.Equal(before, db.ToText());
        }
    }
}
