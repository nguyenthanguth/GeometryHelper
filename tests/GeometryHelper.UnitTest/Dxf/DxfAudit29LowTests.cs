using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfAudit29LowTests
    {
        private static readonly Tolerance Tight = new Tolerance(1E-6, 1E-6);

        private static IReadOnlyList<DxfTypedValue> OwnGroups(DxfEntity entity) =>
            entity.Item.File.OwnGroupsOf(entity.Item, 0);

        [Fact]
        public void A5_AcisBodyOpenLoopErrorMessage_UsesInvariantCultureDecimals()
        {
            CultureInfo prev = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                var tol = new Tolerance(1E-3, 1E-5);
                DxfCurve[] open =
                {
                    new DxfLine(new GeoPoint3(0.0, 0.0, 0.0), new GeoPoint3(1.5, 2.5, 0.0)),
                    new DxfLine(new GeoPoint3(10.0, 0.0, 0.0), new GeoPoint3(0.0, 0.0, 0.0)),
                };

                ArgumentException ex = Assert.Throws<ArgumentException>(() => DxfRegionShape.Create(open, null, tol));
                Assert.Contains("1.5, 2.5", ex.Message);
            }
            finally
            {
                CultureInfo.CurrentCulture = prev;
            }
        }

        [Fact]
        public void EN39_TableRecomputeBlock_ZeroBlockScaleAndInvalidBorderWeight_DoNotThrow()
        {
            var db = new DxfDatabase("AC1032");
            var blk = new DxfBlockTableRecord { Name = "SYM" };
            db.BlockTable.Add(blk);
            blk.AppendEntity(new DxfCircle(new GeoPoint3(0.0, 0.0, 0.0), new GeoVector3(0.0, 0.0, 1.0), 1.0));

            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 2, 2, 10.0, 20.0);
            db.ModelSpace.AppendEntity(table);
            table.SetBlockTableRecord(1, 0, blk, false);

            // Corrupt 144 (BlockScale) to 0.0 and inject invalid border weight 279 = 123
            string dxf = db.ToText();
            int tblAt = dxf.IndexOf("AcDbTable", StringComparison.Ordinal);
            Assert.True(tblAt > 0);
            string dxfZero =
                dxf.Substring(0, tblAt)
                + new System.Text.RegularExpressions.Regex(@"(?m)^(\s*144\r?\n)[^\r\n]+").Replace(
                    dxf.Substring(tblAt),
                    "${1}0.0",
                    1
                );
            // Also inject invalid grid lineweight 279 = 123 on cell (1,0) or border
            DxfDatabase loaded = DxfDatabase.Parse(dxfZero);
            DxfTable loadedTable = loaded.ModelSpace.OfType<DxfTable>().Single();
            loadedTable.SetGridLineWeight(1, 0, DxfGridLineType.HorizontalTop, DxfLineWeight.LineWeight030);
            string dxfBadWeight = loaded.ToText();
            int tblAt2 = dxfBadWeight.IndexOf("AcDbTable", StringComparison.Ordinal);
            string dxfBadBoth =
                dxfBadWeight.Substring(0, tblAt2)
                + new System.Text.RegularExpressions.Regex(@"(?m)^(\s*275\r?\n)\s*30\b").Replace(
                    dxfBadWeight.Substring(tblAt2),
                    "${1}123",
                    1
                );
            DxfDatabase loadedBoth = DxfDatabase.Parse(dxfBadBoth);
            DxfTable tableBoth = loadedBoth.ModelSpace.OfType<DxfTable>().Single();

            tableBoth.RecomputeTableBlock();
            Assert.NotNull(tableBoth.BlockTableRecord);
        }

        [Fact]
        public void EN40_MLeaderAsTheCommandMakesIt_DoesNotDuplicateExistingGroup295()
        {
            var db = new DxfDatabase("AC1032");
            var styles = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", styles);
            styles.SetAt("Standard", new DxfMLeaderStyle());
            var ml = new DxfMLeader();
            db.ModelSpace.AppendEntity(ml);
            ml.MText = new DxfMText { Contents = "Hello" };

            // Remove 172 and add 295=1 at the end of MText section inside CONTEXT_DATA
            string dxf = db.ToText().Replace("\r\n", "\n");
            int ctxAt = dxf.IndexOf("CONTEXT_DATA{", StringComparison.Ordinal);
            int ctxEnd = dxf.IndexOf("\n301\n}\n", ctxAt, StringComparison.Ordinal);
            if (ctxEnd < 0)
            {
                ctxEnd = dxf.IndexOf("\n301\n}", ctxAt, StringComparison.Ordinal);
            }

            Assert.True(ctxAt > 0 && ctxEnd > ctxAt);
            string ctxPart = dxf.Substring(ctxAt, ctxEnd - ctxAt);
            ctxPart = new System.Text.RegularExpressions.Regex(@"(?m)^\s*172\n[^\n]+\n").Replace(ctxPart, string.Empty);
            ctxPart = new System.Text.RegularExpressions.Regex(@"(?m)^\s*91\n[^\n]+\n").Replace(ctxPart, string.Empty);
            ctxPart = new System.Text.RegularExpressions.Regex(@"(?m)^\s*141\n[^\n]+\n").Replace(ctxPart, string.Empty);
            ctxPart = new System.Text.RegularExpressions.Regex(@"(?m)^\s*295\n[^\n]+\n").Replace(ctxPart, string.Empty);
            // Insert 295=1 right after 294 (end of MText section before 296)
            int m294 = ctxPart.IndexOf("\n294\n", StringComparison.Ordinal);
            if (m294 < 0)
            {
                m294 = ctxPart.IndexOf("\n296\n", StringComparison.Ordinal);
            }

            Assert.True(m294 > 0);
            ctxPart = ctxPart.Insert(m294, "\n295\n1");
            DxfDatabase loaded = DxfDatabase.Parse(dxf.Substring(0, ctxAt) + ctxPart + dxf.Substring(ctxEnd));
            DxfMLeader loadedMl = loaded.ModelSpace.OfType<DxfMLeader>().Single();

            loadedMl.AsTheCommandMakesIt(1.0, false);

            // Count 295 inside CONTEXT_DATA (before 301 })
            IReadOnlyList<DxfTypedValue> groups = OwnGroups(loadedMl);
            int openIdx = -1;
            int closeIdx = -1;
            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].TypeCode == 300 && openIdx < 0)
                {
                    openIdx = i;
                }
                else if (groups[i].TypeCode == 301 && openIdx >= 0)
                {
                    closeIdx = i;
                    break;
                }
            }

            int count295 = groups.Skip(openIdx).Take(closeIdx - openIdx).Count(g => g.TypeCode == 295);
            Assert.Equal(1, count295);
        }

        [Fact]
        public void EN41_LineAngularDimension2_HugeCoordinatesDoesNotOverflowMeetingScale()
        {
            // Line 1 along +X, Line 2 at 45 degrees through origin; ArcPoint at (-5e79, 5e79) is in the 135-degree obtuse quadrant.
            // If Meeting overflows scale = sqrt((ax^2+ay^2)*(bx^2+by^2)) to +Infinity, found=false and Sweep returns pi/4 (45 deg) instead of 3*pi/4 (135 deg).
            var dim = new DxfLineAngularDimension2(
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(1E80, 0.0, 0.0),
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(1E80, 1E80, 0.0),
                new GeoPoint3(-5E79, 5E79, 0.0),
                string.Empty,
                null
            );

            Assert.Equal(3.0 * Math.PI / 4.0, dim.Measurement, 6);
        }

        [Fact]
        public void EN42_ErasedDimensionWithoutDimAssoc_ReleaseDimAssocThrowsInvalidOperation()
        {
            var db = new DxfDatabase("AC1032");
            var dim = new DxfAlignedDimension(
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(10.0, 0.0, 0.0),
                new GeoPoint3(5.0, 5.0, 0.0),
                string.Empty,
                db.DimStyleTable["Standard"]
            );
            var blk = new DxfBlockTableRecord { Name = "D1" };
            db.BlockTable.Add(blk);
            dim.DimBlock = blk;
            db.ModelSpace.AppendEntity(dim);

            dim.Erase();

            Assert.Throws<InvalidOperationException>(() => dim.ReleaseDimAssoc());
        }

        [Fact]
        public void EN43_LeaderDimlwdValidationAndUnclosedDstyleOverride()
        {
            var leader = new DxfLeader();
            leader.AppendVertex(new GeoPoint3(0.0, 0.0, 0.0));
            leader.AppendVertex(new GeoPoint3(10.0, 0.0, 0.0));

            // (a) Invalid lineweight is rejected
            Assert.Throws<ArgumentOutOfRangeException>(() => leader.Dimlwd = (DxfLineWeight)999);

            // (b) Unclosed DSTYLE XDATA gets closed properly when adding an override
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(leader);
            leader.XData = new[]
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "DSTYLE"),
                new DxfTypedValue(1002, "{"),
                new DxfTypedValue(1070, "77"),
                new DxfTypedValue(1070, "1"),
                new DxfTypedValue(1002, "}"),
            };
            // Remove closing 1002 } in DXF text
            string dxf = db.ToText().Replace("\r\n", "\n");
            int dstyleAt = dxf.IndexOf("DSTYLE", StringComparison.Ordinal);
            Assert.True(dstyleAt > 0);
            string unclosed =
                dxf.Substring(0, dstyleAt)
                + new System.Text.RegularExpressions.Regex(@"(?m)^\s*1002\n\}\n").Replace(
                    dxf.Substring(dstyleAt),
                    string.Empty,
                    1
                );
            DxfDatabase loaded = DxfDatabase.Parse(unclosed);
            DxfLeader loadedLeader = loaded.ModelSpace.OfType<DxfLeader>().Single();

            loadedLeader.Dimsah = true;

            IReadOnlyList<DxfTypedValue> xdata = loadedLeader.GetXDataForApplication("ACAD");
            int opens = xdata.Count(g => g.TypeCode == 1002 && g.Value == "{");
            int closes = xdata.Count(g => g.TypeCode == 1002 && g.Value == "}");
            Assert.Equal(opens, closes);
        }

        [Fact]
        public void EN44_TableFillSeriesOverflowAndHatchGradientMissingSecondStop()
        {
            // (a) Table Fill(GenerateSeries) with (-1e308, 1e308) must not throw ArgumentOutOfRangeException
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 4, 1, 10.0, 20.0);
            db.ModelSpace.AppendEntity(table);
            table.SetValue(1, 0, -1E308);
            table.SetValue(2, 0, 1E308);
            table.Fill(new DxfCellRange(1, 0, 2, 0), new DxfCellRange(3, 0, 3, 0), DxfTableFillOptions.GenerateSeries);
            Assert.DoesNotContain("Infinity", table.TextString(3, 0));

            // (b) Hatch gradient missing second 463 stop: SetSecondColour must not insert 421 before 450
            var hatch = new DxfHatch();
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[]
                {
                    new GeoPoint2(0.0, 0.0),
                    new GeoPoint2(10.0, 0.0),
                    new GeoPoint2(10.0, 10.0),
                    new GeoPoint2(0.0, 10.0),
                },
                new[] { 0.0, 0.0, 0.0, 0.0 }
            );
            hatch.SetGradient(DxfGradientPatternType.PreDefinedGradient, "LINEAR");
            hatch.SetGradientColors(
                new[]
                {
                    new DxfGradientColor(DxfColor.FromRgb(255, 0, 0), 0.0f),
                    new DxfGradientColor(DxfColor.FromRgb(0, 0, 255), 1.0f),
                }
            );
            db.ModelSpace.AppendEntity(hatch);
            string dxf = db.ToText().Replace("\r\n", "\n");
            // Remove the second 463 group inside HATCH
            int g450 = dxf.IndexOf("\n450\n", StringComparison.Ordinal);
            if (g450 < 0)
            {
                g450 = dxf.IndexOf("\n 450\n", StringComparison.Ordinal);
            }

            Assert.True(g450 > 0);
            string tail = dxf.Substring(g450);
            var rx463 = new System.Text.RegularExpressions.Regex(@"(?m)^\s*463\n[^\n]+\n");
            var matches = rx463.Matches(tail);
            Assert.True(matches.Count >= 2);
            string damaged = dxf.Substring(0, g450) + tail.Remove(matches[1].Index, matches[1].Length);

            DxfDatabase loaded = DxfDatabase.Parse(damaged);
            DxfHatch loadedHatch = loaded.ModelSpace.OfType<DxfHatch>().Single();
            loadedHatch.GradientShift = 0.5f;
            loadedHatch.GradientOneColorMode = true;
            loadedHatch.ShadeTintValue = 0.25f;

            IReadOnlyList<DxfTypedValue> hatchGroups = OwnGroups(loadedHatch);
            int idx450 = -1;
            int idxFirst421 = -1;
            for (int i = 0; i < hatchGroups.Count; i++)
            {
                if (hatchGroups[i].TypeCode == 450 && idx450 < 0)
                {
                    idx450 = i;
                }

                if (hatchGroups[i].TypeCode == 421 && idxFirst421 < 0)
                {
                    idxFirst421 = i;
                }
            }

            Assert.True(idx450 >= 0 && idxFirst421 > idx450);
        }
    }
}
