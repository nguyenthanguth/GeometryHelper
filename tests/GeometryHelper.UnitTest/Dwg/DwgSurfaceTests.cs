using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The seven kinds of surface of a DWG are read with the groups AutoCAD's own DXF of the same drawing has, and written
    /// back; what a version cannot hold is named.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made the drawings. surfaces holds extrusions (straight, tapered, in a direction, associative),
    /// revolutions, lofts, sweeps, plane and NURBS surfaces (of R2018; the older versions hold those as SURFACE), a face of
    /// an exploded cylinder, a patch and an offset; surfaceoptions sweeps with a base point, a twist and along a path, lofts
    /// with draft angles, guides and a path, and a trimmed plane surface.
    /// </remarks>
    public class DwgSurfaceTests
    {
        [Theory]
        [InlineData("surfaces_AC1018", 20, 0)]
        [InlineData("surfaces_AC1024", 20, 0)]
        [InlineData("surfaces_AC1032", 20, 0)]
        [InlineData("surfaceoptions_AC1024", 8, 2)]
        [InlineData("surfaceoptions_AC1032", 10, 0)]
        public void EverySurface_IsReadWithTheGroupsOfAutoCadsDxf(string name, int surfaces, int kept)
        {
            byte[] dxf = DwgReader.ToDxf(DwgAnswerKey.Dwg(name));
            DwgAnswerKey.Result result = DwgAnswerKey.Compare(DwgAnswerKey.Key(name), dxf);

            List<DwgAnswerKey.Record> read = DwgAnswerKey
                .Parse(dxf)
                .Where(r => r.Type.EndsWith("SURFACE", StringComparison.Ordinal))
                .ToList();

            Assert.Equal(surfaces, read.Count);
            // The extended data 1071 of a NURBS surface AutoCAD holds as a SURFACE before R2013 is made anew at each save.
            Assert.DoesNotContain(result.Differences, d => d.Contains("SURFACE") && !d.Contains(": the key has 1071="));
            // Two lofts of R2010 hold cl_loft_spl_sur, which has no form in DXF yet: they are kept as the file holds them.
            Assert.Equal(kept, result.Missing.Where(p => IsSurface(p.Key)).Sum(p => p.Value));
        }

        [Theory]
        [InlineData("surfaces_AC1018", "AC1015", "LOFTEDSURFACE 2, REVOLVEDSURFACE 1")]
        [InlineData("surfaces_AC1018", "AC1018", "")]
        [InlineData("surfaces_AC1018", "AC1021", "")]
        [InlineData("surfaces_AC1018", "AC1024", "EXTRUDEDSURFACE 1, LOFTEDSURFACE 2, SURFACE 2, SWEPTSURFACE 1")]
        [InlineData("surfaces_AC1018", "AC1032", "EXTRUDEDSURFACE 1, LOFTEDSURFACE 2, SURFACE 2, SWEPTSURFACE 1")]
        [InlineData("surfaces_AC1024", "AC1015", "LOFTEDSURFACE 2, REVOLVEDSURFACE 1, SWEPTSURFACE 1")]
        [InlineData("surfaces_AC1024", "AC1018", "LOFTEDSURFACE 2, SWEPTSURFACE 1")]
        [InlineData("surfaces_AC1024", "AC1021", "LOFTEDSURFACE 2, SWEPTSURFACE 1")]
        [InlineData("surfaces_AC1024", "AC1024", "")]
        [InlineData("surfaces_AC1024", "AC1027", "")]
        [InlineData("surfaces_AC1024", "AC1032", "")]
        [InlineData(
            "surfaces_AC1032",
            "AC1015",
            "EXTRUDEDSURFACE 1, LOFTEDSURFACE 2, REVOLVEDSURFACE 1, SWEPTSURFACE 1"
        )]
        [InlineData("surfaces_AC1032", "AC1021", "EXTRUDEDSURFACE 1, LOFTEDSURFACE 2, SWEPTSURFACE 1")]
        [InlineData("surfaces_AC1032", "AC1024", "EXTRUDEDSURFACE 1")]
        [InlineData("surfaces_AC1032", "AC1027", "")]
        [InlineData("surfaces_AC1032", "AC1032", "")]
        [InlineData("surfaceoptions_AC1032", "AC1018", "LOFTEDSURFACE 2, SWEPTSURFACE 2")]
        [InlineData("surfaceoptions_AC1032", "AC1024", "LOFTEDSURFACE 2")]
        [InlineData("surfaceoptions_AC1032", "AC1032", "")]
        public void ASurfaceOfADxf_IsWrittenOrNamed(string name, string version, string named)
        {
            byte[] dxf = DwgAnswerKey.Key(name);
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(dxf));

            byte[] dwg = DwgWriter.ToDwg(db, version, out IDictionary<string, int> leftOut);

            List<KeyValuePair<string, int>> left = leftOut.Where(p => IsSurface(p.Key)).ToList();
            Assert.Equal(named, string.Join(", ", left.Select(p => p.Key + " " + p.Value)));
            Assert.Equal(
                DwgAnswerKey.Parse(dxf).Count(r => IsSurface(r.Type) && r.Section == "ENTITIES"),
                Surfaces(dwg).Count + left.Sum(p => p.Value)
            );
        }

        [Theory]
        [InlineData("surfaces_AC1018", "AC1018")]
        [InlineData("surfaces_AC1024", "AC1024")]
        [InlineData("surfaces_AC1032", "AC1032")]
        [InlineData("surfaceoptions_AC1024", "AC1024")]
        [InlineData("surfaceoptions_AC1032", "AC1032")]
        public void ASurfaceOfADwg_SavedInItsVersion_KeepsItsGroups(string name, string version)
        {
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(name)));

            byte[] dwg = DwgWriter.ToDwg(db, version, out IDictionary<string, int> leftOut);

            Assert.DoesNotContain(leftOut.Keys, k => IsSurface(k));
            DwgAnswerKey.Result result = DwgAnswerKey.Compare(DwgAnswerKey.Key(name), DwgReader.ToDxf(dwg));
            // The sizes of the proxy graphics AutoCAD drew for a surface of R2004 are not kept, nor the graphics of 8 bytes.
            Assert.DoesNotContain(result.Differences, d =>
                d.Contains("SURFACE") && !d.Contains(": the key has 1071=") && !d.Contains("92=")
            );
        }

        [Fact]
        public void SurfacesInABlockCopiedToANewDrawing_AreWritten_WithTheirClasses()
        {
            // The new drawing listed no class for a surface, without which a DWG cannot hold one: all 20 were left out.
            DxfDatabase source = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("surfaces_AC1032")));
            var target = new DxfDatabase("AC1032");
            target.Insert("B", source, true);

            byte[] dwg = DwgWriter.ToDwg(target, "AC1032", out IDictionary<string, int> leftOut);

            Assert.DoesNotContain(leftOut.Keys, k => IsSurface(k));
            Assert.Equal(
                20,
                DwgAnswerKey.Parse(DwgReader.ToDxf(dwg)).Count(r => IsSurface(r.Type) && r.Section == "BLOCKS")
            );
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void AnExtrudedOrSweptSurfaceWrittenBeforeR2007_CarriesTheStampOfAutoCad(string version)
        {
            // AutoCAD 2021 refuses the file (ErrorStatus 53) where such a surface brought down from R2010 lacks it.
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("surfaces_AC1024")));

            byte[] dwg = DwgWriter.ToDwg(db, version, out _);

            Assert.All(Surfaces(dwg).Where(r => r.Type == "EXTRUDEDSURFACE" || r.Type == "SWEPTSURFACE"), r =>
                Assert.Contains(r.Groups, g => g.Key == 1000 && g.Value == "AcDbSavedByObjectVersion")
            );
        }

        [Theory]
        [InlineData("surfaces_AC1024")]
        [InlineData("surfaceoptions_AC1024")]
        public void TheSabOfR2010_HasNoneOfTheFlagsOfR2013(string name)
        {
            // AutoCAD 2021 ends a parametric curve of an R2010 SAB with "surf1 }" (0A 10) and writes no flag after it; with one
            // it refused the file, as it did with the flag R2013 has after a sweep's edges.
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key(name)));
            int surfaces = 0;

            foreach (List<string> lines in SatOf(DwgAnswerKey.Key(name)))
            {
                byte[] sab = DwgSat.ToSab(lines, AcisFormat.For("AC1024"), null);
                byte[] later = DwgSat.ToSab(lines, AcisFormat.For("AC1027"), null);

                if (sab == null || later == null)
                {
                    continue;
                }

                surfaces++;
                Assert.False(Holds(sab, 0x0A, 0x0B, 0x10), "a flag after the side of a parametric curve");

                if (Holds(sab, 0x0A, 0x10))
                {
                    Assert.True(Holds(later, 0x0A, 0x0B, 0x10), "R2013 has the flag");
                }
            }

            Assert.True(surfaces > 0);
        }

        [Theory]
        [InlineData("surfaces_AC1024")]
        [InlineData("surfaceoptions_AC1024")]
        public void TheSatOfR2010_GoesToSabAndBackAsItWas(string name)
        {
            AcisFormat form = AcisFormat.For("AC1024");

            foreach (List<string> lines in SatOf(DwgAnswerKey.Key(name)))
            {
                // The lofts of draft angles and guides (cl_loft_spl_sur and what refers to it) are not in the grammar of SAT.
                if (name == "surfaceoptions_AC1024" && lines.Exists(l => l.Contains("loft_spl_sur")))
                {
                    continue;
                }

                byte[] sab = DwgSat.ToSab(lines, form, null);
                Assert.NotNull(sab);
                string sat = DwgSat.ToSat(sab);
                Assert.NotNull(sat);
                Assert.Equal(
                    lines,
                    sat.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r'))
                );
            }
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        public void ADrawingInsertedAtATurn_LeavesOutTheSurfacesNotMoved_AndSaysSo(string version)
        {
            // One extruded surface refused the whole drawing, which went in while a DWG's surfaces were not read.
            DxfDatabase source = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("surfaces_AC1032")));
            var refused = new[] { "EXTRUDEDSURFACE", "LOFTEDSURFACE", "REVOLVEDSURFACE", "SWEPTSURFACE" };
            var target = new DxfDatabase(version);

            target.Insert(GeoTransform3.RotationZ(0.5), source, true);

            Assert.DoesNotContain(target.ModelSpace.OfType<DxfEntity>(), e => refused.Contains(e.DxfName));
            Assert.Equal(
                source.ModelSpace.OfType<DxfEntity>().Count(e => e.DxfName == "PLANESURFACE"),
                target.ModelSpace.OfType<DxfEntity>().Count(e => e.DxfName == "PLANESURFACE")
            );
            Assert.Contains(target.CopyWarnings, w => refused.All(w.Contains));
        }

        [Fact]
        public void ADrawingInsertedScaledMoreOneWay_LeavesOutItsSurfaces_AndSaysSo()
        {
            DxfDatabase source = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("surfaces_AC1032")));

            // A circle or a region refuses such a scale, as AutoCAD refuses it.
            foreach (DxfEntity other in source.ModelSpace.OfType<DxfEntity>().ToList())
            {
                if (other.DxfName != "LINE" && !IsSurface(other.DxfName))
                {
                    other.Erase();
                }
            }

            int others = source.ModelSpace.OfType<DxfEntity>().Count(e => !IsSurface(e.DxfName));
            var target = new DxfDatabase("AC1032");

            target.Insert(GeoTransform3.Scaling(2.0, 1.0, 1.0), source, true);

            Assert.Equal(others, target.ModelSpace.OfType<DxfEntity>().Count());
            Assert.Contains(target.CopyWarnings, w => w.Contains("PLANESURFACE") && w.Contains("SWEPTSURFACE"));
        }

        [Fact]
        public void ALoftOfTwoPaths_IsNamedAndNotWritten()
        {
            // DWG has one flag for the path of a loft and room for one: a second made the record one nobody reads.
            string dxf = Encoding.UTF8.GetString(DwgAnswerKey.Key("surfaceoptions_AC1032")).Replace("\r\n", "\n");
            int from = dxf.IndexOf(
                "\n 92\n",
                dxf.IndexOf("\nENTITIES\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );

            while (!dxf.Substring(from, 24).Contains("\n 90\n"))
            {
                from = dxf.IndexOf("\n 92\n", from + 1, StringComparison.Ordinal);
            }

            string path = dxf.Substring(from, dxf.IndexOf("\n 70\n", from, StringComparison.Ordinal) - from);
            DxfDatabase db = DxfDatabase.Parse(dxf.Insert(from, path));

            byte[] dwg = DwgWriter.ToDwg(db, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Equal(1, leftOut["LOFTEDSURFACE"]);
            Assert.Equal(9, Surfaces(dwg).Count);
            Assert.Empty(DwgReader.Open(new MemoryStream(dwg)).UnreadEntityCounts);
        }

        private static bool IsSurface(string type) => type.EndsWith("SURFACE", StringComparison.Ordinal);

        private static List<DwgAnswerKey.Record> Surfaces(byte[] dwg) =>
            DwgAnswerKey.Parse(DwgReader.ToDxf(dwg)).Where(r => IsSurface(r.Type) && r.Section == "ENTITIES").ToList();

        private static IEnumerable<List<string>> SatOf(byte[] dxf)
        {
            foreach (DwgAnswerKey.Record record in DwgAnswerKey.Parse(dxf).Where(r => IsSurface(r.Type)))
            {
                var lines = new List<string>();
                var line = string.Empty;

                foreach (KeyValuePair<int, string> group in record.Groups)
                {
                    if (group.Key == 1 || group.Key == 3)
                    {
                        line += group.Value;

                        if (group.Key == 1)
                        {
                            lines.Add(DxfUnknownEntity.Plain(line));
                            line = string.Empty;
                        }
                    }
                }

                if (lines.Count > 0)
                {
                    yield return lines;
                }
            }
        }

        private static bool Holds(byte[] bytes, params int[] run) =>
            Enumerable
                .Range(0, bytes.Length - run.Length)
                .Any(at => run.Select((b, i) => bytes[at + i] == b).All(x => x));
    }
}
