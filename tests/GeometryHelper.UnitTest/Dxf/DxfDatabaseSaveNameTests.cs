using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What <see cref="DxfDatabase.Save(string)"/> writes to a path is what its name says: a DWG to a .dwg, a .dwt or a .dws,
    /// which AutoCAD 2021 refused (ErrorStatus 434) while it was given the text of a DXF, and a DXF to any other.
    /// </summary>
    public class DxfDatabaseSaveNameTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "gh-save-" + Guid.NewGuid().ToString("N"));

        public DxfDatabaseSaveNameTests() => Directory.CreateDirectory(_folder);

        public void Dispose() => Directory.Delete(_folder, true);

        [Theory]
        [InlineData("AC1015", "plan.dwg")]
        [InlineData("AC1024", "plan.DWG")]
        [InlineData("AC1032", "plan.dwt")]
        [InlineData("AC1027", "plan.dws")]
        public void ADrawingSavedToANameOfADwg_IsADwgOfItsOwnVersion(string version, string name)
        {
            DxfDatabase db = OneLine(version);
            string path = Path.Combine(_folder, name);

            db.Save(path);

            Assert.Equal(version, Start(path));
            Assert.Equal(path, db.Filename);
            Assert.Single(DwgReader.Open(path).ModelSpace);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ADrawingSavedInAVersionToADwg_IsADwgOfThatVersion(string version)
        {
            string path = Path.Combine(_folder, "plan.dwg");

            Assert.Empty(OneLine("AC1032").Save(path, version.ToLowerInvariant()));

            Assert.Equal(version, Start(path));
            Assert.Single(DwgReader.Open(path).ModelSpace);
        }

        [Theory]
        [InlineData("AC1009")]
        [InlineData("AC1014")]
        [InlineData("AC1500")]
        public void AVersionNoDwgIsWrittenOf_IsRefusedAsTheDwgWriterRefusesIt_AndNoFileIsMade(string version)
        {
            string path = Path.Combine(_folder, "plan.dwg");

            var refused = Assert.Throws<NotSupportedException>(() => OneLine("AC1032").Save(path, version));

            Assert.Contains("A DWG file of " + version, refused.Message, StringComparison.Ordinal);
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void ADwgOfADrawingOfR12_IsRefused_AndTheFileThereStays()
        {
            string dxf = Path.Combine(_folder, "old.dxf");
            OneLine("AC1032").Save(dxf, "AC1009");
            string path = Path.Combine(_folder, "plan.dwg");
            File.WriteAllText(path, "as it was");

            Assert.Throws<NotSupportedException>(() => DxfDatabase.Open(dxf).Save(path));

            Assert.Equal("as it was", File.ReadAllText(path));
        }

        [Fact]
        public void ADrawingSavedToAnyOtherName_IsADxf()
        {
            string path = Path.Combine(_folder, "plan.dxf");
            OneLine("AC1032").Save(path);
            string other = Path.Combine(_folder, "plan.bak");
            OneLine("AC1032").Save(other, "AC1024");

            Assert.StartsWith("  0\n", Start(path, 4), StringComparison.Ordinal);
            Assert.StartsWith("  0\n", Start(other, 4), StringComparison.Ordinal);
        }

        private static DxfDatabase OneLine(string version)
        {
            var db = new DxfDatabase(version);
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            return db;
        }

        private static string Start(string path, int length = 6) =>
            new string(File.ReadAllBytes(path).Take(length).Select(b => (char)b).ToArray()).Replace("\r", "");
    }
}
