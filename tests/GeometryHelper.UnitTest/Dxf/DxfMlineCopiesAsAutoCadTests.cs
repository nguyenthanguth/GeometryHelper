using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Multilines against what AutoCAD 2021 gets when it explodes them: five of them, two crossed by MLEDIT (an open cross),
    /// one cut through by Cut All and a closed one, exploded as they are, mirrored and scaled. The pieces are compared by
    /// their ends, the middle of an arc and their colour.
    /// </summary>
    public class DxfMlineCopiesAsAutoCadTests
    {
        // The case, its multiline, the mirror line and the base and factor of the scale the feed copied it by.
        private static readonly (string Key, double[] First, double[] Second, double[] Base, double Factor)[] Copies =
        {
            ("1 0", new[] { 937.0, 300 }, new[] { 958.0, 331 }, new[] { 900.0, 300 }, 2.5),
            ("1 1", new[] { 937.0, 300 }, new[] { 958.0, 331 }, new[] { 900.0, 300 }, 2.5),
            ("118 0", new[] { 11137.0, 3300 }, new[] { 11158.0, 3331 }, new[] { 11100.0, 3300 }, 400.0),
            ("168 0", new[] { 5137.0, 5100 }, new[] { 5158.0, 5131 }, new[] { 5100.0, 5100 }, 0.5),
        };

        private static string Text(string name)
        {
            var assembly = typeof(DxfMlineCopiesAsAutoCadTests).Assembly;
            string found = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".Multilines." + name + ".gz"));

            using (var unpack = new GZipStream(assembly.GetManifestResourceStream(found), CompressionMode.Decompress))
            using (var reader = new StreamReader(unpack, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        [Theory]
        [InlineData('x')]
        [InlineData('n')]
        [InlineData('t')]
        public void AMultiline_ExplodedAsItIsMirroredOrScaled_IsDrawnAsAutoCadDrawsIt(char tag)
        {
            string[] lines = Text("pieces.txt").Split('\n');
            DxfDatabase db = DxfDatabase.Parse(Text("multilines.dxf"));

            foreach (var copy in Copies)
            {
                string[] key = copy.Key.Split(' ');
                string handle = lines.Single(l => l.StartsWith("#" + key[0] + " h" + key[1] + " ")).Split(' ')[2];
                DxfEntity mline = ByHandle<DxfEntity>(db, handle);

                if (tag == 'n')
                {
                    var across = new GeoVector3(copy.First[1] - copy.Second[1], copy.Second[0] - copy.First[0], 0.0);
                    mline = mline.GetTransformedCopy(
                        GeoTransform3.Mirror(
                            new GeoPlane3(
                                new GeoPoint3(copy.First[0], copy.First[1], 0.0),
                                across.Multiply(1.0 / across.Length)
                            )
                        )
                    );
                }
                else if (tag == 't')
                {
                    mline = mline.GetTransformedCopy(
                        GeoTransform3.Scaling(new GeoPoint3(copy.Base[0], copy.Base[1], 0.0), copy.Factor)
                    );
                }

                List<(int Colour, double[] Points)> expected = lines
                    .Where(l => l.StartsWith("#" + key[0] + " " + tag + key[1] + " "))
                    .Select(AutoCadPiece)
                    .ToList();
                List<(int Colour, double[] Points)> ours = ((DxfUnknownEntity)mline).Explode().Select(Ours).ToList();

                Assert.NotEmpty(expected);
                Assert.Equal(expected.Count, ours.Count);
                double near = 2E-6 + (expected.SelectMany(p => p.Points).Max(v => Math.Abs(v)) * 1E-9);

                foreach ((int colour, double[] points) in expected)
                {
                    int at = ours.FindIndex(o =>
                        o.Colour == colour
                        && o.Points.Length == points.Length
                        && o.Points.Zip(points, (a, b) => Math.Abs(a - b)).All(d => d <= near)
                    );
                    Assert.True(
                        at >= 0,
                        "case " + copy.Key + " " + tag + ": no piece of colour " + colour + " through " + points[0]
                    );
                    ours.RemoveAt(at);
                }
            }
        }

        // A mirrored multiline is kept as AutoCAD keeps it: the scale negated and the normal as it was.
        [Fact]
        public void AMirroredMultiline_KeepsItsNormalAndTakesANegativeScale()
        {
            DxfDatabase db = DxfDatabase.Parse(Text("multilines.dxf"));
            string handle = Text("pieces.txt").Split('\n').Single(l => l.StartsWith("#168 h0 ")).Split(' ')[2];
            var mline = (DxfUnknownEntity)
                ByHandle<DxfEntity>(db, handle)
                    .GetTransformedCopy(
                        GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0, 0, 0), new GeoVector3(1.0, 0.0, 0.0)))
                    );

            var builder = new DxfMlineBuilder(mline);

            Assert.Equal(-4.0, builder.Scale);
            Assert.Equal(1.0, builder.Normal.Z);
        }

        private static (int, double[]) AutoCadPiece(string line)
        {
            var codes = new Dictionary<int, double[]>();

            foreach (Match match in Regex.Matches(line, @"(\d+):(\S+)"))
            {
                codes[int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture)] = match
                    .Groups[2]
                    .Value.Split(',')
                    .Select(v => Numbers.Parse(v))
                    .ToArray();
            }

            int colour = codes.ContainsKey(62) ? (int)codes[62][0] : 256;

            if (line.Split(' ')[2] == "LINE")
            {
                return (colour, Ends(codes[10], codes[11]));
            }

            // Every arc of a flat multiline lies on the floor, its centre and angles the world's.
            Assert.Equal(1.0, codes[210][2]);
            return (colour, Arc(codes[10], codes[40][0], codes[50][0], codes[51][0]));
        }

        private static (int, double[]) Ours(DxfEntity entity)
        {
            if (entity is DxfLine line)
            {
                return (entity.ColorIndex, Ends(Array(line.StartPoint), Array(line.EndPoint)));
            }

            var arc = (DxfArc)entity;
            Assert.Equal(1.0, arc.Normal.Z, 9);
            return (entity.ColorIndex, Arc(Array(arc.Center), arc.Radius, arc.StartAngle, arc.EndAngle));
        }

        private static double[] Array(GeoPoint3 p) => new[] { p.X, p.Y, p.Z };

        private static double[] Ends(double[] a, double[] b) =>
            (
                a[0] > b[0] + 1E-6 || (Math.Abs(a[0] - b[0]) <= 1E-6 && a[1] > b[1]) ? b.Concat(a) : a.Concat(b)
            ).ToArray();

        private static double[] Arc(double[] centre, double radius, double start, double end)
        {
            double sweep = (end - start) % (2.0 * Math.PI);
            sweep = sweep <= 0.0 ? sweep + (2.0 * Math.PI) : sweep;
            double[] At(double angle) =>
                new[] { centre[0] + (radius * Math.Cos(angle)), centre[1] + (radius * Math.Sin(angle)), centre[2] };
            return Ends(At(start), At(start + sweep)).Concat(At(start + (sweep / 2.0))).ToArray();
        }
    }
}
