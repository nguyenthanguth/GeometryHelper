using System;
using System.IO;
using System.Reflection;
using GeometryHelper.IfcConvert.Core;
using Xunit;

namespace GeometryHelper.IfcConvert.UnitTest
{
    /// <summary>
    /// <see cref="IfcEngine.IsAvailable"/> tells whether the xBIM geometry engine loads, and
    /// <see cref="IfcEngineLoader.Register"/> answers xBIM's request for <c>Xbim.Geometry.Engine</c> from a folder.
    /// </summary>
    [Collection("IfcEngine")]
    public class IfcEngineTests
    {
        [Fact]
        public void WhereTheEngineIsBesideTheTests_IsAvailable_IsTrueWithNoReason()
        {
            bool available = IfcEngine.IsAvailable(out string reason);

            Assert.True(available, reason);
            Assert.Empty(reason);
        }

        [Fact]
        public void ALoadThatFailed_IsDescribedByItsErrorTheFileNeededAndTheFoldersLookedIn()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ifc-engine-" + Guid.NewGuid().ToString("N"));
            IfcEngineLoader.Register(folder);

            string reason = IfcEngine.Describe(
                new TypeInitializationException("X", new FileLoadException("Failed to load Xbim.Geometry.Engine64.dll"))
            );

            string file = Environment.Is64BitProcess ? "Xbim.Geometry.Engine64.dll" : "Xbim.Geometry.Engine32.dll";
            Assert.Contains("FileLoadException: Failed to load Xbim.Geometry.Engine64.dll.", reason);
            Assert.Contains(file, reason);
            Assert.Contains(folder + " does not hold it", reason);
            Assert.Contains("IfcEngineLoader.Register", reason);
        }

        [Theory]
        [InlineData("Xbim.Geometry.Engine", true, "Xbim.Geometry.Engine64.dll")]
        [InlineData("Xbim.Geometry.Engine", false, "Xbim.Geometry.Engine32.dll")]
        [InlineData("Xbim.Geometry.Engine.dll", true, "Xbim.Geometry.Engine64.dll")]
        [InlineData("XBIM.GEOMETRY.ENGINE.DLL", false, "Xbim.Geometry.Engine32.dll")]
        [InlineData(
            "Xbim.Geometry.Engine, Version=5.1.0.0, Culture=neutral, PublicKeyToken=null",
            true,
            "Xbim.Geometry.Engine64.dll"
        )]
        [InlineData("Xbim.Geometry.Engine64", true, null)]
        [InlineData("Xbim.Geometry.Engine.Interop", true, null)]
        [InlineData("Xbim.Ifc", true, null)]
        [InlineData("", true, null)]
        [InlineData(null, false, null)]
        public void ARequestForTheEngine_IsMappedToTheFileOfTheBitnessOfTheProcess(
            string requested,
            bool is64BitProcess,
            string expected
        )
        {
            Assert.Equal(expected, IfcEngineLoader.GetEngineFileName(requested, is64BitProcess));
        }

        [Fact]
        public void RegisteringAFolderAgain_InAnyOtherSpelling_ChangesNothing()
        {
            string folder = Path.Combine(Path.GetTempPath(), "ifc-engine-" + Guid.NewGuid().ToString("N"));
            int before = IfcEngineLoader.RegisteredDirectories.Count;

            IfcEngineLoader.Register(folder);
            IfcEngineLoader.Register(folder + Path.DirectorySeparatorChar);
            IfcEngineLoader.Register(folder.ToUpperInvariant());
            IfcEngineLoader.Register("  " + folder + "  ");

            Assert.Equal(before + 1, IfcEngineLoader.RegisteredDirectories.Count);
        }

        [Fact]
        public void TheRootOfADrive_KeepsItsSeparator_WhereAFolderLosesItsClosingOne()
        {
            string root = Path.GetPathRoot(Path.GetTempPath());
            string folder = Path.Combine(root, "ifc-engine-" + Guid.NewGuid().ToString("N"));

            Assert.EndsWith(@"\", IfcEngineLoader.NormalizeDirectory(root));
            Assert.Equal(root, IfcEngineLoader.NormalizeDirectory(root));
            Assert.Equal(root, IfcEngineLoader.NormalizeDirectory("  " + root + "  "));
            Assert.Equal(folder, IfcEngineLoader.NormalizeDirectory(folder + @"\"));
            Assert.Equal(folder, IfcEngineLoader.NormalizeDirectory(folder + "/"));

            IfcEngineLoader.Register(root);
            Assert.Contains(root, IfcEngineLoader.RegisteredDirectories);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        public void RegisteringNoFolder_Throws(string directory)
        {
            Assert.Throws<ArgumentNullException>(() => IfcEngineLoader.Register(directory));
        }

        [Fact]
        public void ARegisteredFolder_AnswersTheRequestForTheEngineWithTheFileOfTheProcessBitness()
        {
            // The engine files sit beside the tests and earlier tests have loaded the engine, so this is the weak check:
            // that the call and the load go through. IfcEngineRegisterTests shows that the hook is what finds the engine.
            IfcEngineLoader.Register(AppDomain.CurrentDomain.BaseDirectory);

            Assembly engine = Assembly.Load("Xbim.Geometry.Engine");

            Assert.EndsWith(
                Environment.Is64BitProcess ? "Xbim.Geometry.Engine64.dll" : "Xbim.Geometry.Engine32.dll",
                engine.Location,
                StringComparison.OrdinalIgnoreCase
            );
        }
    }
}
