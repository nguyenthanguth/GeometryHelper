using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A DXF of R12 written without its sections and tables is read with them put into its bytes, as AutoCAD 2021 gives them
    /// on opening it, and everything else as it was.
    /// </summary>
    public sealed class R12CompletionTests
    {
        private const string Entities =
            "0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n10\n0\n20\n0\n11\n9\n21\n0\n0\nENDSEC\n0\nEOF\n";

        private static DxfDatabase Read(string text) =>
            DxfDatabase.Open(new MemoryStream(Encoding.ASCII.GetBytes(text)));

        private static string Text(DxfDatabase database)
        {
            var saved = new MemoryStream();
            database.Save(saved);
            return Encoding.ASCII.GetString(saved.ToArray());
        }

        [Fact]
        public void EntitiesAlone_AreGivenTheSectionsBeforeThem_AndKeptByteForByte()
        {
            DxfDatabase completed = Read(Entities).CompletedR12();

            string text = Text(completed);
            Assert.StartsWith("0\nSECTION\n2\nHEADER\n0\nENDSEC\n0\nSECTION\n2\nTABLES\n", text);
            Assert.EndsWith("0\nSECTION\n2\nBLOCKS\n0\nENDSEC\n" + Entities, text);
            Assert.Equal(
                new[] { "Standard" },
                completed.DimStyleTable.Cast<DxfDimStyleTableRecord>().Select(s => s.Name).ToArray()
            );
        }

        [Theory]
        [InlineData("AC1006")]
        [InlineData("AC1012")]
        [InlineData("AC1015")]
        public void ADrawingOfAnotherVersion_IsGivenBackAsItIs(string version)
        {
            DxfDatabase database = Read(
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\n" + version + "\n0\nENDSEC\n" + Entities
            );

            Assert.Same(database, database.CompletedR12());
        }

        [Fact]
        public void AChangeMadeSinceTheReading_IsKept()
        {
            DxfDatabase database = Read(Entities);
            ((DxfLine)database.ModelSpace.Single()).EndPoint = new GeoPoint3(7, 3, 0);

            DxfDatabase completed = database.CompletedR12();

            Assert.Equal(new GeoPoint3(7, 3, 0), ((DxfLine)completed.ModelSpace.Single()).EndPoint);
            Assert.Contains("BLOCKS", Text(completed));
        }

        [Theory]
        [InlineData("0\n")]
        [InlineData("1\n0\nDIMSTYLE\n2\nMINE\n70\n0\n40\n1\n")]
        public void ALastDimStyleTableWithoutItsEndtab_IsReadAsItIs(string table)
        {
            // The other tables are there, so that no ENDTAB is put in after the one left open.
            string others = string.Concat(
                new[] { "LTYPE", "LAYER", "STYLE", "APPID" }.Select(n => "0\nTABLE\n2\n" + n + "\n70\n0\n0\nENDTAB\n")
            );
            DxfDatabase database = Read(
                "0\nSECTION\n2\nTABLES\n" + others + "0\nTABLE\n2\nDIMSTYLE\n70\n" + table + "0\nENDSEC\n" + Entities
            );

            DxfDatabase completed = database.CompletedR12();

            Assert.False(completed.DimStyleTable.Has("Standard"));
            Assert.Single(completed.ModelSpace.OfType<DxfLine>());
        }

        [Fact]
        public void TablesPutInAfterAnOpenDimStyleTable_AreNotGivenItsStyle()
        {
            DxfDatabase completed = Read("0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nDIMSTYLE\n70\n0\n0\nENDSEC\n" + Entities)
                .CompletedR12();

            Assert.DoesNotContain("\n2\nStandard\n70\n0\n3\n", Text(completed).Replace("\r", "").Replace(" ", ""));
            Assert.False(completed.DimStyleTable.Has("Standard"));
        }

        [Fact]
        public void TheFileNames_AreKept()
        {
            string path = Path.Combine(Path.GetTempPath(), "r12-" + Guid.NewGuid().ToString("N") + ".dxf");
            File.WriteAllText(path, Entities);

            try
            {
                DxfDatabase completed = DxfDatabase.Open(path).CompletedR12();

                Assert.Equal(path, completed.Filename);
                Assert.Equal(path, completed.OriginalFileName);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Fact]
        public void AStoppedToken_StopsTheReadingAnew()
        {
            // The walk over the records looks at the token every 4 096 of them.
            string lines = string.Concat(Enumerable.Repeat("0\nLINE\n8\n0\n10\n0\n20\n0\n11\n9\n21\n0\n", 5000));
            DxfDatabase database = Read("0\nSECTION\n2\nENTITIES\n" + lines + "0\nENDSEC\n0\nEOF\n");

            Assert.ThrowsAny<OperationCanceledException>(() =>
                database.CompletedR12(new CancellationToken(canceled: true))
            );
        }
    }
}
