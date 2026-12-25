using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A line a cell shows, though the rows of its kind hide it, saved in a version before R2007: such a version tells of it
    /// by its lineweight, which is the one the line has, not by block.
    /// </summary>
    public class DxfTableShownWeightsTests
    {
        private static DxfTable Table(out DxfDatabase db)
        {
            db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            var table = new DxfTable(GeoPoint3.Origin, 4, 3, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            return table;
        }

        private static DxfTable Again(DxfDatabase db, string version)
        {
            string before = db.ToText();
            var stream = new MemoryStream();
            db.Save(stream, version);
            Assert.Equal(before, db.ToText());
            stream.Position = 0;
            return DxfDatabase.Open(stream).ModelSpace.OfType<DxfTable>().Single();
        }

        [Theory]
        [InlineData(false, "AC1015")]
        [InlineData(false, "AC1018")]
        [InlineData(true, "AC1015")]
        public void AShownLeftLine_KeepsTheLineweightOfItsKindOfRow(bool ofTheStyle, string version)
        {
            DxfTable table = Table(out DxfDatabase db);
            var style = (DxfTableStyle)table.TableStyle;

            if (ofTheStyle)
            {
                style.SetGridLineWeight(
                    DxfLineWeight.LineWeight050,
                    DxfGridLineType.VerticalInside,
                    DxfRowType.DataRow
                );
            }
            else
            {
                table.SetGridLineWeight(
                    DxfLineWeight.LineWeight050,
                    DxfGridLineType.VerticalInside,
                    DxfRowType.DataRow
                );
            }

            table.SetGridVisibility(false, DxfGridLineType.VerticalInside, DxfRowType.DataRow);
            table.SetGridVisibility(3, 1, DxfGridLineType.VerticalLeft, true);

            DxfTable read = Again(db, version);

            Assert.Equal(DxfLineWeight.LineWeight050, read.GetGridLineWeight(3, 1, DxfGridLineType.VerticalLeft));
        }

        [Fact]
        public void AShownLineOfNoLineweight_StaysByBlock()
        {
            DxfTable table = Table(out DxfDatabase db);
            table.SetGridVisibility(false, DxfGridLineType.VerticalInside, DxfRowType.DataRow);
            table.SetGridVisibility(3, 1, DxfGridLineType.VerticalLeft, true);

            DxfTable read = Again(db, "AC1015");

            Assert.Equal(DxfLineWeight.ByBlock, read.GetGridLineWeight(3, 1, DxfGridLineType.VerticalLeft));
        }
    }
}
