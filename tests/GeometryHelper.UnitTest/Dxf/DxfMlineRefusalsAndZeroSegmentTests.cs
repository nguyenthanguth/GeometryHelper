using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What AutoCAD 2021 takes and refuses of multiline styles and multilines: angles of 10 to 170 degrees (a DXF of an angle
    /// of 0 it discards whole, "Bad mlstyle start angle"), a style of no element, and a vertex given twice, which it keeps as
    /// a segment of no length.
    /// </summary>
    public class DxfMlineRefusalsAndZeroSegmentTests
    {
        [Theory]
        [InlineData(0.0)]
        [InlineData(5.0)]
        [InlineData(9.9)]
        [InlineData(171.0)]
        [InlineData(180.0)]
        [InlineData(270.0)]
        public void AStyleOfAnAngleAutoCADRefuses_IsRefused(double degrees)
        {
            var db = new DxfDatabase("AC1032");

            Assert.ThrowsAny<ArgumentException>(() =>
                db.AddMlineStyle("A", new DxfMlineStyleSettings { StartAngle = degrees * Math.PI / 180.0 })
            );
            Assert.ThrowsAny<ArgumentException>(() =>
                db.AddMlineStyle("B", new DxfMlineStyleSettings { EndAngle = degrees * Math.PI / 180.0 })
            );
        }

        [Theory]
        [InlineData(10.0)]
        [InlineData(90.0)]
        [InlineData(170.0)]
        public void AStyleOfAnAngleAutoCADTakes_IsAdded(double degrees)
        {
            var db = new DxfDatabase("AC1032");

            DxfMlineStyle style = db.AddMlineStyle(
                "A",
                new DxfMlineStyleSettings
                {
                    StartAngle = degrees * Math.PI / 180.0,
                    EndAngle = degrees * Math.PI / 180.0,
                }
            );

            Assert.Equal(degrees, style.StartAngle * 180.0 / Math.PI, 9);
        }

        [Fact]
        public void AStyleOfNoElement_IsAddedAndKept_AndDrawsNoMultiline()
        {
            var db = new DxfDatabase("AC1032");
            var settings = new DxfMlineStyleSettings();
            settings.Elements.Clear();

            DxfMlineStyle style = db.AddMlineStyle("EMPTY", settings);

            Assert.Empty(style.Elements);
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream, "AC1032");
                stream.Position = 0;
                Assert.Empty(((DxfMlineStyle)DwgReader.Open(stream).MLStyleDictionary.GetAt("EMPTY")).Elements);
            }

            // The builder takes no style of no element: it would draw nothing.
            Assert.Throws<ArgumentException>(() => new DxfMlineBuilder(style));
        }

        // Each case: the points, whether closed, and each vertex's direction (12) and miter (13) as AutoCAD 2021 wrote them.
        public static IEnumerable<object[]> Zero() =>
            new[]
            {
                new object[]
                {
                    "0,0 10,0 10,0 20,10",
                    false,
                    "1,0;0,1 1,0;0,1 .707,.707;-.383,.924 .707,.707;-.707,.707",
                },
                new object[]
                {
                    "0,0 0,0 10,0 20,10",
                    false,
                    "0,1;-1,0 1,0;-.707,.707 .707,.707;-.383,.924 .707,.707;-.707,.707",
                },
                new object[]
                {
                    "0,0 10,0 20,10 20,10",
                    false,
                    "1,0;0,1 .707,.707;-.383,.924 .707,.707;-.707,.707 .707,.707;-.707,.707",
                },
                new object[] { "5,5 5,5 5,5", false, "0,1;-1,0 0,1;-1,0 0,1;-1,0" },
                new object[]
                {
                    "0,0 0,0 -10,-10 0,-20",
                    false,
                    "0,1;-1,0 -.707,-.707;-.383,-.924 .707,-.707;1,0 .707,-.707;.707,.707",
                },
                new object[] { "0,0 10,0 10,0 10,0 10,10", false, "1,0;0,1 1,0;0,1 1,0;0,1 0,1;-.707,.707 0,1;-1,0" },
                new object[]
                {
                    "0,0 10,0 10,0 10,10",
                    true,
                    "1,0;.924,.383 1,0;0,1 0,1;-.707,.707 -.707,-.707;-.383,-.924",
                },
                new object[]
                {
                    "0,0 10,0 10,10 0,0",
                    true,
                    "1,0;0,1 0,1;-.707,.707 -.707,-.707;-.383,-.924 1,0;.924,.383",
                },
            };

        [Theory]
        [MemberData(nameof(Zero))]
        public void AVertexGivenTwice_IsASegmentOfNoLength_AsAutoCADWritesIt(
            string points,
            bool closed,
            string expected
        )
        {
            var db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var builder = new DxfMlineBuilder((DxfMlineStyle)db.MLStyleDictionary.GetAt("Standard"))
            {
                IsClosed = closed,
            };

            foreach (string point in points.Split(' '))
            {
                string[] xy = point.Split(',');
                builder.Points.Add(
                    new GeoPoint3(
                        double.Parse(xy[0], CultureInfo.InvariantCulture),
                        double.Parse(xy[1], CultureInfo.InvariantCulture),
                        0.0
                    )
                );
            }

            db.ModelSpace.AppendEntity(builder.Build());

            string record = Records(db.ToText()).Single(r => r.StartsWith("  0\nMLINE\n", StringComparison.Ordinal));
            string[] lines = record.Split('\n');
            var vertices = new List<string>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "12")
                {
                    vertices.Add(Pair(lines, i) + ";");
                }
                else if (lines[i].Trim() == "13")
                {
                    vertices[vertices.Count - 1] += Pair(lines, i);
                }
            }

            string[] want = expected.Split(' ');
            Assert.Equal(want.Length, vertices.Count);

            for (int v = 0; v < want.Length; v++)
            {
                double[] a = want[v]
                    .Split(',', ';')
                    .Select(t => double.Parse(t, CultureInfo.InvariantCulture))
                    .ToArray();
                double[] b = vertices[v]
                    .Split(',', ';')
                    .Select(t => double.Parse(t, CultureInfo.InvariantCulture))
                    .ToArray();

                for (int k = 0; k < a.Length; k++)
                {
                    Assert.True(Math.Abs(a[k] - b[k]) < 1E-3, "vertex " + v + ": " + vertices[v] + " for " + want[v]);
                }
            }

            Assert.DoesNotContain("NaN", record, StringComparison.Ordinal);
        }

        // Where a multiline turns straight back AutoCAD 2021 writes the miter along the segment after the vertex, along the
        // one before at the ends of a closing segment, and the offsets 0.5 over its least cosine, 5000.
        [Theory]
        [InlineData("20,0 -20,0 20,0", false, 1, "1,0 5000")]
        [InlineData("20,0 20,0 -20,0 -20,0 20,0", false, 3, "1,0 5000")]
        [InlineData("-10,10 -20,20 -20,20", true, 0, ".707,-.707 5000")]
        public void AMultilineThatTurnsStraightBack_HasTheMiterAndOffsetsOfAutoCAD(
            string points,
            bool closed,
            int turn,
            string expected
        )
        {
            var db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var builder = new DxfMlineBuilder((DxfMlineStyle)db.MLStyleDictionary.GetAt("Standard"))
            {
                IsClosed = closed,
                Justification = DxfMlineJustification.Zero,
            };

            foreach (string point in points.Split(' '))
            {
                string[] xy = point.Split(',');
                builder.Points.Add(
                    new GeoPoint3(
                        double.Parse(xy[0], CultureInfo.InvariantCulture),
                        double.Parse(xy[1], CultureInfo.InvariantCulture),
                        0.0
                    )
                );
            }

            db.ModelSpace.AppendEntity(builder.Build());

            string record = Records(db.ToText()).Single(r => r.StartsWith("  0\nMLINE\n", StringComparison.Ordinal));
            string[] lines = record.Split('\n');
            var miters = new List<double[]>();
            var offsets = new List<double>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "13")
                {
                    string[] m = Pair(lines, i).Split(',');
                    miters.Add(m.Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray());
                }
                else if (lines[i].Trim() == "41")
                {
                    offsets.Add(double.Parse(lines[i + 1].Trim(), CultureInfo.InvariantCulture));
                }
            }

            string[] want = expected.Split(' ');
            double[] miter = want[0].Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            Assert.Equal(miter[0], miters[turn][0], 3);
            Assert.Equal(miter[1], miters[turn][1], 3);
            Assert.Contains(offsets, o => Math.Abs(o - double.Parse(want[1], CultureInfo.InvariantCulture)) < 1E-6);
        }

        private static string Pair(string[] lines, int at) => lines[at + 1].Trim() + "," + lines[at + 3].Trim();
    }
}
