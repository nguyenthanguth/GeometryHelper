using System;
using System.Linq;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>The DIMSTYLE table's own list in its head, 71 and its 340s, as AutoCAD 2021 keeps it.</summary>
    public class DxfDimStyleHeadListTests
    {
        [Fact]
        public void ANewDrawing_ListsItsCurrentStyleAlone()
        {
            var db = new DxfDatabase("AC1032");

            Assert.Equal(new[] { "ISO-25" }, Listed(db));
        }

        [Fact]
        public void AStyleAdded_IsListedFirst()
        {
            var db = new DxfDatabase("AC1032");

            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "MINE" });

            Assert.Equal(new[] { "MINE", "ISO-25" }, Listed(db));
        }

        [Fact]
        public void AStyleOfAKindOfDimension_PutsItsParentFirst_AndIsNotListed()
        {
            var db = new DxfDatabase("AC1032");
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "MINE" });

            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "Standard$0" });
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "mine$2" });

            Assert.Equal(new[] { "MINE", "Standard", "ISO-25" }, Listed(db));
        }

        [Fact]
        public void AStyleOfAKind_WithNoParent_IsListed()
        {
            var db = new DxfDatabase("AC1032");

            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "NONE$3" });

            Assert.Equal(new[] { "NONE$3", "ISO-25" }, Listed(db));
        }

        [Fact]
        public void AStyleRenamedKeepsItsPlace_AndOneErasedLeavesTheList()
        {
            var db = new DxfDatabase("AC1032");
            var first = new DxfDimStyleTableRecord { Name = "A" };
            var second = new DxfDimStyleTableRecord { Name = "B" };
            db.DimStyleTable.Add(first);
            db.DimStyleTable.Add(second);

            first.Name = "C";
            Assert.Equal(new[] { "B", "C", "ISO-25" }, Listed(db));

            second.Erase();
            Assert.Equal(new[] { "C", "ISO-25" }, Listed(db));
        }

        [Fact]
        public void Purge_GivesAnUnusedStandardStyleOnlyWhereItIsAsked()
        {
            var db = new DxfDatabase("AC1032");
            var standard = new DxfDBObject[] { db.DimStyleTable["Standard"] };
            var current = new DxfDBObject[] { db.DimStyleTable["ISO-25"] };

            Assert.Empty(db.Purge(standard));
            Assert.Single(db.Purge(standard, true));
            // The current style is used, as before.
            Assert.Empty(db.Purge(current, true));
        }

        /// <summary>The names of the styles the head of the DIMSTYLE table lists, in its order; 71 counts them.</summary>
        private static string[] Listed(DxfDatabase db)
        {
            string[] lines = db.ToText().Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
            int at = Array.IndexOf(lines, "AcDbDimStyleTable") + 1;
            Assert.Equal("71", lines[at].Trim());
            int count = Convert.ToInt32(lines[at + 1].Trim(), System.Globalization.CultureInfo.InvariantCulture);
            var names = new string[count];

            for (int i = 0; i < count; i++)
            {
                Assert.Equal("340", lines[at + 2 + 2 * i].Trim());
                string handle = lines[at + 3 + 2 * i].Trim();
                names[i] = db.DimStyleTable.Cast<DxfDimStyleTableRecord>().Single(s => s.Handle == handle).Name;
            }

            Assert.NotEqual("340", lines[at + 2 + 2 * count].Trim());
            return names;
        }
    }
}
