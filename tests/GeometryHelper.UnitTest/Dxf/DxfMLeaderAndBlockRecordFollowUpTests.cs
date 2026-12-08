using System;
using System.Collections.Generic;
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
    /// Regression tests for DXF MULTILEADER 1-based block attribute indices (group 177) and R2000/R2004
    /// BLOCK_RECORD insert units (70), explodable (280), block scaling (281) and extension dictionaries,
    /// matching AutoCAD 2021.
    /// </summary>
    public class DxfMLeaderAndBlockRecordFollowUpTests
    {
        private static DxfDatabase MakeMLeaderDrawing(
            out DxfMLeader mleader,
            out DxfAttributeDefinition def1,
            out DxfAttributeDefinition def2,
            out DxfAttributeDefinition def3
        )
        {
            var db = new DxfDatabase("AC1032");
            var styles = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", styles);
            styles.SetAt("Standard", new DxfMLeaderStyle());

            var block = new DxfBlockTableRecord { Name = "TAGBLK" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 5.0));
            def1 = new DxfAttributeDefinition(new GeoPoint3(0, 2, 0), "DEF1", "TAG1", "P1", null);
            def2 = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "DEF2", "TAG2", "P2", null);
            def3 = new DxfAttributeDefinition(new GeoPoint3(0, -2, 0), "DEF3", "TAG3", "P3", null);
            block.AppendEntity(def1);
            block.AppendEntity(def2);
            block.AppendEntity(def3);

            mleader = new DxfMLeader();
            db.ModelSpace.AppendEntity(mleader);
            mleader.BlockContent = block;
            mleader.BlockPosition = new GeoPoint3(10, 10, 0);
            mleader.AddLeaderLine(new GeoPoint3(0, 0, 0));
            return db;
        }

        private static List<KeyValuePair<int, string>> GroupsOfRecord(string dxf, string type, string matchGroup2)
        {
            string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
            var current = new List<KeyValuePair<int, string>>();
            string currentType = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (!int.TryParse(lines[i].Trim(), out int code))
                {
                    continue;
                }

                string value = lines[i + 1];

                if (code == 0)
                {
                    if (
                        currentType == type
                        && (matchGroup2 == null || current.Exists(g => g.Key == 2 && g.Value.Trim() == matchGroup2))
                    )
                    {
                        return current;
                    }

                    current = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(0, value.Trim()) };
                    currentType = value.Trim();
                }
                else if (currentType != null)
                {
                    current.Add(new KeyValuePair<int, string>(code, value));
                }
            }

            if (
                currentType == type
                && (matchGroup2 == null || current.Exists(g => g.Key == 2 && g.Value.Trim() == matchGroup2))
            )
            {
                return current;
            }

            return null;
        }

        private static List<KeyValuePair<int, string>> GroupsByHandle(string dxf, string handle)
        {
            string[] lines = dxf.Replace("\r\n", "\n").Split('\n');
            var current = new List<KeyValuePair<int, string>>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (!int.TryParse(lines[i].Trim(), out int code))
                {
                    continue;
                }

                string value = lines[i + 1];

                if (code == 0)
                {
                    if (
                        current.Exists(g =>
                            g.Key == 5 && string.Equals(g.Value.Trim(), handle, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                    {
                        return current;
                    }

                    current = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(0, value.Trim()) };
                }
                else
                {
                    current.Add(new KeyValuePair<int, string>(code, value));
                }
            }

            return current.Exists(g =>
                g.Key == 5 && string.Equals(g.Value.Trim(), handle, StringComparison.OrdinalIgnoreCase)
            )
                ? current
                : null;
        }

        private static string SaveVersionText(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static DxfDatabase MakeBlockRecordDrawing()
        {
            var db = new DxfDatabase("AC1032");

            var blkDef = new DxfBlockTableRecord
            {
                Name = "BLK_DEF",
                Units = DxfUnits.Undefined,
                Explodable = true,
                BlockScaling = DxfBlockScaling.Any,
            };
            db.BlockTable.Add(blkDef);
            blkDef.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));

            var blkIn = new DxfBlockTableRecord
            {
                Name = "BLK_IN",
                Units = DxfUnits.Inches,
                Explodable = true,
                BlockScaling = DxfBlockScaling.Any,
            };
            db.BlockTable.Add(blkIn);
            blkIn.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));

            var blkMmNoExpUni = new DxfBlockTableRecord
            {
                Name = "BLK_MM_NOEXP_UNI",
                Units = DxfUnits.Millimeters,
                Explodable = false,
                BlockScaling = DxfBlockScaling.Uniform,
            };
            db.BlockTable.Add(blkMmNoExpUni);
            blkMmNoExpUni.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));

            var blkInXdic = new DxfBlockTableRecord
            {
                Name = "BLK_IN_XDIC",
                Units = DxfUnits.Inches,
                Explodable = false,
                BlockScaling = DxfBlockScaling.Uniform,
            };
            db.BlockTable.Add(blkInXdic);
            blkInXdic.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            blkInXdic.XData = new[]
            {
                new DxfTypedValue(1001, "MYAPP"),
                new DxfTypedValue(1000, "OTHER_APP"),
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "KEEP_ME"),
            };
            blkInXdic.CreateExtensionDictionary();
            var xrec1 = new DxfXrecord { Data = new[] { new DxfTypedValue(1, "MY_CUSTOM_VAL") } };
            blkInXdic.ExtensionDictionary.SetAt("MY_CUSTOM_KEY", xrec1);

            var blkDefXdic = new DxfBlockTableRecord
            {
                Name = "BLK_DEF_XDIC",
                Units = DxfUnits.Undefined,
                Explodable = true,
                BlockScaling = DxfBlockScaling.Any,
            };
            db.BlockTable.Add(blkDefXdic);
            blkDefXdic.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            blkDefXdic.CreateExtensionDictionary();
            var xrec2 = new DxfXrecord { Data = new[] { new DxfTypedValue(1, "KEEP_DEF_VAL") } };
            blkDefXdic.ExtensionDictionary.SetAt("MY_CUSTOM_KEY", xrec2);

            return db;
        }

        private static List<int> ExtractAttributeIndices(List<KeyValuePair<int, string>> mleaderGroups)
        {
            int ctxEnd = mleaderGroups.FindIndex(g => g.Key == 301);
            Assert.True(ctxEnd >= 0);
            var indices = new List<int>();

            for (int i = ctxEnd + 1; i < mleaderGroups.Count; i++)
            {
                if (mleaderGroups[i].Key == 177)
                {
                    indices.Add(int.Parse(mleaderGroups[i].Value.Trim()));
                }
            }

            return indices;
        }

        [Fact]
        public void SetBlockAttribute_WritesOneBasedAttributeIndices_MatchingAutoCad2021()
        {
            DxfDatabase db = MakeMLeaderDrawing(
                out DxfMLeader mleader,
                out DxfAttributeDefinition def1,
                out DxfAttributeDefinition def2,
                out DxfAttributeDefinition def3
            );

            mleader.SetBlockAttribute(def1, new DxfAttributeReference { Tag = "TAG1", TextString = "VAL1" });
            mleader.SetBlockAttribute(def2, new DxfAttributeReference { Tag = "TAG2", TextString = "VAL2" });
            mleader.SetBlockAttribute(def3, new DxfAttributeReference { Tag = "TAG3", TextString = "VAL3" });

            string dxf = db.ToText();
            List<KeyValuePair<int, string>> mlGroups = GroupsOfRecord(dxf, "MULTILEADER", null);
            Assert.NotNull(mlGroups);
            Assert.Equal(new[] { 1, 2, 3 }, ExtractAttributeIndices(mlGroups));

            // Updating an existing attribute preserves its 1-based index and updates only its value.
            mleader.SetBlockAttribute(def2, new DxfAttributeReference { Tag = "TAG2", TextString = "VAL2_MOD" });
            List<KeyValuePair<int, string>> updatedGroups = GroupsOfRecord(db.ToText(), "MULTILEADER", null);
            Assert.Equal(new[] { 1, 2, 3 }, ExtractAttributeIndices(updatedGroups));

            DxfDatabase roundTrip = DxfDatabase.Parse(db.ToText());
            DxfMLeader rtLeader = Assert.Single(roundTrip.ModelSpace.OfType<DxfMLeader>());
            List<DxfAttributeDefinition> rtDefs = roundTrip
                .BlockTable["TAGBLK"]
                .OfType<DxfAttributeDefinition>()
                .ToList();
            Assert.Equal("VAL1", rtLeader.GetBlockAttribute(rtDefs.Single(d => d.Tag == "TAG1")).TextString);
            Assert.Equal("VAL2_MOD", rtLeader.GetBlockAttribute(rtDefs.Single(d => d.Tag == "TAG2")).TextString);
            Assert.Equal("VAL3", rtLeader.GetBlockAttribute(rtDefs.Single(d => d.Tag == "TAG3")).TextString);
        }

        [Fact]
        public void GetBlockAttribute_AndSetBlockAttribute_ReadBothZeroBasedAndOneBasedForms()
        {
            DxfDatabase db = MakeMLeaderDrawing(
                out DxfMLeader mleader,
                out DxfAttributeDefinition def1,
                out DxfAttributeDefinition def2,
                out DxfAttributeDefinition def3
            );
            mleader.SetBlockAttribute(def1, new DxfAttributeReference { Tag = "TAG1", TextString = "VAL1" });
            mleader.SetBlockAttribute(def2, new DxfAttributeReference { Tag = "TAG2", TextString = "VAL2" });

            string oneBasedDxf = db.ToText().Replace("\r\n", "\n");
            Assert.Equal(new[] { 1, 2, 3 }, ExtractAttributeIndices(GroupsOfRecord(oneBasedDxf, "MULTILEADER", null)));

            // Verify reading 1-based form directly.
            DxfDatabase oneDb = DxfDatabase.Parse(oneBasedDxf);
            DxfMLeader oneLeader = Assert.Single(oneDb.ModelSpace.OfType<DxfMLeader>());
            List<DxfAttributeDefinition> oneDefs = oneDb.BlockTable["TAGBLK"].OfType<DxfAttributeDefinition>().ToList();
            Assert.Equal("VAL1", oneLeader.GetBlockAttribute(oneDefs.Single(d => d.Tag == "TAG1")).TextString);
            Assert.Equal("VAL2", oneLeader.GetBlockAttribute(oneDefs.Single(d => d.Tag == "TAG2")).TextString);
            Assert.Equal("DEF3", oneLeader.GetBlockAttribute(oneDefs.Single(d => d.Tag == "TAG3")).TextString);

            // Produce a legacy 0-based 2-entry DXF (177 = 0, 1) and verify both reading and adding a 3rd attribute work.
            int ctxEnd = oneBasedDxf.IndexOf("\n301\n}\n", StringComparison.Ordinal);
            Assert.True(ctxEnd >= 0);
            string tail = oneBasedDxf.Substring(ctxEnd);
            int third330 = tail.IndexOf("\n330\n" + def3.Handle + "\n", StringComparison.Ordinal);
            int g294 = tail.IndexOf("\n294\n", third330, StringComparison.Ordinal);
            Assert.True(third330 >= 0 && g294 > third330);
            tail = tail.Substring(0, third330) + tail.Substring(g294);
            tail = tail.Replace("\n177\n1\n", "\n177\n0\n").Replace("\n177\n2\n", "\n177\n1\n");
            string zeroBasedDxf = oneBasedDxf.Substring(0, ctxEnd) + tail;
            Assert.Equal(new[] { 0, 1 }, ExtractAttributeIndices(GroupsOfRecord(zeroBasedDxf, "MULTILEADER", null)));

            DxfDatabase legacyDb = DxfDatabase.Parse(zeroBasedDxf);
            DxfMLeader legacyLeader = Assert.Single(legacyDb.ModelSpace.OfType<DxfMLeader>());
            List<DxfAttributeDefinition> legacyDefs = legacyDb
                .BlockTable["TAGBLK"]
                .OfType<DxfAttributeDefinition>()
                .ToList();
            DxfAttributeDefinition lDef1 = legacyDefs.Single(d => d.Tag == "TAG1");
            DxfAttributeDefinition lDef2 = legacyDefs.Single(d => d.Tag == "TAG2");
            DxfAttributeDefinition lDef3 = legacyDefs.Single(d => d.Tag == "TAG3");

            Assert.Equal("VAL1", legacyLeader.GetBlockAttribute(lDef1).TextString);
            Assert.Equal("VAL2", legacyLeader.GetBlockAttribute(lDef2).TextString);
            Assert.Equal("DEF3", legacyLeader.GetBlockAttribute(lDef3).TextString);

            List<DxfAttributeReference> explodedAttrs = legacyLeader
                .Explode()
                .OfType<DxfBlockReference>()
                .Single()
                .AttributeCollection.ToList();
            Assert.Equal("VAL1", explodedAttrs.Single(a => a.Tag == "TAG1").TextString);
            Assert.Equal("VAL2", explodedAttrs.Single(a => a.Tag == "TAG2").TextString);

            // Setting a 3rd attribute on a legacy 0-based (0, 1) multileader normalizes to AutoCAD's 1-based block
            // order (1, 2, 3) and survives DWG round-trip with all three values intact.
            legacyLeader.SetBlockAttribute(lDef3, new DxfAttributeReference { Tag = "TAG3", TextString = "VAL3" });
            Assert.Equal(
                new[] { 1, 2, 3 },
                ExtractAttributeIndices(GroupsOfRecord(legacyDb.ToText(), "MULTILEADER", null))
            );

            byte[] dwg = DwgWriter.ToDwg(legacyDb, "AC1032");
            DxfDatabase afterDwg = DwgReader.Open(new MemoryStream(dwg));
            DxfMLeader dwgLeader = Assert.Single(afterDwg.ModelSpace.OfType<DxfMLeader>());
            List<DxfAttributeDefinition> dwgDefs = afterDwg
                .BlockTable["TAGBLK"]
                .OfType<DxfAttributeDefinition>()
                .ToList();
            Assert.Equal("VAL1", dwgLeader.GetBlockAttribute(dwgDefs.Single(d => d.Tag == "TAG1")).TextString);
            Assert.Equal("VAL2", dwgLeader.GetBlockAttribute(dwgDefs.Single(d => d.Tag == "TAG2")).TextString);
            Assert.Equal("VAL3", dwgLeader.GetBlockAttribute(dwgDefs.Single(d => d.Tag == "TAG3")).TextString);
            Assert.Equal(
                new[] { 1, 2, 3 },
                ExtractAttributeIndices(GroupsOfRecord(afterDwg.ToText(), "MULTILEADER", null))
            );
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void SaveAsR2000OrR2004_PreservesBlockRecordUnitsExplodableScalingAndExtensionDictionary(string version)
        {
            DxfDatabase db = MakeBlockRecordDrawing();
            string oldDxf = SaveVersionText(db, version);

            // BLK_DEF: default (70=0, 280=1, 281=0) -> no DesignCenter Data, no xdictionary.
            List<KeyValuePair<int, string>> defRec = GroupsOfRecord(oldDxf, "BLOCK_RECORD", "BLK_DEF");
            Assert.NotNull(defRec);
            Assert.DoesNotContain(defRec, g => g.Key == 1000 && g.Value == "DesignCenter Data");
            Assert.DoesNotContain(defRec, g => g.Key == 102 && g.Value == "{ACAD_XDICTIONARY");

            // BLK_IN: 70=1, 280=1, 281=0 -> DesignCenter Data (1, 1), no xdictionary.
            List<KeyValuePair<int, string>> inRec = GroupsOfRecord(oldDxf, "BLOCK_RECORD", "BLK_IN");
            Assert.NotNull(inRec);
            Assert.DoesNotContain(inRec, g => g.Key == 70);
            Assert.DoesNotContain(inRec, g => g.Key == 280);
            Assert.DoesNotContain(inRec, g => g.Key == 281);
            Assert.DoesNotContain(inRec, g => g.Key == 102 && g.Value == "{ACAD_XDICTIONARY");
            int dcIn = inRec.FindIndex(g => g.Key == 1000 && g.Value == "DesignCenter Data");
            Assert.True(dcIn >= 0);
            Assert.Equal("1", inRec[dcIn + 2].Value.Trim());
            Assert.Equal("1", inRec[dcIn + 3].Value.Trim());

            // BLK_MM_NOEXP_UNI: 70=4, 280=0, 281=1 -> DesignCenter Data (1, 4) + xdictionary -> AcDbBlockTableRecordData -> Edit (0, 1, 0).
            List<KeyValuePair<int, string>> mmRec = GroupsOfRecord(oldDxf, "BLOCK_RECORD", "BLK_MM_NOEXP_UNI");
            Assert.NotNull(mmRec);
            int dcMm = mmRec.FindIndex(g => g.Key == 1000 && g.Value == "DesignCenter Data");
            Assert.True(dcMm >= 0);
            Assert.Equal("4", mmRec[dcMm + 3].Value.Trim());
            int xdMm = mmRec.FindIndex(g => g.Key == 102 && g.Value == "{ACAD_XDICTIONARY");
            Assert.True(xdMm >= 0);
            List<KeyValuePair<int, string>> mmDict = GroupsByHandle(oldDxf, mmRec[xdMm + 1].Value.Trim());
            Assert.NotNull(mmDict);
            int btrEntry = mmDict.FindIndex(g => g.Key == 3 && g.Value == "AcDbBlockTableRecordData");
            Assert.True(btrEntry >= 0);
            List<KeyValuePair<int, string>> mmSub = GroupsByHandle(oldDxf, mmDict[btrEntry + 1].Value.Trim());
            Assert.NotNull(mmSub);
            int editEntry = mmSub.FindIndex(g => g.Key == 3 && g.Value == "Edit");
            Assert.True(editEntry >= 0);
            List<KeyValuePair<int, string>> mmXrec = GroupsByHandle(oldDxf, mmSub[editEntry + 1].Value.Trim());
            Assert.NotNull(mmXrec);
            Assert.Equal(
                new[] { "0", "1", "0" },
                mmXrec.Where(g => g.Key == 1070).Select(g => g.Value.Trim()).ToArray()
            );

            // BLK_IN_XDIC: preserves existing ACAD XData (KEEP_ME), MYAPP XData, and existing MY_CUSTOM_KEY xdictionary entry.
            List<KeyValuePair<int, string>> xdicRec = GroupsOfRecord(oldDxf, "BLOCK_RECORD", "BLK_IN_XDIC");
            Assert.NotNull(xdicRec);
            Assert.Contains(xdicRec, g => g.Key == 1000 && g.Value == "KEEP_ME");
            Assert.Contains(xdicRec, g => g.Key == 1000 && g.Value == "OTHER_APP");
            Assert.Contains(xdicRec, g => g.Key == 1000 && g.Value == "DesignCenter Data");
            int xdIn = xdicRec.FindIndex(g => g.Key == 102 && g.Value == "{ACAD_XDICTIONARY");
            Assert.True(xdIn >= 0);
            List<KeyValuePair<int, string>> inDict = GroupsByHandle(oldDxf, xdicRec[xdIn + 1].Value.Trim());
            Assert.Contains(inDict, g => g.Key == 3 && g.Value == "MY_CUSTOM_KEY");
            Assert.Contains(inDict, g => g.Key == 3 && g.Value == "AcDbBlockTableRecordData");

            // BLK_DEF_XDIC: preserves MY_CUSTOM_KEY without adding AcDbBlockTableRecordData.
            List<KeyValuePair<int, string>> defXdicRec = GroupsOfRecord(oldDxf, "BLOCK_RECORD", "BLK_DEF_XDIC");
            int xdDef = defXdicRec.FindIndex(g => g.Key == 102 && g.Value == "{ACAD_XDICTIONARY");
            Assert.True(xdDef >= 0);
            List<KeyValuePair<int, string>> defDict = GroupsByHandle(oldDxf, defXdicRec[xdDef + 1].Value.Trim());
            Assert.Contains(defDict, g => g.Key == 3 && g.Value == "MY_CUSTOM_KEY");
            Assert.DoesNotContain(defDict, g => g.Key == 3 && g.Value == "AcDbBlockTableRecordData");

            // Upgrading the R2000/R2004 DXF back to AC1032 restores 70, 280, 281 and cleans up round-trip structures.
            string upgradedDxf = SaveVersionText(DxfDatabase.Parse(oldDxf), "AC1032");
            DxfDatabase up = DxfDatabase.Parse(upgradedDxf);

            Assert.Equal(DxfUnits.Undefined, up.BlockTable["BLK_DEF"].Units);
            Assert.True(up.BlockTable["BLK_DEF"].Explodable);
            Assert.Equal(DxfBlockScaling.Any, up.BlockTable["BLK_DEF"].BlockScaling);

            Assert.Equal(DxfUnits.Inches, up.BlockTable["BLK_IN"].Units);
            Assert.True(up.BlockTable["BLK_IN"].Explodable);
            Assert.Equal(DxfBlockScaling.Any, up.BlockTable["BLK_IN"].BlockScaling);
            Assert.Null(up.BlockTable["BLK_IN"].GetXDataForApplication("ACAD"));

            Assert.Equal(DxfUnits.Millimeters, up.BlockTable["BLK_MM_NOEXP_UNI"].Units);
            Assert.False(up.BlockTable["BLK_MM_NOEXP_UNI"].Explodable);
            Assert.Equal(DxfBlockScaling.Uniform, up.BlockTable["BLK_MM_NOEXP_UNI"].BlockScaling);
            Assert.Null(up.BlockTable["BLK_MM_NOEXP_UNI"].GetXDataForApplication("ACAD"));
            Assert.Null(up.BlockTable["BLK_MM_NOEXP_UNI"].ExtensionDictionary);

            Assert.Equal(DxfUnits.Inches, up.BlockTable["BLK_IN_XDIC"].Units);
            Assert.False(up.BlockTable["BLK_IN_XDIC"].Explodable);
            Assert.Equal(DxfBlockScaling.Uniform, up.BlockTable["BLK_IN_XDIC"].BlockScaling);
            IReadOnlyList<DxfTypedValue> acadXd = up.BlockTable["BLK_IN_XDIC"].GetXDataForApplication("ACAD");
            Assert.NotNull(acadXd);
            Assert.Contains(acadXd, v => v.TypeCode == 1000 && v.Value == "KEEP_ME");
            Assert.DoesNotContain(acadXd, v => v.TypeCode == 1000 && v.Value == "DesignCenter Data");
            Assert.NotNull(up.BlockTable["BLK_IN_XDIC"].ExtensionDictionary);
            Assert.True(up.BlockTable["BLK_IN_XDIC"].ExtensionDictionary.Contains("MY_CUSTOM_KEY"));
            Assert.False(up.BlockTable["BLK_IN_XDIC"].ExtensionDictionary.Contains("AcDbBlockTableRecordData"));

            Assert.Equal(DxfUnits.Undefined, up.BlockTable["BLK_DEF_XDIC"].Units);
            Assert.NotNull(up.BlockTable["BLK_DEF_XDIC"].ExtensionDictionary);
            Assert.True(up.BlockTable["BLK_DEF_XDIC"].ExtensionDictionary.Contains("MY_CUSTOM_KEY"));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void SaveAsR2000OrR2004Dwg_PreservesBlockRecordUnitsExplodableScalingAndExtensionDictionary(
            string version
        )
        {
            DxfDatabase db = MakeBlockRecordDrawing();
            byte[] dwg = DwgWriter.ToDwg(db, version);
            string dxfFromDwg = Encoding.UTF8.GetString(DwgReader.ToDxf(dwg));

            string upgraded = SaveVersionText(DxfDatabase.Parse(dxfFromDwg), "AC1032");
            DxfDatabase up = DxfDatabase.Parse(upgraded);

            Assert.Equal(DxfUnits.Inches, up.BlockTable["BLK_IN"].Units);
            Assert.Equal(DxfUnits.Millimeters, up.BlockTable["BLK_MM_NOEXP_UNI"].Units);
            Assert.False(up.BlockTable["BLK_MM_NOEXP_UNI"].Explodable);
            Assert.Equal(DxfBlockScaling.Uniform, up.BlockTable["BLK_MM_NOEXP_UNI"].BlockScaling);

            Assert.Equal(DxfUnits.Inches, up.BlockTable["BLK_IN_XDIC"].Units);
            Assert.False(up.BlockTable["BLK_IN_XDIC"].Explodable);
            Assert.Equal(DxfBlockScaling.Uniform, up.BlockTable["BLK_IN_XDIC"].BlockScaling);
            Assert.NotNull(up.BlockTable["BLK_IN_XDIC"].ExtensionDictionary);
            Assert.True(up.BlockTable["BLK_IN_XDIC"].ExtensionDictionary.Contains("MY_CUSTOM_KEY"));
        }

        private static List<Tuple<string, int, string>> ExtractAttributeEntries(
            List<KeyValuePair<int, string>> mleaderGroups
        )
        {
            int ctxEnd = mleaderGroups.FindIndex(g => g.Key == 301);
            Assert.True(ctxEnd >= 0);
            var result = new List<Tuple<string, int, string>>();

            for (int i = ctxEnd + 1; i < mleaderGroups.Count; i++)
            {
                if (mleaderGroups[i].Key != 330)
                {
                    continue;
                }

                string handle = mleaderGroups[i].Value.Trim();
                int idx = -1;
                string text = string.Empty;
                int j = i + 1;

                while (j < mleaderGroups.Count)
                {
                    int k = mleaderGroups[j].Key;

                    if (k == 177)
                    {
                        idx = int.Parse(mleaderGroups[j].Value.Trim());
                    }
                    else if (k == 302)
                    {
                        text = mleaderGroups[j].Value;
                    }
                    else if (k != 44)
                    {
                        break;
                    }

                    j++;
                }

                result.Add(Tuple.Create(handle, idx, text));
                i = j - 1;
            }

            return result;
        }

        [Fact]
        public void SetBlockAttribute_OutOfOrderAndSubset_WritesBlockOrderEntriesWithOneBasedPositions()
        {
            // Leader A: TAG3 set first, then TAG1 (out of block order, TAG2 left at default).
            DxfDatabase dbA = MakeMLeaderDrawing(
                out DxfMLeader leaderA,
                out DxfAttributeDefinition aDef1,
                out DxfAttributeDefinition aDef2,
                out DxfAttributeDefinition aDef3
            );
            leaderA.SetBlockAttribute(aDef3, new DxfAttributeReference { Tag = "TAG3", TextString = "A_V3" });
            leaderA.SetBlockAttribute(aDef1, new DxfAttributeReference { Tag = "TAG1", TextString = "A_V1" });

            List<Tuple<string, int, string>> entriesA = ExtractAttributeEntries(
                GroupsOfRecord(dbA.ToText(), "MULTILEADER", null)
            );
            Assert.Equal(
                new[]
                {
                    Tuple.Create(aDef1.Handle, 1, "A_V1"),
                    Tuple.Create(aDef2.Handle, 2, "DEF2"),
                    Tuple.Create(aDef3.Handle, 3, "A_V3"),
                },
                entriesA
            );

            // Leader B: only TAG2 set (TAG1 and TAG3 left at defaults).
            DxfDatabase dbB = MakeMLeaderDrawing(
                out DxfMLeader leaderB,
                out DxfAttributeDefinition bDef1,
                out DxfAttributeDefinition bDef2,
                out DxfAttributeDefinition bDef3
            );
            leaderB.SetBlockAttribute(bDef2, new DxfAttributeReference { Tag = "TAG2", TextString = "B_V2" });

            List<Tuple<string, int, string>> entriesB = ExtractAttributeEntries(
                GroupsOfRecord(dbB.ToText(), "MULTILEADER", null)
            );
            Assert.Equal(
                new[]
                {
                    Tuple.Create(bDef1.Handle, 1, "DEF1"),
                    Tuple.Create(bDef2.Handle, 2, "B_V2"),
                    Tuple.Create(bDef3.Handle, 3, "DEF3"),
                },
                entriesB
            );
        }

        [Fact]
        public void SetBlockAttribute_CountsConstantAndInvisibleAttDefsInBlockOrderPosition()
        {
            var db = new DxfDatabase("AC1032");
            var styles = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", styles);
            styles.SetAt("Standard", new DxfMLeaderStyle());

            var block = new DxfBlockTableRecord { Name = "CONSTBLK" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 5.0));

            var tc0 = new DxfAttributeDefinition(new GeoPoint3(0, 4, 0), "DC0", "TC0", "PC0", null) { Constant = true };
            var ta = new DxfAttributeDefinition(new GeoPoint3(0, 2, 0), "DA", "TA", "PA", null);
            var ti = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "DI", "TI", "PI", null) { Invisible = true };
            var tb = new DxfAttributeDefinition(new GeoPoint3(0, -2, 0), "DB", "TB", "PB", null);
            block.AppendEntity(tc0);
            block.AppendEntity(ta);
            block.AppendEntity(ti);
            block.AppendEntity(tb);

            var mleader = new DxfMLeader();
            db.ModelSpace.AppendEntity(mleader);
            mleader.BlockContent = block;
            mleader.BlockPosition = new GeoPoint3(10, 10, 0);
            mleader.AddLeaderLine(new GeoPoint3(0, 0, 0));

            mleader.SetBlockAttribute(tb, new DxfAttributeReference { Tag = "TB", TextString = "C_VB" });

            List<Tuple<string, int, string>> entries = ExtractAttributeEntries(
                GroupsOfRecord(db.ToText(), "MULTILEADER", null)
            );
            Assert.Equal(
                new[]
                {
                    Tuple.Create(tc0.Handle, 1, string.Empty),
                    Tuple.Create(ta.Handle, 2, "DA"),
                    Tuple.Create(ti.Handle, 3, "DI"),
                    Tuple.Create(tb.Handle, 4, "C_VB"),
                },
                entries
            );

            List<DxfAttributeReference> exploded = mleader
                .Explode()
                .OfType<DxfBlockReference>()
                .Single()
                .AttributeCollection.ToList();
            Assert.Equal(3, exploded.Count);
            Assert.Equal("DA", exploded.Single(a => a.Tag == "TA").TextString);
            Assert.Equal("DI", exploded.Single(a => a.Tag == "TI").TextString);
            Assert.Equal("C_VB", exploded.Single(a => a.Tag == "TB").TextString);
        }

        [Fact]
        public void GetBlockAttribute_MapsOneBasedIndexByBlockPosition_MatchingAutoCadOrdTranscripts()
        {
            // Mirrors rv-ghfu4/acad/ord1.out and ord2.out:
            // Leader A has [330=TAG3, 177=1, 302=A_V3] and [330=TAG1, 177=2, 302=A_V1].
            // AutoCAD 2021 reads: [TAG1]=A_V3, [TAG2]=A_V1, [TAG3]=DEF3.
            DxfDatabase db = MakeMLeaderDrawing(
                out DxfMLeader mleader,
                out DxfAttributeDefinition def1,
                out DxfAttributeDefinition def2,
                out DxfAttributeDefinition def3
            );
            mleader.SetBlockAttribute(def1, new DxfAttributeReference { Tag = "TAG1", TextString = "PLACEHOLDER" });
            string baseDxf = db.ToText().Replace("\r\n", "\n");
            int ctxEnd = baseDxf.IndexOf("\n301\n}\n", StringComparison.Ordinal);
            Assert.True(ctxEnd >= 0);

            string ReplaceAttrBlock(string src, string replacement)
            {
                int first330 = src.IndexOf("\n330\n" + def1.Handle + "\n", ctxEnd, StringComparison.Ordinal);
                int g294 = src.IndexOf("\n294\n", first330, StringComparison.Ordinal);
                Assert.True(first330 >= 0 && g294 > first330);
                return src.Substring(0, first330) + replacement + src.Substring(g294);
            }

            // Leader A: [TAG3, 177=1, A_V3], [TAG1, 177=2, A_V1]
            string dxfA = ReplaceAttrBlock(
                baseDxf,
                "\n330\n"
                    + def3.Handle
                    + "\n177\n1\n 44\n1.0\n302\nA_V3"
                    + "\n330\n"
                    + def1.Handle
                    + "\n177\n2\n 44\n1.0\n302\nA_V1"
            );
            DxfDatabase parsedA = DxfDatabase.Parse(dxfA);
            DxfMLeader mlA = Assert.Single(parsedA.ModelSpace.OfType<DxfMLeader>());
            List<DxfAttributeDefinition> defsA = parsedA.BlockTable["TAGBLK"].OfType<DxfAttributeDefinition>().ToList();
            Assert.Equal("A_V3", mlA.GetBlockAttribute(defsA.Single(d => d.Tag == "TAG1")).TextString);
            Assert.Equal("A_V1", mlA.GetBlockAttribute(defsA.Single(d => d.Tag == "TAG2")).TextString);
            Assert.Equal("DEF3", mlA.GetBlockAttribute(defsA.Single(d => d.Tag == "TAG3")).TextString);

            // Leader B: [TAG2, 177=1, B_V2] -> AutoCAD 2021 reads [TAG1]=B_V2, [TAG2]=DEF2, [TAG3]=DEF3.
            string dxfB = ReplaceAttrBlock(baseDxf, "\n330\n" + def2.Handle + "\n177\n1\n 44\n1.0\n302\nB_V2");
            DxfDatabase parsedB = DxfDatabase.Parse(dxfB);
            DxfMLeader mlB = Assert.Single(parsedB.ModelSpace.OfType<DxfMLeader>());
            List<DxfAttributeDefinition> defsB = parsedB.BlockTable["TAGBLK"].OfType<DxfAttributeDefinition>().ToList();
            Assert.Equal("B_V2", mlB.GetBlockAttribute(defsB.Single(d => d.Tag == "TAG1")).TextString);
            Assert.Equal("DEF2", mlB.GetBlockAttribute(defsB.Single(d => d.Tag == "TAG2")).TextString);
            Assert.Equal("DEF3", mlB.GetBlockAttribute(defsB.Single(d => d.Tag == "TAG3")).TextString);

            // Leader C: zero handle (330=0) mapped purely by 1-based position 177=2 -> TAG2.
            string dxfC = ReplaceAttrBlock(baseDxf, "\n330\n0\n177\n2\n 44\n1.0\n302\nBY_POS");
            DxfDatabase parsedC = DxfDatabase.Parse(dxfC);
            DxfMLeader mlC = Assert.Single(parsedC.ModelSpace.OfType<DxfMLeader>());
            List<DxfAttributeDefinition> defsC = parsedC.BlockTable["TAGBLK"].OfType<DxfAttributeDefinition>().ToList();
            Assert.Equal("DEF1", mlC.GetBlockAttribute(defsC.Single(d => d.Tag == "TAG1")).TextString);
            Assert.Equal("BY_POS", mlC.GetBlockAttribute(defsC.Single(d => d.Tag == "TAG2")).TextString);
            Assert.Equal("DEF3", mlC.GetBlockAttribute(defsC.Single(d => d.Tag == "TAG3")).TextString);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void SaveAsR2000OrR2004_RewritesStaleDesignCenterAndBlockRecordDataFromGroups(string version)
        {
            var db = new DxfDatabase("AC1032");

            // BLK_STALE_DIFF: 70=4, 280=0, 281=1, but carries stale DesignCenter Data (1) and stale Edit (0, 0, 1).
            var b1 = new DxfBlockTableRecord
            {
                Name = "BLK_STALE_DIFF",
                Units = DxfUnits.Millimeters,
                Explodable = false,
                BlockScaling = DxfBlockScaling.Uniform,
            };
            db.BlockTable.Add(b1);
            b1.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            b1.XData = new[]
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "KEEP_ME"),
                new DxfTypedValue(1000, "DesignCenter Data"),
                new DxfTypedValue(1002, "{"),
                new DxfTypedValue(1070, "1"),
                new DxfTypedValue(1070, "1"),
                new DxfTypedValue(1002, "}"),
            };
            b1.CreateExtensionDictionary();
            b1.ExtensionDictionary.SetAt("MY_KEY", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "MY_VAL") } });
            var sub1 = new DxfDBDictionary();
            b1.ExtensionDictionary.SetAt("AcDbBlockTableRecordData", sub1);
            sub1.SetAt("Edit", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "STALE_EDIT_1") } });

            // BLK_STALE_DEF: 70=0, 280=1, 281=0, but carries stale DesignCenter Data (4) and stale Edit (0, 1, 0).
            var b2 = new DxfBlockTableRecord
            {
                Name = "BLK_STALE_DEF",
                Units = DxfUnits.Undefined,
                Explodable = true,
                BlockScaling = DxfBlockScaling.Any,
            };
            db.BlockTable.Add(b2);
            b2.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            b2.XData = new[]
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "DesignCenter Data"),
                new DxfTypedValue(1002, "{"),
                new DxfTypedValue(1070, "1"),
                new DxfTypedValue(1070, "4"),
                new DxfTypedValue(1002, "}"),
            };
            b2.CreateExtensionDictionary();
            var sub2 = new DxfDBDictionary();
            b2.ExtensionDictionary.SetAt("AcDbBlockTableRecordData", sub2);
            sub2.SetAt("Edit", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "STALE_EDIT_2") } });

            string staleDxf = db.ToText()
                .Replace("\r\n", "\n")
                .Replace("  1\nSTALE_EDIT_1", "1070\n0\n1070\n0\n1070\n1")
                .Replace("  1\nSTALE_EDIT_2", "1070\n0\n1070\n1\n1070\n0");

            string oldDxf = SaveVersionText(DxfDatabase.Parse(staleDxf), version);

            // BLK_STALE_DIFF: DesignCenter Data rewritten to 4, Edit rewritten to (0, 1, 0), KEEP_ME and MY_KEY kept.
            List<KeyValuePair<int, string>> rec1 = GroupsOfRecord(oldDxf, "BLOCK_RECORD", "BLK_STALE_DIFF");
            Assert.NotNull(rec1);
            Assert.Contains(rec1, g => g.Key == 1000 && g.Value == "KEEP_ME");
            int dc1 = rec1.FindIndex(g => g.Key == 1000 && g.Value == "DesignCenter Data");
            Assert.True(dc1 >= 0);
            Assert.Equal("4", rec1[dc1 + 3].Value.Trim());
            int xd1 = rec1.FindIndex(g => g.Key == 102 && g.Value == "{ACAD_XDICTIONARY");
            List<KeyValuePair<int, string>> dict1 = GroupsByHandle(oldDxf, rec1[xd1 + 1].Value.Trim());
            Assert.Contains(dict1, g => g.Key == 3 && g.Value == "MY_KEY");
            int btr1 = dict1.FindIndex(g => g.Key == 3 && g.Value == "AcDbBlockTableRecordData");
            List<KeyValuePair<int, string>> subRec1 = GroupsByHandle(oldDxf, dict1[btr1 + 1].Value.Trim());
            int ed1 = subRec1.FindIndex(g => g.Key == 3 && g.Value == "Edit");
            List<KeyValuePair<int, string>> xrec1 = GroupsByHandle(oldDxf, subRec1[ed1 + 1].Value.Trim());
            Assert.Equal(
                new[] { "0", "1", "0" },
                xrec1.Where(g => g.Key == 1070).Select(g => g.Value.Trim()).ToArray()
            );

            // BLK_STALE_DEF: stale DesignCenter Data removed (70=0), Edit rewritten to (0, 0, 1).
            List<KeyValuePair<int, string>> rec2 = GroupsOfRecord(oldDxf, "BLOCK_RECORD", "BLK_STALE_DEF");
            Assert.NotNull(rec2);
            Assert.DoesNotContain(rec2, g => g.Key == 1000 && g.Value == "DesignCenter Data");
            int xd2 = rec2.FindIndex(g => g.Key == 102 && g.Value == "{ACAD_XDICTIONARY");
            List<KeyValuePair<int, string>> dict2 = GroupsByHandle(oldDxf, rec2[xd2 + 1].Value.Trim());
            int btr2 = dict2.FindIndex(g => g.Key == 3 && g.Value == "AcDbBlockTableRecordData");
            List<KeyValuePair<int, string>> subRec2 = GroupsByHandle(oldDxf, dict2[btr2 + 1].Value.Trim());
            int ed2 = subRec2.FindIndex(g => g.Key == 3 && g.Value == "Edit");
            List<KeyValuePair<int, string>> xrec2 = GroupsByHandle(oldDxf, subRec2[ed2 + 1].Value.Trim());
            Assert.Equal(
                new[] { "0", "0", "1" },
                xrec2.Where(g => g.Key == 1070).Select(g => g.Value.Trim()).ToArray()
            );

            // Round-tripping back to AC1032 restores the exact 70/280/281 values.
            DxfDatabase up = DxfDatabase.Parse(SaveVersionText(DxfDatabase.Parse(oldDxf), "AC1032"));
            Assert.Equal(DxfUnits.Millimeters, up.BlockTable["BLK_STALE_DIFF"].Units);
            Assert.False(up.BlockTable["BLK_STALE_DIFF"].Explodable);
            Assert.Equal(DxfBlockScaling.Uniform, up.BlockTable["BLK_STALE_DIFF"].BlockScaling);
            Assert.Equal(DxfUnits.Undefined, up.BlockTable["BLK_STALE_DEF"].Units);
            Assert.True(up.BlockTable["BLK_STALE_DEF"].Explodable);
            Assert.Equal(DxfBlockScaling.Any, up.BlockTable["BLK_STALE_DEF"].BlockScaling);
        }
    }
}
