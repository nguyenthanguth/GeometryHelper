using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for audit29 MEDIUM findings whose first file is under <c>Database/</c> or <c>Reader/</c>:
    /// rows R3, R4, R5, R6, R7, D11, D12, D13, D15, D16, D17, D18, D19 and D20 (R2 and D14 verified NOT REAL).
    /// </summary>
    public class DxfDatabaseReaderAudit29MediumTests
    {
        private static string G(params object[] pairs)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < pairs.Length; i += 2)
            {
                sb.Append(Convert.ToString(pairs[i], CultureInfo.InvariantCulture))
                    .Append('\n')
                    .Append(Convert.ToString(pairs[i + 1], CultureInfo.InvariantCulture))
                    .Append('\n');
            }

            return sb.ToString();
        }

        [Fact]
        public void R3_DxfReader_Skips999CommentsBetweenSectionAndSectionName()
        {
            string dxf =
                "0\nSECTION\n999\nheader note\n2\nHEADER\n9\n$ACADVER\n1\nAC1032\n0\nENDSEC\n"
                + "0\nSECTION\n999\nentities note\n2\nENTITIES\n"
                + "0\nTEXT\n8\n0\n10\n0\n20\n0\n30\n0\n40\n2.5\n1\ncaf\u00E9\n"
                + "0\nENDSEC\n0\nEOF\n";

            DxfDocument doc = DxfReader.Parse(dxf, new DxfReadOptions { Tolerance = Tolerance.Default });
            Assert.Single(doc.Shapes);
            Assert.Equal("caf\u00E9", Assert.IsType<DxfText>(doc.Shapes[0].Shape).Value);

            // Also verify byte stream with UTF-8 R2018 and 999 between SECTION and HEADER decodes UTF-8, not cp1252.
            using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(dxf)))
            {
                DxfDocument fromBytes = DxfReader.Read(ms, new DxfReadOptions { Tolerance = Tolerance.Default });
                Assert.Single(fromBytes.Shapes);
                Assert.Equal("caf\u00E9", Assert.IsType<DxfText>(fromBytes.Shapes[0].Shape).Value);
            }
        }

        [Fact]
        public void R4_ReadSpline_ScalesFitToleranceWhenToMillimetersIsTrue()
        {
            // Construct a valid cubic spline in meters ($INSUNITS = 6, scale = 1000) with fit points and deliberately shifted control point
            // such that control points deviate by 5e-10 m (= 5e-7 mm > 1e-10 mm), and fitTolerance (44) = 1e-12 m (= 1e-9 mm > 1e-10 mm).
            // Without scaling fitTolerance, FitsAnew sees 1e-12 <= 1e-10 (SeamGap) and refits! With scaling, 1e-9 > 1e-10 so it does NOT refit.
            var fit = new List<GeoPoint3>
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(1, 1, 0),
                new GeoPoint3(2, 0, 0),
                new GeoPoint3(3, 1, 0),
            };
            var ctrl = new List<GeoPoint3>
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(0.5, 0.5, 0),
                new GeoPoint3(1, 1.5, 0),
                new GeoPoint3(2, -0.5, 0),
                new GeoPoint3(2.5, 0.5, 0),
                new GeoPoint3(3, 1, 0),
            };
            var knots = new List<double> { 0, 0, 0, 0, 1, 2, 3, 3, 3, 3 };

            var sb = new StringBuilder();
            sb.Append(G(0, "SECTION", 2, "HEADER", 9, "$INSUNITS", 70, 6, 0, "ENDSEC"));
            sb.Append(G(0, "SECTION", 2, "ENTITIES"));
            sb.Append(
                G(0, "SPLINE", 8, "0", 70, 8, 71, 3, 72, knots.Count, 73, ctrl.Count, 74, fit.Count, 44, "1E-12")
            );
            foreach (double k in knots)
            {
                sb.Append(G(40, k.ToString("R", CultureInfo.InvariantCulture)));
            }

            foreach (GeoPoint3 p in ctrl)
            {
                sb.Append(
                    G(
                        10,
                        p.X.ToString("R", CultureInfo.InvariantCulture),
                        20,
                        p.Y.ToString("R", CultureInfo.InvariantCulture),
                        30,
                        "0"
                    )
                );
            }

            foreach (GeoPoint3 p in fit)
            {
                sb.Append(
                    G(
                        11,
                        p.X.ToString("R", CultureInfo.InvariantCulture),
                        21,
                        p.Y.ToString("R", CultureInfo.InvariantCulture),
                        31,
                        "0"
                    )
                );
            }

            sb.Append(G(0, "ENDSEC", 0, "EOF"));

            DxfDocument doc = DxfReader.Parse(
                sb.ToString(),
                new DxfReadOptions { ToMillimeters = true, Tolerance = Tolerance.Default }
            );
            Assert.Single(doc.Shapes);
            // Expected: did NOT refit from fit points (fitTol = 1e-12 m * 1000 = 1e-9 mm > 1e-10 mm), so control point 2 keeps the +50 mm shift.
            var sp = Assert.IsType<GeoSpline3>(doc.Shapes[0].Shape);
            Assert.Equal(ctrl[2].Y * 1000.0, sp.ControlPoints[2].Y, 3);
        }

        [Fact]
        public void R5_DxfWriter_AddCircle2AndArc2_RejectZeroRadiusOrZeroSweep()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new DxfWriter().Add(default(GeoCircle2)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new DxfWriter().Add(default(GeoArc2)));
        }

        [Fact]
        public void R6_DxfWriter_TiltedLargeArc3AndExtremeCircle3_NeverWriteNaNOrInfinity()
        {
            var tiltedNormal = new GeoVector3(1, 1, 1).Normalize();
            GeoArc3 hugeArc = GeoArc3.FromCircle(
                GeoPoint3.Origin,
                tiltedNormal,
                1.5e308,
                new GeoPoint3(1, -1, 0),
                Math.PI / 2.0
            );
            string dxfArc = new DxfWriter().Add(hugeArc).ToString();
            Assert.DoesNotContain("NaN", dxfArc, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Infinity", dxfArc, StringComparison.OrdinalIgnoreCase);

            var circleNormal = new GeoVector3(1, 1, 0).Normalize();
            var extremeCircle = new GeoCircle3(new GeoPoint3(1.5e308, 1.5e308, 0), circleNormal, 10.0);
            Assert.Throws<ArgumentOutOfRangeException>(() => new DxfWriter().Add(extremeCircle));
        }

        [Fact]
        public void R7_TwoVertexClosedLwPolyline_HalvesHugeBulgeWithoutOverflowAndPreservesBulgeOnOpenFallback()
        {
            // (a) Huge bulge 1e160 must NOT overflow to 0.0 (which previously turned the curve into a straight GeoPolyline3).
            string dxfHuge =
                G(0, "SECTION", 2, "ENTITIES")
                + G(0, "LWPOLYLINE", 8, "0", 90, 2, 70, 1, 10, "0", 20, "0", 42, "1E+160", 10, "10", 20, "0", 42, "0")
                + G(0, "ENDSEC", 0, "EOF");
            DxfDocument docHuge = DxfReader.Parse(dxfHuge, new DxfReadOptions { Tolerance = Tolerance.Default });
            Assert.Single(docHuge.Shapes);
            Assert.IsNotType<GeoPolyline3>(docHuge.Shapes[0].Shape);
            var arcHuge = Assert.IsType<GeoPolylineArc3>(docHuge.Shapes[0].Shape);
            Assert.Contains(arcHuge.Bulges, b => Math.Abs(b) > 0.9);

            // (b) Tiny chord (just above EqualPoint = 1e-3) 2-vertex closed polyline that fails TryLoop with PlanAs2D = false must fall back to original bulge 0.5, not halved 0.236.
            string dxfTiny =
                G(0, "SECTION", 2, "ENTITIES")
                + G(0, "LWPOLYLINE", 8, "0", 90, 2, 70, 1, 10, "0", 20, "0", 42, "0.5", 10, "0.0015", 20, "0", 42, "0")
                + G(0, "ENDSEC", 0, "EOF");
            DxfDocument docTiny = DxfReader.Parse(
                dxfTiny,
                new DxfReadOptions { Tolerance = Tolerance.Default, PlanAs2D = false }
            );
            Assert.Single(docTiny.Shapes);
            var open3 = Assert.IsType<GeoPolylineArc3>(docTiny.Shapes[0].Shape);
            Assert.Equal(0.5, open3.GetBulgeAt(0), 6);
        }

        [Fact]
        public void D11_PlotSettingsCopyFrom_RejectsErasedSourceAndClearsOmittedGroups()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_PLOTSETTINGS", new DxfDBDictionary());
            var src = new DxfPlotSettings();
            var dest = new DxfPlotSettings();
            db.PlotSettingsDictionary.SetAt("SRC", src);
            db.PlotSettingsDictionary.SetAt("DEST", dest);

            dest.CurrentStyleSheet = "monochrome.ctb";
            // src has no group 7 (CurrentStyleSheet omitted): CopyFrom must clear group 7 on dest.
            string srcText = db.ToText().Replace("\r\n", "\n");
            string srcRec = Records(srcText)
                .First(r =>
                    r.StartsWith("  0\nPLOTSETTINGS\n", StringComparison.Ordinal) && r.Contains("\n  1\nSRC\n")
                );
            string strippedSrc = System.Text.RegularExpressions.Regex.Replace(srcRec, @"\n  7\n[^\n]*\n", "\n");
            DxfDatabase parsed = DxfDatabase.Parse(srcText.Replace(srcRec, strippedSrc));
            var pSrc = (DxfPlotSettings)parsed.PlotSettingsDictionary.GetAt("SRC");
            var pDest = (DxfPlotSettings)parsed.PlotSettingsDictionary.GetAt("DEST");

            Assert.Equal("monochrome.ctb", pDest.CurrentStyleSheet);
            pDest.CopyFrom(pSrc);
            Assert.Equal(string.Empty, pDest.CurrentStyleSheet);

            // Erased source must throw InvalidOperationException.
            parsed.PlotSettingsDictionary.Remove("SRC");
            Assert.True(pSrc.IsErased);
            Assert.Throws<InvalidOperationException>(() => pDest.CopyFrom(pSrc));
        }

        [Fact]
        public void D12_DimStyleTableRecord_UsesNameGroups5To7InR14InsteadOfHandleGroups342To344()
        {
            // Minimal R14 (AC1014) DXF with AcDbSymbolTableRecord / AcDbDimStyleTableRecord markers and group 5 = _ARCHTICK.
            string r14 =
                G(0, "SECTION", 2, "HEADER", 9, "$ACADVER", 1, "AC1014", 9, "$HANDSEED", 5, "100", 0, "ENDSEC")
                + G(0, "SECTION", 2, "TABLES")
                + G(0, "TABLE", 2, "BLOCK_RECORD", 5, "1", 100, "AcDbSymbolTable", 70, 1)
                + G(
                    0,
                    "BLOCK_RECORD",
                    5,
                    "20",
                    330,
                    "1",
                    100,
                    "AcDbSymbolTableRecord",
                    100,
                    "AcDbBlockTableRecord",
                    2,
                    "_ARCHTICK"
                )
                + G(0, "ENDTAB")
                + G(0, "TABLE", 2, "DIMSTYLE", 5, "A", 100, "AcDbSymbolTable", 70, 1)
                + G(
                    0,
                    "DIMSTYLE",
                    105,
                    "27",
                    330,
                    "A",
                    100,
                    "AcDbSymbolTableRecord",
                    100,
                    "AcDbDimStyleTableRecord",
                    2,
                    "Standard",
                    70,
                    0,
                    5,
                    "_ARCHTICK"
                )
                + G(0, "ENDTAB")
                + G(0, "ENDSEC")
                + G(0, "SECTION", 2, "BLOCKS")
                + G(
                    0,
                    "BLOCK",
                    5,
                    "21",
                    330,
                    "20",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbBlockBegin",
                    2,
                    "_ARCHTICK",
                    70,
                    0,
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    3,
                    "_ARCHTICK"
                )
                + G(0, "ENDBLK", 5, "22", 330, "20", 100, "AcDbEntity", 8, "0", 100, "AcDbBlockEnd")
                + G(0, "ENDSEC")
                + G(0, "SECTION", 2, "ENTITIES", 0, "ENDSEC", 0, "EOF");

            DxfDatabase db = DxfDatabase.Parse(r14);
            DxfDimStyleTableRecord style = db.DimStyleTable["Standard"];
            Assert.NotNull(style.Dimblk);
            Assert.Equal("_ARCHTICK", style.Dimblk.Name);

            style.Dimblk1 = db.BlockTable["_ARCHTICK"];
            string saved = db.ToText().Replace("\r\n", "\n");
            string dsRec = Records(saved).First(r => r.Contains("\nDIMSTYLE\n") && r.Contains("\nStandard\n"));
            Assert.Contains("\n6\n_ARCHTICK\n", dsRec);
            Assert.DoesNotContain("\n343\n", dsRec);
            Assert.Equal("_ARCHTICK", DxfDatabase.Parse(saved).DimStyleTable["Standard"].Dimblk1.Name);
        }

        [Fact]
        public void D13_LayerTableRecord_PreservesColorBookNameOnAddOrders430After420AndClears430OnTrueColorChange()
        {
            var db = new DxfDatabase("AC1032");
            DxfColor namedRgb = DxfColor.OfRgb(0xAF2B1E, "RAL CLASSIC$RAL 3000");

            var layer = new DxfLayerTableRecord { Name = "BOOK_L", Color = namedRgb };
            Assert.Equal("RAL CLASSIC$RAL 3000", layer.Color.ColorName);
            db.LayerTable.Add(layer);
            Assert.Equal("RAL CLASSIC$RAL 3000", layer.Color.ColorName);

            // Check 430 comes right after 420 and before 6 / 390 / 347.
            string rec = Records(db.ToText().Replace("\r\n", "\n"))
                .First(r => r.StartsWith("  0\nLAYER\n", StringComparison.Ordinal) && r.Contains("\n  2\nBOOK_L\n"));
            int pos420 = rec.IndexOf("\n420\n", StringComparison.Ordinal);
            int pos430 = rec.IndexOf("\n430\n", StringComparison.Ordinal);
            int pos6 = rec.IndexOf("\n  6\n", StringComparison.Ordinal);
            Assert.True(pos420 > 0 && pos430 > pos420 && pos6 > pos430, "Expected 430 between 420 and 6:\n" + rec);

            // Clearing TrueColor must also remove stale 430.
            layer.TrueColor = null;
            string afterClear = Records(db.ToText().Replace("\r\n", "\n"))
                .First(r => r.StartsWith("  0\nLAYER\n", StringComparison.Ordinal) && r.Contains("\n  2\nBOOK_L\n"));
            Assert.DoesNotContain("\n430\n", afterClear);
        }

        [Fact]
        public void D15_TableStyle_CreatesCellStyleMapEvenWhenExtensionDictionaryAlreadyExists()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            var style = new DxfTableStyle();
            db.TableStyleDictionary.SetAt("S1", style);
            style.SetBinaryDataForKey("custom", new byte[] { 1, 2, 3 });

            // Adding a cell style must succeed and keep the existing binary data in the extension dictionary.
            style.AddCellStyle("Totals", "Data");
            Assert.Contains("Totals", style.GetCellStyleNames());
            Assert.Equal(new byte[] { 1, 2, 3 }, style.GetBinaryDataForKey("custom"));
        }

        [Fact]
        public void D16_DatabaseTextGetters_DecodeUnicodeEscapesInPreR2007Drawings()
        {
            var db = new DxfDatabase("AC1018");
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            var ts = new DxfTableStyle();
            db.TableStyleDictionary.SetAt("TS1", ts);
            ts.Description = "Desc \u56FE";

            db.AddMlineStyle("ML1", new DxfMlineStyleSettings { Description = "ML \u56FE" });

            DxfDatabase reopened = Opened(Saved(db));
            var ts2 = (DxfTableStyle)reopened.TableStyleDictionary.GetAt("TS1");
            Assert.Equal("Desc \u56FE", ts2.Description);
            var ml2 = (DxfMlineStyle)reopened.MLStyleDictionary.GetAt("ML1");
            Assert.Equal("ML \u56FE", ml2.Description);

            // Also verify R2007+ TABLESTYLE Format and SCALE Name decode \U+56FE.
            var db32 = new DxfDatabase("AC1032");
            db32.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            var ts32 = new DxfTableStyle();
            db32.TableStyleDictionary.SetAt("TS32", ts32);
            ts32.SetFormat("FMT_PLACEHOLDER", DxfRowType.DataRow);
            var scales = db32.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");
            scales.AddContext(
                new DxfAnnotationScale
                {
                    Name = "SCALE_PLACEHOLDER",
                    PaperUnits = 1,
                    DrawingUnits = 50,
                }
            );
            string withEscapes = db32.ToText()
                .Replace("SCALE_PLACEHOLDER", @"1:50 \U+56FE")
                .Replace("FMT_PLACEHOLDER", @"%lu2 \U+56FE");
            DxfDatabase parsed32 = DxfDatabase.Parse(withEscapes);
            var parsedScales = parsed32.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");
            var found = (DxfAnnotationScale)parsedScales.GetContext("1:50 \u56FE");
            Assert.NotNull(found);
            Assert.Equal("1:50 \u56FE", found.Name);
            var parsedTs32 = (DxfTableStyle)parsed32.TableStyleDictionary.GetAt("TS32");
            Assert.Equal("%lu2 \u56FE", parsedTs32.Format(DxfRowType.DataRow));
        }

        [Fact]
        public void D17_FieldDateBytes_HandlesSpringForwardInvalidDstTimeWithoutThrowing()
        {
            TimeZoneInfo eastern = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
            var springGap = new DateTime(2026, 3, 8, 2, 30, 0, DateTimeKind.Unspecified);
            Assert.True(eastern.IsInvalidTime(springGap));

            string hex = DxfField.DateBytes(springGap, false, eastern);
            Assert.Equal(16, hex.Length);
        }

        [Fact]
        public void D18_GroupInsertAt_RejectsIntMaxValueOnEmptyGroup()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            var group = new DxfGroup("G1", true);
            db.GroupDictionary.SetAt("G1", group);

            Assert.Throws<ArgumentOutOfRangeException>(() => group.InsertAt(int.MaxValue, new DxfEntity[] { line }));
            Assert.Equal(0, group.NumEntities);
        }

        [Fact]
        public void D19_DrawOrderTable_DeduplicatesDuplicateSortKeysWhenReordering()
        {
            var db = new DxfDatabase("AC1032");
            var a = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            var b = new DxfLine(GeoPoint3.Origin, new GeoPoint3(0, 10, 0));
            db.ModelSpace.AppendEntity(a);
            db.ModelSpace.AppendEntity(b);

            // First create SORTENTSTABLE via MoveToTop, then inject duplicate sort key (both using a.Handle).
            DxfDrawOrderTable order = db.ModelSpace.CreateDrawOrderTable();
            order.MoveToTop(new DxfEntity[] { a });
            string text = db.ToText().Replace("\r\n", "\n");
            string sortRec = Records(text).First(r => r.StartsWith("  0\nSORTENTSTABLE\n", StringComparison.Ordinal));
            string dupSort =
                sortRec.Substring(0, sortRec.IndexOf("100\nAcDbSortentsTable\n", StringComparison.Ordinal))
                + "100\nAcDbSortentsTable\n330\n"
                + db.ModelSpace.Handle
                + "\n331\n"
                + b.Handle
                + "\n  5\n"
                + a.Handle
                + "\n";
            DxfDatabase parsed = DxfDatabase.Parse(text.Replace(sortRec, dupSort));
            DxfEntity[] ents = parsed.ModelSpace.ToArray();
            DxfEntity entA = ents.First(e => e.Handle == a.Handle);
            DxfEntity entB = ents.First(e => e.Handle == b.Handle);

            parsed.ModelSpace.DrawOrderTable.MoveToBottom(new[] { entB });
            List<string> full = parsed.ModelSpace.DrawOrderTable.GetFullDrawOrder().Select(e => e.Handle).ToList();
            Assert.Equal(new[] { b.Handle, a.Handle }, full);
        }

        [Fact]
        public void D20_SpatialFilterTryInvert_ReturnsFalseWhenTranslationOverflowProducesInfinity()
        {
            double[] m = { 1.0, 0.0, 0.0, 0.0, 0.0, 1.0, 0.0, 0.0, 0.0, 0.0, 1e-200, 1e200 };
            bool ok = DxfSpatialFilter.TryInvert(m, out double[] inv);
            Assert.False(ok);
            Assert.Null(inv);
        }
    }
}
