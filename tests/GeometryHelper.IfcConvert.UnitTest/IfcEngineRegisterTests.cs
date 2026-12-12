using System;
using System.IO;
using System.Linq;
using GeometryHelper.IfcConvert.Core;
using Xunit;

namespace GeometryHelper.IfcConvert.UnitTest
{
    /// <summary>
    /// <see cref="IfcEngineLoader.Register"/> in an application that has no engine beside it, as a plugin host has:
    /// the test runs in an application domain of its own, so that no earlier test has loaded the engine already and
    /// xBIM's own resolver, which looks in the application folder and the folders above it, has nothing to find.
    /// </summary>
    [Collection("IfcEngine")]
    public class IfcEngineRegisterTests
    {
        /// <summary>
        /// Runs in the other application domain and reports what it saw, as text, which crosses the boundary.
        /// </summary>
        public sealed class Visitor : MarshalByRefObject
        {
            /// <summary>
            /// Asks whether the engine loads, registers <paramref name="engineFolder"/>, asks again, and gives the
            /// answers, the reasons, and the file the engine was loaded from.
            /// </summary>
            public string[] AskThenRegisterThenAsk(string engineFolder)
            {
                bool before = IfcEngine.IsAvailable(out string beforeReason);
                if (before)
                {
                    beforeReason =
                        "it was loaded from "
                        + string.Join(
                            ";",
                            AppDomain
                                .CurrentDomain.GetAssemblies()
                                .Where(a => a.GetName().Name.StartsWith("Xbim.Geometry"))
                                .Select(a => a.Location)
                        );
                }

                IfcEngineLoader.Register(engineFolder);
                bool after = IfcEngine.IsAvailable(out string afterReason);

                string location = AppDomain
                    .CurrentDomain.GetAssemblies()
                    .Where(a =>
                        a.GetName().Name.StartsWith("Xbim.Geometry.Engine") && !a.GetName().Name.EndsWith("Interop")
                    )
                    .Select(a => a.Location)
                    .FirstOrDefault();

                return new[] { before.ToString(), beforeReason, after.ToString(), afterReason, location };
            }
        }

        private static bool IsEngine(string file) =>
            Path.GetFileName(file).StartsWith("Xbim.Geometry.Engine", StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(file).Equals("Xbim.Geometry.Engine.Interop.dll", StringComparison.OrdinalIgnoreCase);

        [Fact]
        public void WhereNoEngineIsBesideTheApplication_IsAvailableIsFalse_UntilTheFolderOfTheEngineIsRegistered()
        {
            string baseFolder = AppDomain.CurrentDomain.BaseDirectory;
            string engineFile = Environment.Is64BitProcess
                ? "Xbim.Geometry.Engine64.dll"
                : "Xbim.Geometry.Engine32.dll";

            // Outside the output folder, since xBIM looks in the folders above the application too. The folder of the
            // engine is the same for every run: the engine is a native file that stays mapped in the process, so it
            // cannot be deleted after, and a copy of it is not made again where it is there.
            string engineFolder = Path.Combine(Path.GetTempPath(), "ifc-engine-register-engine");
            Directory.CreateDirectory(engineFolder);
            string engineCopy = Path.Combine(engineFolder, engineFile);
            string engineOriginal = Path.Combine(baseFolder, engineFile);
            if (!File.Exists(engineCopy) || new FileInfo(engineCopy).Length != new FileInfo(engineOriginal).Length)
            {
                File.Copy(engineOriginal, engineCopy, true);
            }

            // An application folder with every file of the tests but the engine.
            string application = Path.Combine(
                Path.GetTempPath(),
                "ifc-engine-register-" + Guid.NewGuid().ToString("N")
            );
            Directory.CreateDirectory(application);
            foreach (string file in Directory.GetFiles(baseFolder).Where(f => !IsEngine(f)))
            {
                File.Copy(file, Path.Combine(application, Path.GetFileName(file)));
            }

            var setup = new AppDomainSetup
            {
                ApplicationBase = application,
                ConfigurationFile = Path.Combine(application, "GeometryHelper.IfcConvert.UnitTest.dll.config"),
            };
            // The engine is found in the current folder too, which for a test run is the output folder with the engine in it.
            // The assembly runs one test at a time, so changing it for the length of this one touches no other.
            string currentFolder = Directory.GetCurrentDirectory();
            Directory.SetCurrentDirectory(application);
            AppDomain domain = AppDomain.CreateDomain("EngineRegister", null, setup);
            try
            {
                var visitor = (Visitor)
                    domain.CreateInstanceFromAndUnwrap(
                        Path.Combine(application, "GeometryHelper.IfcConvert.UnitTest.dll"),
                        typeof(Visitor).FullName
                    );

                string[] seen = visitor.AskThenRegisterThenAsk(engineFolder);

                Assert.True(seen[0] == "False", "the engine loaded with none beside the application: " + seen[1]);
                Assert.Contains(engineFile, seen[1]);
                Assert.Equal("True", seen[2]);
                Assert.Empty(seen[3]);

                // The engine that answered is the copy in the registered folder, not one xBIM found by itself.
                Assert.NotNull(seen[4]);
                Assert.Equal(Path.GetFullPath(engineCopy), Path.GetFullPath(seen[4]), ignoreCase: true);
            }
            finally
            {
                Directory.SetCurrentDirectory(currentFolder);
                AppDomain.Unload(domain);
                try
                {
                    Directory.Delete(application, true);
                }
                catch { }
            }
        }
    }
}
