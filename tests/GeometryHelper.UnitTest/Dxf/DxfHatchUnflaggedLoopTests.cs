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
    }
}
