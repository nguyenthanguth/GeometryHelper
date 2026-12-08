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
    /// Tests reading and writing <c>VISUALSTYLE</c> objects across DWG versions:
    /// AutoCAD 2004/2007/2010 visual styles with <c>ACAD_XREC_ROUNDTRIP</c> upgraded to R2018,
    /// R2007/R2010 built-in and custom visual styles without <c>ACAD_XREC_ROUNDTRIP</c> saved as AC1027/AC1032 with viewport <c>333</c> links,
    /// listed R2013+ visual styles in AC1021/AC1024 drawings downgraded via <c>DxfVersionConverter</c> with their round-trip records intact,
    /// and the viewport <c>170=4</c> fallback when a <c>333</c> target is not written.
    /// </summary>
    /// <remarks>
    /// matvis_AC10xx was made by probe GhW4b in AutoCAD 2021 (a new drawing with a material and the 25 visual styles of a
    /// new drawing, in each version of DXF); matvis_AC1032 is AutoCAD's own DXF of it as R2018.
    /// </remarks>
    public class DwgOlderVisualStylesTests
    {
        private static byte[] ReadBack(string name)
        {
            DxfDatabase source = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key(name), false));

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(source, stream);
                return DwgReader.ToDxf(stream.ToArray());
            }
        }

        [Theory]
        [InlineData("matvis_AC1018")]
        [InlineData("matvis_AC1021")]
        [InlineData("matvis_AC1024")]
        public void TheVisualStylesOfAnOlderDxf_WrittenAsDwg_AreThoseAutoCadWritesWhenItSavesTheDrawingAsR2018(
            string name
        )
        {
            byte[] back = ReadBack(name);

            DwgAnswerKey.Result result = DwgAnswerKey.Compare(DwgAnswerKey.Key("matvis_AC1032"), back);

            List<DwgAnswerKey.Record> styles = DwgAnswerKey.Parse(back).Where(r => r.Type == "VISUALSTYLE").ToList();
            Assert.Equal(25, styles.Count);
            Assert.All(styles, style => Assert.Contains(style.Groups, g => g.Key == 70 && g.Value.Trim() == "58"));
            Assert.DoesNotContain("VISUALSTYLE", result.Missing.Keys);

            // The drawing was made in AutoCAD 2021 and saved to DXF of each version: the style Realistic (X:33) keeps its
            // lighting model 3 there only from R2010, as 2 in R2004 and R2007, which the DXF cannot give back.
            Assert.All(result.Differences.Where(d => d.Contains(" VISUALSTYLE ")), d =>
            {
                Assert.NotEqual("matvis_AC1024", name);
                Assert.Contains("VISUALSTYLE X:33:", d);
            });
        }

        [Theory]
        [InlineData("matvis_AC1018")]
        [InlineData("matvis_AC1021")]
        [InlineData("matvis_AC1024")]
        public void TheRoundTripRecordOfAVisualStyle_IsTakenIntoTheStyle_AndNotWrittenBesideIt(string name)
        {
            List<DwgAnswerKey.Record> back = DwgAnswerKey.Parse(ReadBack(name));

            Assert.DoesNotContain(back, r =>
                r.Type == "XRECORD" && r.Groups.Any(g => g.Value.Trim().StartsWith("RTVSPost2010Prop"))
            );
            Assert.DoesNotContain(back, r => r.Type == "VISUALSTYLE" && r.Groups.Any(g => g.Key == 360));
        }

        [Theory]
        [InlineData("AC1021", "AC1027")]
        [InlineData("AC1021", "AC1032")]
        [InlineData("AC1024", "AC1027")]
        [InlineData("AC1024", "AC1032")]
        public void R2007AndR2010VisualStylesWithoutRoundTrip_SavedAsDwg_SurviveWithViewportReference(
            string sourceVersion,
            string targetVersion
        )
        {
            bool r2010 = sourceVersion == "AC1024";
            DxfDatabase db = BuildDrawingWithOlderVisualStyles(sourceVersion, r2010);

            byte[] dwg = DwgWriter.ToDwg(db, targetVersion, out IDictionary<string, int> leftOut);
            Assert.DoesNotContain("VISUALSTYLE", leftOut.Keys);

            byte[] dxf = DwgReader.ToDxf(dwg);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            DxfDBDictionary vsDict = reopened.VisualStyleDictionary;
            Assert.NotNull(vsDict);
            Assert.True(vsDict.Contains("Realistic"));
            Assert.True(vsDict.Contains("MyCustomStyle"));

            DxfDBObject realistic = vsDict.GetAt("Realistic");
            DxfDBObject custom = vsDict.GetAt("MyCustomStyle");

            List<DxfViewport> viewports = reopened.PaperSpace.OfType<DxfViewport>().ToList();
            Assert.Equal(2, viewports.Count);
            Assert.Contains(viewports, v =>
                v.ShadePlot == DxfShadePlotType.VisualStyle
                && string.Equals(ShadePlotHandle(v), realistic.Handle, StringComparison.OrdinalIgnoreCase)
            );
            Assert.Contains(viewports, v =>
                v.ShadePlot == DxfShadePlotType.VisualStyle
                && string.Equals(ShadePlotHandle(v), custom.Handle, StringComparison.OrdinalIgnoreCase)
            );

            // Verify both upgraded VISUALSTYLE records have full 58-property R2013+ form and AutoCAD's default tail.
            List<DwgAnswerKey.Record> styles = DwgAnswerKey.Parse(dxf).Where(r => r.Type == "VISUALSTYLE").ToList();
            Assert.Equal(2, styles.Count);

            DwgAnswerKey.Record customRec = styles.Single(r =>
                r.Groups.Any(g => g.Key == 2 && g.Value.Trim() == "MyCustomStyle")
            );
            DwgAnswerKey.Record realisticRec = styles.Single(r =>
                r.Groups.Any(g => g.Key == 2 && g.Value.Trim() == "Realistic")
            );

            foreach (DwgAnswerKey.Record rec in new[] { realisticRec, customRec })
            {
                Assert.Contains(rec.Groups, g => g.Key == 70 && g.Value.Trim() == "58");
                Assert.Contains(rec.Groups, g => g.Key == 177 && g.Value.Trim() == "3");
                Assert.Equal(58, rec.Groups.Count(g => g.Key == 176));
                Assert.Contains(rec.Groups, g => g.Key == 1 && g.Value.Trim() == "strokes_ogs.tif");
                Assert.Contains(rec.Groups, g => g.Key == 62 && g.Value.Trim() == "256");

                if (targetVersion == "AC1032")
                {
                    Assert.DoesNotContain(rec.Groups, g =>
                        g.Key == 1000 && g.Value.Trim() == "AcDbSavedByObjectVersion"
                    );
                }
            }

            // Custom style's properties survive upgrade (including R2007 negative opacity -0.75 -> 0.75 and RGB red).
            Assert.Contains(customRec.Groups, g =>
                g.Key == 40
                && double.TryParse(g.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                && Math.Abs(v - 0.75) < 1e-6
            );
            Assert.Contains(customRec.Groups, g =>
                g.Key == 40
                && double.TryParse(g.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                && Math.Abs(v - 25.0) < 1e-6
            );
            Assert.Contains(customRec.Groups, g => g.Key == 420 && g.Value.Trim() == "16711680");
        }

        [Theory]
        [InlineData("matvis_AC1021", "AC1027")]
        [InlineData("matvis_AC1021", "AC1032")]
        [InlineData("matvis_AC1024", "AC1027")]
        [InlineData("matvis_AC1024", "AC1032")]
        public void MatvisOlderDxfWithoutRoundTripOnRealistic_WrittenAsDwg_KeepsAllStyles(
            string keyName,
            string targetVersion
        )
        {
            string text = StripExtensionDictionary(Encoding.UTF8.GetString(DwgAnswerKey.Key(keyName)), "33");

            byte[] dwg = DwgWriter.ToDwg(text, targetVersion, out IDictionary<string, int> leftOut);
            Assert.DoesNotContain("VISUALSTYLE", leftOut.Keys);

            List<DwgAnswerKey.Record> styles = DwgAnswerKey
                .Parse(DwgReader.ToDxf(dwg))
                .Where(r => r.Type == "VISUALSTYLE")
                .ToList();
            Assert.Equal(25, styles.Count);

            DwgAnswerKey.Record realistic = styles.Single(r =>
                r.Groups.Any(g => g.Key == 2 && g.Value.Trim() == "Realistic")
            );
            Assert.Contains(realistic.Groups, g => g.Key == 70 && g.Value.Trim() == "58");
            Assert.Contains(realistic.Groups, g => g.Key == 177 && g.Value.Trim() == "3");
            Assert.Contains(realistic.Groups, g => g.Key == 1 && g.Value.Trim() == "strokes_ogs.tif");
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        public void ListedVisualStyleInOlderDrawing_SavedAsSameOlderDwgVersion_PreservesRoundTripAndFlags(
            string version
        )
        {
            var db = new DxfDatabase(version);
            var vsDict = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_VISUALSTYLE", vsDict);
            vsDict.Add("Realistic", "VISUALSTYLE", b =>
                AddListedRealisticGroups(b, customTailTexture: "custom_strokes.tif", clearFirstFlag: true)
            );
            DxfDBObject realistic = vsDict.GetAt("Realistic");

            var vp = new DxfViewport
            {
                CenterPoint = new GeoPoint3(50, 50, 0),
                Width = 80,
                Height = 60,
            };
            db.PaperSpace.AppendEntity(vp);
            vp.SetShadePlot(DxfShadePlotType.VisualStyle, realistic);

            byte[] dwg = DwgWriter.ToDwg(db, version, out IDictionary<string, int> leftOut);
            Assert.DoesNotContain("VISUALSTYLE", leftOut.Keys);

            List<DwgAnswerKey.Record> olderRecords = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            Assert.Contains(olderRecords, r =>
                r.Type == "XRECORD"
                && r.Groups.Any(g => g.Key == 102 && g.Value.Trim() == "RTVSPost2010Prop28")
                && r.Groups.Any(g => g.Key == 1 && g.Value.Trim() == "custom_strokes.tif")
            );

            if (version == "AC1021")
            {
                Assert.Contains(olderRecords, r =>
                    r.Type == "XRECORD" && r.Groups.Any(g => g.Key == 102 && g.Value.Trim() == "RTVSPropertyOp0")
                );
            }

            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));
            Assert.NotNull(reopened.VisualStyleDictionary);
            Assert.True(reopened.VisualStyleDictionary.Contains("Realistic"));
            DxfDBObject backStyle = reopened.VisualStyleDictionary.GetAt("Realistic");
            DxfViewport backVp = reopened.PaperSpace.OfType<DxfViewport>().Single();
            Assert.Equal(DxfShadePlotType.VisualStyle, backVp.ShadePlot);
            Assert.Equal(backStyle.Handle, ShadePlotHandle(backVp), StringComparer.OrdinalIgnoreCase);

            // Re-saving the downgraded older DWG to AC1032 restores both the custom R2013 tail property and the 176=0 flag.
            byte[] upgradedDwg = DwgWriter.ToDwg(reopened, "AC1032", out IDictionary<string, int> upgradedLeftOut);
            Assert.DoesNotContain("VISUALSTYLE", upgradedLeftOut.Keys);
            DwgAnswerKey.Record upgradedStyle = DwgAnswerKey
                .Parse(DwgReader.ToDxf(upgradedDwg))
                .Single(r => r.Type == "VISUALSTYLE" && r.Groups.Any(g => g.Key == 2 && g.Value.Trim() == "Realistic"));
            Assert.Contains(upgradedStyle.Groups, g => g.Key == 1 && g.Value.Trim() == "custom_strokes.tif");
            int countAt = upgradedStyle.Groups.FindIndex(g => g.Key == 70 && g.Value.Trim() == "58");
            Assert.True(countAt >= 0);
            KeyValuePair<int, string> firstFlag = upgradedStyle.Groups.Skip(countAt + 1).First(g => g.Key == 176);
            Assert.Equal("0", firstFlag.Value.Trim());
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ViewportShadePlotVisualStyleWithUnwrittenTarget_FallsBackToAsDisplayed(string version)
        {
            var db = new DxfDatabase(version);
            var customDict = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("CUSTOM_UNWRITTEN", customDict);
            customDict.Add("GhostStyle", "UNWRITTEN_CUSTOM_STYLE", b => b.Group(100, "AcDbUnwrittenCustomStyle"));
            DxfDBObject unwritten = customDict.GetAt("GhostStyle");

            var vp = new DxfViewport
            {
                CenterPoint = new GeoPoint3(50, 50, 0),
                Width = 80,
                Height = 60,
            };
            db.PaperSpace.AppendEntity(vp);
            vp.SetShadePlot(DxfShadePlotType.VisualStyle, unwritten);

            byte[] dwg = DwgWriter.ToDwg(db, version, out IDictionary<string, int> leftOut);
            Assert.Contains("UNWRITTEN_CUSTOM_STYLE", leftOut.Keys);

            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));
            DxfViewport backVp = reopened.PaperSpace.OfType<DxfViewport>().Single();
            Assert.Equal(DxfShadePlotType.AsDisplayed, backVp.ShadePlot);
            Assert.True(string.IsNullOrEmpty(ShadePlotHandle(backVp)));
        }

        private static string ShadePlotHandle(DxfViewport viewport) =>
            viewport.Item.Groups.FirstOrDefault(g => g.TypeCode == 333).Value?.Trim();

        private static DxfDatabase BuildDrawingWithOlderVisualStyles(string version, bool r2010)
        {
            var db = new DxfDatabase(version);
            var vsDict = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_VISUALSTYLE", vsDict);

            vsDict.Add("Realistic", "VISUALSTYLE", b =>
            {
                AddOlderVisualStyleGroups(
                    b,
                    r2010,
                    name: "Realistic",
                    styleType: 8,
                    lightingModel: r2010 ? 3 : 2,
                    opacity: r2010 ? "0.6" : "-0.6",
                    specular: "30.0",
                    monoAci: 7,
                    monoRgb: 16777215
                );
                b.Group(1001, "ACAD");
                b.Group(1000, "AcDbSavedByObjectVersion");
                b.Group(1070, "0");
            });

            vsDict.Add("MyCustomStyle", "VISUALSTYLE", b =>
                AddOlderVisualStyleGroups(
                    b,
                    r2010,
                    name: "MyCustomStyle",
                    styleType: 10,
                    lightingModel: 1,
                    opacity: r2010 ? "0.75" : "-0.75",
                    specular: "25.0",
                    monoAci: 1,
                    monoRgb: 16711680
                )
            );

            DxfDBObject realistic = vsDict.GetAt("Realistic");
            DxfDBObject custom = vsDict.GetAt("MyCustomStyle");

            var vp1 = new DxfViewport
            {
                CenterPoint = new GeoPoint3(50, 50, 0),
                Width = 80,
                Height = 60,
            };
            db.PaperSpace.AppendEntity(vp1);
            vp1.SetShadePlot(DxfShadePlotType.VisualStyle, realistic);

            var vp2 = new DxfViewport
            {
                CenterPoint = new GeoPoint3(150, 50, 0),
                Width = 80,
                Height = 60,
            };
            db.PaperSpace.AppendEntity(vp2);
            vp2.SetShadePlot(DxfShadePlotType.VisualStyle, custom);

            return db;
        }

        private static void AddOlderVisualStyleGroups(
            DxfFile.Builder b,
            bool r2010,
            string name,
            int styleType,
            int lightingModel,
            string opacity,
            string specular,
            int monoAci,
            int monoRgb
        )
        {
            b.Group(100, "AcDbVisualStyle");
            b.Group(2, name);
            b.Group(70, styleType.ToString(CultureInfo.InvariantCulture));

            if (r2010)
            {
                b.Group(177, "2");
                b.Group(291, "0");
            }

            void Prop(int code, string value)
            {
                b.Group(code, value);

                if (r2010)
                {
                    b.Group(176, "1");
                }
            }

            Prop(71, "2");
            Prop(72, lightingModel.ToString(CultureInfo.InvariantCulture));
            Prop(73, "0");
            Prop(90, "2");
            Prop(40, opacity);
            Prop(41, specular);

            if (!r2010)
            {
                b.Group(62, "5");
            }

            b.Group(63, monoAci.ToString(CultureInfo.InvariantCulture));
            b.Group(421, monoRgb.ToString(CultureInfo.InvariantCulture));

            if (r2010)
            {
                b.Group(176, "1");
            }

            Prop(74, "0");
            Prop(91, "0");
            Prop(64, "7");
            Prop(65, "257");
            Prop(75, "1");
            Prop(175, "1");
            Prop(42, "1.0");
            Prop(92, "8");
            Prop(66, "257");
            Prop(43, "1.0");
            Prop(76, "1");
            Prop(77, "6");
            Prop(78, "2");
            Prop(67, "7");
            Prop(79, "3");
            Prop(170, "0");
            Prop(171, "0");
            Prop(290, "0");

            if (!r2010)
            {
                b.Group(174, "0");
            }

            Prop(93, "13");
            Prop(44, "0.0");
            Prop(173, "0");

            if (!r2010)
            {
                b.Group(291, "0");
                b.Group(45, "0.0");
            }
        }

        private static void AddListedRealisticGroups(
            DxfFile.Builder b,
            string customTailTexture = null,
            bool clearFirstFlag = false
        )
        {
            DwgAnswerKey.Record realistic = DwgAnswerKey
                .Parse(DwgAnswerKey.Key("matvis_AC1032"))
                .First(r => r.Type == "VISUALSTYLE" && r.Groups.Any(g => g.Key == 2 && g.Value.Trim() == "Realistic"));
            int start = realistic.Groups.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbVisualStyle");
            bool seenCount = false;
            bool clearedFlag = false;

            for (int i = start; i < realistic.Groups.Count && realistic.Groups[i].Key != 1001; i++)
            {
                int code = realistic.Groups[i].Key;
                string value = realistic.Groups[i].Value.Trim();

                if (code == 70 && value == "58")
                {
                    seenCount = true;
                }
                else if (clearFirstFlag && seenCount && !clearedFlag && code == 176)
                {
                    value = "0";
                    clearedFlag = true;
                }
                else if (customTailTexture != null && code == 1)
                {
                    value = customTailTexture;
                }

                b.Group(code, value);
            }
        }

        private static string StripExtensionDictionary(string dxfText, string recordHandle)
        {
            string[] lines = dxfText.Replace("\r\n", "\n").Split('\n');
            var output = new List<string>(lines.Length);

            for (int i = 0; i + 1 < lines.Length; )
            {
                if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "VISUALSTYLE")
                {
                    var rec = new List<string>();
                    rec.Add(lines[i]);
                    rec.Add(lines[i + 1]);
                    int j = i + 2;
                    string handle = null;

                    while (j + 1 < lines.Length && lines[j].Trim() != "0")
                    {
                        if (lines[j].Trim() == "5")
                        {
                            handle = lines[j + 1].Trim();
                        }

                        rec.Add(lines[j]);
                        rec.Add(lines[j + 1]);
                        j += 2;
                    }

                    i = j;

                    if (string.Equals(handle, recordHandle, StringComparison.OrdinalIgnoreCase))
                    {
                        for (int k = 0; k + 1 < rec.Count; )
                        {
                            if (rec[k].Trim() == "102" && rec[k + 1].Trim() == "{ACAD_XDICTIONARY")
                            {
                                k += 6;
                                continue;
                            }

                            output.Add(rec[k]);
                            output.Add(rec[k + 1]);
                            k += 2;
                        }
                    }
                    else
                    {
                        output.AddRange(rec);
                    }

                    continue;
                }

                output.Add(lines[i]);
                output.Add(lines[i + 1]);
                i += 2;
            }

            return string.Join("\n", output) + "\n";
        }
    }
}
