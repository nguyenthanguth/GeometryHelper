using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A spline fitted over the square roots of the chords (70 1096) or one step for each (1160). AutoCAD 2021 writes one to a
    /// DXF with its control points and knots and no fit points, and reads it back as fitted so; given the fit points in a DXF
    /// it fits them anew over the chord lengths, another curve.
    /// </summary>
    public class DxfSplineKindTests
    {
        [Theory]
        [InlineData(1096)]
        [InlineData(1160)]
        public void ReadFromADxfWithoutFitPoints_TheKindOfItsParametersStays(int flags)
        {
            var spline = Saved(Drawing(flags, false));

            Assert.Equal(flags.ToString(), spline.Single(g => g.Code == 70).Value);
            Assert.Equal(4, spline.Count(g => g.Code == 10));
        }

        [Theory]
        [InlineData(1096)]
        [InlineData(1160)]
        public void ThatHoldsItsFitPoints_IsWrittenToADxfWithoutThem(int flags)
        {
            var spline = Saved(Drawing(flags, true));

            Assert.Equal(flags.ToString(), spline.Single(g => g.Code == 70).Value);
            Assert.Equal("0", spline.Single(g => g.Code == 74).Value);
            Assert.DoesNotContain(spline, g => g.Code == 11 || g.Code == 12 || g.Code == 13);
            Assert.Equal(4, spline.Count(g => g.Code == 10));
        }

        [Fact]
        public void OfChordLengths_KeepsItsFitPointsInADxf()
        {
            var spline = Saved(Drawing(1064, true));

            Assert.Equal(2, spline.Count(g => g.Code == 11));
        }

        // The groups of the SPLINE of the drawing as a save writes it.
        private static List<(int Code, string Value)> Saved(string text)
        {
            var stream = new MemoryStream();
            DxfDatabase.Parse(text).Save(stream, "AC1032");
            string[] lines = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r", string.Empty).Split('\n');
            var found = new List<(int, string)>();
            bool inside = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0")
                {
                    inside = lines[i + 1] == "SPLINE";
                }

                if (inside)
                {
                    found.Add((int.Parse(lines[i].Trim()), lines[i + 1].Trim()));
                }
            }

            return found;
        }

        // A cubic of one span from (0, 0) to (30, 0), with the two fit points at its ends where it holds them.
        private static string Drawing(int flags, bool fit)
        {
            var groups = new List<string>
            {
                "0",
                "SECTION",
                "2",
                "HEADER",
                "9",
                "$ACADVER",
                "1",
                "AC1032",
                "0",
                "ENDSEC",
            };
            groups.AddRange(new[] { "0", "SECTION", "2", "ENTITIES", "0", "SPLINE", "5", "A1" });
            groups.AddRange(new[] { "100", "AcDbEntity", "8", "0", "100", "AcDbSpline" });
            groups.AddRange(new[] { "70", flags.ToString(), "71", "3", "72", "8", "73", "4", "74", fit ? "2" : "0" });

            foreach (string knot in new[] { "0", "0", "0", "0", "30", "30", "30", "30" })
            {
                groups.AddRange(new[] { "40", knot });
            }

            foreach (
                string[] point in new[]
                {
                    new[] { "0", "0" },
                    new[] { "10", "20" },
                    new[] { "20", "20" },
                    new[] { "30", "0" },
                }
            )
            {
                groups.AddRange(new[] { "10", point[0], "20", point[1], "30", "0" });
            }

            if (fit)
            {
                groups.AddRange(new[] { "11", "0", "21", "0", "31", "0", "11", "30", "21", "0", "31", "0" });
            }

            groups.AddRange(new[] { "0", "ENDSEC", "0", "EOF" });
            return string.Join("\n", groups) + "\n";
        }
    }
}
