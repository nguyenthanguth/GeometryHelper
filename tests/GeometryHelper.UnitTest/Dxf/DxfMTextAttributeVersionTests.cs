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
