using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Binary DWG round-trip tests for all 14 annotation scale context data classes (<c>ACDB_*OBJECTCONTEXTDATA_CLASS</c>
    /// and <c>ACDB_HATCH*CONTEXTDATA_CLASS</c>) across R2010 (<c>AC1024</c>), R2013 (<c>AC1027</c>), and R2018 (<c>AC1032</c>).
    /// </summary>
    public class DwgAnnotationScaleContextTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static bool IsDoubleGroup(int code) =>
            (code >= 10 && code <= 59) || (code >= 110 && code <= 149) || (code >= 210 && code <= 239);

        private static bool IsHandleGroup(int code) => (code >= 320 && code <= 369) || code == 5 || code == 105;

        private static string RecordHandle(DwgAnswerKey.Record rec) =>
            rec.Groups.FirstOrDefault(g => g.Key == 5).Value?.Trim() ?? string.Empty;

        private static Dictionary<string, string> BlockHandleByName(List<DwgAnswerKey.Record> records)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (DwgAnswerKey.Record r in records)
            {
                if (r.Type != "BLOCK_RECORD")
                {
                    continue;
                }

                string name = SubclassValue(r, "AcDbBlockTableRecord", 2);
                string handle = RecordHandle(r);

                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(handle))
                {
                    map[name] = handle;
                }
            }

            return map;
        }

        private static List<KeyValuePair<int, string>> BodyGroups(DwgAnswerKey.Record rec)
        {
            int start = rec.Groups.FindIndex(g => g.Key == 100);
            int end = rec.Groups.FindIndex(start < 0 ? 0 : start, g => g.Key == 1001);

            if (start < 0)
            {
                return new List<KeyValuePair<int, string>>();
            }

            return rec.Groups.GetRange(start, (end < 0 ? rec.Groups.Count : end) - start);
        }

        /// <summary>
        /// Compares every body group of every <c>ACDB_*CONTEXTDATA_CLASS</c> record before and after a DWG round trip:
        /// identical handle set and record type, exact group codes/integers/strings/handles, resolved <c>*D</c> block
        /// handles for dimension contexts, and floating-point values within <paramref name="tol"/>.
        /// </summary>
        private static void AssertAllContextRecordsMatch(string beforeDxf, byte[] afterDxfBytes, Tolerance tol)
        {
            List<DwgAnswerKey.Record> beforeRecords = DwgAnswerKey.Parse(Encoding.UTF8.GetBytes(beforeDxf));
            List<DwgAnswerKey.Record> afterRecords = DwgAnswerKey.Parse(afterDxfBytes);
            Dictionary<string, string> beforeBlocks = BlockHandleByName(beforeRecords);
            Dictionary<string, string> afterBlocks = BlockHandleByName(afterRecords);

            Dictionary<string, DwgAnswerKey.Record> beforeCtx = beforeRecords
                .Where(r => r.Type.EndsWith("CONTEXTDATA_CLASS", StringComparison.Ordinal))
                .ToDictionary(RecordHandle, r => r, StringComparer.OrdinalIgnoreCase);
            Dictionary<string, DwgAnswerKey.Record> afterCtx = afterRecords
                .Where(r => r.Type.EndsWith("CONTEXTDATA_CLASS", StringComparison.Ordinal))
                .ToDictionary(RecordHandle, r => r, StringComparer.OrdinalIgnoreCase);

            Assert.Equal(
                beforeCtx.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray(),
                afterCtx.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray()
            );

            foreach (string handle in beforeCtx.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                DwgAnswerKey.Record bRec = beforeCtx[handle];
                DwgAnswerKey.Record aRec = afterCtx[handle];
                Assert.Equal(bRec.Type, aRec.Type);

                List<KeyValuePair<int, string>> bGroups = BodyGroups(bRec);
                List<KeyValuePair<int, string>> aGroups = BodyGroups(aRec);
                Assert.Equal(bGroups.Count, aGroups.Count);

                string subclass = null;

                for (int i = 0; i < bGroups.Count; i++)
                {
                    int code = bGroups[i].Key;
                    Assert.Equal(code, aGroups[i].Key);
                    string bVal = bGroups[i].Value.Trim();
                    string aVal = aGroups[i].Value.Trim();

                    if (code == 100)
                    {
                        subclass = bVal;
                        Assert.Equal(bVal, aVal);
                    }
                    else if (code == 2 && subclass == "AcDbDimensionObjectContextData")
                    {
                        if (
                            beforeBlocks.TryGetValue(bVal, out string bBlk)
                            && afterBlocks.TryGetValue(aVal, out string aBlk)
                        )
                        {
                            Assert.True(
                                string.Equals(bBlk, aBlk, StringComparison.OrdinalIgnoreCase),
                                $"Context {handle} block handle mismatch: {bVal}({bBlk}) vs {aVal}({aBlk})"
                            );
                        }
                        else
                        {
                            Assert.Equal(bVal, aVal);
                        }
                    }
                    else if (IsDoubleGroup(code))
                    {
                        double bd = double.Parse(bVal, CultureInfo.InvariantCulture);
                        double ad = double.Parse(aVal, CultureInfo.InvariantCulture);
                        Assert.True(
                            Math.Abs(bd - ad) <= tol.EqualVector,
                            $"Context {handle} ({bRec.Type}) group {code} at index {i}: expected {bd}, got {ad}"
                        );
                    }
                    else if (IsHandleGroup(code))
                    {
                        Assert.True(
                            string.Equals(bVal, aVal, StringComparison.OrdinalIgnoreCase),
                            $"Context {handle} ({bRec.Type}) handle group {code} at index {i}: expected {bVal}, got {aVal}"
                        );
                    }
                    else
                    {
                        Assert.Equal(bVal, aVal);
                    }
                }
            }
        }

        private static DwgObject ReadRawDwgObject(byte[] dwg, string hexHandle)
        {
            DwgContainer container = DwgContainer.Read(dwg);
            List<DwgClass> classes = DwgClass.ReadAll(container.Classes, container.Version);
            var reader = new DwgObjectReader(container.Objects, classes, container.Version);
            ulong h = Convert.ToUInt64(hexHandle, 16);
            long offset = container.ObjectMap.Single(e => e.Key == h).Value;
            return reader.Read(h, offset);
        }

        /// <summary>
        /// The two records of an annotative feature control frame, as AutoCAD 2021 writes them: the point of the frame and
        /// the way its text runs, at the drawing's own scale (290 = 1) and at 1:50 with the frame moved and turned.
        /// </summary>
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void TheContextRecordsOfAFeatureControlFrame_ComeBackFromDwg(string version)
        {
            DxfDatabase db = NewDrawingWithScales(out DxfAnnotationScale scale1, out DxfAnnotationScale scale50);
            var frame = new DxfTolerance { Location = new GeoPoint3(450, 220, 0), Text = "A" };
            db.ModelSpace.AppendEntity(frame);
            frame.CreateExtensionDictionary();
            var manager = new DxfDBDictionary();
            frame.ExtensionDictionary.SetAt("AcDbContextDataManager", manager);
            var scales = new DxfDBDictionary();
            manager.SetAt("ACDB_ANNOTATIONSCALES", scales);
            scales.SetAt("*A1", new DxfXrecord());
            scales.SetAt("*A2", new DxfXrecord());
            var names = (DxfDBDictionary)db.NamedObjectsDictionary.GetAt("ACAD_SCALELIST");
            string before = db.ToText().Replace("\r\n", "\n");

            // Each entry, an XRECORD so far, becomes a record of the frame's class, its handle kept.
            string Record(string entry, DxfAnnotationScale scale, int isDefault, string place)
            {
                string handle = scales.GetAt(entry).Handle;
                string of = names
                    .Select(e => (DxfDBObject)e.Value)
                    .Single(o => ScaleName(before, o.Handle) == scale.Name)
                    .Handle;
                int start = before.IndexOf("XRECORD\n  5\n" + handle + "\n", StringComparison.Ordinal);
                Assert.True(start > 0);
                int end = before.IndexOf("\n  0\n", start, StringComparison.Ordinal);
                string record =
                    "ACDB_FCFOBJECTCONTEXTDATA_CLASS\n  5\n"
                    + handle
                    + "\n330\n"
                    + scales.Handle
                    + "\n100\nAcDbObjectContextData\n 70\n4\n290\n"
                    + isDefault
                    + "\n100\nAcDbAnnotScaleObjectContextData\n340\n"
                    + of
                    + "\n"
                    + place;
                return before.Substring(0, start) + record + before.Substring(end);
            }

            before = Record("*A1", scale1, 1, " 10\n450.0\n 20\n220.0\n 30\n0.0\n 11\n1.0\n 21\n0.0\n 31\n0.0");
            before = Record("*A2", scale50, 0, " 10\n455.5\n 20\n-12.25\n 30\n3.0\n 11\n0.0\n 21\n1.0\n 31\n0.0");

            var stream = new MemoryStream();
            DwgWriter.Write(DxfDatabase.Parse(before), stream, version);

            AssertAllContextRecordsMatch(before, DwgReader.ToDxf(stream.ToArray()), Tol);
            Assert.Equal(
                2,
                before.Split(new[] { "ACDB_FCFOBJECTCONTEXTDATA_CLASS" }, StringSplitOptions.None).Length - 1
            );
        }

        /// <summary>The name (group 300) of the SCALE object of a handle in the text of a DXF.</summary>
        private static string ScaleName(string dxf, string handle)
        {
            DwgAnswerKey.Record record = DwgAnswerKey
                .Parse(Encoding.UTF8.GetBytes(dxf))
                .Single(r => r.Type == "SCALE" && RecordHandle(r) == handle);
            return record.Groups.First(g => g.Key == 300).Value.Trim();
        }

        private static DxfAnnotationScale ScaleOf(DxfDatabase db, string name) =>
            (DxfAnnotationScale)
                db.ObjectContextManager.GetContextCollection(DxfObjectContextManager.AnnotationScales).GetContext(name);

        private static DxfDatabase NewDrawingWithScales(out DxfAnnotationScale scale1, out DxfAnnotationScale scale50)
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            db.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());
            DxfObjectContextCollection scales = db.ObjectContextManager.GetContextCollection(
                DxfObjectContextManager.AnnotationScales
            );

            if (!scales.HasContext("1:1"))
            {
                scales.AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1.0,
                        DrawingUnits = 1.0,
                    }
                );
            }

            if (!scales.HasContext("1:50"))
            {
                scales.AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:50",
                        PaperUnits = 1.0,
                        DrawingUnits = 50.0,
                    }
                );
            }

            scale1 = ScaleOf(db, "1:1");
            scale50 = ScaleOf(db, "1:50");
            db.Cannoscale = "1:1";
            return db;
        }

        private static DxfDBDictionary EnsureAnnotationScalesDictionary(DxfDBObject entity)
        {
            DxfDBDictionary ext = entity.ExtensionDictionary;

            if (ext == null)
            {
                entity.CreateExtensionDictionary();
                ext = entity.ExtensionDictionary;
            }

            if (!ext.Contains("AcDbContextDataManager"))
            {
                ext.SetAt("AcDbContextDataManager", new DxfDBDictionary());
            }

            var manager = (DxfDBDictionary)ext.GetAt("AcDbContextDataManager");

            if (!manager.Contains(DxfObjectContextManager.AnnotationScales))
            {
                manager.SetAt(DxfObjectContextManager.AnnotationScales, new DxfDBDictionary());
            }

            return (DxfDBDictionary)manager.GetAt(DxfObjectContextManager.AnnotationScales);
        }

        private static DxfBlockTableRecord AddDimBlock(DxfDatabase db)
        {
            var block = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            return block;
        }

        private static List<DwgAnswerKey.Record> ContextRecordsOf(
            DxfDatabase db,
            List<DwgAnswerKey.Record> records,
            string entityHandle
        )
        {
            DxfDBObject entity = db.GetObject(entityHandle);
            Assert.NotNull(entity);
            Assert.NotNull(entity.ExtensionDictionary);
            var manager = (DxfDBDictionary)entity.ExtensionDictionary.GetAt("AcDbContextDataManager");
            Assert.NotNull(manager);
            var scales = (DxfDBDictionary)manager.GetAt(DxfObjectContextManager.AnnotationScales);
            Assert.NotNull(scales);

            var result = new List<DwgAnswerKey.Record>();

            foreach (DxfDBDictionaryEntry entry in scales)
            {
                string handle = entry.Value.Handle;
                DwgAnswerKey.Record rec = records.SingleOrDefault(r =>
                    string.Equals(
                        r.Groups.FirstOrDefault(g => g.Key == 5).Value?.Trim(),
                        handle,
                        StringComparison.OrdinalIgnoreCase
                    )
                );
                Assert.NotNull(rec);
                result.Add(rec);
            }

            return result;
        }

        private static string SubclassValue(DwgAnswerKey.Record rec, string subclass, int code, int occurrence = 0)
        {
            string current = null;
            int seen = 0;

            foreach (KeyValuePair<int, string> g in rec.Groups)
            {
                if (g.Key == 100)
                {
                    current = g.Value.Trim();
                    continue;
                }

                if (current == subclass && g.Key == code)
                {
                    if (seen == occurrence)
                    {
                        return g.Value.Trim();
                    }

                    seen++;
                }
            }

            return null;
        }

        private static double SubclassDouble(DwgAnswerKey.Record rec, string subclass, int code, int occurrence = 0)
        {
            string value = SubclassValue(rec, subclass, code, occurrence);
            Assert.NotNull(value);
            return double.Parse(value, CultureInfo.InvariantCulture);
        }

        private static int SubclassInt(DwgAnswerKey.Record rec, string subclass, int code, int occurrence = 0)
        {
            string value = SubclassValue(rec, subclass, code, occurrence);
            Assert.NotNull(value);
            return int.Parse(value, CultureInfo.InvariantCulture);
        }

        private static GeoPoint3 SubclassPoint3(
            DwgAnswerKey.Record rec,
            string subclass,
            int xCode,
            int occurrence = 0
        ) =>
            new GeoPoint3(
                SubclassDouble(rec, subclass, xCode, occurrence),
                SubclassDouble(rec, subclass, xCode + 10, occurrence),
                SubclassDouble(rec, subclass, xCode + 20, occurrence)
            );

        private static GeoPoint2 SubclassPoint2(
            DwgAnswerKey.Record rec,
            string subclass,
            int xCode,
            int occurrence = 0
        ) =>
            new GeoPoint2(
                SubclassDouble(rec, subclass, xCode, occurrence),
                SubclassDouble(rec, subclass, xCode + 10, occurrence)
            );

        private static string ReplaceGroupInRecord(
            string dxf,
            string handle,
            int code,
            string oldValue,
            string newValue
        )
        {
            string[] lines = dxf.Split('\n');
            bool inRecord = false;
            string codeStr = code.ToString(CultureInfo.InvariantCulture);

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string c = lines[i].Trim();
                string v = lines[i + 1].Trim();

                if (c == "0")
                {
                    inRecord = false;
                }
                else if (c == "5" && string.Equals(v, handle, StringComparison.OrdinalIgnoreCase))
                {
                    inRecord = true;
                }
                else if (inRecord && c == codeStr && v == oldValue)
                {
                    lines[i + 1] = newValue;
                    return string.Join("\n", lines);
                }
            }

            Assert.Fail("Group " + code + "=" + oldValue + " not found in record " + handle + ".");
            return dxf;
        }

        private static string AppendContextObjects(
            string dxf,
            string ownerEntityHandle,
            string xdictHandle,
            string mgrHandle,
            string scalesDictHandle,
            string[] entryKeys,
            string[] contextHandles,
            string contextRecordsText
        )
        {
            string tag = "  5\n" + ownerEntityHandle + "\n";
            int at = dxf.IndexOf(tag, StringComparison.Ordinal);
            Assert.True(at >= 0);
            dxf = dxf.Insert(at + tag.Length, "102\n{ACAD_XDICTIONARY\n360\n" + xdictHandle + "\n102\n}\n");

            string entries = string.Empty;

            for (int i = 0; i < entryKeys.Length; i++)
            {
                entries += "  3\n" + entryKeys[i] + "\n350\n" + contextHandles[i] + "\n";
            }

            string added =
                "  0\nDICTIONARY\n  5\n"
                + xdictHandle
                + "\n330\n"
                + ownerEntityHandle
                + "\n100\nAcDbDictionary\n280\n1\n281\n1\n  3\nAcDbContextDataManager\n360\n"
                + mgrHandle
                + "\n"
                + "  0\nDICTIONARY\n  5\n"
                + mgrHandle
                + "\n330\n"
                + xdictHandle
                + "\n100\nAcDbDictionary\n281\n1\n  3\nACDB_ANNOTATIONSCALES\n360\n"
                + scalesDictHandle
                + "\n"
                + "  0\nDICTIONARY\n  5\n"
                + scalesDictHandle
                + "\n330\n"
                + mgrHandle
                + "\n100\nAcDbDictionary\n281\n1\n"
                + entries
                + contextRecordsText;

            int endObjects = dxf.LastIndexOf("  0\nENDSEC\n", StringComparison.Ordinal);
            Assert.True(endObjects >= 0);
            return dxf.Insert(endObjects, added);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void AllFourteenAnnotationScaleContextClasses_RoundTripThroughDwgWithoutLoss(string version)
        {
            DxfDatabase db = NewDrawingWithScales(out DxfAnnotationScale scale1, out DxfAnnotationScale scale50);

            // 1. TEXT
            var text = new DxfDBText
            {
                Position = new GeoPoint3(10, 20, 0),
                Height = 2.5,
                Rotation = 0.0,
                TextString = "TXT_ANNO",
            };
            db.ModelSpace.AppendEntity(text);
            text.Annotative = DxfAnnotativeStates.True;
            text.AddContext(scale50);

            // 2. MTEXT
            var mtext = new DxfMText
            {
                Location = new GeoPoint3(50, 60, 0),
                TextHeight = 2.5,
                Width = 40.0,
                Contents = "MTXT_ANNO",
            };
            db.ModelSpace.AppendEntity(mtext);
            mtext.Annotative = DxfAnnotativeStates.True;
            mtext.AddContext(scale50);

            // 3. ATTDEF (single-line MTextAttributeObjectContextData, 290=0)
            var attdef = new DxfAttributeDefinition
            {
                Position = new GeoPoint3(100, 110, 0),
                Height = 2.5,
                Tag = "TAG1",
                Prompt = "Prompt1",
                TextString = "Default1",
            };
            db.ModelSpace.AppendEntity(attdef);
            attdef.Annotative = DxfAnnotativeStates.True;
            attdef.AddContext(scale50);

            // 4. Annotative BLOCK + INSERT + ATTRIB
            var annoBlock = new DxfBlockTableRecord { Name = "ANNO_BLK" };
            db.BlockTable.Add(annoBlock);
            annoBlock.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            var blkAttDef = new DxfAttributeDefinition
            {
                Position = new GeoPoint3(5, 5, 0),
                Height = 2.5,
                Tag = "ATAG",
                Prompt = "APrompt",
                TextString = "AVAL",
            };
            annoBlock.AppendEntity(blkAttDef);
            annoBlock.Annotative = DxfAnnotativeStates.True;

            var insert = new DxfBlockReference(new GeoPoint3(200, 210, 0), annoBlock) { Rotation = Math.PI / 6.0 };
            db.ModelSpace.AppendEntity(insert);
            var attrib = new DxfAttributeReference
            {
                Position = new GeoPoint3(205, 215, 0),
                Height = 2.5,
                Tag = "ATAG",
                TextString = "AVAL",
            };
            insert.AttributeCollection.AppendAttribute(attrib);
            attrib.AddFirstAttributeContext(scale1);
            insert.AddContext(scale50);
            insert.AddContext(scale1);

            // 5. HATCH (HatchScaleContextData)
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternAngle = Math.PI / 4.0;
            hatch.PatternSpace = 5.0;
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { new GeoPoint2(0, 0), new GeoPoint2(100, 0), new GeoPoint2(100, 80), new GeoPoint2(0, 80) },
                null
            );
            db.ModelSpace.AppendEntity(hatch);
            hatch.Annotative = DxfAnnotativeStates.True;
            hatch.AddContext(scale50);

            // 6. MULTILEADER (MLeaderObjectContextData)
            var mleader = new DxfMLeader
            {
                MText = new DxfMText
                {
                    Contents = "ML_ANNO",
                    Location = new GeoPoint3(320, 310, 0),
                    TextHeight = 2.5,
                },
            };
            db.ModelSpace.AppendEntity(mleader);
            mleader.AddLeaderLine(new GeoPoint3(300, 300, 0));
            mleader.Annotative = DxfAnnotativeStates.True;
            mleader.AddContext(scale50);

            // 7. LEADER (LeaderObjectContextData, added via DXF context records below)
            var leader = new DxfLeader();
            leader.AppendVertex(new GeoPoint3(400, 400, 0));
            leader.AppendVertex(new GeoPoint3(430, 420, 0));
            db.ModelSpace.AppendEntity(leader);

            // 8. Second HATCH for ACDB_HATCHVIEWCONTEXTDATA_CLASS
            var hatchView = new DxfHatch();
            hatchView.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatchView.PatternAngle = Math.PI / 6.0;
            hatchView.PatternSpace = 4.0;
            hatchView.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { new GeoPoint2(500, 0), new GeoPoint2(600, 0), new GeoPoint2(600, 80), new GeoPoint2(500, 80) },
                null
            );
            db.ModelSpace.AppendEntity(hatchView);

            // 9-14. Six DIMENSION types
            DxfDimStyleTableRecord dimStyle = db.DimStyleTable["Standard"];

            DxfBlockTableRecord dAl1 = AddDimBlock(db);
            DxfBlockTableRecord dAl50 = AddDimBlock(db);
            var alDim = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 500, 0),
                new GeoPoint3(100, 500, 0),
                new GeoPoint3(50, 530, 0),
                string.Empty,
                dimStyle
            )
            {
                DimBlock = dAl1,
            };
            db.ModelSpace.AppendEntity(alDim);
            alDim.MakeDimensionAnnotative(scale1);
            alDim.AddDimensionContext(scale50, dAl50, new GeoPoint3(55, 560, 0));

            DxfBlockTableRecord dRa1 = AddDimBlock(db);
            DxfBlockTableRecord dRa50 = AddDimBlock(db);
            var raDim = new DxfRadialDimension(
                new GeoPoint3(200, 500, 0),
                new GeoPoint3(250, 500, 0),
                10.0,
                string.Empty,
                dimStyle
            )
            {
                DimBlock = dRa1,
            };
            db.ModelSpace.AppendEntity(raDim);
            raDim.MakeDimensionAnnotative(scale1);
            raDim.AddDimensionContext(scale50, dRa50, new GeoPoint3(270, 520, 0));

            DxfBlockTableRecord dDm1 = AddDimBlock(db);
            DxfBlockTableRecord dDm50 = AddDimBlock(db);
            var dmDim = new DxfDiametricDimension(
                new GeoPoint3(350, 500, 0),
                new GeoPoint3(450, 500, 0),
                10.0,
                string.Empty,
                dimStyle
            )
            {
                DimBlock = dDm1,
            };
            db.ModelSpace.AppendEntity(dmDim);
            dmDim.MakeDimensionAnnotative(scale1);
            dmDim.AddDimensionContext(scale50, dDm50, new GeoPoint3(465, 525, 0));

            DxfBlockTableRecord dAn1 = AddDimBlock(db);
            DxfBlockTableRecord dAn50 = AddDimBlock(db);
            var anDim = new DxfLineAngularDimension2(
                new GeoPoint3(500, 500, 0),
                new GeoPoint3(600, 500, 0),
                new GeoPoint3(500, 500, 0),
                new GeoPoint3(570, 570, 0),
                new GeoPoint3(560, 525, 0),
                string.Empty,
                dimStyle
            )
            {
                DimBlock = dAn1,
            };
            db.ModelSpace.AppendEntity(anDim);
            anDim.MakeDimensionAnnotative(scale1);
            anDim.AddDimensionContext(scale50, dAn50, new GeoPoint3(580, 540, 0));

            DxfBlockTableRecord dOr1 = AddDimBlock(db);
            DxfBlockTableRecord dOr50 = AddDimBlock(db);
            var orDim = new DxfOrdinateDimension(
                true,
                new GeoPoint3(700, 500, 0),
                new GeoPoint3(700, 560, 0),
                string.Empty,
                dimStyle
            )
            {
                DimBlock = dOr1,
            };
            db.ModelSpace.AppendEntity(orDim);
            orDim.MakeDimensionAnnotative(scale1);
            orDim.AddDimensionContext(scale50, dOr50, new GeoPoint3(705, 590, 0));

            DxfBlockTableRecord dLr1 = AddDimBlock(db);
            DxfBlockTableRecord dLr50 = AddDimBlock(db);
            var lrDim = new DxfRadialDimensionLarge(
                new GeoPoint3(850, 500, 0),
                new GeoPoint3(920, 500, 0),
                new GeoPoint3(870, 510, 0),
                new GeoPoint3(890, 505, 0),
                Math.PI / 4.0,
                string.Empty,
                dimStyle
            )
            {
                DimBlock = dLr1,
            };
            db.ModelSpace.AppendEntity(lrDim);
            lrDim.MakeDimensionAnnotative(scale1);
            lrDim.AddDimensionContext(scale50, dLr50, new GeoPoint3(915, 535, 0));

            // Perturb 1:50 positions on MTEXT and INSERT so per-scale position differs from 1:1 default.
            string dxf = db.ToText().Replace("\r\n", "\n");
            string mtext50Handle = EnsureAnnotationScalesDictionary(mtext).GetAt("*A2").Handle;
            dxf = ReplaceGroupInRecord(dxf, mtext50Handle, 11, "50", "88");
            string insert50Handle = EnsureAnnotationScalesDictionary(insert).GetAt("*A1").Handle;
            dxf = ReplaceGroupInRecord(dxf, insert50Handle, 10, "200", "245");

            // Attach ACDB_LEADEROBJECTCONTEXTDATA_CLASS (1:1 and 1:50 with distinct vertices) to leader.
            string leaderContexts =
                "  0\nACDB_LEADEROBJECTCONTEXTDATA_CLASS\n  5\nF104\n"
                + "102\n{ACAD_REACTORS\n330\nF103\n102\n}\n330\nF103\n"
                + "100\nAcDbObjectContextData\n 70\n4\n290\n1\n"
                + "100\nAcDbAnnotScaleObjectContextData\n340\n"
                + scale1.Handle
                + "\n 70\n2\n 10\n400\n 20\n400\n 30\n0\n 10\n430\n 20\n420\n 30\n0\n"
                + " 11\n1\n 21\n0\n 31\n0\n290\n0\n 12\n1\n 22\n2\n 32\n0\n 13\n3\n 23\n4\n 33\n0\n"
                + "  0\nACDB_LEADEROBJECTCONTEXTDATA_CLASS\n  5\nF105\n"
                + "102\n{ACAD_REACTORS\n330\nF103\n102\n}\n330\nF103\n"
                + "100\nAcDbObjectContextData\n 70\n4\n290\n0\n"
                + "100\nAcDbAnnotScaleObjectContextData\n340\n"
                + scale50.Handle
                + "\n 70\n2\n 10\n400\n 20\n400\n 30\n0\n 10\n485\n 20\n465\n 30\n0\n"
                + " 11\n0\n 21\n1\n 31\n0\n290\n1\n 12\n5\n 22\n6\n 32\n0\n 13\n7\n 23\n8\n 33\n0\n";
            dxf = AppendContextObjects(
                dxf,
                leader.Handle,
                "F101",
                "F102",
                "F103",
                new[] { "*A1", "*A2" },
                new[] { "F104", "F105" },
                leaderContexts
            );

            // Attach ACDB_HATCHVIEWCONTEXTDATA_CLASS (1:1 and 1:50 with dashes, twist angle, flag) to hatchView.
            string hatchViewContexts =
                "  0\nACDB_HATCHVIEWCONTEXTDATA_CLASS\n  5\nF204\n"
                + "102\n{ACAD_REACTORS\n330\nF203\n102\n}\n330\nF203\n"
                + "100\nAcDbObjectContextData\n 70\n4\n290\n1\n"
                + "100\nAcDbAnnotScaleObjectContextData\n340\n"
                + scale1.Handle
                + "\n100\nAcDbHatchObjectContextData\n 78\n1\n 53\n30\n 43\n0\n 44\n0\n 45\n-2\n 46\n3.5\n"
                + " 79\n2\n 49\n10\n 49\n-5\n 40\n1\n 10\n0.8660254037844386\n 20\n0.5\n 30\n0\n 90\n1\n 90\n1\n290\n1\n"
                + "100\nAcDbHatchViewContextData\n330\n0\n 10\n0\n 20\n0\n 30\n1\n 51\n25\n290\n1\n"
                + "  0\nACDB_HATCHVIEWCONTEXTDATA_CLASS\n  5\nF205\n"
                + "102\n{ACAD_REACTORS\n330\nF203\n102\n}\n330\nF203\n"
                + "100\nAcDbObjectContextData\n 70\n4\n290\n0\n"
                + "100\nAcDbAnnotScaleObjectContextData\n340\n"
                + scale50.Handle
                + "\n100\nAcDbHatchObjectContextData\n 78\n1\n 53\n30\n 43\n0\n 44\n0\n 45\n-100\n 46\n175\n"
                + " 79\n2\n 49\n500\n 49\n-250\n 40\n50\n 10\n0.8660254037844386\n 20\n0.5\n 30\n0\n 90\n1\n 90\n1\n290\n1\n"
                + "100\nAcDbHatchViewContextData\n330\n0\n 10\n0\n 20\n0\n 30\n1\n 51\n45\n290\n0\n";
            dxf = AppendContextObjects(
                dxf,
                hatchView.Handle,
                "F201",
                "F202",
                "F203",
                new[] { "*A1", "*A2" },
                new[] { "F204", "F205" },
                hatchViewContexts
            );

            // Round-trip through binary DWG.
            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            byte[] roundTrippedDxf = DwgReader.ToDxf(dwg);
            AssertAllContextRecordsMatch(dxf, roundTrippedDxf, Tol);
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(roundTrippedDxf);
            DxfDatabase again = DxfDatabase.Open(roundTrippedDxf, roundTrippedDxf.Length);

            // Verify every annotative entity kept both 1:1 and 1:50 contexts via GetContexts().
            string[] apiEntities =
            {
                text.Handle,
                mtext.Handle,
                attdef.Handle,
                insert.Handle,
                attrib.Handle,
                hatch.Handle,
                mleader.Handle,
                alDim.Handle,
                raDim.Handle,
                dmDim.Handle,
                anDim.Handle,
                orDim.Handle,
                lrDim.Handle,
            };

            foreach (string handle in apiEntities)
            {
                DxfDBObject read = again.GetObject(handle);
                Assert.NotNull(read);
                string[] names = read.GetContexts()
                    .Select(c => c.Name)
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToArray();
                Assert.Equal(new[] { "1:1", "1:50" }, names);
            }

            // Assert per-scale values for MTEXT.
            List<DwgAnswerKey.Record> mtextCtxs = ContextRecordsOf(again, records, mtext.Handle);
            Assert.Equal(2, mtextCtxs.Count);
            Assert.All(mtextCtxs, r => Assert.Equal("ACDB_MTEXTOBJECTCONTEXTDATA_CLASS", r.Type));
            Assert.Equal(1, SubclassInt(mtextCtxs[0], "AcDbObjectContextData", 290));
            Assert.Equal(0, SubclassInt(mtextCtxs[1], "AcDbObjectContextData", 290));
            Assert.Equal(scale1.Handle, SubclassValue(mtextCtxs[0], "AcDbAnnotScaleObjectContextData", 340));
            Assert.Equal(scale50.Handle, SubclassValue(mtextCtxs[1], "AcDbAnnotScaleObjectContextData", 340));
            Assert.True(
                SubclassPoint3(mtextCtxs[0], "AcDbAnnotScaleObjectContextData", 11)
                    .IsEqualTo(new GeoPoint3(50, 60, 0), Tol)
            );
            Assert.True(
                SubclassPoint3(mtextCtxs[1], "AcDbAnnotScaleObjectContextData", 11)
                    .IsEqualTo(new GeoPoint3(88, 60, 0), Tol)
            );
            Assert.Equal(40.0, SubclassDouble(mtextCtxs[0], "AcDbAnnotScaleObjectContextData", 40), 6);
            Assert.Equal(2000.0, SubclassDouble(mtextCtxs[1], "AcDbAnnotScaleObjectContextData", 40), 6);

            // Assert per-scale values for ATTDEF and ATTRIB (ACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS).
            List<DwgAnswerKey.Record> attdefCtxs = ContextRecordsOf(again, records, attdef.Handle);
            Assert.Equal(2, attdefCtxs.Count);
            Assert.All(attdefCtxs, r => Assert.Equal("ACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS", r.Type));
            Assert.True(
                SubclassPoint2(attdefCtxs[0], "AcDbAnnotScaleObjectContextData", 10)
                    .IsEqualTo(new GeoPoint2(100, 110), Tol)
            );
            Assert.Equal(0, SubclassInt(attdefCtxs[0], "AcDbAnnotScaleObjectContextData", 290));

            List<DwgAnswerKey.Record> attribCtxs = ContextRecordsOf(again, records, attrib.Handle);
            Assert.Equal(2, attribCtxs.Count);
            Assert.All(attribCtxs, r => Assert.Equal("ACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS", r.Type));

            // Assert per-scale values for INSERT (ACDB_BLKREFOBJECTCONTEXTDATA_CLASS).
            // *A1 is 1:50 (default, perturbed to X=245, scale 50), *A2 is 1:1 (X=200, scale 1).
            List<DwgAnswerKey.Record> insCtxs = ContextRecordsOf(again, records, insert.Handle);
            Assert.Equal(2, insCtxs.Count);
            Assert.All(insCtxs, r => Assert.Equal("ACDB_BLKREFOBJECTCONTEXTDATA_CLASS", r.Type));
            Assert.Equal(30.0, SubclassDouble(insCtxs[0], "AcDbAnnotScaleObjectContextData", 50), 6);
            Assert.True(
                SubclassPoint3(insCtxs[0], "AcDbAnnotScaleObjectContextData", 10)
                    .IsEqualTo(new GeoPoint3(245, 210, 0), Tol)
            );
            Assert.True(
                SubclassPoint3(insCtxs[1], "AcDbAnnotScaleObjectContextData", 10)
                    .IsEqualTo(new GeoPoint3(200, 210, 0), Tol)
            );
            Assert.Equal(50.0, SubclassDouble(insCtxs[0], "AcDbAnnotScaleObjectContextData", 41), 6);
            Assert.Equal(1.0, SubclassDouble(insCtxs[1], "AcDbAnnotScaleObjectContextData", 41), 6);

            // Assert per-scale values for HATCH (ACDB_HATCHSCALECONTEXTDATA_CLASS).
            List<DwgAnswerKey.Record> hatchCtxs = ContextRecordsOf(again, records, hatch.Handle);
            Assert.Equal(2, hatchCtxs.Count);
            Assert.All(hatchCtxs, r => Assert.Equal("ACDB_HATCHSCALECONTEXTDATA_CLASS", r.Type));
            Assert.Equal(45.0, SubclassDouble(hatchCtxs[0], "AcDbHatchObjectContextData", 53), 6);
            Assert.Equal(1.0, SubclassDouble(hatchCtxs[0], "AcDbHatchObjectContextData", 40), 6);
            Assert.Equal(50.0, SubclassDouble(hatchCtxs[1], "AcDbHatchObjectContextData", 40), 6);

            // Assert per-scale values for HATCHVIEW (ACDB_HATCHVIEWCONTEXTDATA_CLASS).
            List<DwgAnswerKey.Record> hvCtxs = ContextRecordsOf(again, records, hatchView.Handle);
            Assert.Equal(2, hvCtxs.Count);
            Assert.All(hvCtxs, r => Assert.Equal("ACDB_HATCHVIEWCONTEXTDATA_CLASS", r.Type));
            Assert.Equal(2, SubclassInt(hvCtxs[0], "AcDbHatchObjectContextData", 79));
            Assert.Equal(10.0, SubclassDouble(hvCtxs[0], "AcDbHatchObjectContextData", 49, 0), 6);
            Assert.Equal(-5.0, SubclassDouble(hvCtxs[0], "AcDbHatchObjectContextData", 49, 1), 6);
            Assert.Equal(25.0, SubclassDouble(hvCtxs[0], "AcDbHatchViewContextData", 51), 6);
            Assert.Equal(1, SubclassInt(hvCtxs[0], "AcDbHatchViewContextData", 290));
            Assert.Equal(45.0, SubclassDouble(hvCtxs[1], "AcDbHatchViewContextData", 51), 6);
            Assert.Equal(0, SubclassInt(hvCtxs[1], "AcDbHatchViewContextData", 290));

            // Assert per-scale values for MULTILEADER (ACDB_MLEADEROBJECTCONTEXTDATA_CLASS).
            List<DwgAnswerKey.Record> mlCtxs = ContextRecordsOf(again, records, mleader.Handle);
            Assert.Equal(2, mlCtxs.Count);
            Assert.All(mlCtxs, r => Assert.Equal("ACDB_MLEADEROBJECTCONTEXTDATA_CLASS", r.Type));
            Assert.Equal(1.0, SubclassDouble(mlCtxs[0], "AcDbAnnotScaleObjectContextData", 40, 0), 6);
            Assert.Equal(50.0, SubclassDouble(mlCtxs[1], "AcDbAnnotScaleObjectContextData", 40, 0), 6);
            Assert.Equal("ML_ANNO", SubclassValue(mlCtxs[0], "AcDbAnnotScaleObjectContextData", 304));
            Assert.Equal("ML_ANNO", SubclassValue(mlCtxs[1], "AcDbAnnotScaleObjectContextData", 304));

            // Assert per-scale values for LEADER (ACDB_LEADEROBJECTCONTEXTDATA_CLASS).
            List<DwgAnswerKey.Record> ldrCtxs = ContextRecordsOf(again, records, leader.Handle);
            Assert.Equal(2, ldrCtxs.Count);
            Assert.All(ldrCtxs, r => Assert.Equal("ACDB_LEADEROBJECTCONTEXTDATA_CLASS", r.Type));
            Assert.Equal(2, SubclassInt(ldrCtxs[0], "AcDbAnnotScaleObjectContextData", 70));
            Assert.True(
                SubclassPoint3(ldrCtxs[0], "AcDbAnnotScaleObjectContextData", 10, 1)
                    .IsEqualTo(new GeoPoint3(430, 420, 0), Tol)
            );
            Assert.True(
                SubclassPoint3(ldrCtxs[1], "AcDbAnnotScaleObjectContextData", 10, 1)
                    .IsEqualTo(new GeoPoint3(485, 465, 0), Tol)
            );
            Assert.Equal(1, SubclassInt(ldrCtxs[1], "AcDbAnnotScaleObjectContextData", 290));
            Assert.True(
                SubclassPoint3(ldrCtxs[1], "AcDbAnnotScaleObjectContextData", 12).IsEqualTo(new GeoPoint3(5, 6, 0), Tol)
            );
            Assert.True(
                SubclassPoint3(ldrCtxs[1], "AcDbAnnotScaleObjectContextData", 13).IsEqualTo(new GeoPoint3(7, 8, 0), Tol)
            );

            // Assert all 6 DIMENSION context classes, block names, and per-scale text positions + exact subclass points.
            AssertDimensionContexts(
                again,
                records,
                alDim.Handle,
                "ACDB_ALDIMOBJECTCONTEXTDATA_CLASS",
                "AcDbAlignedDimensionObjectContextData",
                dAl1.Name,
                dAl50.Name,
                new GeoPoint2(55, 560),
                new GeoPoint3(50, 530, 0)
            );
            AssertDimensionContexts(
                again,
                records,
                raDim.Handle,
                "ACDB_RADIMOBJECTCONTEXTDATA_CLASS",
                "AcDbRadialDimensionObjectContextData",
                dRa1.Name,
                dRa50.Name,
                new GeoPoint2(270, 520),
                new GeoPoint3(250, 500, 0)
            );
            AssertDimensionContexts(
                again,
                records,
                dmDim.Handle,
                "ACDB_DMDIMOBJECTCONTEXTDATA_CLASS",
                "AcDbDiametricDimensionObjectContextData",
                dDm1.Name,
                dDm50.Name,
                new GeoPoint2(465, 525),
                new GeoPoint3(350, 500, 0),
                new GeoPoint3(450, 500, 0)
            );
            AssertDimensionContexts(
                again,
                records,
                anDim.Handle,
                "ACDB_ANGDIMOBJECTCONTEXTDATA_CLASS",
                "AcDbAngularDimensionObjectContextData",
                dAn1.Name,
                dAn50.Name,
                new GeoPoint2(580, 540),
                new GeoPoint3(560, 525, 0)
            );
            AssertDimensionContexts(
                again,
                records,
                orDim.Handle,
                "ACDB_ORDDIMOBJECTCONTEXTDATA_CLASS",
                "AcDbOrdinateDimensionObjectContextData",
                dOr1.Name,
                dOr50.Name,
                new GeoPoint2(705, 590),
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(700, 560, 0)
            );

            List<DwgAnswerKey.Record> lrgCtxs = ContextRecordsOf(again, records, lrDim.Handle);
            Assert.Equal(2, lrgCtxs.Count);
            Assert.All(lrgCtxs, r => Assert.Equal("ACDB_RADIMLRGOBJECTCONTEXTDATA_CLASS", r.Type));
            Assert.Equal(dLr1.Name, SubclassValue(lrgCtxs[0], "AcDbDimensionObjectContextData", 2));
            Assert.Equal(dLr50.Name, SubclassValue(lrgCtxs[1], "AcDbDimensionObjectContextData", 2));
            Assert.True(
                SubclassPoint2(lrgCtxs[1], "AcDbDimensionObjectContextData", 10).IsEqualTo(new GeoPoint2(915, 535), Tol)
            );
            Assert.True(
                SubclassPoint3(lrgCtxs[0], "AcDbRadialDimensionObjectContextData", 11)
                    .IsEqualTo(new GeoPoint3(920, 500, 0), Tol)
            );
            Assert.True(
                SubclassPoint3(lrgCtxs[0], "AcDbRadialDimensionLargeObjectContextData", 12)
                    .IsEqualTo(new GeoPoint3(870, 510, 0), Tol)
            );
            Assert.True(
                SubclassPoint3(lrgCtxs[0], "AcDbRadialDimensionLargeObjectContextData", 13)
                    .IsEqualTo(new GeoPoint3(890, 505, 0), Tol)
            );
        }

        private static void AssertDimensionContexts(
            DxfDatabase db,
            List<DwgAnswerKey.Record> records,
            string dimHandle,
            string expectedType,
            string subclassMarker,
            string block1,
            string block50,
            GeoPoint2 expectedPos50,
            params GeoPoint3[] expectedPoints
        )
        {
            List<DwgAnswerKey.Record> ctxs = ContextRecordsOf(db, records, dimHandle);
            Assert.Equal(2, ctxs.Count);
            Assert.All(ctxs, r => Assert.Equal(expectedType, r.Type));
            Assert.Equal(1, SubclassInt(ctxs[0], "AcDbObjectContextData", 290));
            Assert.Equal(0, SubclassInt(ctxs[1], "AcDbObjectContextData", 290));
            Assert.Equal(block1, SubclassValue(ctxs[0], "AcDbDimensionObjectContextData", 2));
            Assert.Equal(block50, SubclassValue(ctxs[1], "AcDbDimensionObjectContextData", 2));
            Assert.True(SubclassPoint2(ctxs[1], "AcDbDimensionObjectContextData", 10).IsEqualTo(expectedPos50, Tol));

            for (int p = 0; p < expectedPoints.Length; p++)
            {
                Assert.True(SubclassPoint3(ctxs[0], subclassMarker, 11 + p).IsEqualTo(expectedPoints[p], Tol));
                Assert.True(SubclassPoint3(ctxs[1], subclassMarker, 11 + p).IsEqualTo(expectedPoints[p], Tol));
            }
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void MTextContextWithStaticAndDynamicColumns_RoundTripsThroughDwg(string version)
        {
            DxfDatabase db = NewDrawingWithScales(out DxfAnnotationScale scale1, out DxfAnnotationScale scale50);
            var mtext = new DxfMText
            {
                Location = new GeoPoint3(10, 20, 0),
                TextHeight = 2.5,
                Width = 100.0,
                Contents = "COL_TEST",
            };
            db.ModelSpace.AppendEntity(mtext);
            mtext.Annotative = DxfAnnotativeStates.True;
            mtext.AddContext(scale50);

            string dxf = db.ToText().Replace("\r\n", "\n");
            string h1 = EnsureAnnotationScalesDictionary(mtext).GetAt("*A1").Handle;
            string h50 = EnsureAnnotationScalesDictionary(mtext).GetAt("*A2").Handle;

            // *A1: dynamic columns with manual heights (71=2, 72=2, 44=100, 45=20, 73=0, 74=1, 46=150, 46=180)
            dxf = ReplaceGroupInRecord(
                dxf,
                h1,
                71,
                "0",
                "2\n 72\n2\n 44\n100\n 45\n20\n 73\n0\n 74\n1\n 46\n150\n 46\n180"
            );
            // *A2: static columns (71=1, 72=3, 44=200, 45=40, 73=1, 74=0)
            dxf = ReplaceGroupInRecord(dxf, h50, 71, "0", "1\n 72\n3\n 44\n200\n 45\n40\n 73\n1\n 74\n0");

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            byte[] outDxf = DwgReader.ToDxf(dwg);
            AssertAllContextRecordsMatch(dxf, outDxf, Tol);
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(outDxf);
            DxfDatabase again = DxfDatabase.Open(outDxf, outDxf.Length);
            List<DwgAnswerKey.Record> ctxs = ContextRecordsOf(again, records, mtext.Handle);

            Assert.Equal(2, SubclassInt(ctxs[0], "AcDbAnnotScaleObjectContextData", 71));
            Assert.Equal(2, SubclassInt(ctxs[0], "AcDbAnnotScaleObjectContextData", 72));
            Assert.Equal(100.0, SubclassDouble(ctxs[0], "AcDbAnnotScaleObjectContextData", 44), 6);
            Assert.Equal(20.0, SubclassDouble(ctxs[0], "AcDbAnnotScaleObjectContextData", 45), 6);
            Assert.Equal(0, SubclassInt(ctxs[0], "AcDbAnnotScaleObjectContextData", 73));
            Assert.Equal(1, SubclassInt(ctxs[0], "AcDbAnnotScaleObjectContextData", 74));
            Assert.Equal(150.0, SubclassDouble(ctxs[0], "AcDbAnnotScaleObjectContextData", 46, 0), 6);
            Assert.Equal(180.0, SubclassDouble(ctxs[0], "AcDbAnnotScaleObjectContextData", 46, 1), 6);

            Assert.Equal(1, SubclassInt(ctxs[1], "AcDbAnnotScaleObjectContextData", 71));
            Assert.Equal(3, SubclassInt(ctxs[1], "AcDbAnnotScaleObjectContextData", 72));
            Assert.Equal(200.0, SubclassDouble(ctxs[1], "AcDbAnnotScaleObjectContextData", 44), 6);
            Assert.Equal(40.0, SubclassDouble(ctxs[1], "AcDbAnnotScaleObjectContextData", 45), 6);
            Assert.Equal(1, SubclassInt(ctxs[1], "AcDbAnnotScaleObjectContextData", 73));
            Assert.Equal(0, SubclassInt(ctxs[1], "AcDbAnnotScaleObjectContextData", 74));
            Assert.Null(SubclassValue(ctxs[1], "AcDbAnnotScaleObjectContextData", 46));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void MultilineAttributeContextWithEmbeddedMText_RoundTripsThroughDwg(string version)
        {
            DxfDatabase db = NewDrawingWithScales(out DxfAnnotationScale scale1, out DxfAnnotationScale scale50);
            var attdef = new DxfAttributeDefinition
            {
                Position = new GeoPoint3(1800, 697.5, 0),
                Height = 2.5,
                Tag = "MTAG",
                Prompt = "MPrompt",
                TextString = "Line1",
            };
            db.ModelSpace.AppendEntity(attdef);

            string dxf = db.ToText().Replace("\r\n", "\n");
            string contexts =
                "  0\nACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS\n  5\nF304\n"
                + "102\n{ACAD_REACTORS\n330\nF303\n102\n}\n330\nF303\n"
                + "100\nAcDbObjectContextData\n 70\n4\n290\n1\n"
                + "100\nAcDbAnnotScaleObjectContextData\n340\n"
                + scale1.Handle
                + "\n 70\n0\n 50\n15\n 10\n1800\n 20\n697.5\n 11\n1800\n 21\n700\n290\n1\n"
                + "101\nEmbedded Object\n"
                + "100\nAcDbObjectContextData\n 70\n4\n290\n1\n"
                + "100\nAcDbAnnotScaleObjectContextData\n340\n"
                + scale1.Handle
                + "\n 70\n1\n 10\n1\n 20\n0\n 30\n0\n 11\n1800\n 21\n700\n 31\n0\n 40\n80\n 41\n0\n 42\n50\n 43\n12\n 71\n0\n";
            dxf = AppendContextObjects(
                dxf,
                attdef.Handle,
                "F301",
                "F302",
                "F303",
                new[] { "*A1" },
                new[] { "F304" },
                contexts
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            byte[] outDxf = DwgReader.ToDxf(dwg);
            AssertAllContextRecordsMatch(dxf, outDxf, Tol);
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(outDxf);
            DwgAnswerKey.Record rec = Assert.Single(records, r =>
                r.Type == "ACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS"
            );
            Assert.Equal(1, SubclassInt(rec, "AcDbAnnotScaleObjectContextData", 290));
            int embeddedIdx = rec.Groups.FindIndex(g => g.Key == 101 && g.Value.Trim() == "Embedded Object");
            Assert.True(embeddedIdx > 0);
            List<KeyValuePair<int, string>> emb = rec.Groups.GetRange(
                embeddedIdx + 1,
                rec.Groups.Count - embeddedIdx - 1
            );
            Assert.Contains(emb, g => g.Key == 340 && g.Value.Trim() == scale1.Handle);
            Assert.Contains(emb, g =>
                g.Key == 40 && Math.Abs(double.Parse(g.Value.Trim(), CultureInfo.InvariantCulture) - 80.0) < 1e-6
            );
            Assert.Contains(emb, g =>
                g.Key == 42 && Math.Abs(double.Parse(g.Value.Trim(), CultureInfo.InvariantCulture) - 50.0) < 1e-6
            );
        }

        // A hatch of several loops holds a type and a flag for each at every scale: the DWG reader once read the first alone, and
        // AutoCAD discarded the DXF saved of the drawing ("Premature end of object").
        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void TheContextOfAHatchOfThreeLoops_KeepsEveryLoopThroughDwg(string version)
        {
            DxfDatabase db = NewDrawingWithScales(out DxfAnnotationScale scale1, out _);
            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.UserDefined, "_USER");
            hatch.PatternSpace = 5.0;

            foreach (double x in new[] { 0.0, 200.0, 400.0 })
            {
                hatch.AppendLoop(
                    DxfHatchLoopTypes.External,
                    new[] { new GeoPoint2(x, 0), new GeoPoint2(x + 100, 0), new GeoPoint2(x + 100, 80) },
                    null
                );
            }

            db.ModelSpace.AppendEntity(hatch);
            string contexts =
                "  0\nACDB_HATCHSCALECONTEXTDATA_CLASS\n  5\nF404\n"
                + "102\n{ACAD_REACTORS\n330\nF403\n102\n}\n330\nF403\n"
                + "100\nAcDbObjectContextData\n 70\n4\n290\n1\n"
                + "100\nAcDbAnnotScaleObjectContextData\n340\n"
                + scale1.Handle
                + "\n100\nAcDbHatchObjectContextData\n 78\n0\n 40\n1\n 10\n0\n 20\n0\n 30\n0\n"
                + " 90\n3\n 90\n5\n290\n1\n 90\n20\n290\n1\n 90\n20\n290\n1\n";
            string dxf = AppendContextObjects(
                db.ToText().Replace("\r\n", "\n"),
                hatch.Handle,
                "F401",
                "F402",
                "F403",
                new[] { "*A1" },
                new[] { "F404" },
                contexts
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            byte[] outDxf = DwgReader.ToDxf(dwg);
            AssertAllContextRecordsMatch(dxf, outDxf, Tol);
            DwgAnswerKey.Record rec = Assert.Single(DwgAnswerKey.Parse(outDxf), r =>
                r.Type == "ACDB_HATCHSCALECONTEXTDATA_CLASS"
            );
            Assert.Equal(4, rec.Groups.Count(g => g.Key == 90));
            Assert.Equal(3, rec.Groups.Count(g => g.Key == 290 && g.Value.Trim() == "1") - 1);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void DimensionContextFlagsAndRotation_RoundTripThroughDwg(string version)
        {
            DxfDatabase db = NewDrawingWithScales(out DxfAnnotationScale scale1, out _);
            DxfBlockTableRecord dimBlock = AddDimBlock(db);
            var dim = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(50, 30, 0),
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = dimBlock,
                TextRotation = 0.5,
            };
            db.ModelSpace.AppendEntity(dim);
            dim.MakeDimensionAnnotative(scale1);

            string dxf = db.ToText().Replace("\r\n", "\n");
            string ctxHandle = EnsureAnnotationScalesDictionary(dim).GetAt("*A1").Handle;
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 293, "0", "1");
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 298, "0", "1");
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 291, "0", "1");
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 70, "0", "1");
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 292, "0", "1");
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 71, "0", "1");
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 280, "0", "4");
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 295, "0", "1");
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 296, "0", "1");
            dxf = ReplaceGroupInRecord(dxf, ctxHandle, 297, "0", "1");

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            byte[] outDxf = DwgReader.ToDxf(dwg);
            AssertAllContextRecordsMatch(dxf, outDxf, Tol);
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(outDxf);
            DwgAnswerKey.Record rec = Assert.Single(records, r => r.Type == "ACDB_ALDIMOBJECTCONTEXTDATA_CLASS");
            Assert.Equal(1, SubclassInt(rec, "AcDbDimensionObjectContextData", 293));
            Assert.Equal(0.5, SubclassDouble(rec, "AcDbDimensionObjectContextData", 140), 6);
            Assert.Equal(1, SubclassInt(rec, "AcDbDimensionObjectContextData", 298));
            Assert.Equal(1, SubclassInt(rec, "AcDbDimensionObjectContextData", 291));
            Assert.Equal(1, SubclassInt(rec, "AcDbDimensionObjectContextData", 70));
            Assert.Equal(1, SubclassInt(rec, "AcDbDimensionObjectContextData", 292));
            Assert.Equal(1, SubclassInt(rec, "AcDbDimensionObjectContextData", 71));
            Assert.Equal(4, SubclassInt(rec, "AcDbDimensionObjectContextData", 280));
            Assert.Equal(1, SubclassInt(rec, "AcDbDimensionObjectContextData", 295));
            Assert.Equal(1, SubclassInt(rec, "AcDbDimensionObjectContextData", 296));
            Assert.Equal(1, SubclassInt(rec, "AcDbDimensionObjectContextData", 297));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void LeaderContextWith260Vertices_RoundTripsThroughDwg(string version)
        {
            DxfDatabase db = NewDrawingWithScales(out DxfAnnotationScale scale1, out _);
            var leader = new DxfLeader();
            leader.AppendVertex(new GeoPoint3(0, 0, 0));
            leader.AppendVertex(new GeoPoint3(10, 10, 0));
            db.ModelSpace.AppendEntity(leader);

            string dxf = db.ToText().Replace("\r\n", "\n");
            var verts = new System.Text.StringBuilder();

            for (int i = 0; i < 260; i++)
            {
                verts.Append(" 10\n").Append(i.ToString(CultureInfo.InvariantCulture)).Append("\n 20\n5\n 30\n0\n");
            }

            string context =
                "  0\nACDB_LEADEROBJECTCONTEXTDATA_CLASS\n  5\nF404\n"
                + "102\n{ACAD_REACTORS\n330\nF403\n102\n}\n330\nF403\n"
                + "100\nAcDbObjectContextData\n 70\n4\n290\n1\n"
                + "100\nAcDbAnnotScaleObjectContextData\n340\n"
                + scale1.Handle
                + "\n 70\n260\n"
                + verts
                + " 11\n1\n 21\n0\n 31\n0\n290\n0\n 12\n0\n 22\n0\n 32\n0\n 13\n0\n 23\n0\n 33\n0\n";
            dxf = AppendContextObjects(
                dxf,
                leader.Handle,
                "F401",
                "F402",
                "F403",
                new[] { "*A1" },
                new[] { "F404" },
                context
            );

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            byte[] outDxf = DwgReader.ToDxf(dwg);
            AssertAllContextRecordsMatch(dxf, outDxf, Tol);
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(outDxf);
            DwgAnswerKey.Record rec = Assert.Single(records, r => r.Type == "ACDB_LEADEROBJECTCONTEXTDATA_CLASS");
            Assert.Equal(260, SubclassInt(rec, "AcDbAnnotScaleObjectContextData", 70));
            Assert.True(
                SubclassPoint3(rec, "AcDbAnnotScaleObjectContextData", 10, 259).IsEqualTo(new GeoPoint3(259, 5, 0), Tol)
            );
        }

        [Fact]
        public void R2018AnnotativeMText_WritesNotAnnotativeBitFalseAndPlainMTextWritesTrue()
        {
            DxfDatabase db = NewDrawingWithScales(out _, out DxfAnnotationScale scale50);

            var annoMText = new DxfMText
            {
                Location = new GeoPoint3(10, 20, 0),
                TextHeight = 2.5,
                Width = 40.0,
                Contents = "ANNO",
            };
            db.ModelSpace.AppendEntity(annoMText);
            annoMText.Annotative = DxfAnnotativeStates.True;
            annoMText.AddContext(scale50);

            var plainMText = new DxfMText
            {
                Location = new GeoPoint3(10, 60, 0),
                TextHeight = 2.5,
                Width = 40.0,
                Contents = "PLAIN",
            };
            db.ModelSpace.AppendEntity(plainMText);

            var turnedOffMText = new DxfMText
            {
                Location = new GeoPoint3(10, 100, 0),
                TextHeight = 2.5,
                Width = 40.0,
                Contents = "OFF",
            };
            db.ModelSpace.AppendEntity(turnedOffMText);
            turnedOffMText.Annotative = DxfAnnotativeStates.True;
            turnedOffMText.Annotative = DxfAnnotativeStates.False;

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), "AC1032", out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            Assert.Equal(false, ReadRawDwgObject(dwg, annoMText.Handle).MTextNotAnnotative);
            Assert.Equal(true, ReadRawDwgObject(dwg, plainMText.Handle).MTextNotAnnotative);
            Assert.Equal(true, ReadRawDwgObject(dwg, turnedOffMText.Handle).MTextNotAnnotative);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void LeaderWithoutHookLine_WritesHookOnXFalseSoContext290StaysZero(string version)
        {
            DxfDatabase db = NewDrawingWithScales(out _, out _);

            var noAnnotationLeader = new DxfLeader();
            noAnnotationLeader.AppendVertex(new GeoPoint3(400, 400, 0));
            noAnnotationLeader.AppendVertex(new GeoPoint3(430, 420, 0));
            db.ModelSpace.AppendEntity(noAnnotationLeader);

            var horizontalWithMText = new DxfLeader();
            horizontalWithMText.AppendVertex(new GeoPoint3(0, 3000, 0));
            horizontalWithMText.AppendVertex(new GeoPoint3(259, 3000, 0));
            db.ModelSpace.AppendEntity(horizontalWithMText);
            var mtext = new DxfMText
            {
                Location = new GeoPoint3(265, 3000, 0),
                TextHeight = 2.5,
                Contents = "L",
            };
            db.ModelSpace.AppendEntity(mtext);
            horizontalWithMText.Annotation = mtext;

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            Assert.Equal(false, ReadRawDwgObject(dwg, noAnnotationLeader.Handle).LeaderHookOnX);
            Assert.Equal(false, ReadRawDwgObject(dwg, horizontalWithMText.Handle).LeaderHookOnX);
        }
    }
}
