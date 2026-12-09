using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfMTextColumnVersionTests
    {
        private static string SaveAs(DxfDatabase database, string version)
        {
            using (var stream = new MemoryStream())
            {
                database.Save(stream, version);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        private static List<List<KeyValuePair<int, string>>> EntitiesOfType(string dxfText, string entityType)
        {
            string[] lines = dxfText.Replace("\r\n", "\n").Split('\n');
            var result = new List<List<KeyValuePair<int, string>>>();
            bool inEntities = false;
            List<KeyValuePair<int, string>> current = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (!int.TryParse(lines[i].Trim(), out int code))
                {
                    continue;
                }

                string value = lines[i + 1].Trim();

                if (code == 2 && value == "ENTITIES")
                {
                    inEntities = true;
                    continue;
                }

                if (inEntities && code == 0 && value == "ENDSEC")
                {
                    if (current != null)
                    {
                        result.Add(current);
                    }

                    break;
                }

                if (!inEntities)
                {
                    continue;
                }

                if (code == 0)
                {
                    if (current != null)
                    {
                        result.Add(current);
                    }

                    current =
                        value == entityType
                            ? new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(0, value) }
                            : null;
                }
                else if (current != null)
                {
                    current.Add(new KeyValuePair<int, string>(code, value));
                }
            }

            return result;
        }

        private static string FirstValue(List<KeyValuePair<int, string>> groups, int code, int beforeCode = -1)
        {
            foreach (KeyValuePair<int, string> group in groups)
            {
                if (beforeCode >= 0 && group.Key == beforeCode)
                {
                    break;
                }

                if (group.Key == code)
                {
                    return group.Value;
                }
            }

            return null;
        }

        private static List<KeyValuePair<int, string>> EmbeddedGroups(List<KeyValuePair<int, string>> groups)
        {
            int at = groups.FindIndex(g => g.Key == 101);
            return at < 0
                ? new List<KeyValuePair<int, string>>()
                : groups.Skip(at).TakeWhile(g => g.Key != 1001).ToList();
        }

        private static List<string> AcadXDataPairs(List<KeyValuePair<int, string>> groups)
        {
            int app = groups.FindIndex(g => g.Key == 1001 && g.Value == "ACAD");

            if (app < 0)
            {
                return new List<string>();
            }

            return groups.Skip(app + 1).TakeWhile(g => g.Key != 1001).Select(g => g.Key + "=" + g.Value).ToList();
        }

        private static DxfDatabase NewR2018WithMText(
            string contents,
            GeoPoint3 location,
            double textHeight,
            Action<DxfMText> configure,
            out string handle
        )
        {
            var db = new DxfDatabase("AC1032");
            var mtext = new DxfMText
            {
                Location = location,
                TextHeight = textHeight,
                Attachment = DxfAttachmentPoint.TopLeft,
                Contents = contents,
            };
            db.ModelSpace.AppendEntity(mtext);
            configure(mtext);
            handle = mtext.Handle;
            return db;
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        public void PartA_DownSavingR2018Columns_WritesSingleColumnWidthInGroup41(string targetVersion)
        {
            DxfDatabase staticDb = NewR2018WithMText(
                "StaticColA\\PStaticColB",
                new GeoPoint3(0.0, 300.0, 0.0),
                10.0,
                m =>
                {
                    m.SetStaticColumns(45.0, 10.0, 2);
                    m.Height = 40.0;
                },
                out _
            );
            string staticSaved = SaveAs(staticDb, targetVersion);
            List<KeyValuePair<int, string>> staticGroups = EntitiesOfType(staticSaved, "MTEXT").First();
            Assert.True(Numbers.TryRead(FirstValue(staticGroups, 41, 1001), out double staticW));
            Assert.Equal(45.0, staticW, 6);

            DxfDatabase dynDb = NewR2018WithMText(
                "DynColA\\PDynColB\\PDynColC",
                new GeoPoint3(0.0, 400.0, 0.0),
                10.0,
                m =>
                {
                    m.SetDynamicColumns(30.0, 5.0, true);
                    m.Height = 20.0;
                    m.Width = 100.0;
                },
                out _
            );
            string dynSaved = SaveAs(dynDb, targetVersion);
            List<KeyValuePair<int, string>> dynGroups = EntitiesOfType(dynSaved, "MTEXT").First();
            Assert.True(Numbers.TryRead(FirstValue(dynGroups, 41, 1001), out double dynW));
            Assert.Equal(30.0, dynW, 6);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void PartB_DownSavingBelowR2007_MovesColumnHeightToDefinedHeightXData(string targetVersion)
        {
            DxfDatabase db = NewR2018WithMText(
                "StaticColA\\PStaticColB",
                new GeoPoint3(0.0, 300.0, 0.0),
                10.0,
                m =>
                {
                    m.SetStaticColumns(45.0, 10.0, 2);
                    m.Height = 40.0;
                },
                out _
            );

            string saved = SaveAs(db, targetVersion);
            List<KeyValuePair<int, string>> groups = EntitiesOfType(saved, "MTEXT").Single();
            Assert.Null(FirstValue(groups, 46, 1001));

            List<string> xdata = AcadXDataPairs(groups);
            int begin = xdata.IndexOf("1000=ACAD_MTEXT_DEFINED_HEIGHT_BEGIN");
            Assert.True(begin >= 0);
            Assert.Equal("1070=46", xdata[begin + 1]);
            Assert.True(Numbers.TryRead(xdata[begin + 2].Substring(5), out double h));
            Assert.Equal(40.0, h, 6);
            Assert.Equal("1000=ACAD_MTEXT_DEFINED_HEIGHT_END", xdata[begin + 3]);

            if (targetVersion == "AC1015")
            {
                int mtextEnd = xdata.IndexOf("1000=MTEXTEND");
                Assert.True(mtextEnd >= 0 && mtextEnd < begin);
            }
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        public void PartB_DownSavingToR2007ThroughR2013_KeepsGroup46WithoutDefinedHeightXData(string targetVersion)
        {
            DxfDatabase db = NewR2018WithMText(
                "StaticColA\\PStaticColB",
                new GeoPoint3(0.0, 300.0, 0.0),
                10.0,
                m =>
                {
                    m.SetStaticColumns(45.0, 10.0, 2);
                    m.Height = 40.0;
                },
                out _
            );

            string saved = SaveAs(db, targetVersion);
            List<KeyValuePair<int, string>> groups = EntitiesOfType(saved, "MTEXT").Single();
            Assert.True(Numbers.TryRead(FirstValue(groups, 46, 1001), out double h46));
            Assert.Equal(40.0, h46, 6);
            Assert.DoesNotContain("1000=ACAD_MTEXT_DEFINED_HEIGHT_BEGIN", AcadXDataPairs(groups));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1027")]
        public void PartC_NoHeightsEmitsNoCode50ZeroPair(string targetVersion)
        {
            DxfDatabase db = NewR2018WithMText(
                "StaticColA\\PStaticColB",
                new GeoPoint3(0.0, 300.0, 0.0),
                10.0,
                m =>
                {
                    m.SetStaticColumns(45.0, 10.0, 2);
                    m.Height = 40.0;
                },
                out _
            );

            string saved = SaveAs(db, targetVersion);
            List<string> xdata = AcadXDataPairs(EntitiesOfType(saved, "MTEXT").Single());
            int infoStart = xdata.IndexOf("1000=ACAD_MTEXT_COLUMN_INFO_BEGIN");
            int infoEnd = xdata.IndexOf("1000=ACAD_MTEXT_COLUMN_INFO_END");
            Assert.True(infoStart >= 0 && infoEnd > infoStart);
            List<string> info = xdata.GetRange(infoStart, infoEnd - infoStart + 1);
            Assert.DoesNotContain("1070=50", info);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1027")]
        public void PartC_DynamicOverflowColumnsSplitIntoLinkedSiblingMTexts(string targetVersion)
        {
            DxfDatabase db = NewR2018WithMText(
                "DynColA\\PDynColB\\PDynColC",
                new GeoPoint3(0.0, 500.0, 0.0),
                10.0,
                m =>
                {
                    m.SetDynamicColumns(30.0, 5.0, true);
                    m.Height = 20.0;
                    m.Width = 100.0;
                },
                out string primaryHandle
            );

            string saved = SaveAs(db, targetVersion);
            List<List<KeyValuePair<int, string>>> mtexts = EntitiesOfType(saved, "MTEXT");
            Assert.Equal(3, mtexts.Count);

            Assert.Equal(primaryHandle, FirstValue(mtexts[0], 5, 100));
            Assert.Equal("DynColA\\P", FirstValue(mtexts[0], 1, 1001));
            Assert.Equal("DynColB\\P", FirstValue(mtexts[1], 1, 1001));
            Assert.Equal("DynColC", FirstValue(mtexts[2], 1, 1001));

            Assert.Equal(0.0, Numbers.Parse(FirstValue(mtexts[0], 10, 1001)), 6);
            Assert.Equal(35.0, Numbers.Parse(FirstValue(mtexts[1], 10, 1001)), 6);
            Assert.Equal(70.0, Numbers.Parse(FirstValue(mtexts[2], 10, 1001)), 6);

            string h1 = FirstValue(mtexts[1], 5, 100);
            string h2 = FirstValue(mtexts[2], 5, 100);
            List<string> primaryXData = AcadXDataPairs(mtexts[0]);
            int linksAt = primaryXData.IndexOf("1000=ACAD_MTEXT_COLUMNS_BEGIN");
            Assert.True(linksAt >= 0);
            Assert.Equal("1070=47", primaryXData[linksAt + 1]);
            Assert.Equal("1070=3", primaryXData[linksAt + 2]);
            Assert.Equal("1005=" + h1, primaryXData[linksAt + 3]);
            Assert.Equal("1005=" + h2, primaryXData[linksAt + 4]);
            Assert.Equal("1000=ACAD_MTEXT_COLUMNS_END", primaryXData[linksAt + 5]);

            Assert.DoesNotContain("1000=ACAD_MTEXT_COLUMNS_BEGIN", AcadXDataPairs(mtexts[1]));
            Assert.DoesNotContain("1000=ACAD_MTEXT_COLUMNS_BEGIN", AcadXDataPairs(mtexts[2]));
            Assert.Contains("1000=ACAD_MTEXT_COLUMN_INFO_BEGIN", AcadXDataPairs(mtexts[1]));
            Assert.Contains("1000=ACAD_MTEXT_COLUMN_INFO_BEGIN", AcadXDataPairs(mtexts[2]));
        }

        [Fact]
        public void PartC_StaticOverflowRotatedAndMiddleCenterPositionsMatchAutoCad2021()
        {
            var db = new DxfDatabase("AC1032");
            var staticRot = new DxfMText
            {
                Location = new GeoPoint3(0.0, 700.0, 0.0),
                TextHeight = 10.0,
                Rotation = Math.PI / 6.0,
                Attachment = DxfAttachmentPoint.TopLeft,
                Contents = "SRot1\\PSRot2\\PSRot3\\PSRot4",
            };
            db.ModelSpace.AppendEntity(staticRot);
            staticRot.SetStaticColumns(45.0, 10.0, 2);
            staticRot.Height = 20.0;

            var dynMc = new DxfMText
            {
                Location = new GeoPoint3(0.0, 800.0, 0.0),
                TextHeight = 10.0,
                Attachment = DxfAttachmentPoint.MiddleCenter,
                Contents = "MCA\\PMCB\\PMCC",
            };
            db.ModelSpace.AppendEntity(dynMc);
            dynMc.SetDynamicColumns(30.0, 5.0, true);
            dynMc.Height = 20.0;
            dynMc.Width = 100.0;

            string saved = SaveAs(db, "AC1015");
            List<List<KeyValuePair<int, string>>> mtexts = EntitiesOfType(saved, "MTEXT");
            // Primary entities stay first, siblings appended in order after primaries.
            Assert.Equal(5, mtexts.Count);
            Assert.Equal(staticRot.Handle, FirstValue(mtexts[0], 5, 100));
            Assert.Equal(dynMc.Handle, FirstValue(mtexts[1], 5, 100));

            Assert.Equal("SRot1\\P", FirstValue(mtexts[0], 1, 1001));
            Assert.Equal("SRot2\\PSRot3\\PSRot4", FirstValue(mtexts[2], 1, 1001));
            Assert.Equal(55.0 * Math.Cos(Math.PI / 6.0), Numbers.Parse(FirstValue(mtexts[2], 10, 1001)), 6);
            Assert.Equal(700.0 + 55.0 * Math.Sin(Math.PI / 6.0), Numbers.Parse(FirstValue(mtexts[2], 20, 1001)), 6);

            Assert.Equal("MCA\\P", FirstValue(mtexts[1], 1, 1001));
            Assert.Equal("MCB\\P", FirstValue(mtexts[3], 1, 1001));
            Assert.Equal("MCC", FirstValue(mtexts[4], 1, 1001));
            Assert.Equal(-35.0, Numbers.Parse(FirstValue(mtexts[1], 10, 1001)), 6);
            Assert.Equal(0.0, Numbers.Parse(FirstValue(mtexts[3], 10, 1001)), 6);
            Assert.Equal(35.0, Numbers.Parse(FirstValue(mtexts[4], 10, 1001)), 6);
        }

        [Fact]
        public void PartD_R2018DynamicColumnsEmbeddedObjectTracksWidthAndColumnCount()
        {
            DxfDatabase db = NewR2018WithMText(
                "DynColA\\PDynColB\\PDynColC",
                new GeoPoint3(0.0, 400.0, 0.0),
                10.0,
                m =>
                {
                    // OpenCAD2D -MTEXT order: SetDynamicColumns, Height, then Width set to 3-column total.
                    m.SetDynamicColumns(30.0, 5.0, true);
                    m.Height = 20.0;
                    m.Width = 100.0;
                },
                out string handle
            );

            string saved = db.ToText();
            List<KeyValuePair<int, string>> groups = EntitiesOfType(saved, "MTEXT").Single();
            List<KeyValuePair<int, string>> embedded = EmbeddedGroups(groups);

            Assert.Equal(100.0, Numbers.Parse(FirstValue(groups, 41, 101)), 6);
            Assert.Equal(100.0, Numbers.Parse(FirstValue(embedded, 40)), 6);
            Assert.Equal(20.0, Numbers.Parse(FirstValue(embedded, 41)), 6);
            Assert.Equal(100.0, Numbers.Parse(FirstValue(embedded, 42)), 6);
            Assert.Equal("2", FirstValue(embedded, 71));
            Assert.Equal("3", FirstValue(embedded, 72));
            Assert.Equal(30.0, Numbers.Parse(FirstValue(embedded, 44)), 6);
            Assert.Equal(5.0, Numbers.Parse(FirstValue(embedded, 45)), 6);
            Assert.Equal("1", FirstValue(embedded, 73));

            DxfDatabase rereadDb = DxfDatabase.Parse(saved);
            DxfMText reread = rereadDb.ModelSpace.OfType<DxfMText>().Single(m => m.Handle == handle);
            Assert.Equal(DxfColumnType.DynamicColumns, reread.ColumnType);
            Assert.Equal(3, reread.ColumnCount);
            Assert.Equal(30.0, reread.ColumnWidth, 6);
            Assert.Equal(5.0, reread.ColumnGutterWidth, 6);
            Assert.Equal(100.0, reread.Width, 6);
            Assert.Equal(20.0, reread.Height, 6);

            // Changing ColumnWidth or ColumnCount also keeps embedded 40, 42, 72 in step.
            reread.ColumnCount = 4;
            List<KeyValuePair<int, string>> afterCount = EmbeddedGroups(
                EntitiesOfType(rereadDb.ToText(), "MTEXT").Single()
            );
            Assert.Equal(135.0, Numbers.Parse(FirstValue(afterCount, 40)), 6);
            Assert.Equal(135.0, Numbers.Parse(FirstValue(afterCount, 42)), 6);
            Assert.Equal("4", FirstValue(afterCount, 72));

            reread.ColumnWidth = 25.0;
            List<KeyValuePair<int, string>> afterWidth = EmbeddedGroups(
                EntitiesOfType(rereadDb.ToText(), "MTEXT").Single()
            );
            Assert.Equal(115.0, Numbers.Parse(FirstValue(afterWidth, 40)), 6);
            Assert.Equal(115.0, Numbers.Parse(FirstValue(afterWidth, 42)), 6);
            Assert.Equal("4", FirstValue(afterWidth, 72));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        public void RoundTrip_DownSavedDynamicAndStaticOverflowColumnsReadBackAndConvertUp(string targetVersion)
        {
            var db = new DxfDatabase("AC1032");
            var stat = new DxfMText
            {
                Location = new GeoPoint3(0.0, 300.0, 0.0),
                TextHeight = 10.0,
                Attachment = DxfAttachmentPoint.TopLeft,
                Contents = "Stat1\\PStat2\\PStat3\\PStat4",
            };
            db.ModelSpace.AppendEntity(stat);
            stat.SetStaticColumns(45.0, 10.0, 2);
            stat.Height = 20.0;

            var dyn = new DxfMText
            {
                Location = new GeoPoint3(0.0, 800.0, 0.0),
                TextHeight = 10.0,
                Attachment = DxfAttachmentPoint.MiddleCenter,
                Contents = "MCA\\PMCB\\PMCC",
            };
            db.ModelSpace.AppendEntity(dyn);
            dyn.SetDynamicColumns(30.0, 5.0, true);
            dyn.Height = 20.0;
            dyn.Width = 100.0;

            string downText = SaveAs(db, targetVersion);
            DxfDatabase downDb = DxfDatabase.Parse(downText);
            DxfMText downStat = downDb.ModelSpace.OfType<DxfMText>().Single(m => m.Handle == stat.Handle);
            DxfMText downDyn = downDb.ModelSpace.OfType<DxfMText>().Single(m => m.Handle == dyn.Handle);

            Assert.Equal(DxfColumnType.StaticColumns, downStat.ColumnType);
            Assert.Equal(2, downStat.ColumnCount);
            Assert.Equal(45.0, downStat.ColumnWidth, 6);
            Assert.Equal(10.0, downStat.ColumnGutterWidth, 6);
            Assert.Equal(20.0, downStat.Height, 6);
            Assert.Equal(100.0, downStat.Width, 6);

            Assert.Equal(DxfColumnType.DynamicColumns, downDyn.ColumnType);
            Assert.Equal(3, downDyn.ColumnCount);
            Assert.Equal(30.0, downDyn.ColumnWidth, 6);
            Assert.Equal(5.0, downDyn.ColumnGutterWidth, 6);
            Assert.True(downDyn.ColumnAutoHeight);
            Assert.Equal(20.0, downDyn.Height, 6);
            Assert.Equal(100.0, downDyn.Width, 6);

            // Convert back up to R2018: siblings rejoin with full contents and restored MC location.
            string upText = SaveAs(downDb, "AC1032");
            DxfDatabase upDb = DxfDatabase.Parse(upText);
            List<DxfMText> upMTexts = upDb.ModelSpace.OfType<DxfMText>().ToList();
            Assert.Equal(2, upMTexts.Count);

            DxfMText upStat = upMTexts.Single(m => m.Handle == stat.Handle);
            Assert.Equal("Stat1\\PStat2\\PStat3\\PStat4", upStat.Contents);
            Assert.Equal(DxfColumnType.StaticColumns, upStat.ColumnType);
            Assert.Equal(2, upStat.ColumnCount);
            Assert.Equal(45.0, upStat.ColumnWidth, 6);
            Assert.Equal(10.0, upStat.ColumnGutterWidth, 6);
            Assert.Equal(20.0, upStat.Height, 6);
            Assert.Equal(100.0, upStat.Width, 6);

            DxfMText upDyn = upMTexts.Single(m => m.Handle == dyn.Handle);
            Assert.Equal("MCA\\PMCB\\PMCC", upDyn.Contents);
            Assert.Equal(DxfColumnType.DynamicColumns, upDyn.ColumnType);
            Assert.Equal(3, upDyn.ColumnCount);
            Assert.Equal(30.0, upDyn.ColumnWidth, 6);
            Assert.Equal(5.0, upDyn.ColumnGutterWidth, 6);
            Assert.Equal(20.0, upDyn.Height, 6);
            Assert.Equal(100.0, upDyn.Width, 6);
            Assert.True(upDyn.Location.IsEqualTo(new GeoPoint3(0.0, 800.0, 0.0), Tolerance.Default));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void PlainMTextWithoutColumns_HasNoColumnArtifactsAndUnchangedContentAtEveryVersion(string targetVersion)
        {
            var db = new DxfDatabase("AC1032");
            var plain = new DxfMText
            {
                Location = new GeoPoint3(10.0, 20.0, 0.0),
                TextHeight = 5.0,
                Width = 80.0,
                Attachment = DxfAttachmentPoint.TopLeft,
                Contents = "PlainLine1\\PPlainLine2",
            };
            db.ModelSpace.AppendEntity(plain);

            byte[] beforeBytes;
            using (var ms = new MemoryStream())
            {
                db.Save(ms, targetVersion);
                beforeBytes = ms.ToArray();
            }

            string text = Encoding.UTF8.GetString(beforeBytes);
            List<List<KeyValuePair<int, string>>> mtexts = EntitiesOfType(text, "MTEXT");
            Assert.Single(mtexts);
            Assert.DoesNotContain("ACAD_MTEXT_COLUMN_INFO_BEGIN", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ACAD_MTEXT_COLUMNS_BEGIN", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ACAD_MTEXT_DEFINED_HEIGHT_BEGIN", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Embedded Object", text, StringComparison.Ordinal);
            Assert.Equal(80.0, Numbers.Parse(FirstValue(mtexts[0], 41, 1001)), 6);

            // Re-saving to the same target version produces identical bytes.
            DxfDatabase reread = DxfDatabase.Parse(text);
            byte[] afterBytes;
            using (var ms = new MemoryStream())
            {
                reread.Save(ms, targetVersion);
                afterBytes = ms.ToArray();
            }

            Assert.Equal(beforeBytes, afterBytes);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1027")]
        public void ManualDynamicColumns_SplitWithPerColumnHeightsAndRoundTripBackToR2018(string targetVersion)
        {
            DxfDatabase db = NewR2018WithMText(
                "Man1\\PMan2\\PMan3\\PMan4\\PMan5",
                new GeoPoint3(0.0, 900.0, 0.0),
                10.0,
                m =>
                {
                    m.SetDynamicColumns(30.0, 5.0, false);
                    m.ColumnCount = 4;
                    m.SetColumnHeight(0, 20.0);
                    m.SetColumnHeight(1, 35.0);
                    m.SetColumnHeight(2, 15.0);
                    m.SetColumnHeight(3, 0.0);
                },
                out string primaryHandle
            );

            string downText = SaveAs(db, targetVersion);
            List<List<KeyValuePair<int, string>>> mtexts = EntitiesOfType(downText, "MTEXT");
            Assert.Equal(4, mtexts.Count);
            Assert.Equal(primaryHandle, FirstValue(mtexts[0], 5, 100));
            Assert.Equal("Man1\\P", FirstValue(mtexts[0], 1, 1001));
            Assert.Equal("Man2\\PMan3\\P", FirstValue(mtexts[1], 1, 1001));
            Assert.Equal("Man4\\P", FirstValue(mtexts[2], 1, 1001));
            Assert.Equal("Man5", FirstValue(mtexts[3], 1, 1001));

            double[] expectedX = { 0.0, 35.0, 70.0, 105.0 };
            double[] expectedH = { 20.0, 35.0, 15.0, 0.0 };

            for (int k = 0; k < 4; k++)
            {
                Assert.Equal(expectedX[k], Numbers.Parse(FirstValue(mtexts[k], 10, 1001)), 6);
                Assert.Equal(30.0, Numbers.Parse(FirstValue(mtexts[k], 41, 1001)), 6);

                if (targetVersion == "AC1027")
                {
                    Assert.Equal(expectedH[k], Numbers.Parse(FirstValue(mtexts[k], 46, 1001)), 6);
                    Assert.DoesNotContain("1000=ACAD_MTEXT_DEFINED_HEIGHT_BEGIN", AcadXDataPairs(mtexts[k]));
                }
                else
                {
                    Assert.Null(FirstValue(mtexts[k], 46, 1001));
                    List<string> xd = AcadXDataPairs(mtexts[k]);
                    int dhAt = xd.IndexOf("1000=ACAD_MTEXT_DEFINED_HEIGHT_BEGIN");

                    if (expectedH[k] > 0.0)
                    {
                        Assert.True(dhAt >= 0);
                        Assert.Equal(expectedH[k], Numbers.Parse(xd[dhAt + 2].Substring(5)), 6);
                    }
                    else
                    {
                        Assert.True(dhAt < 0);
                    }
                }
            }

            DxfDatabase downDb = DxfDatabase.Parse(downText);
            DxfMText downPrimary = downDb.ModelSpace.OfType<DxfMText>().Single(m => m.Handle == primaryHandle);
            Assert.Equal(DxfColumnType.DynamicColumns, downPrimary.ColumnType);
            Assert.False(downPrimary.ColumnAutoHeight);
            Assert.Equal(4, downPrimary.ColumnCount);
            Assert.Equal(20.0, downPrimary.GetColumnHeight(0), 6);
            Assert.Equal(35.0, downPrimary.GetColumnHeight(1), 6);
            Assert.Equal(15.0, downPrimary.GetColumnHeight(2), 6);
            Assert.Equal(0.0, downPrimary.GetColumnHeight(3), 6);

            DxfDatabase upDb = DxfDatabase.Parse(SaveAs(downDb, "AC1032"));
            DxfMText upPrimary = upDb.ModelSpace.OfType<DxfMText>().Single();
            Assert.Equal("Man1\\PMan2\\PMan3\\PMan4\\PMan5", upPrimary.Contents);
            Assert.Equal(DxfColumnType.DynamicColumns, upPrimary.ColumnType);
            Assert.False(upPrimary.ColumnAutoHeight);
            Assert.Equal(4, upPrimary.ColumnCount);
            Assert.Equal(0.0, upPrimary.Height, 6);
            Assert.Equal(20.0, upPrimary.GetColumnHeight(0), 6);
            Assert.Equal(35.0, upPrimary.GetColumnHeight(1), 6);
            Assert.Equal(15.0, upPrimary.GetColumnHeight(2), 6);
            Assert.Equal(0.0, upPrimary.GetColumnHeight(3), 6);
        }

        [Fact]
        public void ReversedFlowAndTopRightAttachments_PositionSiblingsAndRestoreLocationOnRoundTrip()
        {
            var db = new DxfDatabase("AC1032");
            var rev = new DxfMText
            {
                Location = new GeoPoint3(0.0, 1000.0, 0.0),
                TextHeight = 10.0,
                Attachment = DxfAttachmentPoint.TopLeft,
                Contents = "RevA\\PRevB\\PRevC",
            };
            db.ModelSpace.AppendEntity(rev);
            rev.SetDynamicColumns(30.0, 5.0, true);
            rev.ColumnFlowReversed = true;
            rev.Height = 20.0;
            rev.Width = 100.0;

            var tr = new DxfMText
            {
                Location = new GeoPoint3(0.0, 1100.0, 0.0),
                TextHeight = 10.0,
                Attachment = DxfAttachmentPoint.TopRight,
                Contents = "TRA\\PTRB\\PTRC",
            };
            db.ModelSpace.AppendEntity(tr);
            tr.SetDynamicColumns(30.0, 5.0, true);
            tr.Height = 20.0;
            tr.Width = 100.0;

            string downText = SaveAs(db, "AC1015");
            List<List<KeyValuePair<int, string>>> mtexts = EntitiesOfType(downText, "MTEXT");
            Assert.Equal(6, mtexts.Count);

            // Reversed TL (0, 1000): col 0 at X=70, col 1 at X=35, col 2 at X=0 (matches AutoCAD F002).
            Assert.Equal(70.0, Numbers.Parse(FirstValue(mtexts[0], 10, 1001)), 6);
            Assert.Equal(35.0, Numbers.Parse(FirstValue(mtexts[2], 10, 1001)), 6);
            Assert.Equal(0.0, Numbers.Parse(FirstValue(mtexts[3], 10, 1001)), 6);

            // TopRight (0, 1100): col 0 at X=-70, col 1 at X=-35, col 2 at X=0 (matches AutoCAD F003).
            Assert.Equal(-70.0, Numbers.Parse(FirstValue(mtexts[1], 10, 1001)), 6);
            Assert.Equal(-35.0, Numbers.Parse(FirstValue(mtexts[4], 10, 1001)), 6);
            Assert.Equal(0.0, Numbers.Parse(FirstValue(mtexts[5], 10, 1001)), 6);

            DxfDatabase upDb = DxfDatabase.Parse(SaveAs(DxfDatabase.Parse(downText), "AC1032"));
            DxfMText upRev = upDb.ModelSpace.OfType<DxfMText>().Single(m => m.Handle == rev.Handle);
            DxfMText upTr = upDb.ModelSpace.OfType<DxfMText>().Single(m => m.Handle == tr.Handle);

            Assert.Equal("RevA\\PRevB\\PRevC", upRev.Contents);
            Assert.True(upRev.ColumnFlowReversed);
            Assert.True(upRev.Location.IsEqualTo(new GeoPoint3(0.0, 1000.0, 0.0), Tolerance.Default));

            Assert.Equal("TRA\\PTRB\\PTRC", upTr.Contents);
            Assert.True(upTr.Location.IsEqualTo(new GeoPoint3(0.0, 1100.0, 0.0), Tolerance.Default));
        }

        [Fact]
        public void BlockOwnedMultiColumnMText_PlacesSiblingsInsideBlockAndRejoinsOnUpgrade()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "COL_BLK" };
            db.BlockTable.Add(block);
            var mtext = new DxfMText
            {
                Location = new GeoPoint3(0.0, 0.0, 0.0),
                TextHeight = 10.0,
                Attachment = DxfAttachmentPoint.TopLeft,
                Contents = "BlkA\\PBlkB\\PBlkC",
            };
            block.AppendEntity(mtext);
            mtext.SetDynamicColumns(30.0, 5.0, true);
            mtext.Height = 20.0;
            mtext.Width = 100.0;

            string downText = SaveAs(db, "AC1015");
            DxfDatabase downDb = DxfDatabase.Parse(downText);
            DxfBlockTableRecord downBlock = downDb.BlockTable["COL_BLK"];
            DxfMText downPrimary = downBlock.OfType<DxfMText>().Single();
            Assert.Equal(3, downBlock.AllEntities().OfType<DxfMText>().Count());
            Assert.Empty(downDb.ModelSpace.AllEntities().OfType<DxfMText>());

            Assert.Equal(mtext.Handle, downPrimary.Handle);
            Assert.Equal(DxfColumnType.DynamicColumns, downPrimary.ColumnType);
            Assert.Equal(3, downPrimary.ColumnCount);
            Assert.Equal(20.0, downPrimary.Height, 6);

            DxfDatabase upDb = DxfDatabase.Parse(SaveAs(downDb, "AC1032"));
            DxfMText upMText = upDb.BlockTable["COL_BLK"].OfType<DxfMText>().Single();
            Assert.Equal("BlkA\\PBlkB\\PBlkC", upMText.Contents);
            Assert.Equal(3, upMText.ColumnCount);
        }

        [Fact]
        public void R2007ColumnMTextSavedDownToR2000_PreservesHeightInDefinedHeightXData()
        {
            DxfDatabase r2018 = NewR2018WithMText(
                "StaticColA\\PStaticColB",
                new GeoPoint3(0.0, 300.0, 0.0),
                10.0,
                m =>
                {
                    m.SetStaticColumns(45.0, 10.0, 2);
                    m.Height = 40.0;
                },
                out string handle
            );
            DxfDatabase r2007 = DxfDatabase.Parse(SaveAs(r2018, "AC1021"));
            string r2000Text = SaveAs(r2007, "AC1015");

            List<KeyValuePair<int, string>> groups = EntitiesOfType(r2000Text, "MTEXT").Single();
            Assert.Null(FirstValue(groups, 46, 1001));
            List<string> xdata = AcadXDataPairs(groups);
            int dhAt = xdata.IndexOf("1000=ACAD_MTEXT_DEFINED_HEIGHT_BEGIN");
            Assert.True(dhAt >= 0);
            Assert.Equal(40.0, Numbers.Parse(xdata[dhAt + 2].Substring(5)), 6);

            DxfDatabase r2018Again = DxfDatabase.Parse(SaveAs(DxfDatabase.Parse(r2000Text), "AC1032"));
            DxfMText restored = r2018Again.ModelSpace.OfType<DxfMText>().Single(m => m.Handle == handle);
            Assert.Equal(40.0, restored.Height, 6);
            Assert.Equal(DxfColumnType.StaticColumns, restored.ColumnType);
            Assert.Equal(2, restored.ColumnCount);
            Assert.Equal(45.0, restored.ColumnWidth, 6);
            Assert.Equal(10.0, restored.ColumnGutterWidth, 6);
        }

        private static List<string> RecomposeHandles(string dxfText)
        {
            string[] lines = dxfText.Replace("\r\n", "\n").Split('\n');
            bool inObjects = false;
            string currentType = null;
            string currentHandle = null;
            string recomposeHandle = null;
            var records = new Dictionary<string, List<KeyValuePair<int, string>>>(StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<int, string>> current = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (!int.TryParse(lines[i].Trim(), out int code))
                {
                    continue;
                }

                string value = lines[i + 1].Trim();

                if (code == 2 && value == "OBJECTS")
                {
                    inObjects = true;
                    continue;
                }

                if (inObjects && code == 0 && value == "ENDSEC")
                {
                    if (current != null && currentHandle != null)
                    {
                        records[currentHandle] = current;
                    }

                    break;
                }

                if (!inObjects)
                {
                    continue;
                }

                if (code == 0)
                {
                    if (current != null && currentHandle != null)
                    {
                        records[currentHandle] = current;
                    }

                    currentType = value;
                    currentHandle = null;
                    current = new List<KeyValuePair<int, string>> { new KeyValuePair<int, string>(0, value) };
                }
                else if (current != null)
                {
                    if (code == 5 && currentHandle == null)
                    {
                        currentHandle = value;
                    }

                    if (
                        currentType == "DICTIONARY"
                        && current.Count > 0
                        && current[current.Count - 1].Key == 3
                        && current[current.Count - 1].Value == "ACDB_RECOMPOSE_DATA"
                        && (code == 350 || code == 360)
                    )
                    {
                        recomposeHandle = value;
                    }

                    current.Add(new KeyValuePair<int, string>(code, value));
                }
            }

            if (
                recomposeHandle == null
                || !records.TryGetValue(recomposeHandle, out List<KeyValuePair<int, string>> xrec)
            )
            {
                return new List<string>();
            }

            int xrecStart = xrec.FindIndex(g => g.Key == 100 && g.Value == "AcDbXrecord");
            if (xrecStart < 0)
            {
                return new List<string>();
            }

            return xrec.Skip(xrecStart + 1).Where(g => g.Key == 330).Select(g => g.Value).ToList();
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void Round2_M1_DownSavingBelowR2007_ListsPrimaryColumnMTextsInAcdbRecomposeData(string targetVersion)
        {
            var db = new DxfDatabase("AC1032");
            var plain = new DxfMText
            {
                Location = new GeoPoint3(0.0, 100.0, 0.0),
                TextHeight = 10.0,
                Width = 80.0,
                Contents = "PlainOnly",
            };
            db.ModelSpace.AppendEntity(plain);

            var statUnsplit = new DxfMText
            {
                Location = new GeoPoint3(0.0, 200.0, 0.0),
                TextHeight = 10.0,
                Contents = "StatA\\PStatB",
            };
            db.ModelSpace.AppendEntity(statUnsplit);
            statUnsplit.SetStaticColumns(45.0, 10.0, 2);
            statUnsplit.Height = 40.0;

            var dynSplit = new DxfMText
            {
                Location = new GeoPoint3(0.0, 300.0, 0.0),
                TextHeight = 10.0,
                Contents = "DynA\\PDynB\\PDynC",
            };
            db.ModelSpace.AppendEntity(dynSplit);
            dynSplit.SetDynamicColumns(30.0, 5.0, true);
            dynSplit.Height = 20.0;
            dynSplit.Width = 100.0;

            string saved = SaveAs(db, targetVersion);
            List<string> handles = RecomposeHandles(saved);

            // Both primary column MTEXTs (unsplit static and split dynamic) are listed in handle order,
            // never plain or siblings.
            var expected = new List<string> { statUnsplit.Handle, dynSplit.Handle };
            expected.Sort(DxfTable.CompareHandles);
            Assert.Equal(expected, handles);
            Assert.DoesNotContain(plain.Handle, handles);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void Round2_M1_DownSavingBelowR2007_MergesPrimaryColumnMTextsIntoExistingAcdbRecomposeDataInHandleOrder(
            string targetVersion
        )
        {
            var db = new DxfDatabase("AC1032");
            var plain = new DxfMText
            {
                Location = new GeoPoint3(0.0, 100.0, 0.0),
                TextHeight = 10.0,
                Width = 80.0,
                Contents = "PlainOnly",
            };
            db.ModelSpace.AppendEntity(plain);

            var statUnsplit = new DxfMText
            {
                Location = new GeoPoint3(0.0, 200.0, 0.0),
                TextHeight = 10.0,
                Contents = "StatA\\PStatB",
            };
            db.ModelSpace.AppendEntity(statUnsplit);
            statUnsplit.SetStaticColumns(45.0, 10.0, 2);
            statUnsplit.Height = 40.0;

            var dynSplit = new DxfMText
            {
                Location = new GeoPoint3(0.0, 300.0, 0.0),
                TextHeight = 10.0,
                Contents = "DynA\\PDynB\\PDynC",
            };
            db.ModelSpace.AppendEntity(dynSplit);
            dynSplit.SetDynamicColumns(30.0, 5.0, true);
            dynSplit.Height = 20.0;
            dynSplit.Width = 100.0;

            // Pre-seed ACDB_RECOMPOSE_DATA with an earlier handle, a later handle, and one already-listed primary
            // so MergeRecomposeHandles merges without duplicates and keeps AutoCAD's ascending handle order.
            DxfTable.ListForRecompose(db.File, "50", "FFF0");
            DxfTable.ListForRecompose(db.File, statUnsplit.Handle, null);

            string saved = SaveAs(db, targetVersion);
            List<string> handles = RecomposeHandles(saved);

            var expected = new List<string> { "50", statUnsplit.Handle, dynSplit.Handle, "FFF0" };
            expected.Sort(DxfTable.CompareHandles);
            Assert.Equal(expected, handles);
            Assert.DoesNotContain(plain.Handle, handles);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void Round2_S1_PlainMTextWithDefinedHeight_PreservesHeightBelowR2007AndRoundTrips(string targetVersion)
        {
            var db = new DxfDatabase("AC1032");
            var plain = new DxfMText
            {
                Location = new GeoPoint3(0.0, 400.0, 0.0),
                TextHeight = 10.0,
                Width = 30.0,
                Height = 40.0,
                Contents = "DynOne",
            };
            db.ModelSpace.AppendEntity(plain);

            string downText = SaveAs(db, targetVersion);
            List<KeyValuePair<int, string>> groups = EntitiesOfType(downText, "MTEXT").Single();
            Assert.Null(FirstValue(groups, 46, 1001));
            List<string> xdata = AcadXDataPairs(groups);
            int dhAt = xdata.IndexOf("1000=ACAD_MTEXT_DEFINED_HEIGHT_BEGIN");
            Assert.True(dhAt >= 0);
            Assert.Equal("1070=46", xdata[dhAt + 1]);
            Assert.Equal(40.0, Numbers.Parse(xdata[dhAt + 2].Substring(5)), 6);

            if (targetVersion == "AC1015")
            {
                int mtextEnd = xdata.IndexOf("1000=MTEXTEND");
                Assert.True(mtextEnd >= 0 && mtextEnd < dhAt);
            }

            DxfDatabase downDb = DxfDatabase.Parse(downText);
            Assert.Equal(40.0, downDb.ModelSpace.OfType<DxfMText>().Single().Height, 6);

            DxfDatabase upDb = DxfDatabase.Parse(SaveAs(downDb, "AC1032"));
            Assert.Equal(40.0, upDb.ModelSpace.OfType<DxfMText>().Single().Height, 6);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1027")]
        public void Round2_S2_ColumnsUpWritesNonZeroEmbedded42And43(string targetVersion)
        {
            DxfDatabase db = NewR2018WithMText(
                "Stat1\\PStat2\\PStat3\\PStat4",
                new GeoPoint3(0.0, 300.0, 0.0),
                10.0,
                m =>
                {
                    m.SetStaticColumns(45.0, 10.0, 2);
                    m.Height = 20.0;
                },
                out _
            );

            string downText = SaveAs(db, targetVersion);
            string upText = SaveAs(DxfDatabase.Parse(downText), "AC1032");
            List<KeyValuePair<int, string>> embedded = EmbeddedGroups(EntitiesOfType(upText, "MTEXT").Single());

            Assert.Equal(100.0, Numbers.Parse(FirstValue(embedded, 40)), 6);
            Assert.Equal(100.0, Numbers.Parse(FirstValue(embedded, 42)), 6);
            // Col 2 has 3 lines of height 10 with 5/3 line spacing: 10 + 2 * 16.6667 = 43.3333.
            Assert.Equal(10.0 + 2.0 * (10.0 * 5.0 / 3.0), Numbers.Parse(FirstValue(embedded, 43)), 6);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void Round2_S3_WrappedParagraphsKeep76And47ConsistentAndUnsplitStaticKeepsColumns(string targetVersion)
        {
            string sixLongParagraphs =
                "Alpha beta gamma delta epsilon zeta eta theta\\P"
                + "Iota kappa lambda mu nu xi omicron pi rho\\P"
                + "Sigma tau upsilon phi chi psi omega alpha\\P"
                + "Beta gamma delta epsilon zeta eta theta iota\\P"
                + "Kappa lambda mu nu xi omicron pi rho sigma\\P"
                + "Tau upsilon phi chi psi omega alpha beta";

            var db = new DxfDatabase("AC1032");
            var dyn = new DxfMText
            {
                Location = new GeoPoint3(0.0, 0.0, 0.0),
                TextHeight = 2.5,
                Contents = sixLongParagraphs,
            };
            db.ModelSpace.AppendEntity(dyn);
            dyn.SetDynamicColumns(30.0, 5.0, true);
            dyn.Height = 20.0;
            dyn.ColumnCount = 5;

            var stat = new DxfMText
            {
                Location = new GeoPoint3(0.0, 100.0, 0.0),
                TextHeight = 2.5,
                Contents = sixLongParagraphs,
            };
            db.ModelSpace.AppendEntity(stat);
            stat.SetStaticColumns(30.0, 5.0, 3);
            stat.Height = 30.0;

            string downText = SaveAs(db, targetVersion);
            List<List<KeyValuePair<int, string>>> mtexts = EntitiesOfType(downText, "MTEXT");
            List<KeyValuePair<int, string>> dynRec = mtexts.Single(m => FirstValue(m, 5, 100) == dyn.Handle);
            List<string> dynXd = AcadXDataPairs(dynRec);

            // Dynamic split counts paragraphs -> 2 columns: both 76 and 47 must agree (2, never 76=5 with 47=2).
            int idx76 = dynXd.IndexOf("1070=76");
            int idx47 = dynXd.IndexOf("1070=47");
            Assert.True(idx76 >= 0 && idx47 >= 0);
            Assert.Equal("1070=2", dynXd[idx76 + 1]);
            Assert.Equal("1070=2", dynXd[idx47 + 1]);

            // Unsplit static 3-column MTEXT below R2007 still writes ACAD_MTEXT_COLUMNS so GH's reader keeps StaticColumns.
            List<KeyValuePair<int, string>> statRec = mtexts.Single(m => FirstValue(m, 5, 100) == stat.Handle);
            Assert.Contains("1000=ACAD_MTEXT_COLUMNS_BEGIN", AcadXDataPairs(statRec));

            DxfDatabase downDb = DxfDatabase.Parse(downText);
            DxfMText downStat = downDb.ModelSpace.OfType<DxfMText>().Single(m => m.Handle == stat.Handle);
            Assert.Equal(DxfColumnType.StaticColumns, downStat.ColumnType);
            Assert.Equal(3, downStat.ColumnCount);
            Assert.Equal(30.0, downStat.ColumnWidth, 6);
            Assert.Equal(5.0, downStat.ColumnGutterWidth, 6);
            Assert.Equal(30.0, downStat.Height, 6);
        }
    }
}
