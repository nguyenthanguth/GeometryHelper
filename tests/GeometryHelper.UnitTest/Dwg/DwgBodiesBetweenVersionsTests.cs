using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Solids and surfaces carried between the versions of a DXF and a DWG. The drawings were made by AutoCAD 2021 from
    /// shapes drawn by a script.
    /// </summary>
    public class DwgBodiesBetweenVersionsTests
    {
        private static DxfDatabase Key(string name) =>
            DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key(name), false));

        private static int Solids(DxfDatabase database) =>
            database.ModelSpace.Count(entity => entity.DxfName == "3DSOLID");

        private static DxfDatabase ThroughDwg(DxfDatabase database, string version)
        {
            var written = new MemoryStream();
            DwgWriter.Write(database, written, version);
            return DwgReader.Open(new MemoryStream(written.ToArray(), false));
        }

        // A box with a circle imprinted on its top and a cylinder with a line imprinted on its side.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void ImprintedSolids_AreInADwgOfEveryVersion(string version)
        {
            Assert.Equal(2, Solids(ThroughDwg(Key("imprint_AC1021"), version)));
        }

        private static readonly string[] Modelled = { "3DSOLID", "REVOLVEDSURFACE", "LOFTEDSURFACE", "SWEPTSURFACE" };

        private static string[] Bodies(DxfDatabase database) =>
            database
                .ModelSpace.Where(entity => Modelled.Contains(entity.DxfName))
                .Select(entity => entity.DxfName)
                .ToArray();

        // turned: splines, a rational one, an elliptical arc and a spline ending on the axis turned about it, and two
        // crossed cylinders. lofted: a loft of two circles and a circle swept along an arc and along a spline.
        [Theory]
        [InlineData("turned_AC1015", "AC1021")]
        [InlineData("turned_AC1015", "AC1024")]
        [InlineData("turned_AC1015", "AC1032")]
        [InlineData("turned_AC1021", "AC1015")]
        [InlineData("turned_AC1032", "AC1015")]
        [InlineData("turned_AC1032", "AC1021")]
        [InlineData("lofted_AC1015", "AC1021")]
        [InlineData("lofted_AC1015", "AC1032")]
        [InlineData("lofted_AC1032", "AC1015")]
        [InlineData("lofted_AC1032", "AC1018")]
        [InlineData("lofted_AC1032", "AC1021")]
        public void EverySolidAndSurface_IsInADwgOfAnotherVersion(string drawing, string version)
        {
            DxfDatabase database = Key(drawing);

            Assert.Equal(Bodies(database), Bodies(ThroughDwg(database, version)));
        }

        // swept: a rectangle and an open spline swept along a spline, and a loft of two open splines. Their data name a
        // surface or a curve again by its number among those before it, those within a sweep counted, which goes with it:
        // AutoCAD 2021 ended on opening a drawing whose numbers were left as they were.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        public void TheSurfaceAnEdgeNames_IsThatOfItsFace_WhereASweepGoesAsItsSurface(string version)
        {
            DxfDatabase source = Key("swept_AC1032");
            DxfDatabase written = ThroughDwg(source, version);
            List<List<string[]>> bodies = Records(written);
            int named = 0;

            Assert.Equal(Bodies(source), Bodies(written));
            Assert.Equal(3, bodies.Count);

            foreach (List<string[]> body in bodies)
            {
                Assert.DoesNotContain(body, record => record.Contains("sweep_sur") || record.Contains("loft_spl_sur"));
                List<string> subtypes = Subtypes(body);
                string[] faces = body.Where(record => record[0] == "face")
                    .Select(record => SurfaceOf(body, record))
                    .ToArray();

                foreach (
                    string[] coedge in body.Where(record => record[0].EndsWith("coedge", StringComparison.Ordinal))
                )
                {
                    // An edge of a plane has no curve on the surface.
                    string[] pcurve = coedge
                        .Where(word => word[0] == '$' && Pointer(word) > 0)
                        .Select(word => body[Pointer(word)])
                        .LastOrDefault(record => record[0] == "pcurve");
                    int spline = pcurve == null ? -1 : Array.LastIndexOf(pcurve, "spline");

                    if (spline < 0)
                    {
                        continue;
                    }

                    // spline forward { ref n }: the surface of the face the coedge goes round, and no other.
                    Assert.Equal(new[] { "{", "ref" }, pcurve.Skip(spline + 2).Take(2));
                    string surface = subtypes[int.Parse(pcurve[spline + 4])];
                    string loop = coedge.Last(word =>
                        word[0] == '$' && Pointer(word) > 0 && body[Pointer(word)][0] == "loop"
                    );
                    string[] face = body.Single(record => record[0] == "face" && record.Contains(loop));

                    Assert.Contains(surface, faces);
                    Assert.Equal(SurfaceOf(body, face), surface);
                    named++;
                }

                foreach (string[] curve in body.Where(record => record[0] == "intcurve-curve"))
                {
                    int reference = Array.IndexOf(curve, "ref");

                    if (reference == Array.IndexOf(curve, "{") + 1)
                    {
                        Assert.StartsWith("exact", subtypes[int.Parse(curve[reference + 1])]);
                        Assert.Contains("cur", subtypes[int.Parse(curve[reference + 1])].Split(' ')[0]);
                        named++;
                    }
                }
            }

            Assert.InRange(named, 10, int.MaxValue);
        }

        // surfaces: AutoCAD 2021 saves the lofted surface 163 with one tolerant edge there (3.5E-4) and 167 with two (4.8E-4 and
        // 6.0E-4), the sections that lie off the spline surface the loft goes as, and no other edge of the drawing. With none a
        // body cut there gave the volume of the whole of it, or no cut at all.
        [Theory]
        [InlineData("AC1015", 0)]
        [InlineData("AC1018", 3)]
        [InlineData("AC1021", 3)]
        public void AnEdgeOffTheSurfaceALoftGoesAs_IsATolerantOne_WithItsCoedgesAndVertices(
            string version,
            int expected
        )
        {
            int edges = 0;

            foreach (List<string[]> body in Records(ThroughDwg(Key("surfaces_AC1032"), version)))
            {
                string[][] tolerant = body.Where(record => record[0] == "tedge-edge").ToArray();
                string[][] coedges = body.Where(record => record[0] == "tcoedge-coedge").ToArray();
                string[][] vertices = body.Where(record => record[0] == "tvertex-vertex").ToArray();

                Assert.Equal(tolerant.Length, coedges.Length);
                Assert.Equal(tolerant.Length == 0 ? 0 : 2, vertices.Length);
                Assert.All(tolerant, edge => Assert.InRange(Value(edge.Last()), 3E-4, 1E-3));
                Assert.All(vertices, vertex =>
                {
                    if (version == "AC1021")
                    {
                        Assert.Equal("-1", vertex.Last());
                    }
                    else
                    {
                        Assert.InRange(Value(vertex.Last()), 3E-4, 1E-3);
                    }
                });
                edges += tolerant.Length;
            }

            Assert.Equal(expected, edges);
        }

        // lowered: an ellipse extruded with a taper of 3 degrees (a sweep along a law), a loft of two circles along a line
        // (closed on itself), a line swept along an arc and a loft of two arcs. The R2007 drawing holds the first two and the
        // last as AutoCAD 2021 saves them there, with tolerant edges and vertices.
        [Theory]
        [InlineData("lowered_AC1032", "AC1015")]
        [InlineData("lowered_AC1032", "AC1018")]
        [InlineData("lowered_AC1032", "AC1021")]
        [InlineData("lowered_AC1032", "AC1024")]
        [InlineData("lowered_AC1021", "AC1015")]
        [InlineData("lowered_AC1021", "AC1018")]
        public void ASolidThatGoesDownAsItsSurfaces_IsInTheDwg(string drawing, string version)
        {
            DxfDatabase database = Key(drawing);

            Assert.Equal(4, Bodies(database).Length);
            Assert.Equal(Bodies(database), Bodies(ThroughDwg(database, version)));
        }

        // R2010 has a sweep, but no words for its law "-(0.05*X)" or the offset curve of its rim: AutoCAD 2021 saves the
        // surface and the spline it holds.
        [Fact]
        public void ASweepAlongALaw_GoesToR2010AsTheSurfaceItHolds()
        {
            var written = new MemoryStream();

            Assert.Empty(Key("lowered_AC1032").Save(written, "AC1024"));

            var database = DxfDatabase.Open(new MemoryStream(written.ToArray(), false));
            List<string[]> solid = Records(database)[0];

            Assert.Equal(4, Bodies(database).Length);
            Assert.Contains(solid, record => record.Contains("exact_spl_sur"));
            Assert.Contains(solid, record => record.Contains("exact_int_cur"));
            Assert.DoesNotContain(solid, record => record.Contains("sweep_sur") || record.Contains("offset_int_cur"));
        }

        // The rim of the sweep along a law lies on no surface (null_surface twice). One that lies on a surface is laid out
        // otherwise than the offset curves measured, so the body is refused: here the second surface is a plane.
        [Fact]
        public void AnOffsetCurveOnASurface_IsRefused()
        {
            byte[] sab = Key("lowered_AC1032").ModelSpace.OfType<DxfUnknownEntity>().First().StoredSab();
            AcisFormat r2004 = AcisFormat.For("AC1018");
            byte[] name = Encoding.ASCII.GetBytes("null_surface");
            int curve = At(sab, Encoding.ASCII.GetBytes("offset_int_cur"), 0);
            int second = At(sab, name, At(sab, name, curve) + name.Length);
            var plane = new MemoryStream();
            var write = new BinaryWriter(plane);

            // The name, the root, the normal and the direction of u, then the sense of v and four bounds that are not set.
            write.Write(new byte[] { 0x0D, 5 });
            write.Write(Encoding.ASCII.GetBytes("plane"));

            foreach (double[] triple in new[] { new[] { 0.0, 0, 0 }, new[] { 0.0, 0, 1 }, new[] { 1.0, 0, 0 } })
            {
                write.Write((byte)(triple[0] + triple[1] + triple[2] == 0 ? 0x13 : 0x14));
                Array.ForEach(triple, write.Write);
            }

            write.Write(new byte[] { 0x0B, 0x0B, 0x0B, 0x0B, 0x0B });

            // The tag and the length stand before the name replaced.
            byte[] onAPlane = sab.Take(second - 2)
                .Concat(plane.ToArray())
                .Concat(sab.Skip(second + name.Length))
                .ToArray();

            Assert.NotNull(DwgSat.ToSat(sab, r2004, true));
            Assert.Null(DwgSat.ToSat(onAPlane, r2004, true));
        }

        private static int At(byte[] data, byte[] word, int from)
        {
            int at = from;

            while (!data.Skip(at).Take(word.Length).SequenceEqual(word))
            {
                at++;
                Assert.True(at + word.Length <= data.Length);
            }

            return at;
        }

        // R2004 keeps the tolerance of a tolerant vertex, where R2007 has -1 and R2010 two numbers more for it. ACIS 4.00 has
        // no tolerant records.
        [Fact]
        public void ATolerantVertex_HasItsToleranceInR2004_AndNoneInR2000()
        {
            DxfDatabase source = ThroughDwg(Key("lowered_AC1021"), "AC1024");
            string[][] vertices = Records(ThroughDwg(source, "AC1018"))
                .SelectMany(body => body)
                .Where(record => record[0] == "tvertex-vertex")
                .ToArray();

            Assert.NotEmpty(vertices);
            Assert.All(vertices, vertex =>
            {
                Assert.InRange(Value(vertex.Last()), 1E-12, 1E-2);
                Assert.StartsWith("$", vertex[vertex.Length - 2]);
            });
            Assert.DoesNotContain(Records(ThroughDwg(source, "AC1015")).SelectMany(body => body), record =>
                record[0].StartsWith("t", StringComparison.Ordinal) && record[0].Contains("-")
            );
        }

        // vertex: a solid with a tolerant vertex where no tolerant edge ends. Without the two numbers of R2010 on it,
        // AutoCAD 2021 did not open the DWG (modeling error 75007).
        [Fact]
        public void EveryTolerantVertex_HasItsTwoNumbers_GoingUpFromR2007()
        {
            string[][] vertices = Records(ThroughDwg(Key("vertex_AC1021"), "AC1024"))
                .SelectMany(body => body)
                .Where(record => record[0] == "tvertex-vertex")
                .ToArray();

            Assert.NotEmpty(vertices);
            Assert.All(vertices, vertex =>
            {
                Assert.InRange(Value(vertex[vertex.Length - 1]), 1E-12, 1E-2);
                Assert.InRange(Value(vertex[vertex.Length - 2]), 1E-12, 1E-2);
                Assert.Equal(-1.0, Value(vertex[vertex.Length - 3]));
            });
        }

        // An edge of ACIS 4.00 holds no parameters. The circle of a spline turned by 359 degrees goes from -6.283 to -0.017, and
        // with its edge from 0 to 6.266, the same arc a turn on, AutoCAD 2021 cut 3 388 off a solid where it cuts 62 846.
        [Fact]
        public void AnEdgeOfAnArc_RunsWithinTheBoundsOfTheArc()
        {
            int bounded = 0;

            foreach (List<string[]> body in Records(ThroughDwg(Key("turned_AC1015"), "AC1021")))
            {
                foreach (string[] edge in body.Where(record => record[0] == "edge" && Pointer(record[9]) > 0))
                {
                    string[] curve = body[Pointer(edge[9])];
                    int n = curve.Length;

                    if (curve[0] == "ellipse-curve" && curve[n - 4] == "F" && curve[n - 2] == "F")
                    {
                        Assert.InRange(Value(edge[5]), Value(curve[n - 3]) - 1E-9, Value(curve[n - 1]));
                        Assert.InRange(Value(edge[7]), Value(curve[n - 3]), Value(curve[n - 1]) + 1E-9);
                        bounded++;
                    }
                }
            }

            Assert.InRange(bounded, 1, int.MaxValue);
        }

        private static double Value(string word) => double.Parse(word, CultureInfo.InvariantCulture);

        private static int Pointer(string word) => int.Parse(word.Substring(1));

        // The subtype of the surface of a face, from its brace to the one that closes it.
        private static string SurfaceOf(List<string[]> body, string[] face)
        {
            string[] surface = body[
                Pointer(
                    face.Last(word =>
                        word[0] == '$' && Pointer(word) > 0 && body[Pointer(word)][0].EndsWith("-surface")
                    )
                )
            ];
            return surface.Contains("{") ? Subtype(surface, Array.IndexOf(surface, "{")) : string.Join(" ", surface);
        }

        private static string Subtype(string[] record, int open)
        {
            int depth = 0;
            int at = open;

            do
            {
                depth +=
                    record[at] == "{" ? 1
                    : record[at] == "}" ? -1
                    : 0;
                at++;
            } while (depth > 0);

            return string.Join(" ", record.Skip(open + 1).Take(at - open - 2));
        }

        // The subtypes of a body in the order of their numbers.
        private static List<string> Subtypes(List<string[]> body)
        {
            var subtypes = new List<string>();

            foreach (string[] record in body)
            {
                for (int i = 0; i + 1 < record.Length; i++)
                {
                    if (record[i] == "{" && record[i + 1] != "ref")
                    {
                        subtypes.Add(Subtype(record, i));
                    }
                }
            }

            return subtypes;
        }

        // The records of each body, each as its words.
        private static List<List<string[]>> Records(DxfDatabase database)
        {
            var bodies = new List<List<string[]>>();

            foreach (string record in SatOf(database).Split('#'))
            {
                string[] words = record.Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                int name = Array.FindIndex(words, word => word == "asmheader" || word == "body");

                if (name >= 0 && words.Take(name).Any(word => word.EndsWith("utodesk", StringComparison.Ordinal)))
                {
                    bodies.Add(new List<string[]>());
                    words = words.Skip(name).ToArray();
                }

                if (words.Length > 0)
                {
                    bodies[bodies.Count - 1].Add(words);
                }
            }

            return bodies;
        }

        // The exact spline surfaces of the turned splines, worked out from ACIS 4.00, are those AutoCAD writes in R2007.
        [Fact]
        public void TheSurfaceOfATurnedSpline_IsTheOneAutoCadMakesOfIt()
        {
            double[][] made = Surfaces(ThroughDwg(Key("turned_AC1015"), "AC1021"));
            double[][] key = Surfaces(Key("turned_AC1021"));

            Assert.Equal(4, key.Length);
            Assert.Equal(key.Length, made.Length);

            for (int i = 0; i < key.Length; i++)
            {
                Assert.Equal(key[i].Length, made[i].Length);

                for (int j = 0; j < key[i].Length; j++)
                {
                    Assert.Equal(key[i][j], made[i][j], 6);
                }
            }
        }

        // The numbers of each nurbs surface of a body, from "full nurbs" to the end of its record: the points, the fit
        // tolerance and the lists.
        private static double[][] Surfaces(DxfDatabase database)
        {
            var surfaces = new List<double[]>();
            string[] records = SatOf(database).Split('#');

            foreach (string record in records.Where(record => record.Contains("rot_spl_sur")))
            {
                string surface = record.Substring(record.LastIndexOf("full nurbs", StringComparison.Ordinal));
                var numbers = new List<double>();

                foreach (string word in surface.Split(new[] { ' ', '\n', '^' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (Numbers.TryRead(word, out double number))
                    {
                        numbers.Add(number);
                    }
                }

                surfaces.Add(numbers.ToArray());
            }

            return surfaces.ToArray();
        }

        private static string SatOf(DxfDatabase database) =>
            string.Concat(SatLines(database).SelectMany(lines => lines).Select(line => line + "\n"));

        // The SAT of each body, deciphered. A line of it goes on where a group 3 ends, and a capital A is written "^ ".
        private static List<List<string>> SatLines(DxfDatabase database)
        {
            string[] lines = database.ToText().Replace("\r", string.Empty).Split('\n');
            var bodies = new List<List<string>>();
            string line = string.Empty;
            bool body = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0" || code == "100")
                {
                    body = lines[i + 1] == "AcDbModelerGeometry";

                    if (body)
                    {
                        bodies.Add(new List<string>());
                    }
                }
                else if (body && (code == "1" || code == "3"))
                {
                    line += string.Concat(
                        lines[i + 1].Replace("^ ", "^").Select(c => c > 32 && c < 127 ? (char)(159 - c) : c)
                    );

                    if (code == "1")
                    {
                        bodies[bodies.Count - 1].Add(line);
                        line = string.Empty;
                    }
                }
            }

            return bodies;
        }

        // A body cut short, or with a word of it changed, is refused and not thrown out of the save of the drawing, which
        // would then write none of it: 24 of 32 190 such bodies did.
        [Theory]
        [InlineData("surfaces_AC1024")]
        [InlineData("splines_AC1015")]
        public void ABrokenBody_IsRefused_AndDoesNotEndTheSave(string name)
        {
            int refused = 0;
            int[] places = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };

            foreach (List<string> lines in SatLines(Key(name)))
            {
                for (int i = 3; i < lines.Count; i += 3)
                {
                    var broken = new List<List<string>> { lines.Take(i).ToList() };
                    string[] words = lines[i].Split(' ');

                    // A row of a spline's numbers may hold any number: the words of the others are changed.
                    foreach (
                        int place in lines[i].Any(char.IsLetter) ? places.Where(p => p < words.Length) : places.Take(0)
                    )
                    {
                        string word = words[place];
                        words[place] = "255";
                        broken.Add(new List<string>(lines) { [i] = string.Join(" ", words) });
                        words[place] = word;
                    }

                    foreach (List<string> body in broken)
                    {
                        refused += DwgSat.ToSat(body, AcisFormat.For("AC1015"), true) == null ? 1 : 0;
                        refused += DwgSat.ToSat(body, AcisFormat.For("AC1018"), true) == null ? 1 : 0;
                        refused += DwgSat.ToSab(body, AcisFormat.For("AC1032"), null) == null ? 1 : 0;
                    }
                }
            }

            Assert.InRange(refused, 100, int.MaxValue);
        }

        // A body that has lost a record, the sixth or its last third, has fewer than its head counts: its pointers name
        // other records than they did, and AutoCAD 2021 did not open the DWG such a body was written to.
        [Fact]
        public void ABodyThatHasLostARecord_IsRefused()
        {
            foreach (List<string> lines in SatLines(Key("lowered_AC1021")))
            {
                Assert.NotNull(DwgSat.ToSab(lines, AcisFormat.For("AC1024"), null));

                int sixth = Enumerable
                    .Range(3, lines.Count - 3)
                    .Where(i => lines[i].TrimEnd().EndsWith("#"))
                    .ElementAt(5);
                var dropped = new List<string>(lines);
                dropped.RemoveAt(sixth);

                foreach (List<string> broken in new[] { dropped, lines.Take(lines.Count * 2 / 3).ToList() })
                {
                    Assert.Null(DwgSat.ToSab(broken, AcisFormat.For("AC1024"), null));
                    Assert.Null(DwgSat.ToSat(broken, AcisFormat.For("AC1018"), true));
                }
            }
        }

        // The history of a solid holds its spline as the entity in the bits of its version: AutoCAD 2021 reads one of R2018
        // in a drawing of R2007 without end, so it is left out and named there. history: the profile of a revolve; lofthistory: a
        // section of a loft, with which AutoCAD took 3 GB in a second. One of R2010 is a spline of no points in R2018.
        [Theory]
        [InlineData("history_AC1032", "AC1021", false)]
        [InlineData("history_AC1032", "AC1024", false)]
        [InlineData("history_AC1032", "AC1032", true)]
        [InlineData("lofthistory_AC1032", "AC1021", false)]
        [InlineData("lofthistory_AC1032", "AC1024", false)]
        [InlineData("lofthistory_AC1032", "AC1027", true)]
        [InlineData("lofthistory_AC1024", "AC1021", true)]
        [InlineData("lofthistory_AC1024", "AC1027", false)]
        [InlineData("lofthistory_AC1024", "AC1032", false)]
        public void AHistoryWithASpline_IsCarriedOnlyWhereItsBitsAreTheSame(string name, string version, bool kept)
        {
            var written = new MemoryStream();
            Key(name).Save(written, version);
            string text = Encoding.UTF8.GetString(written.ToArray()).Replace("\r", string.Empty);

            Assert.Equal(kept, text.Contains("\nACSH_HISTORY_CLASS\n  5\n"));
        }

        // A box and an extruded closed spline, each with its history (histories_AC1032, AutoCAD 2021 with SOLIDHIST 1):
        // only the history of the extrusion holds a spline, so only it is left out below R2013, and the box keeps its own.
        [Theory]
        [InlineData("AC1021", 1)]
        [InlineData("AC1024", 1)]
        [InlineData("AC1032", 2)]
        public void AHistoryWithASpline_IsLeftOutAlone(string version, int kept)
        {
            var written = new MemoryStream();
            IReadOnlyList<string> said = Key("histories_AC1032").Save(written, version);
            string text = Encoding.UTF8.GetString(written.ToArray()).Replace("\r", string.Empty);

            Assert.Equal(kept, Regex.Matches(text, "\nACSH_HISTORY_CLASS\n  5\n").Count);
            Assert.Contains("\nACSH_BOX_CLASS\n  5\n", text);
            Assert.Equal(kept == 2, text.Contains("\nACSH_EXTRUSION_CLASS\n  5\n"));

            if (kept == 1)
            {
                Assert.Contains(said, line => line.Contains("ACSH_EXTRUSION_CLASS 1, ACSH_HISTORY_CLASS 1."));
                Assert.DoesNotContain(said, line => line.Contains("ACSH_BOX_CLASS"));
            }
        }

        // An empty drawing AutoCAD saved with ISOLINES 12 and DISPSILH 1, which are in the header of a DWG.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void IsolinesAndDispsilh_OfADwgHeader_AreReadAndWritten(string version)
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("isolines_AC1032"), false));

            DxfDatabase again = ThroughDwg(database, version);

            Assert.Equal(12, database.Isolines);
            Assert.Equal(12, again.Isolines);
            Assert.Equal("1", again.Variable("DISPSILH").Trim());
        }

        // ISOLINES is in no DXF AutoCAD writes: set in such a drawing it is a variable of the objects, and the header of the
        // DWG takes it from there.
        [Fact]
        public void IsolinesSetInADrawingWithoutItInItsHeader_GoIntoTheHeaderOfADwg()
        {
            DxfDatabase database = Key("imprint_AC1021");
            database.Isolines = 12;

            Assert.Equal(12, ThroughDwg(database, "AC1032").File.DwgIsolines);
        }

        // Two lines and a solid of the material Global, a line of ByBlock and one of ByLayer.
        [Fact]
        public void TheMaterialsGlobalAndByBlockOfADwg_AreRead()
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("materials_AC1032"), false));
            string text = database.ToText().Replace("\r", string.Empty);
            string entities = text.Substring(text.IndexOf("\nENTITIES\n", StringComparison.Ordinal));
            entities = entities.Substring(0, entities.IndexOf("\nENDSEC\n", StringComparison.Ordinal));

            Assert.Equal(3, entities.Split(new[] { "\n347\n" }, StringSplitOptions.None).Length - 1);
        }
    }
}
