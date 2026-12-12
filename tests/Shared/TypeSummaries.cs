using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace GeometryHelper.Tests
{
    /// <summary>
    /// Reads the XML documentation a library builds beside its DLL and finds the types that carry more than one
    /// <c>summary</c> tag, or more than one <c>remarks</c> tag. IntelliSense shows the first tag of a type, so a type
    /// with two shows the description of one of its partial files, not the description of the type.
    /// </summary>
    internal static class TypeSummaries
    {
        /// <summary>
        /// The types of a documentation file with more than one <c>summary</c>, each with the count, worst first.
        /// </summary>
        /// <param name="xmlFileName">The documentation file, such as <c>GeometryHelper.xml</c>, beside the test assembly.</param>
        /// <returns>
        /// Lines of the form <c>T:GeometryHelper.Geometry.GeoLine2 has 6 summaries</c>; empty when every type has one.
        /// </returns>
        public static IReadOnlyList<string> TypesWithSeveral(string xmlFileName)
        {
            return TypesWithSeveral(xmlFileName, "summary", "summaries");
        }

        /// <summary>
        /// The types of a documentation file with more than one <c>remarks</c>, each with the count, worst first.
        /// </summary>
        /// <param name="xmlFileName">The documentation file, such as <c>GeometryHelper.xml</c>, beside the test assembly.</param>
        /// <returns>
        /// Lines of the form <c>T:GeometryHelper.Geometry.Arc3 has 6 remarks</c>; empty when every type has at most one.
        /// </returns>
        public static IReadOnlyList<string> TypesWithSeveralRemarks(string xmlFileName)
        {
            return TypesWithSeveral(xmlFileName, "remarks", "remarks");
        }

        private static IReadOnlyList<string> TypesWithSeveral(string xmlFileName, string tag, string plural)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, xmlFileName);
            if (!File.Exists(path))
                throw new FileNotFoundException("The documentation file was not built beside the tests.", path);

            return XDocument
                .Load(path)
                .Descendants("member")
                .Where(m => ((string)m.Attribute("name")).StartsWith("T:", StringComparison.Ordinal))
                .Select(m => new { Name = (string)m.Attribute("name"), Count = m.Elements(tag).Count() })
                .Where(t => t.Count > 1)
                .OrderByDescending(t => t.Count)
                .ThenBy(t => t.Name, StringComparer.Ordinal)
                .Select(t => t.Name + " has " + t.Count + " " + plural)
                .ToList();
        }
    }
}
