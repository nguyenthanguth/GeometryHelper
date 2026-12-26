using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The pattern of a HATCH with a loop that does not close and is not flagged so, as AutoCAD 2021's EXPLODE gives it:
    /// lines 10 apart over a rectangle 400 by 100.
    /// </summary>
    public class DxfHatchUnflaggedLoopTests
    {
        private static DxfHatch Hatch(DxfDatabase database = null)
        {
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternSpace = 10.0;
            (database ?? new DxfDatabase("AC1032")).ModelSpace.AppendEntity(hatch);
            return hatch;
        }

        private static GeoLine3 Line(double x1, double y1, double x2, double y2) =>
            new GeoLine3(new GeoPoint3(x1, y1, 0), new GeoPoint3(x2, y2, 0));

        private static object[] Rectangle() =>
            new object[] { Line(0, 0, 400, 0), Line(400, 0, 400, 100), Line(400, 100, 0, 100), Line(0, 100, 0, 0) };

        // The drawing saved, the loop's type (92) with NotClosed taken off it, and read again.
        private static DxfHatch WithoutTheFlag(DxfDatabase database, int type)
        {
            var saved = new MemoryStream();
            database.Save(saved);
            string text = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
            var flagged = new Regex("\n( *92)\n( *)" + type.ToString(CultureInfo.InvariantCulture) + "\n");
            Assert.Matches(flagged, text);
            text = flagged.Replace(text, "\n$1\n${2}1\n");
            var read = DxfDatabase.Open(new MemoryStream(Encoding.UTF8.GetBytes(text)));
            return read.ModelSpace.OfType<DxfHatch>().Single();
        }

        [Fact]
        public void ALineAcrossIt_FlaggedAsAClosedLoop_DoesNotCutThePattern()
        {
            var database = new DxfDatabase("AC1032");
            DxfHatch hatch = Hatch(database);
            hatch.AppendLoop(new DxfHatchLoop(DxfHatchLoopTypes.External, Rectangle()));
            // AppendLoop takes a loose line only flagged so; a file may hold one that is not.
            var flagged = DxfHatchLoopTypes.External | DxfHatchLoopTypes.NotClosed;
            hatch.AppendLoop(new DxfHatchLoop(flagged, new object[] { Line(100, 0, 100, 100) }));
            hatch = WithoutTheFlag(database, (int)flagged);

            var lines = hatch.Explode().Cast<DxfLine>().ToList();

            Assert.NotEmpty(lines);
            Assert.All(lines, l => Assert.Equal(400.0, Math.Abs(l.EndPoint.X - l.StartPoint.X), 6));
        }

        [Fact]
        public void AnOpenPolylineNotFlaggedOpen_IsNotJoinedToItsStart()
        {
            DxfHatch hatch = Hatch();
            hatch.AppendLoop(new DxfHatchLoop(DxfHatchLoopTypes.External, Rectangle()));
            hatch.AppendLoop(
                new DxfHatchLoop(
                    DxfHatchLoopTypes.External,
                    new GeoPolylineArc3(
                        new[] { new GeoPoint3(50, 10, 0), new GeoPoint3(150, 50, 0), new GeoPoint3(100, 90, 0) }
                    )
                )
            );

            var lines = hatch.Explode().Cast<DxfLine>().ToList();

            Assert.All(lines, l => Assert.Equal(400.0, Math.Abs(l.EndPoint.X - l.StartPoint.X), 6));
        }

        // Two squares 100 by 100 and 60 by 100 side by side, the drawing saved, one LINE of the first written anew in the file
        // and read again. A LINE edge is its two ends, x1 y1 x2 y2.
        private static DxfHatch Neighbours(double[] edge, double[] written)
        {
            var database = new DxfDatabase("AC1032");
            DxfHatch hatch = Hatch(database);
            hatch.AppendLoop(
                new DxfHatchLoop(
                    DxfHatchLoopTypes.External,
                    new object[]
                    {
                        Line(0, 5, 100, 5),
                        Line(100, 5, 100, 105),
                        Line(100, 105, 0, 105),
                        Line(0, 105, 0, 5),
                    }
                )
            );
            hatch.AppendLoop(
                new DxfHatchLoop(
                    DxfHatchLoopTypes.External,
                    new object[]
                    {
                        Line(100, 5, 160, 5),
                        Line(160, 5, 160, 105),
                        Line(160, 105, 100, 105),
                        Line(100, 105, 100, 5),
                    }
                )
            );
            var saved = new MemoryStream();
            database.Save(saved);
            string text = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
            var codes = new[] { 10, 20, 11, 21 };
            var found = new Regex(
                string.Concat(
                    codes.Select((c, i) => "( *" + c + "\n) *" + edge[i].ToString(CultureInfo.InvariantCulture) + "\n")
                )
            );
            Assert.Matches(found, text);
            text = found.Replace(
                text,
                m =>
                    string.Concat(
                        written.Select(
                            (v, i) => m.Groups[i + 1].Value + v.ToString(CultureInfo.InvariantCulture) + "\n"
                        )
                    ),
                1
            );
            var read = DxfDatabase.Open(new MemoryStream(Encoding.UTF8.GetBytes(text)));
            return read.ModelSpace.OfType<DxfHatch>().Single();
        }

        [Theory]
        // The right side of the first square listed backwards: its loop closes all the same.
        [InlineData(new double[] { 100, 5, 100, 105 }, new double[] { 100, 105, 100, 5 })]
        // The top of the first square stopping 2 short of its corner: the loop is loose.
        [InlineData(new double[] { 100, 105, 0, 105 }, new double[] { 100, 105, 2, 105 })]
        public void TwoLoopsSideBySide_AreCutEachByItself(double[] edge, double[] written)
        {
            var lines = Neighbours(edge, written).Explode().Cast<DxfLine>().ToList();

            // AutoCAD 2021: ten lines in each square, none running from one into the other.
            Assert.Equal(20, lines.Count);
            Assert.All(lines, l =>
                Assert.Contains(Math.Round(Math.Abs(l.EndPoint.X - l.StartPoint.X), 6), new[] { 60.0, 100.0 })
            );
        }
    }
}
