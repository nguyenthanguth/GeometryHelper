using System;
using System.Collections.Generic;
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
    /// The medium rows G1-04, 05, 06, 08, 15, 19, 20 and 21 of the audit of 2026-12-13: the text of a drawing as it stands (what
    /// a save adds to it and leaves out of it is pinned), an
    /// audit of a drawing whose tables were made on demand, a group that follows an entity moved to another space, handles
    /// written with leading zeros, the elevation of a heavy polyline, and three inputs a crafted file can overflow or hang on.
    /// </summary>
    public class DxfAuditGhm5Tests
    {
        private static string Saved(DxfDatabase db)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            }
        }

        // G1-04

        [Fact]
        public void ToText_OfADrawingWithAMultilineAttribute_IsTheDrawingAsItStands_WhereSaveSplitsIt()
        {
            var db = new DxfDatabase("AC1015");
            var attdef = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "Line 1", "ML_TAG", "Prompt", null)
            {
                IsMTextAttributeDefinition = true,
            };
            db.ModelSpace.AppendEntity(attdef);

            string saved = Saved(db);
            string text = db.ToText().Replace("\r\n", "\n");

            Assert.Contains("ACAD_MLATT", saved, StringComparison.Ordinal);
            Assert.DoesNotContain("ACAD_MLATT", text, StringComparison.Ordinal);
        }

        [Fact]
        public void ToText_OfADrawingWithSkippedHandles_KeepsTheirPointers_WhereSaveLeavesThemOut()
        {
            string dxf =
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1021\n9\n$HANDSEED\n5\nFFFF\n0\nENDSEC\n"
                + "0\nSECTION\n2\nENTITIES\n0\nENDSEC\n"
                + "0\nSECTION\n2\nOBJECTS\n"
                + "0\nDICTIONARY\n5\nC\n330\n0\n100\nAcDbDictionary\n281\n1\n3\nSKIPPED_ONE\n350\nE0001\n"
                + "0\nENDSEC\n0\nEOF\n";
            DxfDatabase db = DxfDatabase.Parse(dxf);
            db.File.SetSkippedHandles(new HashSet<ulong> { 0xE0001UL });

            string saved = Saved(db);
            string text = db.ToText().Replace("\r\n", "\n");

            Assert.DoesNotContain("SKIPPED_ONE", saved, StringComparison.Ordinal);
            Assert.Contains("SKIPPED_ONE", text, StringComparison.Ordinal);
        }

        // G1-05

        [Fact]
        public void AnAuditOfADrawingWithNoTables_AfterTheActiveViewportIsMade_StillGivesTheTwinLineANewHandle()
        {
            string dxf =
                "0\nSECTION\n2\nENTITIES\n"
                + "0\nLINE\n5\n100\n8\n0\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n"
                + "0\nLINE\n5\n100\n8\n0\n10\n0.0\n20\n5.0\n11\n10.0\n21\n5.0\n"
                + "0\nENDSEC\n0\nEOF\n";
            DxfDatabase db = DxfDatabase.Parse(dxf);
            db.ViewportTable.EnsureActive();

            DxfRepairReport report = db.Audit(true);

            Assert.Contains(report.Repairs, r => r.Kind == DxfRepairKind.DuplicateHandle);
            string[] handles = db.ModelSpace.Select(e => e.Handle).ToArray();
            Assert.Equal(2, handles.Length);
            Assert.NotEqual(handles[0], handles[1], StringComparer.OrdinalIgnoreCase);

            // The tables section stands as made, and the lines are still both in ENTITIES of the saved file.
            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            Assert.True(again.ViewportTable.Has("*Active"));
            Assert.Equal(2, again.ModelSpace.OfType<DxfLine>().Count());
            Assert.DoesNotContain(again.Audit(false).Repairs, r => r.Kind == DxfRepairKind.DuplicateHandle);
        }

        // G1-06

        [Fact]
        public void AGroupMember_MovedToPaperSpace_IsStillInTheGroupAndCannotBeAppendedTwice()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            var group = new DxfGroup("pair", true);
            db.GroupDictionary.SetAt("PAIR", group);
            group.Append(line);
            Assert.Equal(1, group.NumEntities);

            db.PaperSpace.AssumeOwnershipOf(new DxfEntity[] { line });

            Assert.True(group.Has(line));
            Assert.Equal(1, group.NumEntities);
            Assert.Throws<ArgumentException>(() => group.Append(line));
            string record = Records(db.ToText()).Single(r => r.StartsWith("  0\nGROUP\n", StringComparison.Ordinal));
            Assert.Equal(1, record.Split('\n').Count(l => l == "340"));
        }

        // G1-08

        [Fact]
        public void AnEntityAskedForByItsHandleWithLeadingZeros_IsFound()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);

            Assert.True(db.TryGetObject("000" + line.Handle, out DxfDBObject found));
            Assert.Same(line.Item, ((DxfEntity)found).Item);
            Assert.True(db.TryGetObject(" " + line.Handle.ToLowerInvariant() + " ", out _));
        }

        [Fact]
        public void ALayoutThatNamesItsBlockWithLeadingZeros_FindsTheBlock()
        {
            var db = new DxfDatabase("AC1032");
            string saved = db.ToText();
            string handle = db.Layouts.Single(l => l.LayoutName == "Model").BlockTableRecord.Handle;
            string layout = Records(saved)
                .Single(r => r.StartsWith("  0\nLAYOUT\n", StringComparison.Ordinal) && r.Contains("\nModel\n"));
            Assert.Contains("\n330\n" + handle + "\n", layout, StringComparison.Ordinal);
            string padded = saved.Replace(
                layout,
                layout.Replace("\n330\n" + handle + "\n", "\n330\n000" + handle + "\n")
            );

            DxfDatabase read = DxfDatabase.Parse(padded);

            DxfBlockTableRecord block = read.Layouts.Single(l => l.LayoutName == "Model").BlockTableRecord;
            Assert.NotNull(block);
            Assert.Equal(handle, block.Handle);
        }

        // G1-15

        [Fact]
        public void AHeavyPolylineWhoseHeaderHasNoGroup30_KeepsTheHeightOfItsVerticesWhenMoved()
        {
            string dxf =
                "0\nSECTION\n2\nENTITIES\n"
                + "0\nPOLYLINE\n8\n0\n66\n1\n10\n0.0\n20\n0.0\n70\n0\n"
                + "0\nVERTEX\n8\n0\n10\n0.0\n20\n0.0\n30\n25.0\n"
                + "0\nVERTEX\n8\n0\n10\n100.0\n20\n0.0\n30\n25.0\n"
                + "0\nSEQEND\n8\n0\n"
                + "0\nENDSEC\n0\nEOF\n";
            DxfDatabase db = DxfDatabase.Parse(dxf);
            DxfPolyline2d polyline = Assert.Single(db.ModelSpace.OfType<DxfPolyline2d>());
            Assert.Equal(25.0, polyline.Elevation, 6);

            polyline.TransformBy(GeoTransform3.Translation(new GeoVector3(10, 0, 0)));

            Assert.Equal(25.0, polyline.Elevation, 6);
            DxfPolyline2d again = Assert.Single(DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfPolyline2d>());
            Assert.Equal(25.0, again.Elevation, 6);
            GeoAabb3 extents = again.GeometricExtents;
            Assert.Equal(25.0, extents.Min.Z, 6);
            Assert.Equal(10.0, extents.Min.X, 6);
            Assert.Equal(110.0, extents.Max.X, 6);
        }

        // G1-19

        private static List<DxfTypedValue> Reference(int type, string[] handles, bool hasLast)
        {
            var groups = new List<DxfTypedValue>
            {
                new DxfTypedValue(1, "AcDbOsnapPointRef"),
                new DxfTypedValue(72, type.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            };
            groups.AddRange(handles.Select(h => new DxfTypedValue(331, h)));
            groups.Add(new DxfTypedValue(73, "2"));
            groups.Add(new DxfTypedValue(91, "0"));
            groups.Add(new DxfTypedValue(40, "0"));
            groups.Add(new DxfTypedValue(10, "1"));
            groups.Add(new DxfTypedValue(20, "2"));
            groups.Add(new DxfTypedValue(30, "3"));
            groups.Add(new DxfTypedValue(75, hasLast ? "1" : "0"));
            return groups;
        }

        [Fact]
        public void AChainOfLastPointReferencesAHundredThousandLong_IsReadAndWrittenWithoutOverflowingTheStack()
        {
            const int Length = 100000;
            var groups = new List<DxfTypedValue>();

            for (int i = 0; i < Length; i++)
            {
                groups.AddRange(Reference(8, new[] { "1A" }, i < Length - 1));
            }

            DxfOsnapPointRef first = Assert.Single(DxfOsnapPointRef.Read(groups, 0, 1, false));

            int depth = 0;

            for (DxfOsnapPointRef at = first; at != null; at = at.LastPointReference)
            {
                depth++;
            }

            Assert.Equal(Length, depth);
            var written = new List<KeyValuePair<int, string>>();
            first.Write(written);
            Assert.Equal(Length, written.Count(g => g.Key == 1));
        }

        [Fact]
        public void AReferenceThroughNestedBlocks_KeepsEveryHandleOfItsPathWhenWrittenAgain()
        {
            List<DxfTypedValue> groups = Reference(1, new[] { "10", "20", "30" }, false);

            DxfOsnapPointRef reference = Assert.Single(DxfOsnapPointRef.Read(groups, 0, 1, false));
            var written = new List<KeyValuePair<int, string>>();
            reference.Write(written);

            Assert.Equal("30", reference.ObjectHandle);
            Assert.Equal(new[] { "10", "20", "30" }, written.Where(g => g.Key == 331).Select(g => g.Value));
        }

        [Fact]
        public void AReferenceThroughAViewportAndNestedBlocks_KeepsTheViewportFirstAndThePathAfterIt()
        {
            List<DxfTypedValue> groups = Reference(1, new[] { "VP", "20", "30" }, false);

            DxfOsnapPointRef reference = Assert.Single(DxfOsnapPointRef.Read(groups, 0, 1, true));
            var written = new List<KeyValuePair<int, string>>();
            reference.Write(written);

            Assert.Equal("VP", reference.ViewportHandle);
            Assert.Equal("30", reference.ObjectHandle);
            Assert.Equal(new[] { "VP", "20", "30" }, written.Where(g => g.Key == 331).Select(g => g.Value));
        }

        // G1-20

        [Fact]
        public void FieldsThatNameEachOtherAsChildren_GiveADraftThatLeavesTheRingOut()
        {
            DxfDatabase made = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfField top = ByHandle<DxfMText>(made, "73").SetField(new DxfField("x %<\\AcExpr (1)>% y", true));
            DxfField expression = top.GetChildren()[0];
            string saved = made.ToText();
            string record = Records(saved).Single(r => HandleOf(r) == expression.Handle);
            string ring = saved.Replace(
                record,
                record.Replace(
                    "  2\n\\AcExpr (1)\n 90\n0\n",
                    "  2\n\\AcExpr (%<\\_FldIdx 0>%)\n 90\n1\n360\n" + top.Handle + "\n"
                )
            );
            DxfField read = ByHandle<DxfMText>(DxfDatabase.Parse(ring), "73").GetField();

            DxfFieldDraft draft = read.ToDraft();

            DxfFieldDraft child = Assert.Single(draft.Children);
            Assert.Empty(child.Children);
        }

        [Fact]
        public void AFieldThatNamesItselfAsAChild_GivesADraftThatLeavesItselfOut()
        {
            DxfDatabase made = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfField top = ByHandle<DxfMText>(made, "73").SetField(new DxfField("x %<\\AcExpr (1)>% y", true));
            string saved = made.ToText();
            string record = Records(saved).Single(r => HandleOf(r) == top.Handle);
            string own = saved.Replace(
                record,
                record.Replace(
                    "  2\nx %<\\_FldIdx 0>% y\n 90\n1\n360\n",
                    "  2\nx %<\\_FldIdx 0>% y\n 90\n2\n360\n" + top.Handle + "\n360\n"
                )
            );
            Assert.NotEqual(saved, own);
            DxfField read = ByHandle<DxfMText>(DxfDatabase.Parse(own), "73").GetField();

            DxfFieldDraft draft = read.ToDraft();

            Assert.Equal("AcExpr", Assert.Single(draft.Children).Evaluator);
        }

        // G1-21

        private const string EllipseEdgeSat =
            "700 0 1 0\n"
            + "@8 Geometry @14 GeometryHelper @24 Thu Jan 01 00:00:00 2026\n"
            + "1 9.9999999999999995e-007 1e-010\n"
            + "body $-1 $1 $-1 $-1 #\n"
            + "lump $-1 $-1 $2 $0 #\n"
            + "shell $-1 $-1 $-1 $3 $-1 $1 #\n"
            + "face $-1 $-1 $4 $2 $-1 $5 forward single #\n"
            + "loop $-1 $-1 $6 $3 #\n"
            + "plane-surface $-1 0 0 0 0 0 1 1 0 0 forward_v I I I I #\n"
            + "coedge $-1 $6 $6 $-1 $7 forward $4 $-1 #\n"
            + "edge $-1 $8 $8 $6 $9 forward #\n"
            + "vertex $-1 $7 $10 #\n"
            + "ellipse-curve $-1 0 0 0 0 0 1 5 0 0 2 F 0 F SPAN #\n"
            + "point $-1 5 0 0 #\n"
            + "End-of-ACIS-data\n";

        [Theory]
        [InlineData("4e8")]
        [InlineData("1e9")]
        [InlineData("1e10")]
        [InlineData("7")]
        public void AnEllipseEdgeOfMoreThanATurn_IsRefusedAndNeverMeasured(string span)
        {
            string sat = EllipseEdgeSat.Replace("SPAN", span);

            Assert.Null(AcisReader.FromSat(sat.Split('\n')));
        }

        [Theory]
        [InlineData("F 0 F 6.28319")]
        [InlineData("F -3.1416 F 3.1416")]
        public void AnEllipseEdgeOfAWholeTurnWrittenWithFewDigits_IsStillReadAsAWholeTurn(string bounds)
        {
            string sat = EllipseEdgeSat.Replace("F 0 F SPAN", bounds);

            AcisBody body = AcisReader.FromSat(sat.Split('\n'));

            Assert.NotNull(body);
            DxfEllipse ellipse = Assert.IsType<DxfEllipse>(Assert.Single(new DxfRegionShape(body).Loops[0].Curves));
            Assert.Equal(10.0, ellipse.MajorRadius, 6);
        }

        [Fact]
        public void AnEllipseEdgeOfAWholeTurn_IsStillRead()
        {
            string sat = EllipseEdgeSat.Replace("F 0 F SPAN", "F -3.141592653589793116 F 3.141592653589793116");

            AcisBody body = AcisReader.FromSat(sat.Split('\n'));

            Assert.NotNull(body);
            DxfEllipse ellipse = Assert.IsType<DxfEllipse>(Assert.Single(new DxfRegionShape(body).Loops[0].Curves));
            Assert.Equal(10.0, ellipse.MajorRadius, 6);
        }
    }
}
