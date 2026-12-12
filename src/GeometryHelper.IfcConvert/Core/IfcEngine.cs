using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using GeometryHelper.IfcConvert.Core.Internal;

namespace GeometryHelper.IfcConvert.Core
{
    /// <summary>
    /// Reports whether the xBIM geometry engine, which every conversion to solids depends on, can be loaded.
    /// </summary>
    /// <remarks>
    /// The engine is a native, C++/CLI assembly (<c>Xbim.Geometry.Engine64.dll</c> or <c>Xbim.Geometry.Engine32.dll</c>)
    /// that sits beside the application, and it loads on .NET Framework only. Where it is missing, the products of
    /// <see cref="IfcStoreCache"/> and <c>ToIfcGeometries</c> do not throw: they come back without solids, each with a
    /// warning. Ask <see cref="IsAvailable"/> first to tell a missing engine from a model that holds no geometry.
    /// </remarks>
    public static class IfcEngine
    {
        /// <summary>
        /// Tells whether the xBIM geometry engine can be loaded in this process, and if it cannot, why not.
        /// </summary>
        /// <param name="reason">
        /// Empty when the engine loads. Otherwise the error the load ended in, the bitness of the process, the file
        /// the engine is expected in, and the folders looked for it in (the application folder and those given to
        /// <see cref="IfcEngineLoader.Register"/>) with which of them hold the file.
        /// </param>
        /// <returns>True when the engine loads.</returns>
        /// <remarks>
        /// It loads the engine for the calling thread, as the first conversion on it would, so a true answer costs
        /// the conversion nothing later, and a false one is not remembered: put the engine in place or call
        /// <see cref="IfcEngineLoader.Register"/> and ask again (measured in one process: false before the call, true
        /// after it, with the engine not beside the application). The answer for an engine that loads is true on every
        /// thread. It never throws.
        /// </remarks>
        public static bool IsAvailable(out string reason)
        {
            try
            {
                LoadEngine();
                reason = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                reason = Describe(exception);
                return false;
            }
        }

        // The engine type is touched in a method of its own, so that an xBIM assembly that cannot be loaded fails
        // here, inside the try of the caller, and not in IsAvailable itself.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LoadEngine()
        {
            _ = IfcEngineContext.CurrentEngine;
        }

        internal static string Describe(Exception exception)
        {
            // A constructor that fails comes wrapped; the cause is the inner one.
            Exception cause = exception;
            while (
                (cause is TypeInitializationException || cause is System.Reflection.TargetInvocationException)
                && cause.InnerException != null
            )
            {
                cause = cause.InnerException;
            }

            string file = IfcEngineLoader.GetEngineFileName("Xbim.Geometry.Engine", Environment.Is64BitProcess);
            string[] folders = new[] { AppDomain.CurrentDomain.BaseDirectory }
                .Concat(IfcEngineLoader.RegisteredDirectories)
                .Where(folder => !string.IsNullOrWhiteSpace(folder))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            StringBuilder text = new StringBuilder();
            text.Append("The xBIM geometry engine could not be loaded: ")
                .Append(cause.GetType().Name)
                .Append(": ")
                .Append(cause.Message.TrimEnd().TrimEnd('.'))
                .Append(". This is a ")
                .Append(Environment.Is64BitProcess ? "64" : "32")
                .Append("-bit process, so ")
                .Append(file)
                .Append(" is the file it needs; ");

            text.Append(
                string.Join(
                    ", ",
                    folders.Select(folder =>
                        folder + (File.Exists(Path.Combine(folder, file)) ? " holds it" : " does not hold it")
                    )
                )
            );
            text.Append(". Put the file beside the application or give its folder to IfcEngineLoader.Register.");
            return text.ToString();
        }
    }
}
