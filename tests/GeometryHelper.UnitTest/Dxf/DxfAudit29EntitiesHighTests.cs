using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfAudit29EntitiesHighTests
    {
        private static readonly Tolerance Tight = new Tolerance(1E-6, 1E-6);

        private static IReadOnlyList<DxfTypedValue> OwnGroups(DxfEntity entity) =>
            entity.Item.File.OwnGroupsOf(entity.Item, 0);

        [Fact]
        public void EN1_EllipseGetSplitCurves_CutAtEndParamAndPi_SplitsIntoTwoHalves()
        {
            var ellipse = new DxfEllipse(
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoVector3(0.0, 0.0, 1.0),
                new GeoVector3(10.0, 0.0, 0.0),
                0.5,
                0.0,
                2.0 * Math.PI
            );

            IReadOnlyList<DxfCurve> pieces = ellipse.GetSplitCurves(new[] { Math.PI, 2.0 * Math.PI });

            Assert.Equal(2, pieces.Count);
            Assert.Equal(0.0, pieces[0].StartParam, 6);
            Assert.Equal(Math.PI, pieces[0].EndParam, 6);
            Assert.Equal(Math.PI, pieces[1].StartParam, 6);
            Assert.Equal(2.0 * Math.PI, pieces[1].EndParam, 6);
        }

        [Fact]
        public void EN2_DBPointWithNegativeThickness_TranslationKeepsExtrusionDirection()
        {
            var point = new DxfDBPoint(new GeoPoint3(0.0, 0.0, 0.0))
            {
                Normal = new GeoVector3(0.0, 0.0, 1.0),
                Thickness = -5.0,
            };

            point.TransformBy(GeoTransform3.Translation(new GeoVector3(10.0, 0.0, 0.0)));

            GeoVector3 extrusion = point.Normal.Multiply(point.Thickness);
            Assert.True(extrusion.IsEqualTo(new GeoVector3(0.0, 0.0, -5.0), Tight));
            Assert.True(point.Normal.IsEqualTo(new GeoVector3(0.0, 0.0, 1.0), Tight));
            Assert.Equal(-5.0, point.Thickness, 6);
        }

        [Fact]
        public void EN3_FitPointSpline_SetDegreeAndWeight_PersistsChangeWithoutRefittingBack()
        {
            var fitPoints = new[]
            {
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(10.0, 5.0, 0.0),
                new GeoPoint3(20.0, -5.0, 0.0),
                new GeoPoint3(30.0, 0.0, 0.0),
            };

            var splineForDegree = new DxfSpline { FitData = new DxfFitData(fitPoints, 3, 0.0) };
            splineForDegree.Degree = 2;
            Assert.Equal(2, splineForDegree.Degree);

            var splineForWeight = new DxfSpline { FitData = new DxfFitData(fitPoints, 3, 0.0) };
            splineForWeight.SetWeightAt(2, 5.0);
            Assert.True(splineForWeight.IsRational);
            Assert.Equal(5.0, splineForWeight.WeightAt(2), 6);
        }

        [Fact]
        public void EN4_PeriodicFitPointSpline_SetFitPointAt_StaysClosedAndNotPeriodic_AsAutoCads()
        {
            var fitPoints = new[]
            {
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(10.0, 0.0, 0.0),
                new GeoPoint3(10.0, 10.0, 0.0),
                new GeoPoint3(0.0, 10.0, 0.0),
            };

            var spline = new DxfSpline { FitData = new DxfFitData(fitPoints, 3, 0.0) { Periodic = true } };
            Assert.True(spline.IsPeriodic);

            spline.SetFitPointAt(1, new GeoPoint3(12.0, 1.0, 0.0));

            // AutoCAD 2021 (accoreconsole, review of G50): a periodic spline with a fit point set is not periodic after it.
            Assert.False(spline.IsPeriodic);
            Assert.True(spline.Closed);
        }

        [Fact]
        public void EN5_ThreeCornerSolid_SetPointAtFourthCorner_PreservesUnchangedCoordinates()
        {
            var db = new DxfDatabase("AC1032");
            var solid = new DxfSolid(
                new GeoPoint3(0.0, 0.0, 5.0),
                new GeoPoint3(10.0, 0.0, 5.0),
                new GeoPoint3(0.0, 10.0, 5.0)
            );
            db.ModelSpace.AppendEntity(solid);

            // Strip 13/23/33 to represent a 3-corner SOLID whose 4th corner falls back to corner 2.
            string dxf = db.ToText();
            var lines = dxf.Split('\n').ToList();
            bool inSolid = false;
            var filtered = new List<string>();
            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                string code = lines[i].Trim();
                string val = lines[i + 1].Trim();
                if (code == "0")
                {
                    inSolid = val == "SOLID";
                }

                if (inSolid && (code == "13" || code == "23" || code == "33"))
                {
                    continue;
                }

                filtered.Add(lines[i]);
                filtered.Add(lines[i + 1]);
            }

            DxfDatabase loaded = DxfDatabase.Parse(string.Join("\n", filtered));
            DxfSolid three = loaded.ModelSpace.OfType<DxfSolid>().Single();

            three.SetPointAt(3, new GeoPoint3(10.0, 10.0, 5.0));

            Assert.True(three.GetPointAt(3).IsEqualTo(new GeoPoint3(10.0, 10.0, 5.0), Tight));
        }

        [Fact]
        public void EN6_DBTextNonUniformScale_At350Degrees_NormalizesObliqueAngle()
        {
            var text = new DxfDBText
            {
                TextString = "Hello",
                Height = 2.5,
                Rotation = 350.0 * Math.PI / 180.0,
            };

            text.TransformBy(GeoTransform3.Scaling(2.0, 1.0, 1.0));

            double obliqueDegrees = text.Oblique * 180.0 / Math.PI;
            Assert.InRange(obliqueDegrees, -180.0, 180.0);
            Assert.InRange(obliqueDegrees, 14.0, 15.0);
        }

        [Fact]
        public void EN7_MTextLinkedColumnsPreR2018_MirrorAcrossYAxis_MirrorsLinkedColumnAndFlipsAttachment()
        {
            var db = new DxfDatabase("AC1027");
            var col1 = new DxfMText
            {
                Location = new GeoPoint3(10.0, 0.0, 0.0),
                TextHeight = 2.5,
                Width = 5.0,
                Attachment = DxfAttachmentPoint.TopLeft,
                Contents = "Col1",
            };
            var col2 = new DxfMText
            {
                Location = new GeoPoint3(20.0, 0.0, 0.0),
                TextHeight = 2.5,
                Width = 5.0,
                Attachment = DxfAttachmentPoint.TopLeft,
                Contents = "Col2",
            };
            db.ModelSpace.AppendEntity(col1);
            db.ModelSpace.AppendEntity(col2);

            // Link col2 to col1 via ACAD_MTEXT_COLUMNS_BEGIN/END XDATA (pre-R2018 linked columns).
            col1.XData = new[]
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "ACAD_MTEXT_COLUMNS_BEGIN"),
                new DxfTypedValue(1005, col2.Handle),
                new DxfTypedValue(1000, "ACAD_MTEXT_COLUMNS_END"),
            };

            GeoTransform3 mirrorY = GeoTransform3.Scaling(-1.0, 1.0, 1.0);
            col1.TransformBy(mirrorY);

            Assert.True(col1.Location.IsEqualTo(new GeoPoint3(-10.0, 0.0, 0.0), Tight));
            Assert.Equal(DxfAttachmentPoint.TopRight, col1.Attachment);
            Assert.True(col2.Location.IsEqualTo(new GeoPoint3(-20.0, 0.0, 0.0), Tight));
            Assert.Equal(DxfAttachmentPoint.TopRight, col2.Attachment);
        }

        [Fact]
        public void EN8_AttributeDefinitionTurnOffMText_StripsCarriageReturnEncodesCaretAndClearsEmpty()
        {
            var att1 = new DxfAttributeDefinition(new GeoPoint3(0.0, 0.0, 0.0), "OLD", "TAG1", "Prompt", null);
            att1.IsMTextAttributeDefinition = true;
            att1.MTextAttributeDefinition = new DxfMText { Contents = @"A^B\PC" };
            att1.IsMTextAttributeDefinition = false;

            Assert.Equal("A^B", att1.TextString);

            // Embedded MTEXT with ^M^J in DXF produces "\r\n" in MText.Text; turning off must strip \r.
            var db = new DxfDatabase("AC1032");
            var attCr = new DxfAttributeDefinition(new GeoPoint3(0.0, 0.0, 0.0), "OLD", "TAGCR", "Prompt", null);
            attCr.IsMTextAttributeDefinition = true;
            attCr.MTextAttributeDefinition = new DxfMText { Contents = "FIRSTSECOND" };
            db.ModelSpace.AppendEntity(attCr);
            string dxfWithCr = db.ToText().Replace("FIRSTSECOND", "FIRST^M^JSECOND");
            DxfDatabase loaded = DxfDatabase.Parse(dxfWithCr);
            DxfAttributeDefinition loadedAtt = loaded.ModelSpace.OfType<DxfAttributeDefinition>().Single();
            loadedAtt.IsMTextAttributeDefinition = false;

            Assert.DoesNotContain("\r", OwnGroups(loadedAtt).First(g => g.TypeCode == 1).Value);
            Assert.Equal("FIRST", loadedAtt.TextString);

            var att2 = new DxfAttributeDefinition(new GeoPoint3(0.0, 0.0, 0.0), "OLD", "TAG2", "Prompt", null);
            att2.IsMTextAttributeDefinition = true;
            att2.MTextAttributeDefinition = new DxfMText { Contents = string.Empty };
            att2.IsMTextAttributeDefinition = false;

            Assert.Equal(string.Empty, att2.TextString);
        }

        [Fact]
        public void EN9_MultilineAttributeSetFromBlockAndAppendAttribute_KeepsEmbedded101FromR2000_R12DropsIt()
        {
            // R2000 (AC1015) to R2013 (AC1027) accept multiline attributes (written via ACAD_MLATT on save, as AutoCAD 2021
            // does); R12 (AC1009), which has no MTEXT or OBJECTS section, drops the embedded 101 on AppendAttribute and
            // SetAttributeFromBlock.
            var db = new DxfDatabase("AC1027");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);

            var def = new DxfAttributeDefinition(new GeoPoint3(0.0, 0.0, 0.0), "Line1", "T", "P", null);
            def.IsMTextAttributeDefinition = true;
            def.MTextAttributeDefinition = new DxfMText { Contents = @"Line1\PLine2" };

            var insert = new DxfBlockReference(new GeoPoint3(0.0, 0.0, 0.0), block);
            db.ModelSpace.AppendEntity(insert);

            var multilineAttrib = new DxfAttributeReference(new GeoPoint3(0.0, 0.0, 0.0), "A", "T", null);
            multilineAttrib.IsMTextAttribute = true;
            multilineAttrib.MTextAttribute = new DxfMText { Contents = @"A\PB" };
            insert.AttributeCollection.AppendAttribute(multilineAttrib);

            Assert.True(multilineAttrib.IsMTextAttribute);
            Assert.Equal(@"A\PB", multilineAttrib.MTextAttribute.Contents);

            multilineAttrib.SetAttributeFromBlock(def, GeoTransform3.Identity);

            Assert.True(multilineAttrib.IsMTextAttribute);
            Assert.Equal(@"Line1\PLine2", multilineAttrib.MTextAttribute.Contents);

            // In R12 (AC1009), AppendAttribute and SetAttributeFromBlock drop embedded 101.
            DxfDatabase r12 = DxfDatabase.Parse(DxfFileEzdxfDrawings.R12);
            DxfBlockReference r12Insert = r12.ModelSpace.OfType<DxfBlockReference>().First();
            var r12Attrib = new DxfAttributeReference(new GeoPoint3(0.0, 0.0, 0.0), "A", "T", null);
            r12Attrib.IsMTextAttribute = true;
            r12Attrib.MTextAttribute = new DxfMText { Contents = @"A\PB" };
            r12Insert.AttributeCollection.AppendAttribute(r12Attrib);

            Assert.DoesNotContain(OwnGroups(r12Attrib), g => g.TypeCode == 101);
            Assert.False(r12Attrib.IsMTextAttribute);

            r12Attrib.SetAttributeFromBlock(def, GeoTransform3.Identity);

            Assert.DoesNotContain(OwnGroups(r12Attrib), g => g.TypeCode == 101);
            Assert.False(r12Attrib.IsMTextAttribute);
        }

        [Fact]
        public void EN10_PdfUnderlay_PositionAndTransformUseOcsForGroup10()
        {
            var db = new DxfDatabase("AC1032");
            DxfDBDictionary dict = DxfPdfDefinition.CreatePdfDictionary(db);
            var def = new DxfPdfDefinition("dummy.pdf", "1");
            dict.SetAt("dummy", def);

            var underlay = new DxfPdfUnderlay(def)
            {
                Normal = new GeoVector3(0.0, 0.0, -1.0),
                Position = new GeoPoint3(-100.0, 20.0, 0.0),
            };
            db.ModelSpace.AppendEntity(underlay);

            // AutoCAD 2021 verified: for Normal=(0,0,-1), WCS (-100,20,0) is OCS (100,20,0) in group 10/20/30.
            Assert.Equal("100", OwnGroups(underlay).First(g => g.TypeCode == 10).Value);
            Assert.Equal("20", OwnGroups(underlay).First(g => g.TypeCode == 20).Value);
            Assert.True(underlay.Position.IsEqualTo(new GeoPoint3(-100.0, 20.0, 0.0), Tight));

            // Move by (+10, 0, 0) in WCS -> WCS (-90, 20, 0), OCS (90, 20, 0).
            underlay.TransformBy(GeoTransform3.Translation(new GeoVector3(10.0, 0.0, 0.0)));
            Assert.True(underlay.Position.IsEqualTo(new GeoPoint3(-90.0, 20.0, 0.0), Tight));
            Assert.Equal("90", OwnGroups(underlay).First(g => g.TypeCode == 10).Value);
        }

        [Fact]
        public void EN11_PdfUnderlay_ClosedClipGeometry_RejectsZShear_ChecksVersionOnClone_AndRotationOverflow()
        {
            var db = new DxfDatabase("AC1032");
            DxfDBDictionary dict = DxfPdfDefinition.CreatePdfDictionary(db);
            var def = new DxfPdfDefinition("dummy.pdf", "1");
            dict.SetAt("dummy", def);

            var underlay = new DxfPdfUnderlay(def);
            db.ModelSpace.AppendEntity(underlay);
            underlay.SetClipBoundary(new[] { new GeoPoint2(0.0, 0.0), new GeoPoint2(10.0, 10.0) });

            // (a) OwnGeometry returns closed polyline (perimeter 40, not open 30)
            var poly = Assert.IsType<GeoPolyline3>(Assert.Single(underlay.GetGeometry()));
            Assert.Equal(40.0, poly.Length, 6);

            // (b) TransformEntity rejects Z-shear (x + z, y, z)
            var zShear = new GeoTransform3(
                new double[,]
                {
                    { 1.0, 0.0, 1.0, 0.0 },
                    { 0.0, 1.0, 0.0, 0.0 },
                    { 0.0, 0.0, 1.0, 0.0 },
                    { 0.0, 0.0, 0.0, 1.0 },
                }
            );
            Assert.Throws<ArgumentException>(() => underlay.TransformBy(zShear));

            // (c) Clone of resident underlay appended to R2000 (AC1015) is refused
            var r2000 = new DxfDatabase("AC1015");
            var clone = (DxfPdfUnderlay)underlay.Clone();
            Assert.Throws<InvalidOperationException>(() => r2000.ModelSpace.AppendEntity(clone));

            // (d) Rotation overflow (* 180/pi -> Infinity) is refused
            Assert.Throws<ArgumentOutOfRangeException>(() => underlay.Rotation = double.MaxValue);
        }

        [Fact]
        public void EN12_MlineExplode_CutElementWithSingleParameter_EmitsNoLine()
        {
            var db = new DxfDatabase("AC1032");
            DxfMlineStyle style = db.AddMlineStyle("TWO", new DxfMlineStyleSettings());
            var builder = new DxfMlineBuilder(style);
            builder.Points.Add(new GeoPoint3(0.0, 0.0, 0.0));
            builder.Points.Add(new GeoPoint3(100.0, 0.0, 0.0));
            DxfUnknownEntity mline = builder.Build();
            db.ModelSpace.AppendEntity(mline);

            // Replace first element's 74=2 (offset + start 0) with 74=1 (offset only = element cut completely).
            string dxf = db.ToText().Replace("\r\n", "\n");
            string cut = System.Text.RegularExpressions.Regex.Replace(
                dxf,
                @"(?m)^(\s*74\n)\s*2\n(\s*41\n0(?:\.0+)?)\n\s*41\n0(?:\.0+)?",
                "${1}1\n$2",
                System.Text.RegularExpressions.RegexOptions.None
            );
            // Only replace the first occurrence (vertex 0, element 0).
            int idx = dxf.IndexOf("\n 74\n", StringComparison.Ordinal);
            if (idx < 0)
            {
                idx = dxf.IndexOf("\n74\n", StringComparison.Ordinal);
            }

            Assert.True(idx >= 0);
            string cutFirst =
                dxf.Substring(0, idx)
                + new System.Text.RegularExpressions.Regex(
                    @"(?m)^(\s*74\n)\s*2\n(\s*41\n[^\n]+)\n\s*41\n[^\n]+"
                ).Replace(dxf.Substring(idx), "${1}1\n$2", 1);

            DxfDatabase loaded = DxfDatabase.Parse(cutFirst);
            DxfUnknownEntity loadedMline = loaded.ModelSpace.OfType<DxfUnknownEntity>().Single();
            IReadOnlyList<DxfEntity> parts = loadedMline.Explode();

            // AutoCAD 2021 verified: element 0 (74=1) produces 0 lines; only element 1 produces 1 line.
            Assert.Single(parts);
        }

        [Fact]
        public void EN13_ViewportFreezeLayersInR2000_WritesCode341Not331()
        {
            var db = new DxfDatabase("AC1015");
            var layer = new DxfLayerTableRecord { Name = "FRZ" };
            db.LayerTable.Add(layer);
            var vp = new DxfViewport();
            db.BlockTable["*Paper_Space"].AppendEntity(vp);

            vp.FreezeLayersInViewport(new[] { layer });

            // AutoCAD 2021 verified: R2000 writes 341 for frozen layers in VIEWPORT, not 331.
            IReadOnlyList<DxfTypedValue> groups = OwnGroups(vp);
            Assert.Contains(groups, g => g.TypeCode == 341 && g.Value.Trim() == layer.Handle);
            Assert.DoesNotContain(groups, g => g.TypeCode == 331);
        }

        [Fact]
        public void EN14_ViewportAndMTextAppendingToR2000_StripsNewerGroupsAndChecksShadePlot333Version()
        {
            // (a) SetShadePlot with a visual style (group 333) requires R2007 (AC1021), refused on R2004 (AC1018).
            var r2004 = new DxfDatabase("AC1018");
            var vp2004 = new DxfViewport();
            r2004.BlockTable["*Paper_Space"].AppendEntity(vp2004);
            var dummyStyle = new DxfXrecord();
            r2004.NamedObjectsDictionary.SetAt("DUMMY_VS", dummyStyle);
            Assert.Throws<InvalidOperationException>(() =>
                vp2004.SetShadePlot(DxfShadePlotType.VisualStyle, dummyStyle)
            );

            // (b) Viewport with R2007 groups appended to R2000 strips R2004/R2007 groups without duplicating 100 AcDbViewport.
            var r2000 = new DxfDatabase("AC1015");
            var vp = new DxfViewport { GridMajor = 10, Brightness = 25.0 };
            r2000.BlockTable["*Paper_Space"].AppendEntity(vp);
            IReadOnlyList<DxfTypedValue> vpGroups = OwnGroups(vp);
            Assert.DoesNotContain(vpGroups, g => g.TypeCode == 61 || g.TypeCode == 141);
            Assert.Single(vpGroups, g => g.TypeCode == 100 && g.Value.Trim() == "AcDbViewport");

            // (c) MText with R2004/R2007 groups appended to R2000 strips 90, 63, 45, 441, 46 without duplicating 100 AcDbMText.
            var mtext = new DxfMText
            {
                Contents = "Hi",
                BackgroundFill = true,
                Height = 50.0,
            };
            r2000.ModelSpace.AppendEntity(mtext);
            IReadOnlyList<DxfTypedValue> mtextGroups = OwnGroups(mtext);
            Assert.DoesNotContain(mtextGroups, g => g.TypeCode == 90 || g.TypeCode == 45 || g.TypeCode == 46);
            Assert.Single(mtextGroups, g => g.TypeCode == 100 && g.Value.Trim() == "AcDbMText");

            // Round-trip saved DXF keeps exactly one subclass marker per entity.
            DxfDatabase r2000Back = DxfDatabase.Parse(r2000.ToText());
            DxfViewport vpBack = r2000Back.BlockTable["*Paper_Space"].OfType<DxfViewport>().Single();
            DxfMText mtextBack = r2000Back.ModelSpace.OfType<DxfMText>().Single();
            Assert.Single(OwnGroups(vpBack), g => g.TypeCode == 100 && g.Value.Trim() == "AcDbViewport");
            Assert.Single(OwnGroups(mtextBack), g => g.TypeCode == 100 && g.Value.Trim() == "AcDbMText");
        }

        [Fact]
        public void EN15_MLeaderAppending_RegistersClassAndDowngradesR2007Groups()
        {
            // (a) R2018 registers MULTILEADER in CLASSES with count >= 1
            var r2018 = new DxfDatabase("AC1032");
            var styles2018 = new DxfDBDictionary();
            r2018.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", styles2018);
            styles2018.SetAt("Standard", new DxfMLeaderStyle());
            var ml18 = new DxfMLeader();
            r2018.ModelSpace.AppendEntity(ml18);
            Assert.Contains("\n  1\nMULTILEADER\n", r2018.ToText().Replace("\r", string.Empty));

            // (b) R2007 (AC1021) strips 270/271/272/273, keeps single 100 AcDbMLeader, and writes XDATA ACAD_MLEADERVER = 2
            var r2007 = new DxfDatabase("AC1021");
            var styles2007 = new DxfDBDictionary();
            r2007.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", styles2007);
            styles2007.SetAt("Standard", new DxfMLeaderStyle());
            var ml07 = new DxfMLeader();
            r2007.ModelSpace.AppendEntity(ml07);

            IReadOnlyList<DxfTypedValue> groups = OwnGroups(ml07);
            Assert.DoesNotContain(groups, g =>
                g.TypeCode == 270 || g.TypeCode == 271 || g.TypeCode == 272 || g.TypeCode == 273
            );
            Assert.Single(groups, g => g.TypeCode == 100 && g.Value.Trim() == "AcDbMLeader");
            IReadOnlyList<DxfTypedValue> ver = ml07.GetXDataForApplication("ACAD_MLEADERVER");
            Assert.NotNull(ver);
            Assert.Contains(ver, g => g.TypeCode == 1070 && g.Value.Trim() == "2");

            DxfDatabase r2007Back = DxfDatabase.Parse(r2007.ToText());
            DxfMLeader ml07Back = r2007Back.ModelSpace.OfType<DxfMLeader>().Single();
            Assert.Single(OwnGroups(ml07Back), g => g.TypeCode == 100 && g.Value.Trim() == "AcDbMLeader");
        }

        [Fact]
        public void EN16_ClonedTableAppendedToOlderDatabase_DowngradesForR2004AndRejectsR12()
        {
            var src = new DxfDatabase("AC1032");
            var tbl = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 2, 2, 10.0, 20.0);
            src.ModelSpace.AppendEntity(tbl);

            // (a) Clone into R2004 strips R2010 group 280 and downgrades R2007 CELL_VALUE
            var dst2004 = new DxfDatabase("AC1018");
            var clone2004 = (DxfTable)tbl.Clone();
            dst2004.ModelSpace.AppendEntity(clone2004);
            IReadOnlyList<DxfTypedValue> groups = OwnGroups(clone2004);
            Assert.DoesNotContain(groups, g => g.TypeCode == 280);
            Assert.DoesNotContain(groups, g => g.TypeCode == 301 && g.Value == "CELL_VALUE");

            // (b) Clone into R12 is rejected
            byte[] r12Bytes = DxfSpeed11Scenarios.Saved(new DxfDatabase("AC1015"), "AC1009");
            DxfDatabase dstR12 = DxfDatabase.Parse(System.Text.Encoding.ASCII.GetString(r12Bytes));
            Assert.Throws<ArgumentException>(() => dstR12.ModelSpace.AppendEntity((DxfTable)tbl.Clone()));
        }

        [Fact]
        public void EN17_MLeaderSetBlockAttribute_EncodesCaretsAndHandlesMissing302WithoutCorruptingNext()
        {
            var db = new DxfDatabase("AC1032");
            var styles = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", styles);
            styles.SetAt("Standard", new DxfMLeaderStyle());
            var block = new DxfBlockTableRecord { Name = "TAGBLK" };
            db.BlockTable.Add(block);
            var def1 = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "D1", "A1", "P1", null);
            var def2 = new DxfAttributeDefinition(new GeoPoint3(0, 5, 0), "D2", "A2", "P2", null);
            block.AppendEntity(def1);
            block.AppendEntity(def2);

            var ml = new DxfMLeader();
            db.ModelSpace.AppendEntity(ml);
            ml.BlockContent = block;

            // (a) Caret and newline encoding round-trip
            var attr1 = new DxfAttributeReference(new GeoPoint3(0, 0, 0), "A^B", "A1", null);
            ml.SetBlockAttribute(def1, attr1);
            Assert.Equal("A^B", ml.GetBlockAttribute(def1).TextString);

            // (b) Second attribute set, then remove first attribute's 302 from DXF and update first attribute -> must not overwrite second attribute's 302
            ml.SetBlockAttribute(def2, new DxfAttributeReference(new GeoPoint3(0, 0, 0), "SECOND", "A2", null));
            string dxf = db.ToText().Replace("\r\n", "\n");
            // Remove first attribute's 302 line pair
            string damaged = new System.Text.RegularExpressions.Regex(@"(?m)^\s*302\nA\^\^B\n").Replace(
                dxf,
                string.Empty,
                1
            );
            if (damaged == dxf)
            {
                damaged = new System.Text.RegularExpressions.Regex(@"(?m)^\s*302\nA\^B\n").Replace(
                    dxf,
                    string.Empty,
                    1
                );
            }

            DxfDatabase loaded = DxfDatabase.Parse(damaged);
            DxfMLeader loadedMl = loaded.ModelSpace.OfType<DxfMLeader>().Single();
            DxfBlockTableRecord loadedBlock = loaded.BlockTable["TAGBLK"];
            DxfAttributeDefinition lDef1 = loadedBlock.OfType<DxfAttributeDefinition>().First(d => d.Tag == "A1");
            DxfAttributeDefinition lDef2 = loadedBlock.OfType<DxfAttributeDefinition>().First(d => d.Tag == "A2");

            loadedMl.SetBlockAttribute(lDef1, new DxfAttributeReference(new GeoPoint3(0, 0, 0), "FIRST", "A1", null));
            Assert.Equal("FIRST", loadedMl.GetBlockAttribute(lDef1).TextString);
            Assert.Equal("SECOND", loadedMl.GetBlockAttribute(lDef2).TextString);
        }

        [Fact]
        public void EN18_DimensionText_EncodesAndDecodesCaretsWithoutRawNewline()
        {
            var db = new DxfDatabase("AC1032");
            var dim = new DxfAlignedDimension(
                new GeoPoint3(0.0, 0.0, 0.0),
                new GeoPoint3(10.0, 0.0, 0.0),
                new GeoPoint3(5.0, 5.0, 0.0),
                "A\nB",
                db.DimStyleTable["Standard"]
            );
            var blk = new DxfBlockTableRecord { Name = "D1" };
            db.BlockTable.Add(blk);
            dim.DimBlock = blk;
            db.ModelSpace.AppendEntity(dim);

            // AutoCAD 2021 verified: ^J in group 1 decodes to \n, while raw \n breaks DXF.
            Assert.Equal("A^JB", OwnGroups(dim).First(g => g.TypeCode == 1).Value);
            Assert.Equal("A\nB", dim.DimensionText);

            dim.DimensionText = "X^Y\nZ";
            Assert.DoesNotContain("\n", OwnGroups(dim).First(g => g.TypeCode == 1).Value);
            Assert.Equal("X^Y\nZ", dim.DimensionText);
        }

        [Fact]
        public void EN19_TableCellFormatMarks_IgnoresControlCharactersAndOverflow()
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 2, 2, 10.0, 20.0);
            db.ModelSpace.AppendEntity(table);

            table.SetValue(1, 0, 1234.5);
            table.SetFormat(1, 0, "%lu2%pr2%th10%ds13");
            string text1 = table.TextString(1, 0);
            Assert.DoesNotContain("\n", text1);
            Assert.DoesNotContain("\r", text1);

            table.SetFormat(1, 0, "%lu2%pr2%th65546");
            string text2 = table.TextString(1, 0);
            Assert.DoesNotContain("\n", text2);
        }

        [Fact]
        public void EN20_TableSetBlockTableRecord_EncodesAttributeNewlineInGroup300()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "NLBLK" };
            db.BlockTable.Add(block);
            var def = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "TMP", "T", "P", null);
            block.AppendEntity(def);
            // Parse a drawing where ATTDEF group 1 has ^J so def.TextString contains '\n'.
            string dxfWithCaret = db.ToText().Replace("TMP", "A^JB");
            DxfDatabase loaded = DxfDatabase.Parse(dxfWithCaret);
            DxfBlockTableRecord loadedBlock = loaded.BlockTable["NLBLK"];
            DxfAttributeDefinition loadedDef = loadedBlock.OfType<DxfAttributeDefinition>().Single();
            Assert.Equal("A\nB", loadedDef.TextString);

            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 2, 2, 10.0, 20.0);
            loaded.ModelSpace.AppendEntity(table);
            table.SetBlockTableRecord(1, 0, loadedBlock, false);

            Assert.DoesNotContain(OwnGroups(table), g => g.TypeCode == 300 && g.Value.Contains("\n"));
            // Verify the saved DXF parses cleanly without corruption
            DxfDatabase reparsed = DxfDatabase.Parse(loaded.ToText());
            Assert.Single(reparsed.ModelSpace.OfType<DxfTable>());
        }
    }
}
