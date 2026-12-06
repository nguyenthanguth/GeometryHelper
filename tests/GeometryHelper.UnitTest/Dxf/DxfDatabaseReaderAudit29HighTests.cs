using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for audit29 HIGH findings whose first file is under <c>Database/</c> or <c>Reader/</c>:
    /// rows R1, D1, D2, D3, D4, D5, D6, D7, D8, D9 and D10 (E4 verified NOT REAL in AutoCAD 2021).
    /// </summary>
    public class DxfDatabaseReaderAudit29HighTests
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
        public void R1_DxfWriter_LargeEllipseAndExtremeExtents_NeverWriteNaNOrInfinity()
        {
            string dxf2 = new DxfWriter()
                .Add(new GeoEllipse2(GeoPoint2.Origin, new GeoVector2(0, 1), 1e155, 1.0))
                .ToString();
            Assert.DoesNotContain("NaN", dxf2, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Infinity", dxf2, StringComparison.OrdinalIgnoreCase);

            string dxf3 = new DxfWriter()
                .Add(new GeoEllipse3(GeoPoint3.Origin, new GeoVector3(0, 0, 1), new GeoVector3(0, 1, 0), 1e155, 1.0))
                .ToString();
            Assert.DoesNotContain("NaN", dxf3, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Infinity", dxf3, StringComparison.OrdinalIgnoreCase);

            string dxfPoints = new DxfWriter().Add(new GeoPoint2(-1e308, 0)).Add(new GeoPoint2(1e308, 0)).ToString();
            Assert.DoesNotContain("NaN", dxfPoints, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Infinity", dxfPoints, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void D1_LayoutCopyFrom_DoesNotOverwriteAcDbLayoutGroupsWhenPlotSettingsOmitsCodes1Or76()
        {
            var srcDb = new DxfDatabase("AC1032");
            srcDb.NamedObjectsDictionary.SetAt("ACAD_PLOTSETTINGS", new DxfDBDictionary());
            DxfPlotSettings srcInit = new DxfPlotSettings();
            srcDb.PlotSettingsDictionary.SetAt("SetupA", srcInit);
            srcInit.PlotSettingsName = "SetupA";
            string srcText = srcDb.ToText().Replace("\r\n", "\n");
            string srcRec = Records(srcText)
                .First(r =>
                    r.StartsWith("  0\nPLOTSETTINGS\n", StringComparison.Ordinal) && r.Contains("\n  1\nSetupA\n")
                );
            string srcRec76 = srcRec.Contains("\n 76\n")
                ? srcRec.Replace("\n 76\n0\n", "\n 76\n2\n")
                : srcRec + " 76\n2\n";
            DxfDatabase srcParsed = DxfDatabase.Parse(srcText.Replace(srcRec, srcRec76));
            DxfPlotSettings src = (DxfPlotSettings)srcParsed.PlotSettingsDictionary.GetAt("SetupA");

            // Build a drawing whose Layout1 omits groups 1 and 76 in AcDbPlotSettings while keeping group 1 and 76 in AcDbLayout.
            var destDb = new DxfDatabase("AC1032");
            string text = destDb.ToText().Replace("\r\n", "\n");
            string layout1Record = Records(text)
                .First(r => r.StartsWith("  0\nLAYOUT\n", StringComparison.Ordinal) && r.Contains("\n  1\nLayout1\n"));
            int psStart = layout1Record.IndexOf("100\nAcDbPlotSettings\n", StringComparison.Ordinal);
            int layStart = layout1Record.IndexOf("100\nAcDbLayout\n", StringComparison.Ordinal);
            Assert.True(psStart > 0 && layStart > psStart);

            string psPart = layout1Record.Substring(psStart, layStart - psStart);
            string[] psLines = psPart.Split('\n');
            var strippedPs = new List<string>();
            for (int i = 0; i + 1 < psLines.Length; i += 2)
            {
                string c = psLines[i].Trim();
                if (c == "1" || c == "76")
                {
                    continue;
                }

                strippedPs.Add(psLines[i]);
                strippedPs.Add(psLines[i + 1]);
            }

            string layPart = layout1Record.Substring(layStart);
            layPart = layPart.Contains("\n 76\n")
                ? System.Text.RegularExpressions.Regex.Replace(layPart, @"\n 76\n[^\n]+\n", "\n 76\n3\n")
                : layPart + " 76\n3\n";

            string editedRecord = layout1Record.Substring(0, psStart) + string.Join("\n", strippedPs) + "\n" + layPart;
            string editedText = text.Replace(layout1Record, editedRecord);
            DxfDatabase parsed = DxfDatabase.Parse(editedText);
            DxfLayout layout = (DxfLayout)parsed.LayoutDictionary.GetAt("Layout1");

            layout.CopyFrom(src);

            Assert.Equal("Layout1", layout.LayoutName);
            Assert.Equal("SetupA", layout.PlotSettingsName);
            Assert.Equal(DxfPlotSettingsShadePlotType.Hidden, layout.ShadePlot);

            // AcDbLayout's group 76 (UCS orthographic = 3) must stay 3, not be overwritten by ShadePlot (= 2).
            string afterRecord = Records(parsed.ToText().Replace("\r\n", "\n"))
                .First(r => r.StartsWith("  0\nLAYOUT\n", StringComparison.Ordinal) && r.Contains("\n  1\nLayout1\n"));
            string afterLay = afterRecord.Substring(afterRecord.IndexOf("100\nAcDbLayout\n", StringComparison.Ordinal));
            Assert.Contains("\n 76\n3\n", afterLay);
        }

        [Fact]
        public void D2_RadianAngleSetters_RejectOverflowingDegreesInsteadOfWritingInfinity()
        {
            var db = new DxfDatabase("AC1032");
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Angbase = double.MaxValue);

            var lt = new DxfLinetypeTableRecord { Name = "DASHED_S", NumDashes = 1 };
            db.LinetypeTable.Add(lt);
            Assert.Throws<ArgumentOutOfRangeException>(() => lt.SetShapeRotationAt(0, double.MaxValue));

            DxfViewportTableRecord vp = db.ViewportTable.Cast<DxfViewportTableRecord>().First();
            Assert.Throws<ArgumentException>(() => vp.SnapAngle = double.MaxValue);

            DxfDimStyleTableRecord dimStyle = db.DimStyleTable.Cast<DxfDimStyleTableRecord>().First();
            Assert.Throws<ArgumentOutOfRangeException>(() => dimStyle.Dimjogang = double.MaxValue);

            var mlineSettings = new DxfMlineStyleSettings { StartAngle = 1e308 };
            Assert.Throws<ArgumentException>(() => db.AddMlineStyle("BAD_ML", mlineSettings));

            string saved = db.ToText();
            Assert.DoesNotContain("Infinity", saved, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("NaN", saved, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void D3_DynamicBlockParametersAndStretchActions_RejectNonFiniteCoordinates()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B1" };
            db.BlockTable.Add(block);
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            block.AppendEntity(line);

            Assert.Throws<ArgumentException>(() =>
                block.AddLinearParameter(
                    "D",
                    string.Empty,
                    new GeoPoint3(double.PositiveInfinity, 0, 0),
                    GeoPoint3.Origin,
                    1.0,
                    null
                )
            );

            DxfBlockLinearParameter lin = block.AddLinearParameter(
                "D",
                string.Empty,
                GeoPoint3.Origin,
                new GeoPoint3(10, 0, 0),
                1.0,
                null
            );
            Assert.Throws<ArgumentException>(() =>
                block.AddStretchAction(
                    lin,
                    new GeoPoint2(double.NegativeInfinity, 0),
                    new GeoPoint2(10, 10),
                    new DxfEntity[] { line }
                )
            );

            DxfBlockPolarParameter polar = block.AddPolarParameter(
                "P",
                string.Empty,
                "Ang",
                string.Empty,
                GeoPoint3.Origin,
                new GeoPoint3(10, 0, 0),
                1.0,
                null,
                null
            );
            Assert.Throws<ArgumentException>(() =>
                block.AddPolarStretchAction(
                    polar,
                    new GeoPoint2(double.NegativeInfinity, 0),
                    new GeoPoint2(10, 10),
                    new DxfEntity[] { line },
                    Array.Empty<DxfEntity>()
                )
            );
        }

        [Fact]
        public void D4_SetHeader_RejectsControlCharactersAndNormalizesCase()
        {
            var db = new DxfDatabase("AC1032");
            Assert.Throws<ArgumentException>(() => db.SetHeader("$FOO\n0\nENDSEC", new DxfTypedValue(70, "1")));
            Assert.Throws<ArgumentException>(() => db.SetHeader("$FOO\rBAR", new DxfTypedValue(70, "1")));

            db.SetHeader("$ltscale", new DxfTypedValue(40, "2.5"));
            string saved = db.ToText().Replace("\r\n", "\n");
            Assert.DoesNotContain("\n$ltscale\n", saved);
            Assert.Equal(2.5, db.Ltscale, 6);
        }

        [Fact]
        public void D5_SetBinaryDataForKey_ValidatesKeyBeforeCreatingExtensionDictionary()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);

            Assert.Throws<ArgumentException>(() => line.SetBinaryDataForKey("bad\nkey", new byte[] { 1 }));
            Assert.Null(line.ExtensionDictionary);

            Assert.Throws<ArgumentException>(() => line.SetBinaryDataForKey(string.Empty, new byte[] { 1 }));
            Assert.Null(line.ExtensionDictionary);
        }

        [Fact]
        public void D6_DictionaryAndFieldOperations_DoNotMatchObjectsFromAnotherDatabaseWithSameHandle()
        {
            var db1 = new DxfDatabase("AC1032");
            var db2 = new DxfDatabase("AC1032");
            var xr1 = new DxfXrecord();
            var xr2 = new DxfXrecord();
            db1.NamedObjectsDictionary.SetAt("K1", xr1);
            db2.NamedObjectsDictionary.SetAt("K2", xr2);
            Assert.Equal(xr1.Handle, xr2.Handle);

            Assert.False(db1.NamedObjectsDictionary.Contains(xr2));
            Assert.Throws<KeyNotFoundException>(() => db1.NamedObjectsDictionary.NameAt(xr2));
            Assert.Throws<KeyNotFoundException>(() => db1.NamedObjectsDictionary.Remove(xr2));
            Assert.True(db1.NamedObjectsDictionary.Contains("K1"));
            Assert.False(xr1.IsErased);

            var t1 = new DxfDBText
            {
                Position = GeoPoint3.Origin,
                Height = 2.5,
                TextString = "a",
            };
            var t2 = new DxfDBText
            {
                Position = GeoPoint3.Origin,
                Height = 2.5,
                TextString = "b",
            };
            db1.ModelSpace.AppendEntity(t1);
            db2.ModelSpace.AppendEntity(t2);
            DxfField f1 = t1.SetField(new DxfField("%<\\AcVar Login>%"));
            DxfField f2 = t2.SetField(new DxfField("%<\\AcVar Login>%"));
            Assert.Equal(f1.Handle, f2.Handle);

            Assert.Throws<ArgumentException>(() => t1.RemoveField(f2));
            Assert.NotNull(t1.GetField());
        }

        [Fact]
        public void D7_ClonedAnnotativeEntityAndMLeaderAddContext_RegisterAndCountContextClasses()
        {
            var db1 = new DxfDatabase("AC1032");
            db1.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1,
                        DrawingUnits = 1,
                    }
                );
            var text = new DxfDBText
            {
                Position = GeoPoint3.Origin,
                Height = 2.5,
                TextString = "hi",
            };
            db1.ModelSpace.AppendEntity(text);
            text.Annotative = DxfAnnotativeStates.True;

            var db2 = new DxfDatabase("AC1032");
            db2.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1,
                        DrawingUnits = 1,
                    }
                );
            var clone = (DxfDBText)text.Clone();
            db2.ModelSpace.AppendEntity(clone);

            string saved2 = db2.ToText();
            Assert.True(ClassCount(saved2, "ACDB_TEXTOBJECTCONTEXTDATA_CLASS") >= 1);

            // MULTILEADER AddContext registers and counts ACDB_MLEADEROBJECTCONTEXTDATA_CLASS even if CLASSES had 91 = 0 or lacked it.
            var db3 = new DxfDatabase("AC1032");
            db3.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            db3.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());
            db3.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1,
                        DrawingUnits = 1,
                    }
                );
            var ml = new DxfMLeader();
            ml.MText = new DxfMText { Contents = "Note", TextHeight = 2.5 };
            int idx = ml.AddLeader();
            int ll = ml.AddLeaderLine(idx);
            ml.AddFirstVertex(ll, new GeoPoint3(0, 0, 0));
            ml.AddLastVertex(ll, new GeoPoint3(10, 10, 0));
            db3.ModelSpace.AppendEntity(ml);
            ml.Annotative = DxfAnnotativeStates.True;

            string stripped = db3.ToText()
                .Replace("\r\n", "\n")
                .Replace(
                    "  1\nACDB_MLEADEROBJECTCONTEXTDATA_CLASS\n  2\nAcDbMLeaderObjectContextData\n  3\nObjectDBX Classes\n 90\n1153\n 91\n1\n",
                    "  1\nACDB_MLEADEROBJECTCONTEXTDATA_CLASS\n  2\nAcDbMLeaderObjectContextData\n  3\nObjectDBX Classes\n 90\n1153\n 91\n0\n"
                );
            DxfDatabase parsed3 = DxfDatabase.Parse(stripped);
            DxfMLeader parsedMl = parsed3.ModelSpace.OfType<DxfMLeader>().First();
            DxfObjectContextCollection scales = parsed3.ObjectContextManager.GetContextCollection(
                "ACDB_ANNOTATIONSCALES"
            );
            var scale2 = new DxfAnnotationScale
            {
                Name = "1:2",
                PaperUnits = 1,
                DrawingUnits = 2,
            };
            scales.AddContext(scale2);
            parsedMl.AddContext(scales.GetContext("1:2"));

            Assert.True(ClassCount(parsed3.ToText(), "ACDB_MLEADEROBJECTCONTEXTDATA_CLASS") >= 1);
        }

        [Fact]
        public void D8_MLeaderAddContext_ScalesFull3x3BlockMatrixAndHandlesThreeLeaders()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            db.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());
            db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1,
                        DrawingUnits = 1,
                    }
                );
            var blk = new DxfBlockTableRecord { Name = "SYM" };
            db.BlockTable.Add(blk);
            blk.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 2.0));

            var ml = new DxfMLeader();
            int idx = ml.AddLeader();
            int ll = ml.AddLeaderLine(idx);
            ml.AddFirstVertex(ll, new GeoPoint3(0, 0, 0));
            ml.AddLastVertex(ll, new GeoPoint3(10, 10, 0));
            db.ModelSpace.AppendEntity(ml);
            ml.BlockContent = blk;
            ml.BlockRotation = Math.PI / 2.0; // 90 deg: m00=0, m01=-1, m10=1, m11=0
            ml.Annotative = DxfAnnotativeStates.True;

            DxfObjectContextCollection scales = db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");
            scales.AddContext(
                new DxfAnnotationScale
                {
                    Name = "1:2",
                    PaperUnits = 1,
                    DrawingUnits = 2,
                }
            );
            ml.AddContext(scales.GetContext("1:2"));

            string saved = db.ToText().Replace("\r\n", "\n");
            List<string> contexts = Records(saved)
                .Where(r => r.StartsWith("  0\nACDB_MLEADEROBJECTCONTEXTDATA_CLASS\n", StringComparison.Ordinal))
                .ToList();
            Assert.Equal(2, contexts.Count);

            // Second context has factor 2: off-diagonal rotation entries m01=-1, m10=1 must scale to -2, +2.
            string second = contexts[1];
            string[] lines = second.Split('\n');
            var m47 = new List<double>();
            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "47")
                {
                    m47.Add(double.Parse(lines[i + 1].Trim(), CultureInfo.InvariantCulture));
                }
            }

            Assert.Equal(16, m47.Count);
            Assert.Equal(-2.0, m47[1], 6);
            Assert.Equal(2.0, m47[4], 6);
            Assert.Equal(2.0, m47[10], 6);
            Assert.Equal(1.0, m47[15], 6);

            // Part (a): 3-leader MLeader with along < 0 should take the multi-leader branch (leaders.Count >= 2), same as 2 leaders.
            var db3 = new DxfDatabase("AC1032");
            db3.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            db3.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());
            db3.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1,
                        DrawingUnits = 1,
                    }
                );
            var ml3 = new DxfMLeader();
            ml3.MText = new DxfMText { Contents = "Three", TextHeight = 2.5 };
            int l0 = ml3.AddLeader();
            int ll0 = ml3.AddLeaderLine(l0);
            ml3.AddFirstVertex(ll0, new GeoPoint3(20, 0, 0));
            ml3.AddLastVertex(ll0, new GeoPoint3(10, 10, 0));
            int l1 = ml3.AddLeader();
            int ll1 = ml3.AddLeaderLine(l1);
            ml3.AddFirstVertex(ll1, new GeoPoint3(20, 10, 0));
            ml3.AddLastVertex(ll1, new GeoPoint3(10, 10, 0));
            int l2 = ml3.AddLeader();
            int ll2 = ml3.AddLeaderLine(l2);
            ml3.AddFirstVertex(ll2, new GeoPoint3(20, 20, 0));
            ml3.AddLastVertex(ll2, new GeoPoint3(10, 10, 0));
            ml3.TextLocation = new GeoPoint3(0, 10, 0);
            db3.ModelSpace.AppendEntity(ml3);
            ml3.Annotative = DxfAnnotativeStates.True;

            DxfObjectContextCollection s3 = db3.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");
            s3.AddContext(
                new DxfAnnotationScale
                {
                    Name = "1:2",
                    PaperUnits = 1,
                    DrawingUnits = 2,
                }
            );
            ml3.AddContext(s3.GetContext("1:2"));

            List<string> ctx3 = Records(db3.ToText().Replace("\r\n", "\n"))
                .Where(r => r.StartsWith("  0\nACDB_MLEADEROBJECTCONTEXTDATA_CLASS\n", StringComparison.Ordinal))
                .ToList();
            Assert.Equal(2, ctx3.Count);
            // In multi-leader mode, newBase equals oldBase (newEnd == oldBase) rather than shifting with single-leader along < 0.
            double baseX0 = ReadContextGroup(ctx3[0], 10);
            double baseX1 = ReadContextGroup(ctx3[1], 10);
            Assert.Equal(baseX0, baseX1, 6);
        }

        private static double ReadContextGroup(string record, int targetCode)
        {
            string[] lines = record.Split('\n');
            bool inScale = false;
            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim(), CultureInfo.InvariantCulture);
                string val = lines[i + 1].Trim();
                if (code == 100 && val == "AcDbAnnotScaleObjectContextData")
                {
                    inScale = true;
                }
                else if (inScale && code == targetCode)
                {
                    return double.Parse(val, CultureInfo.InvariantCulture);
                }
            }

            throw new InvalidOperationException("Group " + targetCode + " not found.");
        }

        [Fact]
        public void D9_OsnapPointRef_RejectsNonFiniteLastPointAndControlCharsInHandles()
        {
            var valid = new DxfOsnapPointRef(0, DxfOsnapType.Endpoint, "1A", 0, 0.0, GeoPoint3.Origin, null);
            Assert.Throws<ArgumentException>(() => valid.WithLastPoint(new GeoPoint3(double.NaN, 0, 0)));
            Assert.Throws<ArgumentException>(() => valid.WithLastPoint(new GeoPoint3(double.PositiveInfinity, 0, 0)));

            Assert.Throws<ArgumentException>(() =>
                new DxfOsnapPointRef(0, DxfOsnapType.Endpoint, "1A\n999\nBAD", 0, 0.0, GeoPoint3.Origin, null)
            );
            Assert.Throws<ArgumentException>(() =>
                new DxfOsnapPointRef(0, DxfOsnapType.Intersection, "1A", 0, 0.0, GeoPoint3.Origin, "2B\rBAD")
            );
        }

        [Fact]
        public void D10_TableStyleSetTextStyleAndMLeaderStyleDefaultMText_RejectOrEscapeLineBreaks()
        {
            var tableStyle = new DxfTableStyle();
            Assert.Throws<ArgumentException>(() => tableStyle.SetTextStyle("Bad\nName", DxfRowType.DataRow));
            Assert.Throws<ArgumentException>(() => tableStyle.SetTextStyle("Bad\rName", DxfRowType.DataRow));

            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            var mleaderStyle = new DxfMLeaderStyle();
            db.MLeaderStyleDictionary.SetAt("MYML", mleaderStyle);

            // An MTEXT read from DXF with ^J carries a raw '\n' in Contents.
            var mtDb = new DxfDatabase("AC1032");
            var seedMt = new DxfMText
            {
                Location = GeoPoint3.Origin,
                TextHeight = 2.5,
                Contents = "PLACEHOLDER",
            };
            mtDb.ModelSpace.AppendEntity(seedMt);
            DxfDatabase mtParsed = DxfDatabase.Parse(mtDb.ToText().Replace("PLACEHOLDER", "Line1^JLine2^ X"));
            DxfMText mtextWithNewline = mtParsed.ModelSpace.OfType<DxfMText>().First();
            Assert.Equal("Line1\nLine2^X", mtextWithNewline.Contents);

            mleaderStyle.DefaultMText = mtextWithNewline;

            string saved = db.ToText();
            // Group 300 must not contain a raw newline splitting the DXF pair stream.
            DxfDatabase reparsed = DxfDatabase.Parse(saved);
            DxfMLeaderStyle reloaded = (DxfMLeaderStyle)reparsed.MLeaderStyleDictionary.GetAt("MYML");
            Assert.Equal("Line1\nLine2^X", reloaded.DefaultMText.Contents);
        }
    }
}
