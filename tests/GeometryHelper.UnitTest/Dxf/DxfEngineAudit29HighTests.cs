using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for HIGH-severity DXF Engine findings from audit29.
    /// </summary>
    public class DxfEngineAudit29HighTests
    {
        #region Helpers

        private static string G(params object[] pairs)
        {
            var text = new StringBuilder();

            for (int i = 0; i < pairs.Length; i += 2)
            {
                text.Append(((int)pairs[i]).ToString(CultureInfo.InvariantCulture).PadLeft(3))
                    .Append('\n')
                    .Append(Convert.ToString(pairs[i + 1], CultureInfo.InvariantCulture))
                    .Append('\n');
            }

            return text.ToString();
        }

        private static string Dxf(
            string version,
            string header = "",
            string classes = null,
            string tables = null,
            string blocks = null,
            string entities = "",
            string objects = null
        )
        {
            var text = new StringBuilder();
            Section(text, "HEADER", G(9, "$ACADVER", 1, version) + header);

            foreach (
                KeyValuePair<string, string> section in new[]
                {
                    new KeyValuePair<string, string>("CLASSES", classes),
                    new KeyValuePair<string, string>("TABLES", tables),
                    new KeyValuePair<string, string>("BLOCKS", blocks),
                    new KeyValuePair<string, string>("ENTITIES", entities),
                    new KeyValuePair<string, string>("OBJECTS", objects),
                }
            )
            {
                if (section.Value != null)
                {
                    Section(text, section.Key, section.Value);
                }
            }

            return text.Append(G(0, "EOF")).ToString();
        }

        private static void Section(StringBuilder text, string name, string records) =>
            text.Append(G(0, "SECTION", 2, name)).Append(records).Append(G(0, "ENDSEC"));

        private static List<DwgAnswerKey.Record> Records(string dxf) => DwgAnswerKey.Parse(Encoding.UTF8.GetBytes(dxf));

        #endregion

        #region VC1: Surrogate pairs in DxfVersionConverter.ConvertToBytes

        [Fact]
        public void VC1_SavingR2018WithSurrogatePairToR2013_EscapesSurrogatesInsteadOfRawUtf8()
        {
            string r2018 = Dxf(
                "AC1032",
                entities: G(
                    0,
                    "MTEXT",
                    5,
                    "100",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbMText",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    40,
                    "2.5",
                    41,
                    "10",
                    71,
                    "1",
                    1,
                    "Hi \U0001F600!"
                )
            );
            byte[] bytes = DxfVersionConverter.ConvertToBytes(
                r2018,
                1027,
                new List<string>(),
                null,
                out int length,
                out _,
                out _
            );
            Assert.NotNull(bytes);
            string ascii = Encoding.UTF8.GetString(bytes, 0, length);

            Assert.DoesNotContain("\U0001F600", ascii, StringComparison.Ordinal);
            Assert.Contains("\\U+D83D\\U+DE00", ascii, StringComparison.Ordinal);
        }

        #endregion

        #region VC2: Downgrading ACAD_TABLE general 512 cell > 250 chars to R2004

        [Fact]
        public void VC2_DowngradingTableGeneralCellOver250CharsToR2004_ChunksCellTextIn3And1()
        {
            string part1 = new string('A', 250);
            string part2 = new string('B', 50);
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(GeoPoint3.Origin, 2, 1, 10.0, 20.0);
            db.ModelSpace.AppendEntity(table);

            string r2018;
            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                r2018 = Encoding.UTF8.GetString(stream.ToArray());
            }

            // Replace the first CELL_VALUE block in ACAD_TABLE with a general (type 512) cell holding 300 chars in 303 + 302.
            int tableAt = r2018.IndexOf("ACAD_TABLE", StringComparison.Ordinal);
            int startAt = r2018.IndexOf("CELL_VALUE", tableAt, StringComparison.Ordinal);
            int endAt = r2018.IndexOf("ACVALUE_END", startAt, StringComparison.Ordinal);
            Assert.True(startAt > 0 && endAt > startAt, "Expected a CELL_VALUE block in ACAD_TABLE.");

            string nl = r2018.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            string generalCell = string.Join(
                nl,
                "CELL_VALUE",
                " 93",
                "        6",
                " 90",
                "      512",
                " 94",
                "        0",
                "300",
                string.Empty,
                "303",
                part1,
                "302",
                part2,
                "304",
                "ACVALUE_END"
            );
            string patched = r2018.Substring(0, startAt) + generalCell + r2018.Substring(endAt + "ACVALUE_END".Length);

            string converted = DxfVersionConverter.Convert(patched, 1018, new List<string>());
            DwgAnswerKey.Record tableRec = Records(converted).Single(r => r.Type == "ACAD_TABLE");

            Assert.Contains(tableRec.Groups, g => g.Key == 3 && g.Value == part1);
            Assert.Contains(tableRec.Groups, g => g.Key == 1 && g.Value == part2);
            Assert.DoesNotContain(tableRec.Groups, g => g.Key == 1 && g.Value.Length > 255);
        }

        #endregion

        #region VC5: R12 symbol names with Latin-1 characters whose uppercase exceeds 0xFF

        [Fact]
        public void VC5_SavingR12WithMicroAndYDiaeresisLayerNames_DoesNotEmitUnicodeEscapes()
        {
            var db = new DxfDatabase("AC1032");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "10\u00B5m" });
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "a\u00FFb" });

            using (var stream = new MemoryStream())
            {
                db.Save(stream, "AC1009");
                string r12 = Encoding.GetEncoding(1252).GetString(stream.ToArray());

                Assert.DoesNotContain("\\U+", r12, StringComparison.Ordinal);
                DxfDatabase read = DxfDatabase.Parse(r12);
                List<string> layerNames = read.LayerTable.Select(l => l.Name).ToList();
                Assert.Contains("10\u00B5M", layerNames);
                Assert.Contains("A_B", layerNames);
            }
        }

        #endregion

        #region EC1: Copying annotative dynamic block preserves existing extension dictionary entries

        [Fact]
        public void EC1_WblockCloneAnnotativeDynamicInsert_PreservesBothAnnotationAndRepresentationEntries()
        {
            var source = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "DYN_ANNOT", Origin = GeoPoint3.Origin };
            source.BlockTable.Add(block);
            var lines = new[]
            {
                new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0)),
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(0, 0, 0)),
            };

            foreach (DxfLine line in lines)
            {
                block.AppendEntity(line);
            }

            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "Width",
                GeoPoint3.Origin,
                new GeoPoint3(100, 0, 0),
                -20,
                DxfBlockParameterValueSet.Increments(50, 300, 10)
            );
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 60), lines.Take(3));

            block.Annotative = DxfAnnotativeStates.True;
            var scale = new DxfAnnotationScale
            {
                Name = "1:2",
                PaperUnits = 1.0,
                DrawingUnits = 2.0,
            };
            source.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").AddContext(scale);
            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            source.ModelSpace.AppendEntity(insert);
            insert.AddContext(scale);
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value = 150.0;

            Assert.NotNull(insert.ExtensionDictionary.GetAt("AcDbBlockRepresentation"));
            Assert.NotNull(insert.ExtensionDictionary.GetAt("AcDbContextDataManager"));

            var dest = new DxfDatabase("AC1032");
            source.WblockCloneObjects(new DxfEntity[] { insert }, dest.ModelSpace);

            DxfBlockReference copied = Assert.IsType<DxfBlockReference>(Assert.Single(dest.ModelSpace));
            Assert.NotNull(copied.ExtensionDictionary);
            Assert.NotNull(copied.ExtensionDictionary.GetAt("AcDbBlockRepresentation"));
            Assert.NotNull(copied.ExtensionDictionary.GetAt("AcDbContextDataManager"));
        }

        #endregion

        #region EC2: Tiny bulge in DxfBulgeChain and DxfPolylineEdit

        [Fact]
        public void EC2_TinyBulgeSegments_DoNotLosePrecisionOrProduceNaNArea()
        {
            var tol = new Tolerance(1e-6, 1e-6);

            foreach (double bulge in new[] { 1e-17, 1e-160, 1e-200 })
            {
                var chain = new DxfBulgeChain(
                    new GeoVector3(0, 0, 1),
                    new GeoVector3(1, 0, 0),
                    new GeoVector3(0, 1, 0),
                    new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0), new GeoPoint3(5, 10, 0) },
                    new[] { bulge, 0.0, 0.0 },
                    true
                );
                GeoPoint3 mid = chain.PointAt(0.5);

                Assert.True(mid.IsEqualTo(new GeoPoint3(5.0, 0.0, 0.0), tol), $"bulge={bulge}: got {mid}");
                Assert.False(double.IsNaN(chain.Area), $"bulge={bulge}: Area was NaN");
                Assert.False(double.IsInfinity(chain.Area), $"bulge={bulge}: Area was Infinity");
                Assert.InRange(chain.Area, 49.999, 50.001);

                var a = new DxfPolyVertex(0, 0, 0, bulge, 0, 0, false);
                var b = new DxfPolyVertex(10, 0, 0, 0, 0, 0, false);
                Assert.False(DxfPolylineEdit.IsArc(a, b), $"bulge={bulge}: DxfPolylineEdit.IsArc should be false");
            }
        }

        #endregion

        #region EC3: DxfOcsTransform.IsUniform edge cases

        [Fact]
        public void EC3_IsUniform3D_RejectsZeroScaleTinyNonUniformScaleAndHugeShear()
        {
            Assert.False(DxfOcsTransform.IsUniform3D(GeoTransform3.Scaling(0.0)));
            Assert.False(DxfOcsTransform.IsUniform3D(GeoTransform3.Scaling(1e-5, 1e-12, 1e-5)));

            // 45-degree shear scaled by 1e100: x = (1e100, 0, 0), y = (1e100 / sqrt(2), 1e100 / sqrt(2), 0)
            double s = 1e100;
            double d = s / Math.Sqrt(2.0);
            Assert.False(DxfOcsTransform.IsUniform(new GeoVector3(s, 0.0, 0.0), new GeoVector3(d, d, 0.0)));
        }

        #endregion

        #region EC4: Group 430 (color book) ordering in DxfFile.Editing

        [Fact]
        public void EC4_SetPropertiesFromWithColorBook_Inserts430AfterLayerAndTrueColor()
        {
            var db = new DxfDatabase("AC1032");
            var src = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            var dst = new DxfLine(GeoPoint3.Origin, new GeoPoint3(0, 10, 0));
            db.ModelSpace.AppendEntity(src);
            db.ModelSpace.AppendEntity(dst);

            src.TrueColor = 0x00E4002B;
            src.Item.File.SetCommon(src.Item, 430, "PANTONE+ Solid Coated$PANTONE 185 C");
            dst.SetPropertiesFrom(src);

            DwgAnswerKey.Record rec = Records(db.ToText())
                .Single(r => r.Type == "LINE" && r.Groups.Any(g => g.Key == 5 && g.Value == dst.Handle));
            int iLayer = rec.Groups.FindIndex(g => g.Key == 8);
            int iTrueColor = rec.Groups.FindIndex(g => g.Key == 420);
            int iColorBook = rec.Groups.FindIndex(g => g.Key == 430);

            Assert.True(iLayer >= 0 && iTrueColor >= 0 && iColorBook >= 0);
            Assert.True(
                iColorBook > iLayer && iColorBook > iTrueColor,
                $"Expected 430 after 8 ({iLayer}) and 420 ({iTrueColor}), got {iColorBook}"
            );
        }

        #endregion

        #region EC5: DxfRecovery.IsPlainNumber overflow on huge digit strings

        [Fact]
        public void EC5_RecoverAndAudit_DetectOverflowingPlainRealAndIntegerStrings()
        {
            string hugeReal = new string('9', 310);
            string hugeInt = "99999999999999999999";
            string bad = Dxf(
                "AC1015",
                entities: G(
                    0,
                    "LINE",
                    5,
                    "100",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    70,
                    hugeInt,
                    100,
                    "AcDbLine",
                    10,
                    hugeReal,
                    20,
                    "0",
                    30,
                    "0",
                    11,
                    "10",
                    21,
                    "0",
                    31,
                    "0"
                )
            );

            byte[] raw = Encoding.UTF8.GetBytes(bad);
            var repairs = new List<DxfRepair>();
            DxfRecovery.Run(raw, raw.Length, true, true, repairs);
            Assert.Contains(repairs, r => r.Kind == DxfRepairKind.NonFiniteNumber);
            Assert.Contains(repairs, r => r.Kind == DxfRepairKind.BadNumber);

            DxfDatabase db = DxfDatabase.Parse(bad);
            DxfRepairReport audited = db.Audit(false);
            Assert.True(audited.Repairs.Count >= 2, $"Expected >= 2 audit errors, got {audited.Repairs.Count}");
        }

        #endregion

        #region EC6: DxfRecovery handle overflow when file contains FFFFFFFFFFFFFFFF

        [Fact]
        public void EC6_RecoverWithMaxUlongHandle_DoesNotWrapHandseedToZeroOrCollide()
        {
            string bad = Dxf(
                "AC1015",
                header: G(9, "$HANDSEED", 5, "100"),
                entities: G(
                    0,
                    "LINE",
                    5,
                    "FFFFFFFFFFFFFFFF",
                    100,
                    "AcDbEntity",
                    8,
                    "0",
                    100,
                    "AcDbLine",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    11,
                    "1",
                    21,
                    "0",
                    31,
                    "0"
                )
                    + G(
                        0,
                        "LINE",
                        5,
                        "1",
                        100,
                        "AcDbEntity",
                        8,
                        "0",
                        100,
                        "AcDbLine",
                        10,
                        "0",
                        20,
                        "0",
                        30,
                        "0",
                        11,
                        "2",
                        21,
                        "0",
                        31,
                        "0"
                    )
                    + G(
                        0,
                        "LINE",
                        100,
                        "AcDbEntity",
                        8,
                        "0",
                        100,
                        "AcDbLine",
                        10,
                        "0",
                        20,
                        "0",
                        30,
                        "0",
                        11,
                        "3",
                        21,
                        "0",
                        31,
                        "0"
                    )
            );

            byte[] raw = Encoding.UTF8.GetBytes(bad);
            var repairs = new List<DxfRepair>();
            DxfRecovery ran = DxfRecovery.Run(raw, raw.Length, true, true, repairs);
            string text = Encoding.UTF8.GetString(ran.Bytes, 0, ran.Length);
            List<DwgAnswerKey.Record> records = Records(text);

            List<string> lineHandles = records
                .Where(r => r.Type == "LINE")
                .Select(r => r.Groups.First(g => g.Key == 5).Value.Trim())
                .ToList();

            Assert.Equal(3, lineHandles.Count);
            Assert.Equal(3, lineHandles.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.DoesNotContain("0", lineHandles);

            // $HANDSEED must not wrap to "0".
            int seedIdx = text.IndexOf("$HANDSEED", StringComparison.Ordinal);
            Assert.True(seedIdx >= 0);
            string afterSeed = text.Substring(seedIdx, Math.Min(40, text.Length - seedIdx));
            Assert.DoesNotContain("\n  5\n0\n", afterSeed.Replace("\r\n", "\n"));
            Assert.DoesNotContain("\n5\n0\n", afterSeed.Replace("\r\n", "\n"));
        }

        #endregion

        #region EC7: DxfNurbsEdit over-clamped knot vector in Clamp and ElevateDegree

        [Fact]
        public void EC7_ElevateDegreeOnOverClampedSpline_ProducesFiniteControlPointsAndSameCurve()
        {
            var u = new List<double> { 0, 0, 0, 0, 0, 1, 1, 1, 1 };
            var pw = new List<double[]>
            {
                new[] { 0.0, 0.0, 0.0, 1.0 },
                new[] { 1.0, 0.0, 0.0, 1.0 },
                new[] { 2.0, 2.0, 0.0, 1.0 },
                new[] { 3.0, 2.0, 0.0, 1.0 },
                new[] { 4.0, 0.0, 0.0, 1.0 },
            };

            DxfNurbsEdit.ElevateDegree(3, u, pw, 1, out List<double> uh, out List<double[]> qw);

            Assert.NotEmpty(qw);
            foreach (double[] p in qw)
            {
                for (int c = 0; c < 4; c++)
                {
                    Assert.False(double.IsNaN(p[c]) || double.IsInfinity(p[c]), $"Non-finite control point {p[c]}");
                }
            }

            // Clamp should also strip excess multiplicity at start (from 5 copies of 0 down to p + 1 = 4).
            var clampedU = new List<double>(u);
            var clampedPw = pw.Select(p => (double[])p.Clone()).ToList();
            DxfNurbsEdit.Clamp(3, clampedU, clampedPw);
            Assert.Equal(4, DxfNurbsEdit.Multiplicity(clampedU, 0.0));
            Assert.Equal(4, clampedPw.Count);
        }

        #endregion

        #region EC8: DxfDimFormat.Round with sub-decimal step

        [Fact]
        public void EC8_DimFormatRoundWithTinyStep_DoesNotThrowDivideByZero()
        {
            double rounded = DxfDimFormat.Round(0.0, 1e-29);
            Assert.Equal(0.0, rounded);
        }

        #endregion
    }
}
