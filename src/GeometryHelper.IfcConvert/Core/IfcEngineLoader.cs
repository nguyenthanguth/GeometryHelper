using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace GeometryHelper.IfcConvert.Core
{
    /// <summary>
    /// Tells xBIM where its geometry engine is, for a host that does not load this library from disk beside the
    /// engine (AutoCAD plugins and other hosts that read assemblies from memory, as Costura does).
    /// </summary>
    /// <remarks>
    /// <para>
    /// xBIM's geometry engine is a native, C++/CLI assembly that cannot be embedded: <c>Xbim.Geometry.Engine64.dll</c>
    /// for a 64-bit process and <c>Xbim.Geometry.Engine32.dll</c> for a 32-bit one come with the package and sit in the
    /// application folder. Where the host runs from a folder of its own, xBIM asks for an assembly called
    /// <c>Xbim.Geometry.Engine</c> and nothing answers. <see cref="Register"/> answers it from the folder the files
    /// were put in, taking the 64-bit or the 32-bit one by the bitness of the process.
    /// </para>
    /// <para>
    /// Call it once, before the first <see cref="IfcStoreCache"/> is opened. It touches no xBIM type, so it is safe to
    /// call first thing in the host. <see cref="IfcEngine.IsAvailable"/> says afterwards whether the engine loads.
    /// </para>
    /// </remarks>
    public static class IfcEngineLoader
    {
        private const string EngineAssemblyName = "Xbim.Geometry.Engine";

        private static readonly object Gate = new object();
        private static readonly List<string> Directories = new List<string>();
        private static bool _hooked;

        /// <summary>
        /// Lets xBIM's request for <c>Xbim.Geometry.Engine</c> (with or without <c>.dll</c>) load
        /// <c>Xbim.Geometry.Engine64.dll</c> or <c>Xbim.Geometry.Engine32.dll</c>, by the bitness of the process,
        /// from <paramref name="directory"/>.
        /// </summary>
        /// <param name="directory">
        /// The folder that holds the engine files, as a full path or one relative to the current folder at the time of
        /// the call. It is not checked to exist: a host may put the files there after registering.
        /// </param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="directory"/> is null or blank, as the path of
        /// <see cref="IfcStoreCache"/> is.</exception>
        /// <remarks>
        /// Registering a folder twice, in any spelling of its path (letter case, <c>/</c> or <c>\</c>, a closing
        /// separator), changes nothing. The root of a drive keeps its separator (<c>D:\</c>, not <c>D:</c>, which would
        /// mean the current folder of that drive). Folders registered one after another are tried in that order, and the
        /// hook is added to <see cref="AppDomain.AssemblyResolve"/> once, however many are given. It answers only for
        /// the engine's name: any other assembly is left to the runtime. A host that puts the 64-bit engine in
        /// <c>C:\Plugin\native</c> calls <c>IfcEngineLoader.Register(@"C:\Plugin\native")</c>.
        /// </remarks>
        public static void Register(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new ArgumentNullException(nameof(directory));
            }

            string full = NormalizeDirectory(directory);

            lock (Gate)
            {
                if (!Directories.Contains(full, StringComparer.OrdinalIgnoreCase))
                {
                    Directories.Add(full);
                }

                if (!_hooked)
                {
                    AppDomain.CurrentDomain.AssemblyResolve += Resolve;
                    _hooked = true;
                }
            }
        }

        /// <summary>
        /// The full path of a folder in one spelling: without a closing separator, except for a root (<c>D:\</c>,
        /// <c>\\server\share\</c>), which is nothing without it (<c>D:</c> is the current folder of drive D).
        /// </summary>
        internal static string NormalizeDirectory(string directory)
        {
            string full = Path.GetFullPath(directory.Trim());
            string root = Path.GetPathRoot(full);
            return full.Length > root.Length ? full.TrimEnd('\\', '/') : full;
        }

        /// <summary>
        /// The file that answers a request for an assembly: <c>Xbim.Geometry.Engine64.dll</c> or
        /// <c>Xbim.Geometry.Engine32.dll</c> for <c>Xbim.Geometry.Engine</c> asked for with or without <c>.dll</c> or a
        /// version and key after it, and null for any other name.
        /// </summary>
        internal static string GetEngineFileName(string requestedName, bool is64BitProcess)
        {
            if (string.IsNullOrWhiteSpace(requestedName))
            {
                return null;
            }

            // "Xbim.Geometry.Engine, Version=5.1.0.0, Culture=neutral, PublicKeyToken=null" down to its simple name.
            string name = requestedName.Split(',')[0].Trim();
            if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                name = name.Substring(0, name.Length - 4);
            }

            return string.Equals(name, EngineAssemblyName, StringComparison.OrdinalIgnoreCase)
                ? EngineAssemblyName + (is64BitProcess ? "64.dll" : "32.dll")
                : null;
        }

        /// <summary>
        /// The folders given to <see cref="Register"/>, in the order given.
        /// </summary>
        internal static IReadOnlyList<string> RegisteredDirectories
        {
            get
            {
                lock (Gate)
                {
                    return Directories.ToArray();
                }
            }
        }

        private static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            string fileName = GetEngineFileName(args.Name, Environment.Is64BitProcess);
            if (fileName == null)
            {
                return null;
            }

            foreach (string directory in RegisteredDirectories)
            {
                string path = Path.Combine(directory, fileName);
                if (File.Exists(path))
                {
                    return Assembly.LoadFrom(path);
                }
            }

            return null;
        }
    }
}
