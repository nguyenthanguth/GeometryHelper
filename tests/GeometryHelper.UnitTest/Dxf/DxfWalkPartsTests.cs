using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A file walked in parts on several threads, and what names a removed record found on several threads, give what one
    /// thread gives. The parts are made small here, so that drawings of a few thousand records are walked in many.
    /// </summary>
    public class DxfWalkPartsTests
    {
        private static T With<T>(int partBytes, int findingRecords, Func<T> run)
        {
            int part = DxfFile.WalkPartBytes;
            int finding = DxfFile.FindingRecords;

            try
            {
                DxfFile.WalkPartBytes = partBytes;
                DxfFile.FindingRecords = findingRecords;
                return run();
            }
            finally
            {
                DxfFile.WalkPartBytes = part;
                DxfFile.FindingRecords = finding;
            }
        }

        private static byte[] State(DxfDatabase database)
        {
            using (var stream = new MemoryStream())
            {
                database.SaveState(stream);
                return stream.ToArray();
            }
        }

        private static DxfDatabase Read(byte[] state) => DxfDatabase.OpenState(state, state.Length);

        private static DxfDatabase Drawing(Random random)
        {
            var database = new DxfDatabase("AC1032");
            var blocks = new List<DxfBlockTableRecord>();

            for (int b = 0; b < 6; b++)
            {
                var block = new DxfBlockTableRecord { Name = "B" + b };
                database.BlockTable.Add(block);
                blocks.Add(block);

                for (int i = random.Next(40); i >= 0; i--)
                {
                    block.AppendEntity(new DxfLine(new GeoPoint3(i, b, 0), new GeoPoint3(i, b + 1, 0)));
                }
            }

            foreach (string name in new[] { "walls", "SECTION", "ENDSEC", "1" })
            {
                database.LayerTable.Add(new DxfLayerTableRecord { Name = name });
            }

            for (int i = 0; i < 200; i++)
            {
                DxfEntity entity;

                switch (random.Next(4))
                {
                    case 0:
                        entity = new DxfCircle(new GeoPoint3(i, 0, 0), new GeoVector3(0, 0, 1), 1 + random.Next(9));
                        break;
                    case 1:
                        entity = new DxfDBText
                        {
                            Position = new GeoPoint3(i, 1, 0),
                            TextString = random.Next(2) == 0 ? "SECTION" : "0",
                            Height = 2,
                        };
                        break;
                    case 2:
                        entity = new DxfBlockReference(new GeoPoint3(i, 2, 0), blocks[random.Next(blocks.Count)]);
                        break;
                    default:
                        entity = new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 10, 0));
                        break;
                }

                database.ModelSpace.AppendEntity(entity);
            }

            for (int g = 0; g < 8; g++)
            {
                var record = new DxfXrecord { Data = new List<DxfTypedValue> { new DxfTypedValue(1, "state " + g) } };
                database.NamedObjectsDictionary.SetAt("KEPT" + g, record);
            }

            return database;
        }

        // What a reading says of itself, which the parts must give as the one walk does.
        private static string Told(byte[] bytes)
        {
            try
            {
                DxfDatabase database = Read(bytes);
                var told = new StringBuilder();

                foreach (DxfBlockTableRecord block in database.BlockTable)
                {
                    told.Append(block.Name).Append(':');

                    foreach (DxfEntity entity in block)
                    {
                        told.Append(entity.GetType().Name).Append(' ').Append(entity.Handle).Append(';');
                    }
                }

                foreach (string warning in database.Warnings)
                {
                    told.Append(warning);
                }

                using (var saved = new MemoryStream())
                {
                    database.SaveState(saved);
                    told.Append(Convert.ToBase64String(saved.ToArray()));
                }

                database.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)));
                told.Append(database.ToText());
                return told.ToString();
            }
            catch (FormatException e)
            {
                return e.Message;
            }
        }

        private static void Same(byte[] bytes, int partBytes)
        {
            string one = With(int.MaxValue, int.MaxValue, () => Told(bytes));
            string parts = With(partBytes, int.MaxValue, () => Told(bytes));
            Assert.Equal(one, parts);
        }

        [Fact]
        public void ADrawingIsWalkedInParts()
        {
            byte[] state = State(Drawing(new Random(1)));

            int parts = With(2000, int.MaxValue, () => Read(state).File.WalkedParts);
            int one = With(int.MaxValue, int.MaxValue, () => Read(state).File.WalkedParts);

            Assert.Equal(1, one);
            Assert.True(Environment.ProcessorCount < 2 || parts > 2, parts.ToString());
        }

        [Theory]
        [InlineData(1)]
        [InlineData(700)]
        [InlineData(3000)]
        [InlineData(20000)]
        public void TheWalkInPartsReadsWhatOneWalkReads(int partBytes)
        {
            for (int seed = 0; seed < 12; seed++)
            {
                byte[] state = State(Drawing(new Random(seed)));
                Same(state, partBytes);

                string text = Encoding.UTF8.GetString(state);
                Same(Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n")), partBytes);

                // A first text style other than Standard, which the texts that name none are of.
                Same(Encoding.UTF8.GetBytes(Restyled(text)), partBytes);

                // Cut short, and with a line that is no group code: refused with the same words and line.
                Same(state.Take(state.Length * (seed + 1) / 14).ToArray(), partBytes);
                Same(Encoding.UTF8.GetBytes(Spoiled(text, new Random(seed))), partBytes);

                // A handle given twice, far apart.
                Same(Encoding.UTF8.GetBytes(Twice(text)), partBytes);
            }
        }

        private static string Restyled(string text)
        {
            int table = text.IndexOf("AcDbTextStyleTableRecord", StringComparison.Ordinal);
            int name = text.IndexOf("Standard", table, StringComparison.Ordinal);
            return text.Substring(0, name) + "Other" + text.Substring(name + "Standard".Length);
        }

        private static string Spoiled(string text, Random random)
        {
            int at = text.IndexOf("\n  0", random.Next(text.Length / 2), StringComparison.Ordinal);
            return at < 0 ? text : text.Substring(0, at) + "\nnot a code" + text.Substring(at);
        }

        private static string Twice(string text)
        {
            int first = text.IndexOf("AcDbLine", StringComparison.Ordinal);
            int last = text.LastIndexOf("AcDbLine", StringComparison.Ordinal);
            string Handle(int before, out int at)
            {
                int code = text.LastIndexOf("\n  5", before, StringComparison.Ordinal);
                at = text.IndexOf('\n', code + 1) + 1;
                return text.Substring(at, text.IndexOfAny(new[] { '\r', '\n' }, at) - at);
            }

            string one = Handle(first, out _);
            string other = Handle(last, out int where);
            return text.Substring(0, where) + one + text.Substring(where + other.Length);
        }

        [Fact]
        public void ATokenStopsTheWalkInParts()
        {
            byte[] state = State(Drawing(new Random(2)));

            using (var source = new CancellationTokenSource())
            {
                source.Cancel();

                With(500, int.MaxValue, () =>
                    Assert.ThrowsAny<OperationCanceledException>(() =>
                        DxfDatabase.OpenState(state, state.Length, source.Token)
                    )
                );
            }
        }

        [Fact]
        public void ARecordLargerThanAPart_IsLookedPastOnce()
        {
            DxfDatabase made = Drawing(new Random(4));
            var data = new List<DxfTypedValue>();

            for (int i = 0; i < 100000; i++)
            {
                data.Add(new DxfTypedValue(70, "1"));
            }

            made.NamedObjectsDictionary.SetAt("BIG", new DxfXrecord { Data = data });
            byte[] state = State(made);

            // A part of a thirtieth of the file, so that many of the places to cut at stand in the one record.
            DxfFile file = With(state.Length / 30, int.MaxValue, () => Read(state).File);

            Assert.True(
                Environment.ProcessorCount < 2 || (file.WalkedParts > 1 && file.CutsSought <= file.WalkedParts),
                file.CutsSought + " sought for " + file.WalkedParts + " parts"
            );
        }

        // Removes some records that dictionaries name, some entities and a layer, and gives the state saved.
        private static byte[] Removed(byte[] state, int seed, out int found)
        {
            var random = new Random(seed);
            DxfDatabase database = Read(state);

            foreach (string name in Enumerable.Range(0, 8).Where(_ => random.Next(3) == 0).Select(g => "KEPT" + g))
            {
                database.NamedObjectsDictionary.GetAt(name).Erase();
            }

            foreach (DxfEntity entity in database.ModelSpace.Where(_ => random.Next(20) == 0).ToList())
            {
                entity.Erase();
            }

            string last = "KEPT" + random.Next(8);
            DxfDBObject left = database.NamedObjectsDictionary.Contains(last)
                ? database.NamedObjectsDictionary.GetAt(last)
                : null;
            byte[] first = State(database);

            // A second cleaning, of what is removed after the first.
            left?.Erase();
            byte[] second = State(database);
            found = database.File.FoundNaming;
            return first.Concat(second).ToArray();
        }

        [Fact]
        public void OnAThreadOfLowPriority_WhatNamesARemovedRecordIsFoundOnItsOwn()
        {
            byte[] state = State(Drawing(new Random(3)));
            int found = -1;
            Exception failed = null;

            With(int.MaxValue, 1, () =>
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        Removed(state, 3, out found);
                    }
                    catch (Exception e)
                    {
                        failed = e;
                    }
                })
                {
                    Priority = ThreadPriority.BelowNormal,
                };
                thread.Start();
                thread.Join();
                return 0;
            });

            Assert.Null(failed);
            Assert.Equal(0, found);
        }

        [Fact]
        public void RecordsRemovedWithTheirOwners_TurnToAskingEveryRecordOnce()
        {
            var made = new DxfDatabase("AC1032");

            // Lines whose extension dictionaries go with them, each with a dictionary and a record in it.
            for (int i = 0; i < 100; i++)
            {
                var line = new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 10, 0));
                made.ModelSpace.AppendEntity(line);
                line.CreateExtensionDictionary();
                var child = new DxfDBDictionary();
                line.ExtensionDictionary.SetAt("C", child);
                child.SetAt("R", new DxfXrecord { Data = new List<DxfTypedValue> { new DxfTypedValue(1, "r") } });
            }

            byte[] state = State(made);
            int turned = -1;
            int single = -1;
            byte[] Emptied()
            {
                DxfDatabase database = Read(state);

                foreach (DxfEntity line in database.ModelSpace.Where((_, i) => i % 2 == 0).ToList())
                {
                    line.Erase();
                }

                byte[] saved = State(database);
                turned = database.File.TurnedToAll;
                single = database.File.AskedOneByOne;
                return saved;
            }

            byte[] walked = With(int.MaxValue, int.MaxValue, Emptied);
            byte[] asked = With(int.MaxValue, 1, Emptied);

            Assert.Equal(walked, asked);
            Assert.True(Environment.ProcessorCount < 2 || turned == 1, turned.ToString());

            // Once every record is to be asked they are walked in one run, not one call each: 200 or so name what was
            // removed, where 400 records stand in the OBJECTS section alone.
            Assert.True(single < 200, single.ToString());
        }

        [Fact]
        public void WhatNamesARemovedRecord_IsFoundAsTheWalkFindsIt()
        {
            int foundAtAll = 0;

            for (int seed = 0; seed < 25; seed++)
            {
                byte[] state = State(Drawing(new Random(seed)));
                byte[] walked = With(int.MaxValue, int.MaxValue, () => Removed(state, seed, out _));
                int found = 0;
                byte[] asked = With(int.MaxValue, 1, () => Removed(state, seed, out found));

                Assert.Equal(walked, asked);
                foundAtAll += found;
            }

            Assert.True(Environment.ProcessorCount < 2 || foundAtAll > 0);
        }
    }
}
