using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for audit14 HIGH findings whose primary file is under <c>Database/</c>:
    /// rows #13, #14, #15, #16, #17, #19, #20, #21 and #22.
    /// </summary>
    public class DxfDatabaseAudit14HighTests
    {
        private static int? ClassCount(string dxf, string dxfClassName)
        {
            string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
            bool inClasses = false;
            bool match = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1].Trim();

                if (code == "2" && value == "CLASSES")
                {
                    inClasses = true;
                    continue;
                }

                if (inClasses && code == "0" && value == "ENDSEC")
                {
                    break;
                }

                if (!inClasses)
                {
                    continue;
                }

                if (code == "0" && value == "CLASS")
                {
                    match = false;
                }
                else if (code == "1")
                {
                    match = string.Equals(value, dxfClassName, StringComparison.OrdinalIgnoreCase);
                }
                else if (match && code == "91" && int.TryParse(value, out int count))
                {
                    return count;
                }
            }

            return null;
        }

        [Fact]
        public void Row13_TableStyleFieldScaleGeoDataAndDictionaryVar_AreListedAndCountedInClasses()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("GH_CUSTOM", new DxfTableStyle());
            db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:77",
                        PaperUnits = 1,
                        DrawingUnits = 77,
                    }
                );

            var text = new DxfDBText
            {
                Position = new GeoPoint3(0, 0, 0),
                Height = 2.5,
                TextString = "a",
            };
            db.ModelSpace.AppendEntity(text);
            text.SetField(new DxfField("%<\\AcVar Login>%"));

            var geo = new DxfGeoData { BlockTableRecord = db.ModelSpace };
            geo.PostToDb();

            string saved = db.ToText();
            Assert.True(ClassCount(saved, "TABLESTYLE") >= 1);
            Assert.NotNull(ClassCount(saved, "FIELD"));
            Assert.NotNull(ClassCount(saved, "FIELDLIST"));
            Assert.True(ClassCount(saved, "SCALE") >= 1);
            Assert.True(ClassCount(saved, "GEODATA") >= 1);

            // A pre-existing class counted 0 (as ezdxf writes) is bumped to at least 1 when used.
            string withZero = saved
                .Replace("\r\n", "\n")
                .Replace(
                    "  1\nGEODATA\n  2\nAcDbGeoData\n  3\nObjectDBX Classes\n 90\n4095\n 91\n1\n",
                    "  1\nGEODATA\n  2\nAcDbGeoData\n  3\nObjectDBX Classes\n 90\n4095\n 91\n0\n"
                );
            DxfDatabase zeroDb = DxfDatabase.Parse(withZero);
            zeroDb.GeoDataObject.Erase();
            var geo2 = new DxfGeoData { BlockTableRecord = zeroDb.ModelSpace };
            geo2.PostToDb();
            Assert.True(ClassCount(zeroDb.ToText(), "GEODATA") >= 1);

            // Pre-existing DICTIONARYVAR counted 0 is bumped to at least 1 when a dictionary variable is set.
            string dictVarZero = DxfFileEzdxfDrawings.R2018.Replace("\r\n", "\n");
            if (ClassCount(dictVarZero, "DICTIONARYVAR") == null)
            {
                dictVarZero = dictVarZero.Replace(
                    "  0\nENDSEC\n  0\nSECTION\n  2\nTABLES\n",
                    "  0\nCLASS\n  1\nDICTIONARYVAR\n  2\nAcDbDictionaryVar\n  3\nObjectDBX Classes\n 90\n0\n 91\n0\n280\n0\n281\n0\n  0\nENDSEC\n  0\nSECTION\n  2\nTABLES\n"
                );
            }
            DxfDatabase dvDb = DxfDatabase.Parse(dictVarZero);
            dvDb.CenterCrossSize = "0.2x";
            Assert.True(ClassCount(dvDb.ToText(), "DICTIONARYVAR") >= 1);
        }

        [Fact]
        public void Row14_XDataValidation_RejectsBadCodesUnbalancedBracesBadAppIdAndOversize_AndToleratesOldData()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);

            // Invalid group code inside 1000..1071 (AutoCAD rejects 1006 with ErrorStatus=53).
            Assert.Throws<ArgumentException>(() =>
                line.XData = new[] { new DxfTypedValue(1001, "GHAPP"), new DxfTypedValue(1006, "x") }
            );

            // Invalid APPID name (AutoCAD rejects BAD*APP with Error in APPID Table).
            Assert.Throws<ArgumentException>(() =>
                line.XData = new[] { new DxfTypedValue(1001, "BAD*APP"), new DxfTypedValue(1000, "x") }
            );

            // Unbalanced 1002 brace (AutoCAD AUDIT flags XData format Problem).
            Assert.Throws<ArgumentException>(() =>
                line.XData = new[]
                {
                    new DxfTypedValue(1001, "GHAPP"),
                    new DxfTypedValue(1002, "{"),
                    new DxfTypedValue(1000, "x"),
                }
            );
            Assert.Throws<ArgumentException>(() =>
                line.XData = new[] { new DxfTypedValue(1001, "GHAPP"), new DxfTypedValue(1002, "}") }
            );
            Assert.Throws<ArgumentException>(() =>
                line.XData = new[] { new DxfTypedValue(1001, "GHAPP"), new DxfTypedValue(1002, "bad") }
            );

            // Measured AutoCAD 2021 xdsize boundary (entmod, audit71): 32 strings of 250 chars (3 + 32 * 503 = 16099 <= 16383)
            // are accepted, whereas 33 strings of 250 chars (16602 > 16383) give "Too much extended object data - ignored".
            string chunk = new string('A', 250);
            var fits = new List<DxfTypedValue> { new DxfTypedValue(1001, "GHAPP") };
            for (int i = 0; i < 32; i++)
            {
                fits.Add(new DxfTypedValue(1000, chunk));
            }
            line.XData = fits;
            Assert.Equal(33, line.GetXDataForApplication("GHAPP").Count);

            var tooBig = new List<DxfTypedValue>(fits) { new DxfTypedValue(1000, chunk) };
            Assert.Throws<ArgumentException>(() => line.XData = tooBig);
            // Reset GHAPP before testing loaded-file tolerance below.
            line.XData = new[] { new DxfTypedValue(1001, "GHAPP") };

            // Valid XData on an entity whose existing XData from a loaded file has a minor fault succeeds.
            string dxfWithStray = db.ToText()
                .Replace("\r\n", "\n")
                .Replace(" 31\n0\n", " 31\n0\n1000\norphan\n1001\nOLDAPP\n1000\nkept\n");
            DxfDatabase loaded = DxfDatabase.Parse(dxfWithStray);
            DxfLine loadedLine = loaded.ModelSpace.OfType<DxfLine>().Single();
            loadedLine.XData = new[] { new DxfTypedValue(1001, "NEWAPP"), new DxfTypedValue(1000, "ok") };
            Assert.NotNull(loadedLine.GetXDataForApplication("NEWAPP"));
        }

        [Fact]
        public void Row14_FileReadUnmatchedXDataBrace_SurvivesInternalRewritesAndUnchangedAppWrites()
        {
            // Mirrors rv2-probe/Xd.cs: AutoCAD 2021 opens drawings whose XData carries an unmatched 1002 '{'
            // (probe14_brace_audit), so the library's own XData rewrites and copies must keep that data as-is.
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            var circle = new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 5);
            db.ModelSpace.AppendEntity(circle);
            var data = new[]
            {
                new DxfTypedValue(1001, "MYAPP"),
                new DxfTypedValue(1002, "{"),
                new DxfTypedValue(1000, "UNCLOSEDMARK"),
                new DxfTypedValue(1011, "1"),
                new DxfTypedValue(1021, "2"),
                new DxfTypedValue(1031, "3"),
                new DxfTypedValue(1002, "}"),
            };
            line.XData = data;
            circle.XData = data;

            string text = db.ToText().Replace("\r\n", "\n").Replace("\n1002\n}\n", "\n");
            Assert.DoesNotContain("\n1002\n}\n", text, StringComparison.Ordinal);

            DxfDatabase read = DxfDatabase.Parse(text);
            DxfLine l = read.ModelSpace.OfType<DxfLine>().Single();
            DxfCircle c = read.ModelSpace.OfType<DxfCircle>().Single();

            l.XDataTransformBy(GeoTransform3.Translation(new GeoVector3(5, 0, 0)));
            Assert.Equal("6", l.GetXDataForApplication("MYAPP").Single(g => g.TypeCode == 1011).Value.Trim());

            IReadOnlyList<DxfCurve> split = c.GetSplitCurves(new[] { 0.0, Math.PI });
            Assert.Equal(2, split.Count);
            var splitTarget = new DxfDatabase("AC1032");
            foreach (DxfCurve piece in split)
            {
                splitTarget.ModelSpace.AppendEntity(piece);
                Assert.NotNull(piece.GetXDataForApplication("MYAPP"));
            }

            l.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 0, 0)));
            Assert.Equal("11", l.GetXDataForApplication("MYAPP").Single(g => g.TypeCode == 1011).Value.Trim());

            var other = new DxfDatabase("AC1032");
            var cp = (DxfLine)l.Clone();
            other.ModelSpace.AppendEntity(cp);
            Assert.NotNull(cp.GetXDataForApplication("MYAPP"));

            // Public setter passing back the unchanged file-read app alongside a new valid app succeeds.
            var combined = new List<DxfTypedValue>(l.XData)
            {
                new DxfTypedValue(1001, "ADDEDAPP"),
                new DxfTypedValue(1000, "ok"),
            };
            l.XData = combined;
            Assert.NotNull(l.GetXDataForApplication("ADDEDAPP"));

            // Public setter modifying an app while leaving an unmatched brace still throws.
            Assert.Throws<ArgumentException>(() =>
                l.XData = new[]
                {
                    new DxfTypedValue(1001, "MYAPP"),
                    new DxfTypedValue(1002, "{"),
                    new DxfTypedValue(1000, "MODIFIED"),
                }
            );
        }

        [Fact]
        public void Row15_PlotSettingsSetterAndCopyFrom_DoNotOverwriteAcDbLayoutGroups()
        {
            // An R2000 layout whose AcDbPlotSettings lacks group 1 and group 76, while AcDbLayout has both.
            var r2000 = new DxfDatabase("AC1015");
            string text = r2000.ToText().Replace("\r\n", "\n");

            int layout1 = text.IndexOf("  1\nLayout1\n", StringComparison.Ordinal);
            Assert.True(layout1 > 0);
            int psMarker = text.LastIndexOf("100\nAcDbPlotSettings\n", layout1, StringComparison.Ordinal);
            int lyMarker = text.LastIndexOf("100\nAcDbLayout\n", layout1, StringComparison.Ordinal);
            string psPart = text.Substring(psMarker, lyMarker - psMarker).Replace("  1\n\n", string.Empty);
            string patched =
                text.Substring(0, psMarker)
                + psPart
                + text.Substring(lyMarker, layout1 - lyMarker)
                + "  1\nLayout1\n"
                + text.Substring(layout1 + "  1\nLayout1\n".Length);
            int ucsAt = patched.IndexOf("  1\nLayout1\n", StringComparison.Ordinal) + "  1\nLayout1\n".Length;
            patched = patched.Insert(ucsAt, " 76\n1\n");

            DxfDatabase loaded = DxfDatabase.Parse(patched);
            DxfLayout layout = loaded.Layouts.Single(l => l.LayoutName == "Layout1");

            layout.PlotSettingsName = "Setup1";
            Assert.Equal("Setup1", layout.PlotSettingsName);
            Assert.Equal("Layout1", layout.LayoutName);

            // CopyFrom an R2018 setup (which has 76 = 0) must not overwrite AcDbLayout's 76 = 1.
            var r2018 = new DxfDatabase("AC1032");
            r2018.NamedObjectsDictionary.SetAt("ACAD_PLOTSETTINGS", new DxfDBDictionary());
            var setup = new DxfPlotSettings();
            r2018.PlotSettingsDictionary.SetAt("A3", setup);
            layout.CopyFrom(setup);
            Assert.Equal("Layout1", layout.LayoutName);
            string layoutRec = Records(loaded.ToText()).Single(r => HandleOf(r) == layout.Handle);
            int afterLayoutMarker = layoutRec.IndexOf("100\nAcDbLayout\n", StringComparison.Ordinal);
            Assert.Contains(" 76\n1\n", layoutRec.Substring(afterLayoutMarker), StringComparison.Ordinal);
        }

        [Fact]
        public void Row16_R2000LayoutAndCopyFrom_DoNotEmitShadePlotGroups76To78()
        {
            var r2000 = new DxfDatabase("AC1015");
            var added = new DxfLayout { LayoutName = "Sheet2" };
            added.AddToLayoutDictionary(r2000, null);

            string addedRec = Records(r2000.ToText()).Single(r => HandleOf(r) == added.Handle);
            int lyAt = addedRec.IndexOf("100\nAcDbLayout\n", StringComparison.Ordinal);
            string psPart = addedRec.Substring(0, lyAt);
            Assert.DoesNotContain("\n 76\n", psPart, StringComparison.Ordinal);
            Assert.DoesNotContain("\n 77\n", psPart, StringComparison.Ordinal);
            Assert.DoesNotContain("\n 78\n", psPart, StringComparison.Ordinal);

            var r2018 = new DxfDatabase("AC1032");
            r2018.NamedObjectsDictionary.SetAt("ACAD_PLOTSETTINGS", new DxfDBDictionary());
            var setup = new DxfPlotSettings();
            r2018.PlotSettingsDictionary.SetAt("A3", setup);
            added.CopyFrom(setup);

            string afterCopy = Records(r2000.ToText()).Single(r => HandleOf(r) == added.Handle);
            string psAfter = afterCopy.Substring(0, afterCopy.IndexOf("100\nAcDbLayout\n", StringComparison.Ordinal));
            Assert.DoesNotContain("\n 76\n", psAfter, StringComparison.Ordinal);
            Assert.DoesNotContain("\n 77\n", psAfter, StringComparison.Ordinal);
            Assert.DoesNotContain("\n 78\n", psAfter, StringComparison.Ordinal);
        }

        [Fact]
        public void Row17_TextSettersInDatabase_RejectLineBreaks()
        {
            var db = new DxfDatabase("AC1032");
            DxfLayout layout = db.Layouts.First();
            Assert.Throws<ArgumentException>(() => layout.PlotSettingsName = "A\n0\nEOF");
            Assert.Throws<ArgumentException>(() => layout.PlotConfigurationName = "A\rB");

            var ts = new DxfTableStyle();
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt("TS1", ts);
            Assert.Throws<ArgumentException>(() => ts.Description = "line1\nline2");
            Assert.Throws<ArgumentException>(() => ts.SetFormat("a\nb", DxfRowType.DataRow));
            ts.AddCellStyle("User1", "Data");
            Assert.Throws<ArgumentException>(() => ts.RenameCellStyle("User1", "Bad\nName"));

            Assert.Throws<ArgumentException>(() => db.CenterCrossSize = "0.1x\n");
            Assert.Throws<ArgumentException>(() => db.CenterLayer = "0\nBAD");

            Assert.Throws<ArgumentException>(() => new DxfRasterImageDef("a\nb.png", new GeoVector2(10, 10)));
            var img = new DxfRasterImageDef("ok.png", new GeoVector2(10, 10));
            Assert.Throws<ArgumentException>(() => img.SourceFileName = "bad\r\n.png");

            Assert.Throws<ArgumentException>(() => new DxfPdfDefinition("a\nb.pdf", "1"));
            Assert.Throws<ArgumentException>(() => new DxfPdfDefinition("a.pdf", "1\n2"));
            var pdf = new DxfPdfDefinition("ok.pdf", "1");
            Assert.Throws<ArgumentException>(() => pdf.SourceFileName = "bad\n.pdf");
        }

        [Fact]
        public void Row19_PurgeAndCountHardReferences_DoNotCountDimStyleTableHead340()
        {
            var db = new DxfDatabase("AC1032");
            var unused = new DxfDimStyleTableRecord { Name = "GH_UNUSED_DIM" };
            db.DimStyleTable.Add(unused);

            var counts = new int[1];
            db.CountHardReferences(new DxfDBObject[] { unused }, counts);
            Assert.Equal(0, counts[0]);

            IReadOnlyList<DxfDBObject> free = db.Purge(new DxfDBObject[] { unused });
            Assert.Contains(unused, free);
        }

        [Fact]
        public void Row20_SummaryInfoOnR2000WithExistingTitleHeader_UpdatesWithoutThrowing()
        {
            var r2000 = new DxfDatabase("AC1015");
            string withTitle = r2000
                .ToText()
                .Replace("\r\n", "\n")
                .Replace("  9\n$HANDSEED\n", "  9\n$TITLE\n  1\nOldTitle\n  9\n$HANDSEED\n");
            DxfDatabase db = DxfDatabase.Parse(withTitle);

            db.SummaryInfo = new DxfDatabaseSummaryInfoBuilder(db.SummaryInfo)
            {
                Title = "NewTitle",
            }.ToDatabaseSummaryInfo();

            Assert.Equal("NewTitle", DxfDatabase.Parse(db.ToText()).SummaryInfo.Title);
        }

        [Fact]
        public void Row21_LinetypeClearingDashText_OmitsComplexGroupsAfter74Zero_AndChecksErasedStyle()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfTextStyleTableRecord standard = db.TextStyleTable["Standard"];
            var lt = new DxfLinetypeTableRecord { Name = "GH_COMPLEX", NumDashes = 2 };
            lt.SetDashLengthAt(0, 0.5);
            lt.SetDashLengthAt(1, -0.2);
            lt.SetTextAt(1, "GAS");
            lt.SetShapeStyleAt(1, standard);
            lt.SetShapeScaleAt(1, 0.1);
            db.LinetypeTable.Add(lt);

            lt.SetTextAt(1, string.Empty);
            string rec = Records(db.ToText()).Single(r => HandleOf(r) == lt.Handle);
            Assert.DoesNotContain("\n 75\n", rec, StringComparison.Ordinal);
            Assert.DoesNotContain("\n340\n", rec, StringComparison.Ordinal);
            Assert.DoesNotContain("\n 46\n", rec, StringComparison.Ordinal);

            // Erased text style is rejected by SetShapeStyleAt and AddTo.
            var tempStyle = new DxfTextStyleTableRecord { Name = "GH_GONE_STYLE" };
            db.TextStyleTable.Add(tempStyle);
            var lt2 = new DxfLinetypeTableRecord { Name = "GH_COMPLEX2", NumDashes = 1 };
            lt2.SetDashLengthAt(0, -0.2);
            lt2.SetTextAt(0, "X");
            lt2.SetShapeStyleAt(0, tempStyle);
            tempStyle.Erase();

            Assert.Throws<ArgumentException>(() => lt.SetShapeStyleAt(1, tempStyle));
            Assert.Throws<ArgumentException>(() => db.LinetypeTable.Add(lt2));

            // Setting style and scale BEFORE text preserves both and writes valid complex groups once text is set.
            var ltOrder = new DxfLinetypeTableRecord { Name = "GH_ORDER", NumDashes = 2 };
            ltOrder.SetDashLengthAt(0, 0.5);
            ltOrder.SetDashLengthAt(1, -0.2);
            ltOrder.SetShapeStyleAt(1, standard);
            ltOrder.SetShapeScaleAt(1, 0.1);
            Assert.Same(standard, ltOrder.ShapeStyleAt(1));
            Assert.Equal(0.1, ltOrder.ShapeScaleAt(1));
            ltOrder.SetTextAt(1, "GAS");
            db.LinetypeTable.Add(ltOrder);

            string orderRec = Records(db.ToText()).Single(r => HandleOf(r) == ltOrder.Handle);
            Assert.Contains("\n 74\n2\n", orderRec, StringComparison.Ordinal);
            Assert.Contains("\n340\n" + standard.Handle + "\n", orderRec, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\n 46\n0.1\n", orderRec, StringComparison.Ordinal);
            Assert.Contains("\n  9\nGAS\n", orderRec, StringComparison.Ordinal);

            // Same style-before-text order on an already-resident simple dash.
            var ltRes = new DxfLinetypeTableRecord { Name = "GH_ORDER_RES", NumDashes = 2 };
            ltRes.SetDashLengthAt(0, 0.5);
            ltRes.SetDashLengthAt(1, -0.2);
            db.LinetypeTable.Add(ltRes);
            ltRes.SetShapeStyleAt(1, standard);
            ltRes.SetShapeScaleAt(1, 0.25);
            Assert.Same(standard, ltRes.ShapeStyleAt(1));
            Assert.Equal(0.25, ltRes.ShapeScaleAt(1));
            // Record must not emit complex groups after 74 = 0 before text/shape is set.
            string preRec = Records(db.ToText()).Single(r => HandleOf(r) == ltRes.Handle);
            Assert.DoesNotContain("\n340\n", preRec, StringComparison.Ordinal);
            Assert.DoesNotContain("\n 46\n", preRec, StringComparison.Ordinal);
            ltRes.SetTextAt(1, "HW");
            string postRec = Records(db.ToText()).Single(r => HandleOf(r) == ltRes.Handle);
            Assert.Contains("\n 74\n2\n", postRec, StringComparison.Ordinal);
            Assert.Contains("\n340\n" + standard.Handle + "\n", postRec, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\n 46\n0.25\n", postRec, StringComparison.Ordinal);
            Assert.Contains("\n  9\nHW\n", postRec, StringComparison.Ordinal);

            // On R12, no-op complex setters return quietly while real complex edits throw.
            DxfDatabase r12 = DxfDatabase.Parse(DxfFileEzdxfDrawings.R12);
            var r12Lt = new DxfLinetypeTableRecord { Name = "GH_R12", NumDashes = 1 };
            r12Lt.SetDashLengthAt(0, 0.5);
            r12.LinetypeTable.Add(r12Lt);
            r12Lt.SetTextAt(0, string.Empty);
            r12Lt.SetShapeStyleAt(0, null);
            r12Lt.SetShapeScaleAt(0, 0.0);
            r12Lt.SetShapeNumberAt(0, 0);
            r12Lt.SetShapeIsUcsOrientedAt(0, false);
            Assert.Throws<InvalidOperationException>(() => r12Lt.SetTextAt(0, "GAS"));
            Assert.Throws<InvalidOperationException>(() => r12Lt.SetShapeScaleAt(0, 1.0));
        }

        [Fact]
        public void Row22_BindDependentSymbols_RenamesStyleAndDimStyleReferences()
        {
            var db = new DxfDatabase("AC1032");
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "XREF_TMP_STYLE" });
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "XREF_TMP_DIM" });
            var dimBlock = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(dimBlock);
            var text = new DxfDBText
            {
                Position = new GeoPoint3(0, 0, 0),
                Height = 2.5,
                TextString = "hi",
                TextStyleName = "XREF_TMP_STYLE",
            };
            db.ModelSpace.AppendEntity(text);
            var dim = new DxfAlignedDimension(
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(5, 5, 0),
                string.Empty,
                db.DimStyleTable["XREF_TMP_DIM"]
            )
            {
                DimBlock = dimBlock,
            };
            db.ModelSpace.AppendEntity(dim);

            string raw = db.ToText()
                .Replace("\r\n", "\n")
                .Replace("XREF_TMP_STYLE", "XREF|MyStyle")
                .Replace("XREF_TMP_DIM", "XREF|MyDim");
            DxfDatabase loaded = DxfDatabase.Parse(raw);

            Assert.Equal(1, loaded.BindDependentSymbols("STYLE", new[] { "XREF|MyStyle" }));
            Assert.Equal(1, loaded.BindDependentSymbols("DIMSTYLE", new[] { "XREF|MyDim" }));

            DxfDBText boundText = loaded.ModelSpace.OfType<DxfDBText>().Single();
            DxfAlignedDimension boundDim = loaded.ModelSpace.OfType<DxfAlignedDimension>().Single();
            Assert.Equal("XREF$0$MyStyle", boundText.TextStyleName);
            Assert.Equal("XREF$0$MyDim", boundDim.DimensionStyleName);
        }
    }
}
