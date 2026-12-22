using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Records of a table copied from another drawing by their names. Each name read every record of both tables, so that
    /// 2 000 dimension styles took 15 s and 2 000 layers 6 s under .NET Framework 4.8; the records of each are now read by
    /// name once, and they take 0.04 s and 0.23 s.
    /// </summary>
    public class DxfCopyTableRecordsTests
    {
        private static DxfDatabase Source(int count)
        {
            var database = new DxfDatabase("AC1027");

            for (int i = 0; i < count; i++)
            {
                database.LayerTable.Add(new DxfLayerTableRecord { Name = Name("Layer", i) });
                var style = database.GetDimstyleData();
                style.Name = Name("Style", i);
                style.Dimtxt = 3 + i;
                database.DimStyleTable.Add(style);
            }

            return DxfDatabase.Parse(database.ToText());
        }

        private static string Name(string kind, int i) => kind + i.ToString(CultureInfo.InvariantCulture);

        private static List<DxfDimStyleTableRecord> Styles(DxfDatabase database) =>
            database.DimStyleTable.Cast<DxfDimStyleTableRecord>().ToList();

        [Fact]
        public void NamesInAnyCaseAndTwice_CopyTheFirstRecordOfTheNameOnce_InTheOrderAsked()
        {
            // The source has two styles named Style1, the second written as style1, of another text height.
            string text = Source(4).ToText().Replace("\r", string.Empty).Replace("\nStyle2\n", "\nstyle1\n");
            DxfDatabase source = DxfDatabase.Parse(text);
            var target = new DxfDatabase("AC1027");
            int had = Styles(target).Count;

            target.File.CopyTableRecords(
                source.File,
                "DIMSTYLE",
                new List<string> { "STYLE3", "style1", "Style1", " Style0", "Nothing", "Standard", "Style0" }
            );

            // " Style0" is no name of the source, and Standard is in the target already.
            List<DxfDimStyleTableRecord> copied = Styles(target).Skip(had).ToList();
            Assert.Equal(new[] { "Style3", "Style1", "Style0" }, copied.Select(x => x.Name));
            Assert.Equal(new[] { 6.0, 4.0, 3.0 }, copied.Select(x => x.Dimtxt));

            // A second call finds what the first added, and adds nothing.
            target.File.CopyTableRecords(source.File, "DIMSTYLE", new List<string> { "style3", "STYLE1" });
            Assert.Equal(had + 3, Styles(target).Count);
        }

        [Theory]
        [InlineData("DIMSTYLE", "Style")]
        [InlineData("LAYER", "Layer")]
        public void TwoThousandRecordsOfATable_CopyInUnderTwoSeconds(string table, string kind)
        {
            DxfDatabase source = Source(2000);
            var target = new DxfDatabase("AC1027");
            List<string> names = Enumerable.Range(0, 2000).Select(i => Name(kind, i)).ToList();
            var watch = Stopwatch.StartNew();

            target.File.CopyTableRecords(source.File, table, names);

            watch.Stop();
            Assert.True(
                watch.Elapsed.TotalSeconds < 2.0,
                "2 000 records took " + watch.Elapsed.TotalSeconds.ToString(CultureInfo.InvariantCulture) + " s."
            );
            List<string> copied =
                table == "LAYER"
                    ? target.LayerTable.Cast<DxfLayerTableRecord>().Select(x => x.Name).ToList()
                    : Styles(target).Select(x => x.Name).ToList();
            Assert.Equal(names, copied.Skip(copied.Count - 2000));
        }

        [Fact]
        public void HandlesListedTogether_AreTheHeadListingThemOneByOneWrote()
        {
            DxfDatabase one = Source(4);
            DxfDatabase all = DxfDatabase.Parse(one.ToText());
            var handles = new List<string> { "1A", null, "2B", "1A" };

            foreach (string handle in handles)
            {
                DxfDimStyleTable.ListHandle(one.File, handle, true);
            }

            DxfDimStyleTable.ListHandles(all.File, handles, true);
            Assert.Contains(
                "340\n1A\n340\n2B\n340\n1A",
                all.ToText().Replace("\r", string.Empty).Replace(" ", string.Empty)
            );
            Assert.Equal(one.ToText(), all.ToText());

            foreach (string handle in handles)
            {
                DxfDimStyleTable.ListHandle(one.File, handle, false);
            }

            DxfDimStyleTable.ListHandles(all.File, handles, false);
            Assert.Equal(one.ToText(), all.ToText());
        }
    }
}
