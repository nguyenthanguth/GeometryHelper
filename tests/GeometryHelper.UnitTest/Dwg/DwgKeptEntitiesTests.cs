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
    /// Entities of a class the reader does not decode, such as the surfaces: a DWG read and saved as DWG holds them as the
    /// file held them, among the entities of their block, and where they cannot be kept they are named.
    /// </summary>
    public class DwgKeptEntitiesTests
    {
        private const ulong Kept = 0xFFF0;
        private const string Name = "GBSURFACE";

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        public void AnEntityNotRead_IsWrittenAgain_WhereItStoodInItsBlock(string version)
        {
            DxfDatabase database = WithKeptEntity();
            DxfEntity[] lines = database.ModelSpace.ToArray();

            DxfDatabase read = Reopened(database, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            DwgRawObject raw = Assert.Single(read.File.RawObjects);
            Assert.Equal(Name, raw.Name);
            Assert.Equal(Kept, raw.Handle);
            Assert.Equal(database.File.RawObjects[0].Owner, raw.Owner);
            Assert.Equal(database.File.RawObjects[0].Entity.Layer, raw.Entity.Layer);
            Assert.Equal(new[] { Hex(lines[0].Handle), Kept, Hex(lines[1].Handle) }, raw.Entity.Order);
            Assert.Equal(36, raw.DataBits);

            // And once more from what was read.
            DwgRawObject again = Assert.Single(Reopened(read, version, out leftOut).File.RawObjects);
            Assert.Equal(raw.Entity.Order, again.Entity.Order);
            Assert.Equal(raw.Entity.ColourBits, again.Entity.ColourBits);
            Assert.Equal(raw.HandleBits, again.HandleBits);
        }

        [Fact]
        public void TheEntitiesNotRead_AreCountedByClass()
        {
            DxfDatabase read = Reopened(WithKeptEntity(), "AC1032", out _);

            KeyValuePair<string, int> counted = Assert.Single(read.UnreadEntityCounts);

            Assert.Equal(Name, counted.Key);
            Assert.Equal(1, counted.Value);
        }

        [Fact]
        public void TheDataStoreRecordOfAnEntity_IsWrittenAgain()
        {
            DxfDatabase database = WithKeptEntity();
            byte[] sab = Encoding.ASCII.GetBytes("ASM BinaryFile4, a body of no matter");
            database.File.RawObjects[0].Entity.Sab = sab;

            DxfDatabase read = Reopened(database, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            Assert.Equal(sab, Assert.Single(read.File.RawObjects).Entity.Sab);
        }

        [Fact]
        public void ALineErasedBeforeIt_AndOneAddedAfter_LeaveItInItsPlace()
        {
            DxfDatabase database = Reopened(WithKeptEntity(), "AC1032", out _);
            DxfEntity[] lines = database.ModelSpace.ToArray();
            lines[0].Erase();
            var added = new DxfLine(new GeoPoint3(0, 9, 0), new GeoPoint3(9, 9, 0));
            database.ModelSpace.AppendEntity(added);

            DxfDatabase read = Reopened(database, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            Assert.Equal(
                new[] { Kept, Hex(lines[1].Handle), Hex(added.Handle) },
                Assert.Single(read.File.RawObjects).Entity.Order
            );
        }

        [Fact]
        public void ItFollowsItsLayerRenamed_AndGoesToLayer0WhereThatIsPurged()
        {
            DxfDatabase database = Reopened(WithKeptEntity(), "AC1032", out _);
            ulong layer = database.File.RawObjects[0].Entity.Layer;
            database.LayerTable["S"].Name = "T";

            DxfDatabase renamed = Reopened(database, "AC1032", out _);

            Assert.Equal(layer, Assert.Single(renamed.File.RawObjects).Entity.Layer);
            Assert.Equal(layer, Hex(renamed.LayerTable["T"].Handle));

            renamed.File.RemoveTableRecord(
                renamed.File.TableItems("LAYER").Single(item => Hex(item.Handle) == layer),
                "LAYER"
            );

            DxfDatabase purged = Reopened(renamed, "AC1032", out _);

            Assert.Equal(Hex(purged.LayerTable["0"].Handle), Assert.Single(purged.File.RawObjects).Entity.Layer);
        }

        [Fact]
        public void OneOfABlockErased_GoesWithIt_AndIsNotNamed()
        {
            DxfDatabase database = WithKeptEntity();
            database.File.RawObjects[0].Owner = 0xFFE0;

            DxfDatabase read = Reopened(database, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            Assert.Null(read.File.RawObjects);
            Assert.Null(database.UnreadEntities());
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1015")]
        public void AnEntityOfR2018_IsNamedWhereAnEarlierFileCannotHoldIt(string version)
        {
            DxfDatabase read = Reopened(WithKeptEntity(), version, out IDictionary<string, int> leftOut);

            Assert.Equal(1, leftOut[Name]);
            Assert.Null(read.File.RawObjects);
            Assert.Equal(2, read.ModelSpace.Count);
        }

        [Fact]
        public void AnEntityThatCannotBeKept_IsNamedByTheDwgAndTheDxfSaved()
        {
            DxfDatabase database = WithKeptEntity();
            database.File.RawObjects[0].Bytes = null;

            Reopened(database, "AC1032", out IDictionary<string, int> leftOut);
            IReadOnlyList<string> said = database.Save(new MemoryStream(), "AC1032");

            Assert.Equal(1, leftOut[Name]);
            Assert.Contains(Name + " 1", Assert.Single(said));
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        public void ADxfSaved_NamesTheEntityItDoesNotHold(string version)
        {
            DxfDatabase read = Reopened(WithKeptEntity(), "AC1032", out _);
            var saved = new MemoryStream();

            IReadOnlyList<string> said = read.Save(saved, version);

            Assert.Contains(said, sentence => sentence.Contains(Name + " 1"));
            Assert.DoesNotContain(Name + "\r\n  5\r\nFFF0", Encoding.UTF8.GetString(saved.ToArray()));
        }

        [Fact]
        public void AStepOfAnUndoList_ReadBackAndGivenWhatWasNotRead_SavesTheEntityStill()
        {
            DxfDatabase database = Reopened(WithKeptEntity(), "AC1032", out _);
            var state = new MemoryStream();
            database.SaveState(state);
            DxfDatabase back = DxfDatabase.Open(new MemoryStream(state.ToArray()));

            back.CarryUnread(database);
            DxfDatabase read = Reopened(back, "AC1032", out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            Assert.Equal(Kept, Assert.Single(read.File.RawObjects).Handle);
        }

        [Theory]
        [InlineData("AC1032", "AC1032")]
        [InlineData("AC1024", "AC1024")]
        [InlineData("AC1015", "AC1015")]
        public void ItKeepsItsPlace_InTheVersionItWasReadIn(string from, string version)
        {
            DxfDatabase database = WithKeptEntity(int.Parse(from.Substring(2), CultureInfo.InvariantCulture));
            ulong[] lines = database.ModelSpace.Select(line => Hex(line.Handle)).ToArray();

            DxfDatabase read = Reopened(
                Reopened(database, version, out _),
                version,
                out IDictionary<string, int> leftOut
            );

            Assert.Empty(leftOut);
            Assert.Equal(new[] { lines[0], Kept, lines[1] }, Assert.Single(read.File.RawObjects).Entity.Order);
            Assert.Equal(2, read.ModelSpace.Count);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        public void AChangeOfTheDrawOrder_GivesNoTwoEntitiesOneSortHandle(string version)
        {
            DxfDatabase database = Reopened(
                WithKeptEntity(int.Parse(version.Substring(2), CultureInfo.InvariantCulture)),
                version,
                out _
            );
            DxfEntity[] lines = database.ModelSpace.ToArray();
            DxfDrawOrderTable table = database.ModelSpace.CreateDrawOrderTable();

            // As AutoCAD writes it where the kept entity was brought above the second line: the two swap their handles.
            database.File.ReplaceOwn(
                table.Item,
                0,
                new[] { 331, 5 },
                new[]
                {
                    Pair(331, Hex(lines[1].Handle)),
                    Pair(5, Kept),
                    Pair(331, Kept),
                    Pair(5, Hex(lines[1].Handle)),
                },
                new[] { 100, 330, 331, 5 },
                false
            );
            AssertOneSortHandleEach(table, lines);

            table.MoveToTop(new[] { lines[0] });
            AssertOneSortHandleEach(table, lines);
            table.MoveToBottom(new[] { lines[0] });
            table.MoveAbove(new[] { lines[0] }, lines[1]);
            table.MoveToBottom(new[] { lines[1] });
            AssertOneSortHandleEach(table, lines);
            Assert.Equal(new[] { lines[1], lines[0] }, table.GetFullDrawOrder());

            DxfDatabase read = Reopened(database, version, out _);

            AssertOneSortHandleEach(read.ModelSpace.DrawOrderTable, read.ModelSpace.ToArray());
        }

        // AutoCAD copies every entity of the definition into the anonymous block of a reshaped INSERT; one not read cannot
        // be copied or moved here, so it is named.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ADynamicBlockReshapedInANewBlock_NamesTheEntitiesNotReadItIsWithout(bool keeps)
        {
            var database = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Flips" };
            database.BlockTable.Add(block);
            var line = new DxfLine(new GeoPoint3(30, 0, 0), new GeoPoint3(30, 5, 0));
            block.AppendEntity(line);
            block.AddFlipAction(
                block.AddFlipParameter("Over", null, new GeoPoint3(20, 0, 0), new GeoPoint3(40, 0, 0)),
                new DxfEntity[] { line }
            );
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            database.ModelSpace.AppendEntity(insert);

            if (keeps)
            {
                database.File.RawObjects = new List<DwgRawObject>
                {
                    new DwgRawObject
                    {
                        Name = "MESH",
                        Version = 1032,
                        Handle = 0xFFF0,
                        Owner = Hex(block.Handle),
                        Entity = new DwgRawEntity(),
                    },
                };
            }

            var logged = new List<string>();
            GeometryHelperLog.Writer = (level, message, exception) => logged.Add(message);

            try
            {
                insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Over").Value = (short)1;
            }
            finally
            {
                GeometryHelperLog.Writer = null;
            }

            Assert.NotEqual("Flips", insert.Name);
            Assert.Equal(
                keeps ? 1 : 0,
                logged.Count(said =>
                    said == "Entities of the DWG that are not read are not in the reshaped block Flips: MESH 1."
                )
            );
        }

        private static KeyValuePair<int, string> Pair(int code, ulong handle) =>
            new KeyValuePair<int, string>(code, handle.ToString("X", CultureInfo.InvariantCulture));

        // The sort handle of each line and of the kept entity, as the table and their own handles give it: all different.
        private static void AssertOneSortHandleEach(DxfDrawOrderTable table, DxfEntity[] lines)
        {
            var sorts = new Dictionary<ulong, ulong>();
            ulong entity = 0;

            foreach (DxfTypedValue group in table.Item.File.ObjectGroupsOf(table.Item))
            {
                if (group.TypeCode == 331)
                {
                    entity = Hex(group.Value);
                }
                else if (group.TypeCode == 5 && entity != 0)
                {
                    sorts[entity] = Hex(group.Value);
                    entity = 0;
                }
            }

            ulong[] keys = lines
                .Select(line => Hex(line.Handle))
                .Append(Kept)
                .Select(handle => sorts.TryGetValue(handle, out ulong sort) ? sort : handle)
                .ToArray();
            Assert.Equal(keys.Length, keys.Distinct().Count());
        }

        [Fact]
        public void AKeptEntityWithAHandleTooLongToRead_IsOnlyNamed()
        {
            // A DWG of R2000, whose objects stand in it as they are, with an entity of 16 null handles of its class.
            DxfDatabase database = WithKeptEntity(1015);
            DwgRawObject kept = database.File.RawObjects[0];
            var bytes = new byte[32];
            Array.Copy(kept.Bytes, bytes, kept.Bytes.Length);
            kept.Bytes = bytes;
            kept.HandlesAt = 16 * 8;
            kept.HandleBits = 16 * 8;
            byte[] dwg = DwgWriter.ToDwg(database, "AC1015", out _);
            DwgRawObject read = Assert.Single(Opened(dwg).File.RawObjects);
            int at = IndexOf(dwg, read.Bytes);

            // The first of them made a handle of 15 bytes, and the check sum of the object made again.
            for (int bit = read.HandlesAt + 4; bit < read.HandlesAt + 8; bit++)
            {
                dwg[at + (bit / 8)] |= (byte)(0x80 >> (bit % 8));
            }

            int crc = DwgCrc.Of(dwg, at, read.Bytes.Length, DwgCrc.Seed);
            dwg[at + read.Bytes.Length] = (byte)crc;
            dwg[at + read.Bytes.Length + 1] = (byte)(crc >> 8);

            DxfDatabase damaged = Opened(dwg);

            Assert.Null(Assert.Single(damaged.File.RawObjects).Bytes);
            Reopened(damaged, "AC1015", out IDictionary<string, int> leftOut);
            Assert.Equal(1, leftOut[Name]);
        }

        private static DxfDatabase Opened(byte[] dwg)
        {
            using (var stream = new MemoryStream(dwg, false))
            {
                return DwgReader.Open(stream);
            }
        }

        private static int IndexOf(byte[] file, byte[] part)
        {
            for (int i = 0; i + part.Length <= file.Length; i++)
            {
                if (file.Skip(i).Take(part.Length).SequenceEqual(part))
                {
                    return i;
                }
            }

            throw new InvalidOperationException("The object is not in the file.");
        }

        [Fact]
        public void WhatItNames_IsInUse()
        {
            DxfDatabase database = Reopened(WithKeptEntity(), "AC1032", out _);
            DxfLayerTableRecord layer = database.LayerTable["S"];

            Assert.True(layer.IsUsed);
            Assert.Empty(database.Purge(new DxfDBObject[] { layer }));
            Assert.Throws<InvalidOperationException>(() => layer.Erase());
        }

        [Fact]
        public void WhatOnlyAnEntityOfAnErasedBlockNames_IsNotInUse()
        {
            DxfDatabase database = WithKeptEntity();
            database.File.RawObjects = new List<DwgRawObject> { database.File.RawObjects[0] };
            database.File.RawObjects[0].Owner = 0xFFE0;

            Assert.False(database.LayerTable["S"].IsUsed);
            Assert.Single(database.Purge(new DxfDBObject[] { database.LayerTable["S"] }));
        }

        [Fact]
        public void ADrawingWithNoHandles_HasNothingToSayOfACopy()
        {
            DxfDatabase database = DxfDatabase.Parse(
                "0\nSECTION\n2\nBLOCKS\n0\nBLOCK\n8\n0\n2\nB\n70\n0\n10\n0\n20\n0\n0\nENDBLK\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n"
            );

            Assert.Null(database.BlockTable["B"].Handle);
            Assert.Null(database.UnreadEntitiesNotCopied(new[] { database.BlockTable["B"] }));
            Assert.Equal(0, database.UnreadEntityCount(database.BlockTable["B"]));
        }

        [Fact]
        public void ANewDefinitionDropsIt_AndTheStateKeptBeforeHoldsItStill()
        {
            DxfDatabase database = Reopened(WithKeptEntity(), "AC1032", out _);
            object before = database.UnreadState;

            database.DropUnreadOf(database.ModelSpace);

            Assert.Null(database.UnreadEntities());
            Assert.Equal(0, database.UnreadEntityCount(database.ModelSpace));
            database.UnreadState = before;
            Assert.Equal(1, database.UnreadEntityCount(database.ModelSpace));
        }

        [Fact]
        public void ALayerDeletedTakesIt_AndALayerMergedMovesIt()
        {
            DxfDatabase database = Reopened(WithKeptEntity(), "AC1032", out _);
            object before = database.UnreadState;

            database.MoveUnreadToLayer("S", "0");

            Assert.False(database.LayerTable["S"].IsUsed);
            database.UnreadState = before;
            Assert.True(database.LayerTable["S"].IsUsed);
            database.DropUnreadOnLayer("S");
            Assert.False(database.LayerTable["S"].IsUsed);
            Assert.Equal(0, database.UnreadEntityCount(database.ModelSpace));
        }

        [Fact]
        public void AGroupWrittenToDxf_NamesNoEntityThatIsNotInTheFile()
        {
            DxfDatabase database = Reopened(WithKeptEntity(), "AC1032", out _);
            DxfEntity line = database.ModelSpace.First();
            var group = new DxfGroup();
            database.GroupDictionary.SetAt("G", group);
            group.Append(line);

            // The group as a DWG read one gives it: a member that is an entity not read.
            string named = "\n340\n" + line.Handle + "\n";
            string text = database.ToText().Replace("\r\n", "\n");
            Assert.Contains(named, text);
            DxfDatabase back = DxfDatabase.Parse(text.Replace(named, named + "340\nFFF0\n"));
            back.CarryUnread(database);
            var saved = new MemoryStream();

            back.Save(saved);

            string written = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n");
            Assert.DoesNotContain("\n340\nFFF0\n", written);
            Assert.Contains("340\n" + line.Handle + "\n", written);
        }

        [Fact]
        public void TheDrawOrderGivenBack_ChangesNothing_AndEachKeptFollowsTheLineItFollowed()
        {
            DxfDatabase database = Reopened(WithKeptEntity(), "AC1032", out _);
            DxfEntity[] lines = database.ModelSpace.ToArray();
            DxfDrawOrderTable table = database.ModelSpace.CreateDrawOrderTable();

            // The kept entity, with no sort handle of its own, is drawn by its handle, over both lines; the first line brought
            // to the front leaves it following the second.
            table.MoveToTop(new[] { lines[0] });
            ulong[] before = { Hex(lines[1].Handle), Kept, Hex(lines[0].Handle) };
            Assert.Equal(before, Drawn(table));

            table.SetFullDrawOrder(table.GetFullDrawOrder());
            Assert.Equal(before, Drawn(table));

            table.SetFullDrawOrder(new[] { lines[0], lines[1] });
            Assert.Equal(new[] { Hex(lines[0].Handle), Hex(lines[1].Handle), Kept }, Drawn(table));
        }

        [Fact]
        public void ErasingManyBlocks_OfADrawingThatKeepsSomething_WalksItOnce()
        {
            DxfDatabase database = WithKeptEntity();

            for (int i = 0; i < 20000; i++)
            {
                database.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 5, 0)));
            }

            var blocks = new List<DxfBlockTableRecord>();

            for (int i = 0; i < 2000; i++)
            {
                var block = new DxfBlockTableRecord { Name = "B" + i.ToString(CultureInfo.InvariantCulture) };
                database.BlockTable.Add(block);
                blocks.Add(block);
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();

            foreach (DxfBlockTableRecord block in blocks)
            {
                block.Erase();
            }

            // A tenth of a second; with the whole drawing walked for each block, twenty.
            Assert.True(watch.Elapsed.TotalSeconds < 8.0, watch.Elapsed.ToString());
        }

        [Fact]
        public void WhatAnExplodeWouldLose_IsCountedByName()
        {
            DxfDatabase database = Reopened(WithKeptEntity(), "AC1032", out _);
            var part = new DxfBlockTableRecord { Name = "PART", Origin = new GeoPoint3(0, 0, 0) };
            database.BlockTable.Add(part);
            part.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(9, 0, 0)));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), part);
            database.ModelSpace.AppendEntity(insert);

            Assert.Empty(insert.LostByExplode());

            // The kept entity put among those of the block.
            DwgRawObject raw = database.File.RawObjects[0].OwnedBy(Hex(part.Handle));
            database.File.RawObjects = new List<DwgRawObject> { raw };

            KeyValuePair<string, int> lost = Assert.Single(insert.LostByExplode());
            Assert.Equal(Name, lost.Key);
            Assert.Equal(1, lost.Value);
        }

        [Theory]
        [InlineData(1.0, 1.0, 0.0)]
        [InlineData(2.0, 1.0, 30.0)]
        public void ASolidInTheBlock_IsLostByExploding(double x, double y, double degrees)
        {
            DxfDatabase database = DxfDatabase.Parse(
                "0\nSECTION\n2\nBLOCKS\n0\nBLOCK\n8\n0\n2\nB\n70\n0\n10\n0\n20\n0\n"
                    + "0\n3DSOLID\n8\n0\n100\nAcDbModelerGeometry\n70\n1\n"
                    + "0\nLINE\n8\n0\n10\n0\n20\n0\n11\n9\n21\n0\n"
                    + "0\nTEXT\n8\n0\n10\n0\n20\n0\n40\n2.5\n1\n\n"
                    + "0\nENDBLK\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nINSERT\n8\n0\n2\nB\n10\n0\n20\n0\n0\nENDSEC\n0\nEOF\n"
            );
            DxfBlockReference insert = database.ModelSpace.OfType<DxfBlockReference>().Single();
            insert.ScaleFactors = new GeoVector3(x, y, 1.0);
            insert.Rotation = degrees * Math.PI / 180.0;

            KeyValuePair<string, int> lost = Assert.Single(insert.LostByExplode());

            Assert.Equal("3DSOLID", lost.Key);
            Assert.Equal(1, lost.Value);
        }

        [Theory]
        [InlineData("CAMERA", 1.0, 0.0)]
        [InlineData("MESH", 2.0, 0.0)]
        [InlineData("LIGHT", 1.0, 30.0)]
        [InlineData("SECTIONOBJECT", 2.0, 0.0)]
        [InlineData("MLINE", 2.0, 0.0)]
        [InlineData("OLE2FRAME", 1.0, 30.0)]
        public void WhatCannotBePlaced_IsLostByExploding_AndNothingElse(string type, double x, double degrees)
        {
            // Beside it an empty TEXT, which makes nothing and has nothing to lose.
            DxfDatabase database = DxfDatabase.Parse(
                "0\nSECTION\n2\nBLOCKS\n0\nBLOCK\n8\n0\n2\nB\n70\n0\n10\n0\n20\n0\n0\n"
                    + type
                    + "\n8\n0\n"
                    + (
                        // An MLINE of a style the drawing has not, and an OLE2FRAME 10 by 5.
                        type == "MLINE"
                            ? "100\nAcDbMline\n2\nNOSTYLE\n40\n1\n72\n2\n73\n2\n10\n0\n20\n0\n30\n0\n11\n0\n21\n0\n31\n0\n12\n1\n22\n0\n32\n0\n13\n0\n23\n1\n33\n0\n11\n9\n21\n0\n31\n0\n12\n1\n22\n0\n32\n0\n13\n0\n23\n1\n33\n0\n"
                        : type == "OLE2FRAME" ? "100\nAcDbOle2Frame\n70\n2\n10\n0\n20\n5\n30\n0\n11\n10\n21\n0\n31\n0\n"
                        : string.Empty
                    )
                    + "0\nTEXT\n8\n0\n10\n0\n20\n0\n40\n2.5\n1\n\n"
                    + "0\nENDBLK\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nINSERT\n8\n0\n2\nB\n10\n0\n20\n0\n0\nENDSEC\n0\nEOF\n"
            );
            DxfBlockReference insert = database.ModelSpace.OfType<DxfBlockReference>().Single();
            insert.ScaleFactors = new GeoVector3(x, 1.0, 1.0);
            insert.Rotation = degrees * Math.PI / 180.0;

            KeyValuePair<string, int> lost = Assert.Single(insert.LostByExplode());

            Assert.Equal(type, lost.Key);
            Assert.Equal(1, lost.Value);
        }

        [Fact]
        public void AMultileaderScaledMoreOneWayThanAnother_IsLostByExploding()
        {
            var database = new DxfDatabase("AC1032");
            database.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            database.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());
            var block = new DxfBlockTableRecord { Name = "B" };
            database.BlockTable.Add(block);
            block.AppendEntity(new DxfMLeader());
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            database.ModelSpace.AppendEntity(insert);
            Assert.Empty(insert.LostByExplode());

            insert.ScaleFactors = new GeoVector3(2.0, 1.0, 1.0);

            Assert.Equal("MULTILEADER", Assert.Single(insert.LostByExplode()).Key);
        }

        private static ulong[] Drawn(DxfDrawOrderTable table) => table.DrawnHandles().Select(Hex).ToArray();

        private static ulong Hex(string handle) =>
            ulong.Parse(handle, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        private static DxfDatabase Reopened(DxfDatabase database, string version, out IDictionary<string, int> leftOut)
        {
            byte[] dwg = DwgWriter.ToDwg(database, version, out leftOut);

            using (var stream = new MemoryStream(dwg, false))
            {
                return DwgReader.Open(stream);
            }
        }

        // A new drawing with a layer S and two lines in model space, and between them an entity of a class not read, on S,
        // in the colour ByLayer, with 36 bits of data, 32 of texts and one handle.
        private static DxfDatabase WithKeptEntity(int version = 1032)
        {
            var blank = new DxfDatabase("AC" + version.ToString(CultureInfo.InvariantCulture));
            blank.LayerTable.Add(new DxfLayerTableRecord { Name = "S" });
            blank.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(9, 0, 0)));
            blank.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 5, 0), new GeoPoint3(9, 5, 0)));
            string[] lines = blank.ToText().Replace("\r\n", "\n").Split('\n');
            var text = new List<string>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                text.Add(lines[i]);
                text.Add(lines[i + 1]);

                if (lines[i].Trim() == "2" && lines[i + 1].Trim() == "CLASSES")
                {
                    text.AddRange(new[] { "0", "CLASS", "1", Name, "2", "GbSurface", "3", "ObjectDBX Classes" });
                    text.AddRange(new[] { "90", "0", "91", "1", "280", "0", "281", "1" });
                }
            }

            DxfDatabase database = DxfDatabase.Parse(string.Join("\r\n", text) + "\r\n");
            ulong[] handles = database.ModelSpace.Select(line => Hex(line.Handle)).ToArray();
            ulong model = Hex(database.ModelSpace.Handle);

            database.File.RawObjects = new List<DwgRawObject>
            {
                new DwgRawObject
                {
                    Name = Name,
                    Version = version,
                    Handle = Kept,
                    Owner = model,
                    Bytes = new byte[] { 0xA5, 0x3C, 0x0F, 0x91, 0xB0, 0x12, 0x34, 0x56, 0x78, 0, 0x41, 0x0C, 0xC0 },
                    DataAt = 0,
                    DataBits = 36,
                    StringsAt = 40,
                    StringBits = 32,
                    HandlesAt = 80,
                    HandleBits = 16,
                    Entity = new DwgRawEntity
                    {
                        Order = new[] { handles[0], Kept, handles[1] },
                        ColourAt = 96,
                        ColourBits = 2,
                        Layer = Hex(database.LayerTable["S"].Handle),
                        LinetypeScale = 1.0,
                        LineWeight = 29,
                    },
                },
            };

            return database;
        }
    }
}
