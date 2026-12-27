using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    // The text style a table's TABLECONTENT names for a cell, as the cell's own is changed or taken away.
    public class DxfTableContentTextStyleTests
    {
        // A table saved with the cell (1, 0) in the style A, so that it holds a TABLECONTENT naming A, and opened again.
        private static DxfDatabase Opened(out string a, out string b)
        {
            var database = new DxfDatabase("AC1032");

            foreach (string name in new[] { "A", "B" })
            {
                database.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = name, FileName = "txt.shx" });
            }

            var table = new DxfTable(new GeoPoint3(0, 0, 0), 4, 3, 9.0, 30.0);
            database.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 0, "r1c0");
            table.SetTextStyle(1, 0, database.TextStyleTable["A"]);
            var stream = new MemoryStream();
            database.Save(stream);
            stream.Position = 0;
            DxfDatabase back = DxfDatabase.Open(stream);
            a = back.TextStyleTable["A"].Handle;
            b = back.TextStyleTable["B"].Handle;
            return back;
        }

        // The pointers (340) to a handle among the groups of the drawing's TABLECONTENT.
        private static int Named(DxfDatabase database, string handle)
        {
            string[] lines = database.ToText().Replace("\r", string.Empty).Split('\n');
            bool content = false;
            int found = 0;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0")
                {
                    content = lines[i + 1].Trim() == "TABLECONTENT";
                }
                else if (content && lines[i].Trim() == "340" && lines[i + 1].Trim() == handle)
                {
                    found++;
                }
            }

            return found;
        }

        private static DxfTable Table(DxfDatabase database) => database.ModelSpace.OfType<DxfTable>().Single();

        [Fact]
        public void AStyleSetOnACellIsTheOneItsContentNames()
        {
            DxfDatabase database = Opened(out string a, out string b);
            Assert.True(Named(database, a) > 0);

            Table(database).SetTextStyle(1, 0, database.TextStyleTable["B"]);

            Assert.Equal(0, Named(database, a));
            Assert.True(Named(database, b) > 0);
        }

        [Fact]
        public void OverridesTakenAwayFromACellLeaveNoStyleInItsContent()
        {
            DxfDatabase database = Opened(out string a, out _);

            Table(database).RemoveAllOverrides(1, 0);

            Assert.Equal(0, Named(database, a));
        }

        [Fact]
        public void OverridesClearedFromATableLeaveNoStyleInItsContent()
        {
            DxfDatabase database = Opened(out string a, out _);

            Table(database).ClearTableStyleOverrides(0);

            Assert.Equal(0, Named(database, a));
        }
    }
}
