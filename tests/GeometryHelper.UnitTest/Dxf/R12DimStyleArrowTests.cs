using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A dimension style added to a drawing of R12 names its three arrows (5, 6 and 7), each empty where there is none:
    /// AutoCAD 2021 discards a DXF of R12 whose DIMSTYLE is without its 5.
    /// </summary>
    public sealed class R12DimStyleArrowTests
    {
        private const string R12 =
            "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n0\nENDSEC\n"
            + "0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nDIMSTYLE\n70\n0\n0\nENDTAB\n0\nENDSEC\n"
            + "0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n";

        // The groups of the dimension style Standard of a drawing as saved, "code=value" each.
        private static string[] Record(DxfDatabase database)
        {
            var saved = new MemoryStream();
            database.Save(saved);
            string[] lines = System.Text.Encoding.ASCII.GetString(saved.ToArray()).Replace("\r", "").Split('\n');
            var pairs = Enumerable
                .Range(0, lines.Length / 2)
                .Select(i => lines[2 * i].Trim() + "=" + lines[2 * i + 1])
                .ToList();
            int from = pairs.LastIndexOf("0=DIMSTYLE");
            return pairs.Skip(from + 1).TakeWhile(p => !p.StartsWith("0=")).ToArray();
        }

        [Fact]
        public void AStyleWithNoArrowOfItsOwn_HasTheThreeNamesEmpty_AfterItsTexts()
        {
            DxfDatabase database = DxfDatabase.Parse(R12);

            database.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "Standard" });

            string[] record = Record(database);
            Assert.Equal(new[] { "2=Standard", "70=0", "3=", "4=", "5=", "6=", "7=" }, record.Take(7).ToArray());
        }

        [Fact]
        public void AStyleWithAnArrow_NamesItInItsPlaceOnce()
        {
            DxfDatabase database = DxfDatabase.Parse(
                R12.Replace("2\nENTITIES", "2\nBLOCKS\n0\nENDSEC\n0\nSECTION\n2\nENTITIES")
            );
            var arrow = new DxfBlockTableRecord { Name = "ARW" };
            database.BlockTable.Add(arrow);

            database.DimStyleTable.Add(
                new DxfDimStyleTableRecord { Name = "Standard", Dimblk = database.BlockTable["ARW"] }
            );

            string[] record = Record(database);
            Assert.Equal(new[] { "5=ARW", "6=", "7=" }, record.Skip(4).Take(3).ToArray());
            Assert.Single(record, p => p.StartsWith("5="));
        }
    }
}
