using System;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Multiline ATTDEF and ATTRIB across DXF and DWG versions: native inline embedded MTEXT in R2018 (AC1032),
    /// <c>ACAD_MLATT</c> round-trip in R2000 (AC1015) to R2013 (AC1027), and permanent split in R12 (AC1009), matching
    /// AutoCAD 2021.
    /// </summary>
    public class DxfMTextAttributeVersionTests
    {
        private static readonly string[] SupportedVersions =
        {
            "AC1015",
            "AC1018",
            "AC1021",
            "AC1024",
            "AC1027",
            "AC1032",
        };

        private static readonly string[] PreR2018Versions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027" };

        [Fact]
        public void MultilineAttdefAndAttrib_AreAcceptedInEveryVersionFromR2000ToR2018_AndRefusedInR12()
        {
            foreach (string version in SupportedVersions)
            {
                DxfDatabase db = BuildMultilineDrawing(version);

                DxfAttributeDefinition standalone = db.ModelSpace.OfType<DxfAttributeDefinition>().Single();
                Assert.True(standalone.IsMTextAttributeDefinition);
                Assert.Equal("ML_STAND", standalone.Tag);
                Assert.Equal("Line One\\PLine Two\\PLine Three", standalone.MTextAttributeDefinition.Contents);
                Assert.Equal("Line One Line Two Line Three", standalone.TextString);

                DxfAttributeDefinition blockDef = db.BlockTable["BLK_ML"].OfType<DxfAttributeDefinition>().Single();
                Assert.True(blockDef.IsMTextAttributeDefinition);
                Assert.Equal("ML_BLK", blockDef.Tag);
                Assert.Equal("Def One\\PDef Two", blockDef.MTextAttributeDefinition.Contents);

                DxfAttributeReference attrib = db
                    .ModelSpace.OfType<DxfBlockReference>()
                    .Single()
                    .AttributeCollection.Single();
                Assert.True(attrib.IsMTextAttribute);
                Assert.Equal("ML_BLK", attrib.Tag);
                Assert.Equal("Val One\\PVal Two\\PVal Three", attrib.MTextAttribute.Contents);
                Assert.Equal("Val One Val Two Val Three", attrib.TextString);
            }

            DxfDatabase r12 = DxfDatabase.Parse(DxfFileEzdxfDrawings.R12);
            DxfAttributeDefinition r12Def = r12.BlockTable["BOLT"].OfType<DxfAttributeDefinition>().Single();
            InvalidOperationException defError = Assert.Throws<InvalidOperationException>(() =>
                r12Def.IsMTextAttributeDefinition = true
            );
            Assert.Contains("AC1015", defError.Message, StringComparison.Ordinal);

            DxfAttributeReference r12Att = r12
                .ModelSpace.OfType<DxfBlockReference>()
                .First(b => b.AttributeCollection.Count > 0)
                .AttributeCollection.First();
            InvalidOperationException attError = Assert.Throws<InvalidOperationException>(() =>
                r12Att.IsMTextAttribute = true
            );
            Assert.Contains("AC1015", attError.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void SavingMultilineAttributesToDxf_WritesInlineInR2018_AcadMlattInR2000ToR2013_AndSplitOnlyInR12_AndReadsBack()
        {
            DxfDatabase source = BuildMultilineDrawing("AC1032");

            foreach (string version in SupportedVersions)
            {
                byte[] bytes = SaveToBytes(source, version);
                string text = Encoding.UTF8.GetString(bytes);

                if (version == "AC1032")
                {
                    Assert.Contains("Embedded Object", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("ACAD_MLATT", text, StringComparison.Ordinal);
                }
                else
                {
                    Assert.Contains("ACAD_MLATT", text, StringComparison.Ordinal);
                    Assert.Contains("ACAD_MATT_HEIGHT", text, StringComparison.Ordinal);
                    Assert.Contains("ML_STAND_001", text, StringComparison.Ordinal);
                    Assert.Contains("ML_STAND_002", text, StringComparison.Ordinal);
                    Assert.Contains("ML_STAND_003", text, StringComparison.Ordinal);
                    Assert.Contains("ML_BLK_001", text, StringComparison.Ordinal);
                    Assert.Contains("ML_BLK_002", text, StringComparison.Ordinal);
                    Assert.Contains("ML_BLK_003", text, StringComparison.Ordinal);
                }

                DxfDatabase opened = OpenFromBytes(bytes);
                AssertMultilineDrawingIntact(opened, version);
            }

            byte[] r12Bytes = SaveToBytes(source, "AC1009");
            string r12Text = Encoding.ASCII.GetString(r12Bytes);
            Assert.DoesNotContain("ACAD_MLATT", r12Text, StringComparison.Ordinal);
            Assert.Contains("ML_STAND_001", r12Text, StringComparison.Ordinal);
            Assert.Contains("ML_STAND_002", r12Text, StringComparison.Ordinal);
            Assert.Contains("ML_STAND_003", r12Text, StringComparison.Ordinal);

            DxfDatabase openedR12 = OpenFromBytes(r12Bytes);
            Assert.Equal(3, openedR12.ModelSpace.OfType<DxfAttributeDefinition>().Count());
            Assert.Equal(3, openedR12.ModelSpace.OfType<DxfBlockReference>().Single().AttributeCollection.Count);
        }

        [Fact]
        public void SavingSameVersionPreR2018DatabaseWithMultilineAttributes_WritesAcadMlattAndReadsBack()
        {
            foreach (string version in PreR2018Versions)
            {
                DxfDatabase db = BuildMultilineDrawing(version);
                byte[] bytes = SaveSameVersionBytes(db);
                string text = Encoding.UTF8.GetString(bytes);

                Assert.Contains("ACAD_MLATT", text, StringComparison.Ordinal);
                Assert.Contains("ML_STAND_001", text, StringComparison.Ordinal);
                Assert.Contains("ML_STAND_002", text, StringComparison.Ordinal);
                Assert.Contains("ML_STAND_003", text, StringComparison.Ordinal);

                // Saving must not mutate the in-memory drawing.
                AssertMultilineDrawingIntact(db, version);

                // Reopening restores the single multiline ATTDEF and ATTRIB cleanly.
                DxfDatabase reopened = OpenFromBytes(bytes);
                AssertMultilineDrawingIntact(reopened, version);
            }
        }

        [Fact]
        public void UpgradingAcadMlattDxfToR2018_ReassemblesInlineEmbeddedMText()
        {
            DxfDatabase source = BuildMultilineDrawing("AC1032");

            foreach (string version in PreR2018Versions)
            {
                byte[] older = SaveToBytes(source, version);
                string olderText = Encoding.UTF8.GetString(older);
                Assert.Contains("ACAD_MLATT", olderText, StringComparison.Ordinal);

                string upgraded = DxfVersionConverter.Convert(olderText, DxfVersions.Number("AC1032"), null);
                Assert.DoesNotContain("ACAD_MLATT", upgraded, StringComparison.Ordinal);
                Assert.DoesNotContain("ML_STAND_002", upgraded, StringComparison.Ordinal);
                Assert.DoesNotContain("ML_BLK_002", upgraded, StringComparison.Ordinal);
                Assert.Contains("101", upgraded, StringComparison.Ordinal);
                Assert.Contains("Embedded Object", upgraded, StringComparison.Ordinal);

                DxfDatabase opened = DxfDatabase.Parse(upgraded);
                AssertMultilineDrawingIntact(opened, "AC1032");
            }
        }

        [Fact]
        public void WritingAndReadingMultilineAttributesInDwg_WorksAcrossEveryVersionFromR2000ToR2018()
        {
            DxfDatabase r2018 = BuildMultilineDrawing("AC1032");

            foreach (string version in SupportedVersions)
            {
                byte[] fromR2018 = WriteDwgBytes(r2018, version);
                DxfDatabase readFromR2018 = OpenDwgBytes(fromR2018);
                AssertMultilineDrawingIntact(readFromR2018, version);

                DxfDatabase native = BuildMultilineDrawing(version);
                byte[] fromNative = WriteDwgBytes(native, version);
                DxfDatabase readFromNative = OpenDwgBytes(fromNative);
                AssertMultilineDrawingIntact(readFromNative, version);
            }
        }

        [Fact]
        public void MultilineAttributeEdgeCases_EmptySingleLineLongAndRotated_RoundTripThroughPreR2018DxfAndDwg()
        {
            var db = new DxfDatabase("AC1027");
            string longText = new string('A', 120) + "\\P" + new string('B', 120) + "\\P" + new string('C', 60);

            var empty = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), string.Empty, "EMPTY_ML", "Empty", null);
            db.ModelSpace.AppendEntity(empty);
            empty.MTextAttributeDefinition = new DxfMText
            {
                Contents = string.Empty,
                Location = new GeoPoint3(0, 0, 0),
                TextHeight = 2.5,
                Width = 25.0,
            };

            var oneLine = new DxfAttributeDefinition(new GeoPoint3(0, 20, 0), "Only one", "ONE_ML", "One", null);
            db.ModelSpace.AppendEntity(oneLine);
            oneLine.MTextAttributeDefinition = new DxfMText
            {
                Contents = "Only one",
                Location = new GeoPoint3(0, 20, 0),
                TextHeight = 2.5,
                Width = 40.0,
            };

            var longDef = new DxfAttributeDefinition(new GeoPoint3(0, 40, 0), "A", "LONG_ML", "Long", null);
            db.ModelSpace.AppendEntity(longDef);
            longDef.MTextAttributeDefinition = new DxfMText
            {
                Contents = longText,
                Location = new GeoPoint3(0, 40, 0),
                TextHeight = 2.5,
                Width = 100.0,
            };

            var rotated = new DxfAttributeDefinition(new GeoPoint3(10, 60, 0), "R1", "ROT_ML", "Rot", null);
            db.ModelSpace.AppendEntity(rotated);
            double radians = 30.0 * Math.PI / 180.0;
            rotated.MTextAttributeDefinition = new DxfMText
            {
                Contents = "R1\\PR2",
                Location = new GeoPoint3(10, 60, 0),
                Direction = new GeoVector3(Math.Cos(radians), Math.Sin(radians), 0.0),
                TextHeight = 5.0,
                Width = 50.0,
                Attachment = DxfAttachmentPoint.MiddleCenter,
                LineSpacingStyle = DxfLineSpacingStyle.Exactly,
                LineSpacingFactor = 1.5,
            };

            foreach (string version in new[] { "AC1027", "AC1015" })
            {
                DxfDatabase fromDxf = OpenFromBytes(SaveToBytes(db, version));
                AssertEdgeCases(fromDxf, longText);

                DxfDatabase fromDwg = OpenDwgBytes(WriteDwgBytes(db, version));
                AssertEdgeCases(fromDwg, longText);
            }
        }

        [Fact]
        public void CopyingMultilineAttributeAcrossVersions_KeepsMTextInR2000ToR2018_AndDropsItInR12()
        {
            DxfDatabase source = BuildMultilineDrawing("AC1032");
            DxfBlockReference insert = source.ModelSpace.OfType<DxfBlockReference>().Single();

            foreach (string version in new[] { "AC1027", "AC1015" })
            {
                var into = new DxfDatabase(version);
                var copy = (DxfBlockReference)insert.GetTransformedCopy(GeoTransform3.Identity);
                into.ModelSpace.AppendEntity(copy);

                DxfAttributeReference copied = copy.AttributeCollection.Single();
                Assert.True(copied.IsMTextAttribute);
                Assert.Equal("Val One\\PVal Two\\PVal Three", copied.MTextAttribute.Contents);
            }

            DxfDatabase r12 = DxfDatabase.Parse(DxfFileEzdxfDrawings.R12);
            var r12Copy = (DxfBlockReference)insert.GetTransformedCopy(GeoTransform3.Identity);
            r12.ModelSpace.AppendEntity(r12Copy);
            DxfAttributeReference r12Copied = r12Copy.AttributeCollection.Single();
            Assert.False(r12Copied.IsMTextAttribute);
            Assert.Equal("Val One Val Two Val Three", r12Copied.TextString);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        public void AutoCadShapedAcadMlattDxf_ReadsBackMultilineAttdefAndAttrib_AndUpgradesToR2018(string version)
        {
            string dxf = BuildAutoCadShapedAcadMlattDxf(version);

            DxfDatabase opened = DxfDatabase.Parse(dxf);
            AssertMultilineDrawingIntact(opened, version);
            Assert.Null(opened.ModelSpace.OfType<DxfAttributeDefinition>().Single().ExtensionDictionary);
            Assert.Null(opened.BlockTable["BLK_ML"].OfType<DxfAttributeDefinition>().Single().ExtensionDictionary);
            Assert.Null(
                opened.ModelSpace.OfType<DxfBlockReference>().Single().AttributeCollection.Single().ExtensionDictionary
            );

            string upgraded = DxfVersionConverter.Convert(dxf, DxfVersions.Number("AC1032"), null);
            Assert.DoesNotContain("ACAD_MLATT", upgraded, StringComparison.Ordinal);
            Assert.DoesNotContain("ML_STAND_002", upgraded, StringComparison.Ordinal);
            Assert.DoesNotContain("ML_BLK_002", upgraded, StringComparison.Ordinal);
            Assert.Contains("Embedded Object", upgraded, StringComparison.Ordinal);

            DxfDatabase upgradedDb = DxfDatabase.Parse(upgraded);
            AssertMultilineDrawingIntact(upgradedDb, "AC1032");
            Assert.True(upgradedDb.ModelSpace.OfType<DxfAttributeDefinition>().Single().LockPositionInBlock);
            Assert.True(
                upgradedDb
                    .ModelSpace.OfType<DxfBlockReference>()
                    .Single()
                    .AttributeCollection.Single()
                    .LockPositionInBlock
            );
        }

        [Fact]
        public void DwgWriter_OrdinaryTextContainingEmbeddedObjectOrAcadMlatt_DoesNotInvokeConverter()
        {
            var db = new DxfDatabase("AC1027");
            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(0, 0, 0),
                    Height = 2.5,
                    TextString = "Embedded Object",
                }
            );
            db.ModelSpace.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(0, 10, 0),
                    TextHeight = 2.5,
                    Contents = "See Embedded Object",
                }
            );
            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(0, 20, 0),
                    Height = 2.5,
                    TextString = "ACAD_MLATT",
                }
            );

            string dxfText = db.ToText();
            int before = DwgWriter.ConversionCount;

            byte[] fromTextSame = DwgWriter.ToDwg(dxfText, "AC1027");
            byte[] fromDbSame = DwgWriter.ToDwg(db, "AC1027");
            byte[] fromTextR2018 = DwgWriter.ToDwg(dxfText, "AC1032");

            Assert.Equal(before, DwgWriter.ConversionCount);
            Assert.Equal(fromDbSame, fromTextSame);

            DxfDatabase readBack = OpenDwgBytes(fromTextSame);
            Assert.Contains(readBack.ModelSpace.OfType<DxfDBText>(), t =>
                string.Equals(t.TextString, "Embedded Object", StringComparison.Ordinal)
            );
            Assert.Contains(OpenDwgBytes(fromTextR2018).ModelSpace.OfType<DxfDBText>(), t =>
                string.Equals(t.TextString, "ACAD_MLATT", StringComparison.Ordinal)
            );
        }

        [Fact]
        public void DwgWriter_PreR2018DrawingWithOnlyMultilineAttrib_ConvertsAndReadsBackIntact()
        {
            var db = new DxfDatabase("AC1027");
            var block = new DxfBlockTableRecord { Name = "BLK_SINGLE_DEF" };
            db.BlockTable.Add(block);
            var def = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "Default", "NOTE", "Prompt", null);
            block.AppendEntity(def);

            var insert = new DxfBlockReference(new GeoPoint3(10, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var attrib = new DxfAttributeReference();
            attrib.SetAttributeFromBlock(def, insert.BlockTransform);
            insert.AttributeCollection.AppendAttribute(attrib);
            attrib.MTextAttribute = new DxfMText
            {
                Contents = "Attrib Line 1\\PAttrib Line 2",
                Location = new GeoPoint3(10, 0, 0),
                TextHeight = 2.5,
                Width = 35.0,
            };

            DxfDatabase fromDb = OpenDwgBytes(WriteDwgBytes(db, "AC1027"));
            DxfAttributeReference readFromDb = fromDb
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .AttributeCollection.Single();
            Assert.True(readFromDb.IsMTextAttribute);
            Assert.Equal("Attrib Line 1\\PAttrib Line 2", readFromDb.MTextAttribute.Contents);

            DxfDatabase fromText = OpenDwgBytes(DwgWriter.ToDwg(db.ToText(), "AC1027"));
            DxfAttributeReference readFromText = fromText
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .AttributeCollection.Single();
            Assert.True(readFromText.IsMTextAttribute);
            Assert.Equal("Attrib Line 1\\PAttrib Line 2", readFromText.MTextAttribute.Contents);
        }

        [Fact]
        public void RoundTripXrecordWithOtherData_ChangingTextHeightAndSavingAc1027_WritesNewHeightAndKeepsOtherData()
        {
            var seed = new DxfDatabase("AC1027");
            var seedDef = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "Line One", "RT_TAG", "Prompt", null);
            seed.ModelSpace.AppendEntity(seedDef);
            seedDef.MTextAttributeDefinition = new DxfMText
            {
                Contents = "Line One\\PLine Two",
                Location = new GeoPoint3(0, 0, 0),
                TextHeight = 2.5,
                Width = 40.0,
            };

            string ac1027 = Encoding.UTF8.GetString(SaveSameVersionBytes(seed));

            // Inject another entry into RT_TAG's ACAD_XREC_ROUNDTRIP beside ACAD_MATT_HEIGHT.
            string nl = ac1027.Contains("\r\n") ? "\r\n" : "\n";
            string target = "ACAD_MATT_HEIGHT" + nl + "140" + nl + "2.5" + nl;
            int at = ac1027.IndexOf(target, StringComparison.Ordinal);
            Assert.True(at >= 0, "Expected ACAD_MATT_HEIGHT/140/2.5 in AC1027 DXF.");
            string withExtra =
                ac1027.Substring(0, at + target.Length)
                + "300"
                + nl
                + "CUSTOM_ROUNDTRIP_DATA"
                + nl
                + ac1027.Substring(at + target.Length);

            DxfDatabase opened = DxfDatabase.Parse(withExtra);
            DxfAttributeDefinition standalone = opened.ModelSpace.OfType<DxfAttributeDefinition>().Single();
            DxfXrecord rtOpen = Assert.IsType<DxfXrecord>(standalone.ExtensionDictionary?.GetAt("ACAD_XREC_ROUNDTRIP"));
            Assert.Contains(rtOpen.Data, g => g.TypeCode == 300 && g.Value == "CUSTOM_ROUNDTRIP_DATA");

            DxfMText mt = standalone.MTextAttributeDefinition;
            mt.TextHeight = 7.5;
            standalone.MTextAttributeDefinition = mt;

            byte[] resavedBytes = SaveToBytes(opened, "AC1027");
            string resavedText = Encoding.UTF8.GetString(resavedBytes);
            Assert.Contains("CUSTOM_ROUNDTRIP_DATA", resavedText, StringComparison.Ordinal);

            // Inspect the raw saved ACAD_XREC_ROUNDTRIP xrecord (before DxfDatabase reassembly strips it).
            DxfFile rawFile = DxfFile.OpenText(resavedBytes, resavedBytes.Length);
            string dictHandle = Assert.Single(rawFile.AcadMlattDictionaryHandles());
            DxfItem dictItem = rawFile.ObjectItem(dictHandle);
            var dictGroups = rawFile.ObjectGroupsOf(dictItem);
            string rtHandle = null;

            for (int i = 0; i < dictGroups.Count - 1; i++)
            {
                if (dictGroups[i].TypeCode == 3 && dictGroups[i].Value == "ACAD_XREC_ROUNDTRIP")
                {
                    rtHandle = dictGroups[i + 1].Value;
                    break;
                }
            }

            Assert.NotNull(rtHandle);
            var rtRaw = new DxfXrecord(rawFile.ObjectItem(rtHandle));
            Assert.Contains(rtRaw.Data, g => g.TypeCode == 300 && g.Value == "CUSTOM_ROUNDTRIP_DATA");

            int heightIdx = -1;

            for (int k = 0; k < rtRaw.Data.Count - 1; k++)
            {
                if (rtRaw.Data[k].TypeCode == 102 && rtRaw.Data[k].Value == "ACAD_MATT_HEIGHT")
                {
                    heightIdx = k;
                    break;
                }
            }

            Assert.True(heightIdx >= 0, "Expected ACAD_MATT_HEIGHT in resaved ACAD_XREC_ROUNDTRIP.");
            Assert.Equal(140, rtRaw.Data[heightIdx + 1].TypeCode);
            Assert.Equal("7.5", rtRaw.Data[heightIdx + 1].Value.Trim());
            Assert.DoesNotContain(rtOpen.Data, g => g.TypeCode == 102 && g.Value == "ACAD_MATT_HEIGHT");

            DxfDatabase reopened = OpenFromBytes(resavedBytes);
            DxfAttributeDefinition reopenedDef = reopened.ModelSpace.OfType<DxfAttributeDefinition>().Single();
            Assert.Equal(7.5, reopenedDef.MTextAttributeDefinition.TextHeight, 6);
            DxfXrecord rtReopened = Assert.IsType<DxfXrecord>(
                reopenedDef.ExtensionDictionary?.GetAt("ACAD_XREC_ROUNDTRIP")
            );
            Assert.Contains(rtReopened.Data, g => g.TypeCode == 300 && g.Value == "CUSTOM_ROUNDTRIP_DATA");
            Assert.DoesNotContain(rtReopened.Data, g => g.TypeCode == 102 && g.Value == "ACAD_MATT_HEIGHT");
        }

        private static string BuildAutoCadShapedAcadMlattDxf(string version)
        {
            // Faithfully reproduces the exact entity/XDATA/DICTIONARY/XRECORD groups AutoCAD 2021 writes
            // in out_2000.dxf (AC1015), out_2004.dxf (AC1018), and out_2007.dxf (AC1021).
            bool preR2007 =
                string.Equals(version, "AC1015", StringComparison.Ordinal)
                || string.Equals(version, "AC1018", StringComparison.Ordinal);
            string lockTail = preR2007 ? "1001\nAcDbAttr\n1070\n     0\n1070\n     1\n" : "280\n     1\n";

            var sb = new StringBuilder();
            sb.Append("  0\nSECTION\n  2\nHEADER\n  9\n$ACADVER\n  1\n").Append(version).Append('\n');
            sb.Append("  9\n$DWGCODEPAGE\n  3\nANSI_1252\n  9\n$HANDSEED\n  5\n400\n  0\nENDSEC\n");
            sb.Append("  0\nSECTION\n  2\nTABLES\n");
            sb.Append("  0\nTABLE\n  2\nLTYPE\n  5\n5\n330\n0\n100\nAcDbSymbolTable\n 70\n     1\n");
            sb.Append(
                "  0\nLTYPE\n  5\n16\n330\n5\n100\nAcDbSymbolTableRecord\n100\nAcDbLinetypeTableRecord\n  2\nContinuous\n 70\n     0\n  3\nSolid line\n 72\n    65\n 73\n     0\n 40\n0.0\n"
            );
            sb.Append("  0\nENDTAB\n");
            sb.Append("  0\nTABLE\n  2\nLAYER\n  5\n2\n330\n0\n100\nAcDbSymbolTable\n 70\n     1\n");
            sb.Append(
                "  0\nLAYER\n  5\n10\n330\n2\n100\nAcDbSymbolTableRecord\n100\nAcDbLayerTableRecord\n  2\n0\n 70\n     0\n 62\n     7\n  6\nContinuous\n"
            );
            sb.Append("  0\nENDTAB\n");
            sb.Append("  0\nTABLE\n  2\nSTYLE\n  5\n3\n330\n0\n100\nAcDbSymbolTable\n 70\n     1\n");
            sb.Append(
                "  0\nSTYLE\n  5\n11\n330\n3\n100\nAcDbSymbolTableRecord\n100\nAcDbTextStyleTableRecord\n  2\nStandard\n 70\n     0\n 40\n0.0\n 41\n1.0\n 50\n0.0\n 71\n     0\n 42\n2.5\n  3\ntxt\n  4\n\n"
            );
            sb.Append("  0\nENDTAB\n");
            sb.Append("  0\nTABLE\n  2\nAPPID\n  5\n9\n330\n0\n100\nAcDbSymbolTable\n 70\n     2\n");
            sb.Append(
                "  0\nAPPID\n  5\n12\n330\n9\n100\nAcDbSymbolTableRecord\n100\nAcDbRegAppTableRecord\n  2\nACAD\n 70\n     0\n"
            );
            sb.Append(
                "  0\nAPPID\n  5\n13\n330\n9\n100\nAcDbSymbolTableRecord\n100\nAcDbRegAppTableRecord\n  2\nAcDbAttr\n 70\n     0\n"
            );
            sb.Append("  0\nENDTAB\n");
            sb.Append("  0\nTABLE\n  2\nBLOCK_RECORD\n  5\n1\n330\n0\n100\nAcDbSymbolTable\n 70\n     3\n");
            sb.Append(
                "  0\nBLOCK_RECORD\n  5\n1F\n330\n1\n100\nAcDbSymbolTableRecord\n100\nAcDbBlockTableRecord\n  2\n*Model_Space\n"
            );
            sb.Append(
                "  0\nBLOCK_RECORD\n  5\n1B\n330\n1\n100\nAcDbSymbolTableRecord\n100\nAcDbBlockTableRecord\n  2\n*Paper_Space\n"
            );
            sb.Append(
                "  0\nBLOCK_RECORD\n  5\n159\n330\n1\n100\nAcDbSymbolTableRecord\n100\nAcDbBlockTableRecord\n  2\nBLK_ML\n"
            );
            sb.Append("  0\nENDTAB\n  0\nENDSEC\n");

            sb.Append("  0\nSECTION\n  2\nBLOCKS\n");
            sb.Append(
                "  0\nBLOCK\n  5\n20\n330\n1F\n100\nAcDbEntity\n  8\n0\n100\nAcDbBlockBegin\n  2\n*Model_Space\n 70\n     0\n 10\n0.0\n 20\n0.0\n 30\n0.0\n  3\n*Model_Space\n  1\n\n"
            );
            sb.Append("  0\nENDBLK\n  5\n21\n330\n1F\n100\nAcDbEntity\n  8\n0\n100\nAcDbBlockEnd\n");
            sb.Append(
                "  0\nBLOCK\n  5\n1C\n330\n1B\n100\nAcDbEntity\n  8\n0\n100\nAcDbBlockBegin\n  2\n*Paper_Space\n 70\n     0\n 10\n0.0\n 20\n0.0\n 30\n0.0\n  3\n*Paper_Space\n  1\n\n"
            );
            sb.Append("  0\nENDBLK\n  5\n1D\n330\n1B\n100\nAcDbEntity\n  8\n0\n100\nAcDbBlockEnd\n");
            sb.Append(
                "  0\nBLOCK\n  5\n15A\n330\n159\n100\nAcDbEntity\n  8\n0\n100\nAcDbBlockBegin\n  2\nBLK_ML\n 70\n     2\n 10\n0.0\n 20\n0.0\n 30\n0.0\n  3\nBLK_ML\n  1\n\n"
            );
            sb.Append(
                    "  0\nATTDEF\n  5\n15C\n102\n{ACAD_XDICTIONARY\n360\n26B\n102\n}\n330\n159\n100\nAcDbEntity\n  8\n0\n  6\nContinuous\n100\nAcDbText\n 10\n0.0\n 20\n2.5\n 30\n0.0\n 40\n2.5\n  1\nDef One\n100\nAcDbAttributeDefinition\n  3\nBlock attr prompt\n  2\nML_BLK_001\n 70\n     0\n"
                )
                .Append(lockTail);
            sb.Append(
                    "  0\nATTDEF\n  5\n269\n102\n{ACAD_XDICTIONARY\n360\n26A\n102\n}\n330\n159\n100\nAcDbEntity\n  8\n0\n  6\nContinuous\n100\nAcDbText\n 10\n0.0\n 20\n-1.666666666666666\n 30\n0.0\n 40\n2.5\n  1\nDef Two\n100\nAcDbAttributeDefinition\n  3\nBlock attr prompt\n  2\nML_BLK_002\n 70\n     0\n"
                )
                .Append(lockTail);
            sb.Append("  0\nENDBLK\n  5\n15B\n330\n159\n100\nAcDbEntity\n  8\n0\n100\nAcDbBlockEnd\n");
            sb.Append("  0\nENDSEC\n");

            sb.Append("  0\nSECTION\n  2\nENTITIES\n");
            sb.Append(
                    "  0\nATTDEF\n  5\n155\n102\n{ACAD_XDICTIONARY\n360\n266\n102\n}\n330\n1F\n100\nAcDbEntity\n  8\n0\n  6\nContinuous\n100\nAcDbText\n 10\n0.0\n 20\n-2.5\n 30\n0.0\n 40\n2.5\n  1\nLine One\n100\nAcDbAttributeDefinition\n  3\nStandalone prompt\n  2\nML_STAND_001\n 70\n     0\n"
                )
                .Append(lockTail);
            sb.Append(
                "  0\nINSERT\n  5\n15E\n330\n1F\n100\nAcDbEntity\n  8\n0\n100\nAcDbBlockReference\n 66\n     1\n  2\nBLK_ML\n 10\n100.0\n 20\n0.0\n 30\n0.0\n"
            );
            sb.Append(
                    "  0\nATTRIB\n  5\n160\n102\n{ACAD_XDICTIONARY\n360\n272\n102\n}\n330\n15E\n100\nAcDbEntity\n  8\n0\n  6\nContinuous\n100\nAcDbText\n 10\n100.0\n 20\n2.5\n 30\n0.0\n 40\n2.5\n  1\nVal One\n100\nAcDbAttribute\n  2\nML_BLK_001\n 70\n     0\n"
                )
                .Append(lockTail);
            sb.Append(
                    "  0\nATTRIB\n  5\n26E\n102\n{ACAD_XDICTIONARY\n360\n26F\n102\n}\n330\n15E\n100\nAcDbEntity\n  8\n0\n  6\nContinuous\n100\nAcDbText\n 10\n100.0\n 20\n-1.666666666666667\n 30\n0.0\n 40\n2.5\n  1\nVal Two\n100\nAcDbAttribute\n  2\nML_BLK_002\n 70\n     0\n"
                )
                .Append(lockTail);
            sb.Append(
                    "  0\nATTRIB\n  5\n270\n102\n{ACAD_XDICTIONARY\n360\n271\n102\n}\n330\n15E\n100\nAcDbEntity\n  8\n0\n  6\nContinuous\n100\nAcDbText\n 10\n100.0\n 20\n-5.833333333333333\n 30\n0.0\n 40\n2.5\n  1\nVal Three\n100\nAcDbAttribute\n  2\nML_BLK_003\n 70\n     0\n"
                )
                .Append(lockTail);
            sb.Append("  0\nSEQEND\n  5\n161\n330\n15E\n100\nAcDbEntity\n  8\n0\n");
            sb.Append(
                    "  0\nATTDEF\n  5\n262\n102\n{ACAD_XDICTIONARY\n360\n263\n102\n}\n330\n1F\n100\nAcDbEntity\n  8\n0\n  6\nContinuous\n100\nAcDbText\n 10\n0.0\n 20\n-6.666666666666666\n 30\n0.0\n 40\n2.5\n  1\nLine Two\n100\nAcDbAttributeDefinition\n  3\nStandalone prompt\n  2\nML_STAND_002\n 70\n     0\n"
                )
                .Append(lockTail);
            sb.Append(
                    "  0\nATTDEF\n  5\n264\n102\n{ACAD_XDICTIONARY\n360\n265\n102\n}\n330\n1F\n100\nAcDbEntity\n  8\n0\n  6\nContinuous\n100\nAcDbText\n 10\n0.0\n 20\n-10.83333333333333\n 30\n0.0\n 40\n2.5\n  1\nLine Three\n100\nAcDbAttributeDefinition\n  3\nStandalone prompt\n  2\nML_STAND_003\n 70\n     0\n"
                )
                .Append(lockTail);
            sb.Append("  0\nENDSEC\n");

            sb.Append("  0\nSECTION\n  2\nOBJECTS\n");
            sb.Append("  0\nDICTIONARY\n  5\nC\n330\n0\n100\nAcDbDictionary\n281\n     1\n");
            // Empty helper extension dictionaries as AutoCAD 2021 writes them on _002/_003 entities.
            sb.Append("  0\nDICTIONARY\n  5\n26A\n330\n269\n100\nAcDbDictionary\n280\n     1\n281\n     1\n");
            sb.Append("  0\nDICTIONARY\n  5\n263\n330\n262\n100\nAcDbDictionary\n280\n     1\n281\n     1\n");
            sb.Append("  0\nDICTIONARY\n  5\n265\n330\n264\n100\nAcDbDictionary\n280\n     1\n281\n     1\n");
            sb.Append("  0\nDICTIONARY\n  5\n26F\n330\n26E\n100\nAcDbDictionary\n280\n     1\n281\n     1\n");
            sb.Append("  0\nDICTIONARY\n  5\n271\n330\n270\n100\nAcDbDictionary\n280\n     1\n281\n     1\n");
            // Extension dictionaries holding ACAD_MLATT + ACAD_XREC_ROUNDTRIP.
            sb.Append(
                "  0\nDICTIONARY\n  5\n26B\n330\n15C\n100\nAcDbDictionary\n280\n     1\n281\n     1\n  3\nACAD_MLATT\n360\n26D\n  3\nACAD_XREC_ROUNDTRIP\n360\n26C\n"
            );
            sb.Append(
                "  0\nDICTIONARY\n  5\n266\n330\n155\n100\nAcDbDictionary\n280\n     1\n281\n     1\n  3\nACAD_MLATT\n360\n268\n  3\nACAD_XREC_ROUNDTRIP\n360\n267\n"
            );
            sb.Append(
                "  0\nDICTIONARY\n  5\n272\n330\n160\n100\nAcDbDictionary\n280\n     1\n281\n     1\n  3\nACAD_MLATT\n360\n274\n  3\nACAD_XREC_ROUNDTRIP\n360\n273\n"
            );
            // ACAD_MLATT and ACAD_XREC_ROUNDTRIP XRECORDs copied from AutoCAD 2021 out_2004.dxf.
            sb.Append(
                "  0\nXRECORD\n  5\n26D\n102\n{ACAD_REACTORS\n330\n26B\n102\n}\n330\n26B\n100\nAcDbXrecord\n280\n     1\n 70\n     4\n 70\n     0\n 70\n     1\n340\n269\n 40\n1.0\n  2\nML_BLK\n  1\nEmbedded Object\n 10\n0.0\n 20\n5.0\n 30\n0.0\n 40\n2.5\n 41\n30.0\n 46\n0.0\n 71\n     1\n 72\n     5\n  1\nDef One\\PDef Two\n 73\n     1\n 44\n1.0\n"
            );
            sb.Append(
                "  0\nXRECORD\n  5\n26C\n102\n{ACAD_REACTORS\n330\n26B\n102\n}\n330\n26B\n100\nAcDbXrecord\n280\n     1\n102\nACAD_MATT_HEIGHT\n140\n2.5\n"
            );
            sb.Append(
                "  0\nXRECORD\n  5\n268\n102\n{ACAD_REACTORS\n330\n266\n102\n}\n330\n266\n100\nAcDbXrecord\n280\n     1\n 70\n     4\n 70\n     0\n 70\n     2\n340\n262\n340\n264\n 40\n1.0\n  2\nML_STAND\n  1\nEmbedded Object\n 10\n0.0\n 20\n0.0\n 30\n0.0\n 40\n2.5\n 41\n40.0\n 46\n0.0\n 71\n     1\n 72\n     5\n  1\nLine One\\PLine Two\\PLine Three\n 73\n     1\n 44\n1.0\n"
            );
            sb.Append(
                "  0\nXRECORD\n  5\n267\n102\n{ACAD_REACTORS\n330\n266\n102\n}\n330\n266\n100\nAcDbXrecord\n280\n     1\n102\nACAD_MATT_HEIGHT\n140\n2.5\n"
            );
            sb.Append(
                "  0\nXRECORD\n  5\n274\n102\n{ACAD_REACTORS\n330\n272\n102\n}\n330\n272\n100\nAcDbXrecord\n280\n     1\n 70\n     2\n 70\n     0\n 70\n     2\n340\n26E\n340\n270\n 40\n1.0\n  2\nML_BLK\n  1\nEmbedded Object\n 10\n100.0\n 20\n5.0\n 30\n0.0\n 40\n2.5\n 41\n30.0\n 46\n0.0\n 71\n     1\n 72\n     5\n  1\nVal One\\PVal Two\\PVal Three\n 73\n     1\n 44\n1.0\n"
            );
            sb.Append(
                "  0\nXRECORD\n  5\n273\n102\n{ACAD_REACTORS\n330\n272\n102\n}\n330\n272\n100\nAcDbXrecord\n280\n     1\n102\nACAD_MATT_HEIGHT\n140\n2.5\n"
            );
            sb.Append("  0\nENDSEC\n  0\nEOF\n");
            return sb.ToString();
        }

        private static DxfDatabase BuildMultilineDrawing(string version)
        {
            var db = new DxfDatabase(version);

            var standalone = new DxfAttributeDefinition(
                new GeoPoint3(0, 0, 0),
                "Line One",
                "ML_STAND",
                "Standalone prompt",
                null
            );
            db.ModelSpace.AppendEntity(standalone);
            standalone.MTextAttributeDefinition = new DxfMText
            {
                Contents = "Line One\\PLine Two\\PLine Three",
                Location = new GeoPoint3(0, 0, 0),
                TextHeight = 2.5,
                Width = 40.0,
            };

            var block = new DxfBlockTableRecord { Name = "BLK_ML" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(20, 0, 0)));
            var blockDef = new DxfAttributeDefinition(
                new GeoPoint3(0, 5, 0),
                "Def One",
                "ML_BLK",
                "Block attr prompt",
                null
            );
            block.AppendEntity(blockDef);
            blockDef.MTextAttributeDefinition = new DxfMText
            {
                Contents = "Def One\\PDef Two",
                Location = new GeoPoint3(0, 5, 0),
                TextHeight = 2.5,
                Width = 30.0,
            };

            var insert = new DxfBlockReference(new GeoPoint3(100, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var attrib = new DxfAttributeReference();
            attrib.SetAttributeFromBlock(blockDef, insert.BlockTransform);
            insert.AttributeCollection.AppendAttribute(attrib);
            attrib.MTextAttribute = new DxfMText
            {
                Contents = "Val One\\PVal Two\\PVal Three",
                Location = new GeoPoint3(100, 5, 0),
                TextHeight = 2.5,
                Width = 30.0,
            };

            return db;
        }

        private static void AssertMultilineDrawingIntact(DxfDatabase db, string expectedVersion)
        {
            Assert.Equal(expectedVersion, db.Version);

            DxfAttributeDefinition standalone = db.ModelSpace.OfType<DxfAttributeDefinition>().Single();
            Assert.Equal("ML_STAND", standalone.Tag);
            Assert.Equal("Standalone prompt", standalone.Prompt);
            Assert.True(standalone.IsMTextAttributeDefinition);
            Assert.Equal("Line One\\PLine Two\\PLine Three", standalone.MTextAttributeDefinition.Contents);
            Assert.Equal("Line One Line Two Line Three", standalone.TextString);
            Assert.Equal(40.0, standalone.MTextAttributeDefinition.Width, 6);

            DxfAttributeDefinition blockDef = db.BlockTable["BLK_ML"].OfType<DxfAttributeDefinition>().Single();
            Assert.Equal("ML_BLK", blockDef.Tag);
            Assert.True(blockDef.IsMTextAttributeDefinition);
            Assert.Equal("Def One\\PDef Two", blockDef.MTextAttributeDefinition.Contents);
            Assert.Equal(30.0, blockDef.MTextAttributeDefinition.Width, 6);

            DxfAttributeReference attrib = db
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .AttributeCollection.Single();
            Assert.Equal("ML_BLK", attrib.Tag);
            Assert.True(attrib.IsMTextAttribute);
            Assert.Equal("Val One\\PVal Two\\PVal Three", attrib.MTextAttribute.Contents);
            Assert.Equal("Val One Val Two Val Three", attrib.TextString);
            Assert.Equal(30.0, attrib.MTextAttribute.Width, 6);
        }

        private static void AssertEdgeCases(DxfDatabase db, string longText)
        {
            var defs = db.ModelSpace.OfType<DxfAttributeDefinition>().ToDictionary(d => d.Tag, StringComparer.Ordinal);
            Assert.Equal(4, defs.Count);

            Assert.True(defs["EMPTY_ML"].IsMTextAttributeDefinition);
            Assert.Equal(string.Empty, defs["EMPTY_ML"].MTextAttributeDefinition.Contents);

            Assert.True(defs["ONE_ML"].IsMTextAttributeDefinition);
            Assert.Equal("Only one", defs["ONE_ML"].MTextAttributeDefinition.Contents);

            Assert.True(defs["LONG_ML"].IsMTextAttributeDefinition);
            Assert.Equal(longText, defs["LONG_ML"].MTextAttributeDefinition.Contents);

            DxfMText rot = defs["ROT_ML"].MTextAttributeDefinition;
            Assert.NotNull(rot);
            Assert.Equal("R1\\PR2", rot.Contents);
            Assert.Equal(DxfAttachmentPoint.MiddleCenter, rot.Attachment);
            Assert.Equal(5.0, rot.TextHeight, 6);
            Assert.Equal(50.0, rot.Width, 6);
            Assert.Equal(DxfLineSpacingStyle.Exactly, rot.LineSpacingStyle);
            Assert.Equal(1.5, rot.LineSpacingFactor, 6);
        }

        private static byte[] SaveToBytes(DxfDatabase db, string version)
        {
            using (var ms = new MemoryStream())
            {
                db.Save(ms, version);
                return ms.ToArray();
            }
        }

        private static byte[] SaveSameVersionBytes(DxfDatabase db)
        {
            using (var ms = new MemoryStream())
            {
                db.Save(ms);
                return ms.ToArray();
            }
        }

        private static DxfDatabase OpenFromBytes(byte[] bytes)
        {
            using (var ms = new MemoryStream(bytes, false))
            {
                return DxfDatabase.Open(ms);
            }
        }

        private static byte[] WriteDwgBytes(DxfDatabase db, string version)
        {
            using (var ms = new MemoryStream())
            {
                DwgWriter.Write(db, ms, version);
                return ms.ToArray();
            }
        }

        private static DxfDatabase OpenDwgBytes(byte[] bytes)
        {
            using (var ms = new MemoryStream(bytes, false))
            {
                return DwgReader.Open(ms);
            }
        }
    }
}
