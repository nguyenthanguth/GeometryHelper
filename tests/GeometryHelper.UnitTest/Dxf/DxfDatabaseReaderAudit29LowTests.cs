using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for audit29 LOW (size S) findings whose first file is under <c>Database/</c> or <c>Reader/</c>:
    /// rows R8, R9, R10, R11, D21, D22, D23, D24 and D25.
    /// </summary>
    public class DxfDatabaseReaderAudit29LowTests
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
        public void R8_DxfWriter_AddInvalidDxfShape_DoesNotLeakLinetypeOrHandle()
        {
            var w = new DxfWriter();
            string before = w.ToString();

            Assert.ThrowsAny<ArgumentException>(() =>
                w.Add(new DxfShape(new GeoPoint2(double.NaN, 0), linetype: "DASHED_LEAK"))
            );

            string after = w.ToString();
            Assert.DoesNotContain("DASHED_LEAK", after, StringComparison.Ordinal);
            Assert.Equal(before, after);
        }

        [Fact]
        public void R9_DxfReader_HugeArcAndEllipseAngles_DoNotOverflowToNaN()
        {
            string arcDxf =
                G(0, "SECTION", 2, "ENTITIES")
                + G(0, "ARC", 8, "0", 10, "0", 20, "0", 30, "0", 40, "5", 50, "-1E+308", 51, "1E+308")
                + G(0, "ENDSEC", 0, "EOF");
            DxfDocument arcDoc = DxfReader.Parse(
                arcDxf,
                new DxfReadOptions { PlanAs2D = false, Tolerance = Tolerance.Default }
            );
            Assert.Single(arcDoc.Shapes);
            Assert.Empty(arcDoc.Warnings);

            string ellipseDxf =
                G(0, "SECTION", 2, "ENTITIES")
                + G(
                    0,
                    "ELLIPSE",
                    8,
                    "0",
                    10,
                    "0",
                    20,
                    "0",
                    30,
                    "0",
                    11,
                    "10",
                    21,
                    "0",
                    31,
                    "0",
                    40,
                    "0.5",
                    41,
                    "-1E+308",
                    42,
                    "1E+308"
                )
                + G(0, "ENDSEC", 0, "EOF");
            DxfDocument ellipseDoc = DxfReader.Parse(
                ellipseDxf,
                new DxfReadOptions { PlanAs2D = false, Tolerance = Tolerance.Default }
            );
            Assert.Single(ellipseDoc.Shapes);
            Assert.Empty(ellipseDoc.Warnings);
        }

        [Fact]
        public void R10_DxfTextRejectsNulAndReaderKeepsPercent000Literal()
        {
            Assert.Throws<ArgumentException>(() =>
                new DxfText(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 2.5, 0.0, "Hello\0World")
            );

            string dxf =
                G(0, "SECTION", 2, "ENTITIES")
                + G(0, "TEXT", 8, "0", 10, "0", 20, "0", 30, "0", 40, "2.5", 1, "Foo%%000Bar")
                + G(0, "ENDSEC", 0, "EOF");
            DxfDocument doc = DxfReader.Parse(dxf, new DxfReadOptions { Tolerance = Tolerance.Default });
            Assert.Single(doc.Shapes);
            var text = Assert.IsType<DxfText>(doc.Shapes[0].Shape);
            Assert.Equal("Foo%%000Bar", text.Value);
        }

        [Fact]
        public void R11_DxfWriter_EscapedLayerNameDoesNotExceed255Characters()
        {
            string dxf = new DxfWriter().Add(GeoPoint2.Origin, new string('\u00E9', 40)).ToString();
            string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
            bool inLayerTable = false;
            string foundLayerName = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1];
                if (code == "2" && value.Trim() == "LAYER")
                {
                    inLayerTable = true;
                }
                else if (inLayerTable && code == "0" && value.Trim() == "ENDTAB")
                {
                    break;
                }
                else if (inLayerTable && code == "2" && value.Contains(@"\U+00E9"))
                {
                    foundLayerName = value;
                    break;
                }
            }

            Assert.NotNull(foundLayerName);
            Assert.True(foundLayerName.Length <= 255, "Escaped layer name length was " + foundLayerName.Length);
        }

        [Fact]
        public void D21_CenterLtScale_SmallPositiveValueDoesNotRoundToZero()
        {
            var db = new DxfDatabase("AC1032");
            db.CenterLtScale = 1e-7;

            Assert.True(db.CenterLtScale > 0.0);
            Assert.Equal(1e-7, db.CenterLtScale, 12);
        }

        [Fact]
        public void D22_RenameAndSaveMlineStyle_ThrowArgumentExceptionOnDanglingHandle()
        {
            var db = new DxfDatabase("AC1032");
            db.AddMlineStyle("S1", new DxfMlineStyleSettings());
            string text = db.ToText().Replace("\r\n", "\n");
            // Point ACAD_MLINESTYLE entry S1 to a non-existent handle FFFF.
            string dictRec = Records(text).First(r => r.Contains("\n  3\nS1\n"));
            string brokenDict = System.Text.RegularExpressions.Regex.Replace(
                dictRec,
                @"(\n  3\nS1\n350\n)[^\n]+\n",
                "${1}FFFF\n"
            );
            DxfDatabase parsed = DxfDatabase.Parse(text.Replace(dictRec, brokenDict));

            Assert.Throws<ArgumentException>(() => parsed.RenameMlineStyle("S1", "S2"));
            Assert.Throws<ArgumentException>(() => parsed.SaveMlineStyleFile("S1", "unused.mln"));
        }

        [Fact]
        public void D23_PdmodeRejectsOutOfInt16RangeAndLightingUnitsHandlesCorruptValue256()
        {
            var db = new DxfDatabase("AC1032");
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Pdmode = 100000);
            Assert.Throws<ArgumentOutOfRangeException>(() => db.Pdmode = -100000);

            db.LightingUnits = 1;
            string corrupt = db.ToText().Replace("\r\n", "\n");
            string varRec = Records(corrupt)
                .First(r => r.StartsWith("  0\nDICTIONARYVAR\n", StringComparison.Ordinal) && r.Contains("\n  1\n1\n"));
            DxfDatabase parsed = DxfDatabase.Parse(
                corrupt.Replace(varRec, varRec.Replace("\n  1\n1\n", "\n  1\n256\n"))
            );

            Assert.Equal((byte)0, parsed.LightingUnits);
            parsed.LightingUnits = 0;
            string rewritten = parsed.ToText().Replace("\r\n", "\n");
            string varRecAfter = Records(rewritten)
                .First(r => r.StartsWith("  0\nDICTIONARYVAR\n", StringComparison.Ordinal));
            Assert.Contains("\n  1\n0\n", varRecAfter);
            Assert.DoesNotContain("\n  1\n256\n", varRecAfter);
            Assert.Equal((byte)0, DxfDatabase.Parse(rewritten).LightingUnits);
        }

        [Fact]
        public void D24_ErasedLayer_RemoveAllOverridesAndRemoveViewportOverridesThrow()
        {
            var db = new DxfDatabase("AC1032");
            var layer = new DxfLayerTableRecord { Name = "TEMP" };
            db.LayerTable.Add(layer);
            var vp = new DxfViewport
            {
                CenterPoint = new GeoPoint3(50, 50, 0),
                Width = 20,
                Height = 20,
            };
            db.PaperSpace.AppendEntity(vp);

            layer.Erase();
            Assert.Throws<InvalidOperationException>(() => layer.RemoveAllOverrides());
            Assert.Throws<InvalidOperationException>(() => layer.RemoveViewportOverrides(vp));
        }

        [Fact]
        public void D25_AnnotationNextContextKeyIsCaseInsensitiveAndXData1013DoesNotOverflow()
        {
            var db = new DxfDatabase("AC1032");
            db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1,
                        DrawingUnits = 1,
                    }
                );
            db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:2",
                        PaperUnits = 1,
                        DrawingUnits = 2,
                    }
                );

            var text = new DxfDBText
            {
                Position = GeoPoint3.Origin,
                Height = 2.5,
                TextString = "hi",
            };
            db.ModelSpace.AppendEntity(text);
            text.Annotative = DxfAnnotativeStates.True;

            // Lowercase *a1 in ACDB_ANNOTATIONSCALES dictionary must not be overwritten by NextContextKey returning *A1.
            string lowered = db.ToText().Replace("\r\n", "\n").Replace("\n  3\n*A1\n", "\n  3\n*a1\n");
            DxfDatabase parsed = DxfDatabase.Parse(lowered);
            DxfDBText parsedText = parsed.ModelSpace.OfType<DxfDBText>().First();
            parsedText.AddContext(
                parsed.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").GetContext("1:2")
            );
            Assert.Equal(2, parsedText.GetContexts().Count);

            // XData 1013 with huge direction (1e200, 0, 0) rotated 90 deg must rotate to (0, 1e200, 0), not stay (1e200, 0, 0).
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.XData = new[]
            {
                new DxfTypedValue(1001, "GHAPP"),
                new DxfTypedValue(1013, "1E+200"),
                new DxfTypedValue(1023, "0"),
                new DxfTypedValue(1033, "0"),
            };
            line.XDataTransformBy(GeoTransform3.RotationZ(Math.PI / 2.0));
            IReadOnlyList<DxfTypedValue> xdata = line.GetXDataForApplication("GHAPP");
            double rx = double.Parse(xdata[1].Value, CultureInfo.InvariantCulture);
            double ry = double.Parse(xdata[2].Value, CultureInfo.InvariantCulture);
            Assert.True(Math.Abs(rx) < 1e190, "Expected rotated X near 0, got " + rx);
            Assert.True(Math.Abs(ry - 1e200) < 1e190, "Expected rotated Y near 1e200, got " + ry);
        }

        [Fact]
        public void XData1013NearUnderflow_TurnsUnderRotationAndNonUniformScale()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);

            // (1E-200, 0, 0) rotated 90 deg about Z must turn to (0, 1E-200, 0), not stay unturned.
            line.XData = new[]
            {
                new DxfTypedValue(1001, "GHAPP"),
                new DxfTypedValue(1013, "1E-200"),
                new DxfTypedValue(1023, "0"),
                new DxfTypedValue(1033, "0"),
            };
            line.XDataTransformBy(GeoTransform3.RotationZ(Math.PI / 2.0));
            IReadOnlyList<DxfTypedValue> turned = line.GetXDataForApplication("GHAPP");
            double rx = double.Parse(turned[1].Value, CultureInfo.InvariantCulture);
            double ry = double.Parse(turned[2].Value, CultureInfo.InvariantCulture);
            Assert.True(Math.Abs(rx) < 1E-210, "Expected rotated X near 0, got " + rx);
            Assert.True(Math.Abs(ry - 1E-200) < 1E-212, "Expected rotated Y near 1E-200, got " + ry);

            // (3E-200, 4E-200, 0) (length 5E-200) under Scaling(2, 1, 1) keeps length 5E-200 in direction (6, 4, 0)/sqrt(52).
            line.XData = new[]
            {
                new DxfTypedValue(1001, "GHAPP"),
                new DxfTypedValue(1013, "3E-200"),
                new DxfTypedValue(1023, "4E-200"),
                new DxfTypedValue(1033, "0"),
            };
            line.XDataTransformBy(GeoTransform3.Scaling(2.0, 1.0, 1.0));
            IReadOnlyList<DxfTypedValue> scaled = line.GetXDataForApplication("GHAPP");
            double sx = double.Parse(scaled[1].Value, CultureInfo.InvariantCulture);
            double sy = double.Parse(scaled[2].Value, CultureInfo.InvariantCulture);
            double expectedX = 5E-200 * (6.0 / Math.Sqrt(52.0));
            double expectedY = 5E-200 * (4.0 / Math.Sqrt(52.0));
            Assert.True(Math.Abs(sx - expectedX) < 1E-212, "Expected scaled X near " + expectedX + ", got " + sx);
            Assert.True(Math.Abs(sy - expectedY) < 1E-212, "Expected scaled Y near " + expectedY + ", got " + sy);

            // (1E-200, 0, 0) under Scaling(1E200) * RotationZ(90 deg) must keep length 1E-200, not collapse to 0.
            line.XData = new[]
            {
                new DxfTypedValue(1001, "GHAPP"),
                new DxfTypedValue(1013, "1E-200"),
                new DxfTypedValue(1023, "0"),
                new DxfTypedValue(1033, "0"),
            };
            line.XDataTransformBy(
                GeoTransform3.Scaling(1E200, 1E200, 1E200).Multiply(GeoTransform3.RotationZ(Math.PI / 2.0))
            );
            IReadOnlyList<DxfTypedValue> hugeScaled = line.GetXDataForApplication("GHAPP");
            double hx = double.Parse(hugeScaled[1].Value, CultureInfo.InvariantCulture);
            double hy = double.Parse(hugeScaled[2].Value, CultureInfo.InvariantCulture);
            Assert.True(Math.Abs(hx) < 1E-210, "Expected X near 0, got " + hx);
            Assert.True(Math.Abs(hy - 1E-200) < 1E-212, "Expected Y near 1E-200, got " + hy);
        }
    }
}
