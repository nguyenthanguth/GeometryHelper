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

        [Theory]
        [InlineData("plan.dwg.")]
        [InlineData("plan.dwg ")]
        public void ANameWindowsTakesForADwg_IsGivenADwg(string name)
        {
            OneLine("AC1032").Save(Path.Combine(_folder, name));

            Assert.Equal("AC1032", Start(Path.Combine(_folder, "plan.dwg")));
        }

        [Theory]
        [InlineData("plan.dwg.dxf")]
        [InlineData("plan")]
        public void ADwgInTheMiddleOfANameOrNoneAtAll_IsADxf(string name)
        {
            OneLine("AC1032").Save(Path.Combine(_folder, name));

            Assert.StartsWith("  0\n", Start(Path.Combine(_folder, name), 4), StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("plan.dwg")]
        [InlineData("plan.dxf")]
        public void AWriteThatFailsHalfWay_LeavesTheFileThereAsItWas(string name)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllText(path, "as it was");

            Assert.Throws<IOException>(() => DxfDatabase.WriteWhole(path, stream =>
                {
                    stream.Write(new byte[100000], 0, 100000);
                    throw new IOException("The disk is full.");
                }));

            Assert.Equal("as it was", File.ReadAllText(path));
            Assert.Single(Directory.GetFiles(_folder));
        }

        [Theory]
        [InlineData("plan.dwg")]
        [InlineData("plan.dxf")]
        public void AFileHeldByAProgramThatLetsItBeWritten_IsWritten_AndNothingIsLeftBesideIt(string name)
        {
            string path = Path.Combine(_folder, name);
            OneLine("AC1032").Save(Path.Combine(_folder, "free-" + name));
            byte[] whole = File.ReadAllBytes(Path.Combine(_folder, "free-" + name));
            File.WriteAllText(path, new string('x', 200000));

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                OneLine("AC1032").Save(path);
            }

            Assert.Equal(whole.Length, new FileInfo(path).Length);
            Assert.Equal(2, Directory.GetFiles(_folder).Length);
        }

        [Theory]
        [InlineData("plan.dwg")]
        [InlineData("plan.dxf")]
        public void AFileThatCannotBeWritten_StaysAsItWas_AndNothingIsLeftBesideIt(string name)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllText(path, "as it was");

            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.ThrowsAny<IOException>(() => OneLine("AC1032").Save(path));
                Assert.ThrowsAny<IOException>(() => OneLine("AC1032").Save(path, "AC1024"));
            }

            File.SetAttributes(path, FileAttributes.ReadOnly);

            try
            {
                Assert.Throws<UnauthorizedAccessException>(() => OneLine("AC1032").Save(path));
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }

            Assert.Equal("as it was", File.ReadAllText(path));
            Assert.Single(Directory.GetFiles(_folder));
            Assert.Throws<DirectoryNotFoundException>(() =>
                OneLine("AC1032").Save(Path.Combine(_folder, "none", name))
            );
        }

        [Fact]
        public void ADwgOpenedAsADxf_SaysWhichReaderToUse()
        {
            string path = Path.Combine(_folder, "plan.dwg");
            OneLine("AC1032").Save(path);

            var refused = Assert.Throws<FormatException>(() => DxfDatabase.Open(path));

            Assert.Contains("DwgReader", refused.Message, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        public void APaperViewportOfADrawingMadeInCode_IsSavedWithTheViewportOfItsSheetAhead(string version)
        {
            // AutoCAD 2021 audits one error in a layout of a DXF that has viewports and no viewport 1.
            DxfDatabase db = OneLine("AC1032");
            var viewport = new DxfViewport
            {
                CenterPoint = new GeoPoint3(100, 100, 0),
                Width = 150,
                Height = 100,
            };
            db.PaperSpace.AppendEntity(viewport);
            viewport.On = true;
            string path = Path.Combine(_folder, "plan.dxf");

            db.Save(path, version);

            Assert.Single(db.PaperSpace);
            DxfViewport[] saved = DxfDatabase.Open(path).PaperSpace.OfType<DxfViewport>().ToArray();
            Assert.Equal(new[] { 1, 2 }, saved.Select(v => v.Number));
            Assert.Equal(150, saved[1].Width);
        }

        [Theory]
        [InlineData("plan.dxf")]
        [InlineData("plan.dwg")]
        public void ADrawingMadeInCode_TakesAMultileader_AndIsGivenTheStyleStandard(string name)
        {
            DxfDatabase db = OneLine("AC1032");
            var leader = new DxfMLeader();
            db.ModelSpace.AppendEntity(leader);
            string path = Path.Combine(_folder, name);

            db.Save(path);

            Assert.Equal("Standard", leader.MLeaderStyle);
            DxfDatabase again = name.EndsWith(".dwg", StringComparison.Ordinal)
                ? DwgReader.Open(path)
                : DxfDatabase.Open(path);
            Assert.Equal("Standard", Assert.Single(again.ModelSpace.OfType<DxfMLeader>()).MLeaderStyle);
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
