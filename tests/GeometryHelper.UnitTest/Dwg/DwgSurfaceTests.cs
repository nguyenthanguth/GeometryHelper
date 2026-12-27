using System;
using System.Collections.Generic;
using System.Globalization;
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
        [InlineData("surfaceoptions_AC1024", 10, 0)]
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
            Assert.Equal(kept, result.Missing.Where(p => IsSurface(p.Key)).Sum(p => p.Value));
        }

        [Theory]
        // AutoCAD 2021 gives the two lofts of R2004 and the loft of R2018 below the AREA of the source (G31).
        [InlineData("surfaces_AC1018", "AC1015", "")]
        [InlineData("surfaces_AC1018", "AC1018", "")]
        [InlineData("surfaces_AC1018", "AC1021", "")]
        // AutoCAD 2021 reads all 19 surfaces of each with the AREA of the source's (G26).
        [InlineData("surfaces_AC1018", "AC1024", "")]
        [InlineData("surfaces_AC1018", "AC1032", "")]
        [InlineData("surfaces_AC1024", "AC1015", "")]
        [InlineData("surfaces_AC1024", "AC1018", "")]
        [InlineData("surfaces_AC1024", "AC1021", "")]
        [InlineData("surfaces_AC1024", "AC1024", "")]
        [InlineData("surfaces_AC1024", "AC1027", "")]
        [InlineData("surfaces_AC1024", "AC1032", "")]
        [InlineData("surfaces_AC1032", "AC1015", "EXTRUDEDSURFACE 1")]
        [InlineData("surfaces_AC1032", "AC1021", "EXTRUDEDSURFACE 1")]
        [InlineData("surfaces_AC1032", "AC1024", "EXTRUDEDSURFACE 1")]
        [InlineData("surfaces_AC1032", "AC1027", "")]
        [InlineData("surfaces_AC1032", "AC1032", "")]
        [InlineData("surfaceoptions_AC1032", "AC1018", "")]
        [InlineData("surfaceoptions_AC1032", "AC1024", "")]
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

        [Theory]
        // A loft closed on itself and an extrusion along a law go as the surfaces they hold: AutoCAD 2021 gives all eleven
        // the AREA of the source's within 6 millionths.
        [InlineData("AC1024", "")]
        [InlineData("AC1021", "")]
        [InlineData("AC1018", "")]
        public void SurfacesOfAHelix_ALoftClosedOrToAPoint_AndARevolveOfAnEllipse_AreWrittenAndReadAgain(
            string version,
            string named
        )
        {
            // In DWG of R2010 four of these, their records not placed by the library's grammar, were not read at all.
            byte[] dxf = DwgAnswerKey.Key("surfmove_curves_none_AC1032");
            int surfaces = DwgAnswerKey.Parse(dxf).Count(r => IsSurface(r.Type) && r.Section == "ENTITIES");

            byte[] dwg = DwgWriter.ToDwg(
                DxfDatabase.Open(new MemoryStream(dxf)),
                version,
                out IDictionary<string, int> leftOut
            );
            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg));

            List<KeyValuePair<string, int>> left = leftOut.Where(p => IsSurface(p.Key)).OrderBy(p => p.Key).ToList();
            Assert.Equal(named, string.Join(", ", left.Select(p => p.Key + " " + p.Value)));
            Assert.Empty(read.UnreadEntityCounts);
            Assert.Equal(
                surfaces - left.Sum(p => p.Value),
                read.ModelSpace.OfType<DxfEntity>().Count(e => IsSurface(e.DxfName))
            );
        }

        [Theory]
        [InlineData("surfaces_AC1024", "AC1024")]
        [InlineData("surfaces_AC1032", "AC1032")]
        public void ADxfOfADwgWithSurfaces_HasThePersistentIdManagerItsDictionaryNames(string name, string version)
        {
            // The entry without its object is what AutoCAD's AUDIT of such a DXF reports as permanently erased.
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(name)));
            byte[] again = DwgWriter.ToDwg(db, version, out _);

            foreach (DxfDatabase read in new[] { db, DwgReader.Open(new MemoryStream(again)) })
            {
                var saved = new MemoryStream();
                read.Save(saved, version);
                string dxf = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
                int entry = dxf.IndexOf("\nACAD_PERSUBENTMGR\n350\n", StringComparison.Ordinal);
                Assert.True(entry >= 0);
                int from = dxf.IndexOf("350\n", entry, StringComparison.Ordinal) + 4;
                string handle = dxf.Substring(from, dxf.IndexOf('\n', from) - from);
                Assert.Contains("\nACDBPERSSUBENTMANAGER\n5\n" + handle + "\n", dxf);
            }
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
        [InlineData("surfkinds_none_AC1024")]
        public void TheSatOfR2010_GoesToSabAndBackAsItWas(string name)
        {
            AcisFormat form = AcisFormat.For("AC1024");

            foreach (List<string> lines in SatOf(DwgAnswerKey.Key(name)))
            {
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
        public void ADrawingInsertedAtATurn_PutsItsSurfacesWhereItIsPut(string version)
        {
            // Into AC1024 one extrusion, whose ACIS data is not turned into R2010's, stays behind as it did before.
            int behind = version == "AC1024" ? 1 : 0;
            DxfDatabase source = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("surfaces_AC1032")));
            var target = new DxfDatabase(version);

            target.Insert(GeoTransform3.RotationZ(0.5), source, true);

            Assert.Equal(behind, target.CopyWarnings.Count);
            Assert.Equal(
                source.ModelSpace.OfType<DxfEntity>().Count(e => IsSurface(e.DxfName)) - behind,
                target.ModelSpace.OfType<DxfEntity>().Count(e => IsSurface(e.DxfName))
            );
            byte[] dwg = DwgWriter.ToDwg(target, version, out IDictionary<string, int> leftOut);
            Assert.DoesNotContain(leftOut.Keys, k => IsSurface(k));
            Assert.Equal(20 - behind, Surfaces(dwg).Count);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        public void ADrawingInsertedAtATurn_LeavesOutTheSurfacesNotMoved_AndSaysSo(string version)
        {
            // A surface keeping the 3D polyline it was made from as ACIS text, as AutoCAD 2021 writes one before it saves the
            // polyline again, does not keep the rest of the drawing out.
            string dxf = Encoding.UTF8.GetString(DwgAnswerKey.Key("surfaces_AC1032")).Replace("\r\n", "\n");
            int at = dxf.IndexOf("\n100\nAcDbExtrudedSurface\n", StringComparison.Ordinal);
            int type = dxf.IndexOf("\n 90\n", at, StringComparison.Ordinal);
            int bits = dxf.IndexOf("\n 90\n", type + 1, StringComparison.Ordinal);
            int end = bits + 1;

            while (
                dxf.IndexOf("\n310\n", end - 1, StringComparison.Ordinal) is int next && next >= 0 && next < end + 20
            )
            {
                end = dxf.IndexOf('\n', next + 5) + 1;
            }

            dxf = dxf.Substring(0, type) + "\n 90\n       16\n 70\n     1\n  1\nnot read" + "\n" + dxf.Substring(end);
            DxfDatabase source = DxfDatabase.Parse(dxf);
            var target = new DxfDatabase(version);
            int extruded = source.ModelSpace.OfType<DxfEntity>().Count(e => e.DxfName == "EXTRUDEDSURFACE");

            target.Insert(GeoTransform3.RotationZ(0.5), source, true);

            Assert.Equal(
                extruded - 1 - (version == "AC1024" ? 1 : 0),
                target.ModelSpace.OfType<DxfEntity>().Count(e => e.DxfName == "EXTRUDEDSURFACE")
            );
            Assert.Contains(target.CopyWarnings, w => w.Contains("EXTRUDEDSURFACE"));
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

        [Theory]
        [InlineData("AC1032", "AC1032")]
        [InlineData("AC1024", "AC1024")]
        [InlineData("AC1024", "AC1027")]
        public void LoftsToAPointOrBetweenGuides_AndRevolvesThatTouchTheirAxis_AreWrittenAndReadAgain(
            string from,
            string version
        )
        {
            // R2010 kept the lofts to a point, between guides and along a path and the revolves touching their axis unread.
            // The one surface left out has a region among its sections, kept as ACIS text: DWG would hold it without it.
            byte[] dxf = DwgAnswerKey.Key("surfkinds_none_" + from);
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(dxf));

            byte[] dwg = DwgWriter.ToDwg(db, version, out IDictionary<string, int> leftOut);

            Assert.Equal(
                "LOFTEDSURFACE 1",
                string.Join(", ", leftOut.Where(p => IsSurface(p.Key)).Select(p => p.Key + " " + p.Value))
            );
            Assert.Empty(DwgReader.Open(new MemoryStream(dwg)).UnreadEntityCounts);
            Assert.Equal(11, Surfaces(dwg).Count);

            if (from == version)
            {
                DwgAnswerKey.Result result = DwgAnswerKey.Compare(dxf, DwgReader.ToDxf(dwg));
                Assert.DoesNotContain(result.Differences, d =>
                    d.Contains("SURFACE") && !d.Contains(": the key has 1071=") && !d.Contains("92=")
                );
            }
        }

        // The spline data of a surface from R2013, its flags said to be closed too (4): the flags stand in as many bits.
        private static string Closed(string hex)
        {
            byte[] data = Enumerable
                .Range(0, hex.Length / 2)
                .Select(i => Convert.ToByte(hex.Substring(2 * i, 2), 16))
                .ToArray();
            var from = new DwgBitReader(data);
            var to = new DwgBitWriter();
            int scenario = from.BitLong();
            int flags = from.BitLong();
            to.BitLong(scenario);
            to.BitLong(flags | 4);

            for (long bit = to.Position; bit < 8L * data.Length; bit++)
            {
                to.Bit(from.Bit());
            }

            return string.Concat(to.ToArray().Select(value => value.ToString("X2")));
        }

        [Fact]
        public void ASurfaceLeftOutOfAnEarlierVersion_IsCountedOnce()
        {
            // A closed spline fitted with the root of the chord or with uniform knots has no place in the data of R2010, and
            // each of the two surfaces was named in the warning as two.
            string text = Encoding.UTF8.GetString(DwgAnswerKey.Key("surfkinds_none_AC1032"));

            foreach (string start in new[] { "40509405032EEF", "40509409032EEF" })
            {
                int at = text.IndexOf(start, StringComparison.Ordinal);
                int length = text.IndexOfAny(new[] { '\r', '\n' }, at) - at;
                text = text.Substring(0, at) + Closed(text.Substring(at, length)) + text.Substring(at + length);
            }

            DxfDatabase db = DxfDatabase.Open(new MemoryStream(Encoding.UTF8.GetBytes(text)));

            IReadOnlyList<string> warnings = db.Save(new MemoryStream(), "AC1024");

            Assert.Contains(warnings, w => w.Contains("EXTRUDEDSURFACE 2"));
        }

        [Fact]
        public void SurfacesOfOpenFitSplines_GoToR2010()
        {
            // The splines fitted with the root of the chord and with uniform knots have no place of their own in the data of
            // R2010: they go as control points and knots, as AutoCAD 2021 saves them. Both surfaces were left out.
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("surfkinds_none_AC1032")));
            var saved = new MemoryStream();

            IReadOnlyList<string> warnings = db.Save(saved, "AC1024");

            Assert.DoesNotContain(warnings, w => w.Contains("EXTRUDEDSURFACE"));
        }

        [Theory]
        [InlineData("AC1024", "AC1021")]
        [InlineData("AC1024", "AC1018")]
        [InlineData("AC1021", "AC1024")]
        [InlineData("AC1018", "AC1024")]
        public void AnExtrudedHelix_HasTheHelixOfTheVersionItGoesTo(string from, string to)
        {
            // AutoCAD 2021 writes the number 22600 after the name of a helix from R2010 on, and up to R2004 another name and
            // neither its axis nor the sides it has none of. With R2010's helix in it, it refused the whole file of R2007 or
            // R2004 (ErrorStatus 53). The axis coming up from R2004 is made of the rise, in its last digits another.
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("surfhelix_" + from)));
            var saved = new MemoryStream();
            db.Save(saved, to);
            byte[] dwg = DwgWriter.ToDwg(db, to, out IDictionary<string, int> leftOut);
            List<string> wanted = Assert.Single(SatOf(DwgAnswerKey.Key("surfhelix_" + to)));

            Assert.DoesNotContain(leftOut.Keys, k => IsSurface(k));
            AssertSameWords(wanted, Assert.Single(SatOf(saved.ToArray())));
            AssertSameWords(wanted, Assert.Single(SatOf(DwgReader.ToDxf(dwg))));
        }

        [Theory]
        [InlineData(3, true)]
        [InlineData(20, true)]
        [InlineData(20000, false)]
        public void CurvesOnSurfacesOfCurves_AreReadSoDeep_AndTheRestLeft(int levels, bool read)
        {
            // Each curve lies on a surface that is swept along the next. A text of a thousand levels, of 100 kB, ended the
            // program with its stack full, which no caller can catch.
            List<string> lines = Assert.Single(SatOf(DwgAnswerKey.Key("surfhelix_AC1024")));
            int from = lines.FindLastIndex(l => l.StartsWith("intcurve-curve", StringComparison.Ordinal));
            int to = lines.FindIndex(from, l => l.TrimEnd().EndsWith("#", StringComparison.Ordinal));
            string text = string.Join(" ", lines.GetRange(from, to - from + 1));
            int open = text.IndexOf('{');
            int close = text.LastIndexOf('}') + 1;
            string deep =
                string.Concat(
                    Enumerable.Repeat(
                        "{ exact_int_cur 22600 full nullbs 0 spline forward { cyl_spl_sur 22600 intcurve forward ",
                        levels
                    )
                )
                + text.Substring(open, close - open)
                + string.Concat(
                    Enumerable.Repeat(
                        " I I 0 0 1 0 0 0 none I I I I OPEN OPEN NON_SINGULAR NON_SINGULAR 0 0 0 0 0 0 F } I I I I "
                            + "null_surface nullbs nullbs I I 0 0 0 0 I I UNEXTENDED UNEXTENDED }",
                        levels
                    )
                );
            lines.RemoveRange(from, to - from + 1);
            lines.Insert(from, text.Substring(0, open) + deep + text.Substring(close));

            byte[] sab = DwgSat.ToSab(lines, AcisFormat.For("AC1024"), null);

            Assert.Equal(read, sab != null);
            Assert.Equal(read, sab != null && DwgSat.ToSat(sab) != null);
        }

        // Two texts the same word for word, their numbers but for the last digits.
        private static void AssertSameWords(List<string> wanted, List<string> made)
        {
            string[] a = string.Join(" ", wanted).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string[] b = string.Join(" ", made).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(a.Length, b.Length);

            for (int i = 0; i < a.Length; i++)
            {
                if (
                    double.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                    && double.TryParse(b[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                )
                {
                    Assert.Equal(x, y, 1E-13);
                }
                else
                {
                    Assert.Equal(a[i], b[i]);
                }
            }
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
                    else if (lines.Count > 0)
                    {
                        // A loft with a region among its sections has the text of the region after its own.
                        yield return lines;
                        lines = new List<string>();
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
