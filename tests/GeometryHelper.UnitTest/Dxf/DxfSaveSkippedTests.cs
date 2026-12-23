using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing opened from a DWG saves without the dictionary entries and reactors that point at objects left out of it
    /// (<c>SetSkippedHandles</c>). Each save looked at every record of the file for them, so that one small edit of a drawing
    /// of 200 000 records cost 35 ms of saving for the undo list: the records that can hold such a pointer are found once, and
    /// a save looks at them and at the records edited since.
    /// </summary>
    public class DxfSaveSkippedTests
    {
        private static readonly HashSet<ulong> Skipped = new HashSet<ulong> { 0UL, 0xF001UL, 0xF002UL, 0xF003UL };

        /// <summary>
        /// A drawing of R2007 with four lines (the 100 with a reactor on 0xF001 alone, the 101 with one on 0xF001 and on a
        /// live XRECORD, the 102 with none, the 103 with one on 0xF004, which is not skipped), a line of handle 0xF003 (live,
        /// and skipped), two dictionaries and two XRECORDs, one with a reactor on 0xF002.
        /// </summary>
        private static string Drawing(int extraLines = 0) => DxfSaveLackingFileTests.Whole(DrawingRecords(extraLines));

        private static string DrawingRecords(int extraLines)
        {
            var text = new StringBuilder();
            text.Append("0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1021\n9\n$HANDSEED\n5\nFFFFF\n0\nENDSEC\n");
            text.Append(
                "0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLAYER\n70\n1\n0\nLAYER\n5\n10\n100\nAcDbSymbolTableRecord\n100\nAcDbLayerTableRecord\n2\n0\n70\n0\n62\n7\n6\nCONTINUOUS\n0\nENDTAB\n0\nENDSEC\n"
            );
            text.Append("0\nSECTION\n2\nBLOCKS\n0\nENDSEC\n");
            text.Append("0\nSECTION\n2\nENTITIES\n");
            text.Append(Line("100", "0", "0", "{ACAD_REACTORS\n330\nF001"));
            text.Append(Line("101", "10", "0", "{ACAD_REACTORS\n330\nF001\n330\n1F0"));
            text.Append(Line("102", "20", "0", null));
            text.Append(Line("103", "30", "0", "{ACAD_REACTORS\n330\nF004"));
            text.Append(Line("F003", "40", "0", "{ACAD_REACTORS\n330\nF002\n330\nF001"));

            for (int i = 0; i < extraLines; i++)
            {
                text.Append(
                    Line(
                        (0x200 + i).ToString("X", CultureInfo.InvariantCulture),
                        (i % 500).ToString(CultureInfo.InvariantCulture),
                        (i / 500).ToString(CultureInfo.InvariantCulture),
                        i % 20 == 0 ? "{ACAD_REACTORS\n330\n1F0" : null
                    )
                );
            }

            text.Append("0\nENDSEC\n");
            text.Append("0\nSECTION\n2\nOBJECTS\n");
            text.Append(
                "0\nDICTIONARY\n5\nC\n330\n0\n100\nAcDbDictionary\n281\n1\n3\nONE\n350\n1F0\n3\nSKIP1\n350\nF001\n3\nSKIP2\n350\nF002\n3\nKEEP3\n350\nF003\n3\nZERO\n350\n0\n"
            );
            text.Append(
                "0\nACDBDICTIONARYWDFLT\n5\nD\n102\n{ACAD_REACTORS\n330\nC\n102\n}\n330\nC\n100\nAcDbDictionary\n281\n1\n3\nX\n360\nF001\n3\nY\n360\n1F0\n100\nAcDbDictionaryWithDefault\n340\n1F0\n"
            );
            text.Append(
                "0\nXRECORD\n5\n1F0\n102\n{ACAD_REACTORS\n330\nC\n102\n}\n330\nC\n100\nAcDbXrecord\n280\n1\n1\nlive\n"
            );
            text.Append(
                "0\nXRECORD\n5\n1F1\n102\n{ACAD_REACTORS\n330\nF002\n102\n}\n330\nC\n100\nAcDbXrecord\n280\n1\n1\nreactor on a skipped one\n"
            );
            text.Append("0\nENDSEC\n0\nEOF\n");
            return text.ToString();
        }

        private static string Line(string handle, string x, string y, string reactors) =>
            "0\nLINE\n5\n"
            + handle
            + "\n"
            + (reactors == null ? "" : "102\n" + reactors + "\n102\n}\n")
            + "330\n1F\n100\nAcDbEntity\n8\n0\n100\nAcDbLine\n10\n"
            + x
            + "\n20\n"
            + y
            + "\n30\n0\n11\n"
            + x
            + "\n21\n"
            + y
            + "\n31\n5\n";

        private static string Normal(string text) => text.TrimStart('﻿').Replace("\r\n", "\n");

        /// <summary>What the file was saved as before the records that can hold a pointer were found once: the text of the file with each skipped pointer taken out, written from the text alone.</summary>
        private static string Oracle(string text, HashSet<ulong> skipped)
        {
            string[] lines = Normal(text).Split('\n');
            var codes = new List<int>();
            var records = new List<List<int>>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                codes.Add(int.Parse(lines[i].Trim(), CultureInfo.InvariantCulture));

                if (codes[codes.Count - 1] == 0)
                {
                    records.Add(new List<int>());
                }

                records[records.Count - 1].Add(i / 2);
            }

            // The live handles: the first 5 of each record of TABLES, BLOCKS, ENTITIES and OBJECTS but its ENDTAB.
            var absent = new HashSet<ulong>(skipped.Where(h => h != 0));
            string section = null;
            var inSection = new bool[records.Count];

            for (int r = 0; r < records.Count; r++)
            {
                string type = lines[records[r][0] * 2 + 1];

                if (type == "SECTION")
                {
                    section = lines[records[r][1] * 2 + 1];
                    continue;
                }

                if (type == "ENDSEC")
                {
                    section = null;
                    continue;
                }

                inSection[r] =
                    section == "TABLES" || section == "BLOCKS" || section == "ENTITIES" || section == "OBJECTS";

                if (!inSection[r] || type == "ENDTAB")
                {
                    continue;
                }

                foreach (int g in records[r].Skip(1))
                {
                    if (codes[g] == 5)
                    {
                        absent.Remove(Convert.ToUInt64(lines[g * 2 + 1].Trim(), 16));
                        break;
                    }
                }
            }

            var drop = new bool[codes.Count];
            section = null;

            for (int r = 0; r < records.Count; r++)
            {
                string type = lines[records[r][0] * 2 + 1];

                if (type == "SECTION")
                {
                    section = lines[records[r][1] * 2 + 1];
                    continue;
                }

                if (!inSection[r])
                {
                    continue;
                }

                bool isDictionary = (type == "DICTIONARY" || type == "ACDBDICTIONARYWDFLT") && section == "OBJECTS";
                bool braced = false;
                bool reactors = false;
                bool own = false;
                int name = -1;
                int kept = 0;
                int taken = 0;
                int open = -1;

                foreach (int g in records[r].Skip(1))
                {
                    int code = codes[g];

                    if (code == 1001)
                    {
                        break;
                    }

                    if (code == 102)
                    {
                        string value = lines[g * 2 + 1];

                        if (value.StartsWith("{", StringComparison.Ordinal))
                        {
                            braced = true;
                            reactors = value == "{ACAD_REACTORS";
                            open = g;
                            kept = 0;
                            taken = 0;
                        }
                        else
                        {
                            if (reactors && kept == 0 && taken > 0)
                            {
                                drop[open] = true;
                                drop[g] = true;
                            }

                            braced = false;
                            reactors = false;
                        }

                        continue;
                    }

                    if (braced)
                    {
                        if (reactors && code == 330)
                        {
                            ulong h = Convert.ToUInt64(lines[g * 2 + 1].Trim(), 16);

                            if (h != 0 && absent.Contains(h))
                            {
                                drop[g] = true;
                                taken++;
                            }
                            else
                            {
                                kept++;
                            }
                        }
                        else if (reactors)
                        {
                            kept++;
                        }

                        continue;
                    }

                    if (isDictionary)
                    {
                        if (code == 100)
                        {
                            own = lines[g * 2 + 1] == "AcDbDictionary";
                        }
                        else if (own && code == 3)
                        {
                            name = g;
                        }
                        else if (own && (code == 350 || code == 360))
                        {
                            ulong h = Convert.ToUInt64(lines[g * 2 + 1].Trim(), 16);

                            if (name >= 0 && h != 0 && absent.Contains(h))
                            {
                                drop[name] = true;
                                drop[g] = true;
                            }

                            name = -1;
                        }
                    }
                }
            }

            var result = new StringBuilder();

            for (int g = 0; g < codes.Count; g++)
            {
                if (!drop[g])
                {
                    result.Append(lines[g * 2]).Append('\n').Append(lines[g * 2 + 1]).Append('\n');
                }
            }

            return result.ToString();
        }

        private static string Saved(DxfFile file, HashSet<ulong> skipped)
        {
            using (var stream = new MemoryStream())
            {
                file.SaveWithoutSkipped(stream, skipped);
                return Normal(Encoding.UTF8.GetString(stream.ToArray()));
            }
        }

        private static void AssertSaved(DxfDatabase db, HashSet<ulong> skipped, string step)
        {
            string expected = Oracle(db.File.ToText(), skipped);

            Assert.True(
                expected == Saved(db.File, skipped),
                step + ": the stream is not the text written from the text alone"
            );
            Assert.True(
                expected == Normal(db.File.ToTextWithoutSkipped(skipped)),
                step + ": the text is not the text written from the text alone"
            );
            Assert.True(
                expected == Normal(Encoding.UTF8.GetString(SavedByDatabase(db))),
                step + ": DxfDatabase.Save is not the text written from the text alone"
            );
            Assert.Contains("F001", db.File.ToText(), StringComparison.Ordinal);
        }

        private static byte[] SavedByDatabase(DxfDatabase db)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                return stream.ToArray();
            }
        }

        [Fact]
        public void ADrawingWithSkippedHandles_SavedAfterEachEdit_IsTheDrawingWithTheirPointersLeftOut()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing());
            db.File.SetSkippedHandles(Skipped);

            AssertSaved(db, Skipped, "untouched");
            string untouched = Saved(db.File, Skipped);
            Assert.DoesNotContain("SKIP1", untouched, StringComparison.Ordinal);
            Assert.DoesNotContain("SKIP2", untouched, StringComparison.Ordinal);
            Assert.Contains("KEEP3", untouched, StringComparison.Ordinal);
            Assert.DoesNotContain("F001", untouched, StringComparison.Ordinal);

            var added = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(added);
            AssertSaved(db, Skipped, "a line added");

            DxfLine reacted = db.ModelSpace.OfType<DxfLine>().First(l => l.Handle == "101");
            reacted.Color = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3);
            AssertSaved(db, Skipped, "the line with a reactor on a skipped handle and a live one edited");

            DxfLine bare = db.ModelSpace.OfType<DxfLine>().First(l => l.Handle == "100");
            bare.Color = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 4);
            AssertSaved(db, Skipped, "the line with a reactor on a skipped handle alone edited");

            DxfLine holder = db.ModelSpace.OfType<DxfLine>().First(l => l.Handle == "F003");
            holder.Color = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 5);
            AssertSaved(db, Skipped, "the line that holds a skipped handle edited");
            Assert.Contains("KEEP3", Saved(db.File, Skipped), StringComparison.Ordinal);

            var dictionary = (DxfDBDictionary)db.NamedObjectsDictionary;
            dictionary.SetAt("ADDED", new DxfXrecord { Data = new[] { new DxfTypedValue(1, "x") } });
            AssertSaved(db, Skipped, "a dictionary edited");

            holder.Erase();
            AssertSaved(db, Skipped, "the line that holds a skipped handle erased");
            Assert.DoesNotContain("KEEP3", Saved(db.File, Skipped), StringComparison.Ordinal);

            db.UneraseObjects(new DxfEntity[] { holder });
            AssertSaved(db, Skipped, "the line that holds a skipped handle brought back");
            Assert.Contains("KEEP3", Saved(db.File, Skipped), StringComparison.Ordinal);

            added.Erase();
            AssertSaved(db, Skipped, "the line added erased");

            db.Audit(true);
            AssertSaved(db, Skipped, "audited and fixed");
        }

        [Fact]
        public void ASolidWhoseHistoryWasLeftOut_IsSavedWithNoHistory()
        {
            // A DWG keeps the history of a 3DSOLID (ACSH_HISTORY_CLASS), which the DXF of it lacks: AutoCAD 2021 took a solid
            // that still named it out of its block on EXPLODE and gave nothing, and reads 350 of 0 as it reads its own.
            string text = Drawing();
            string solids = Solid("300", "F001") + Solid("301", "1F0") + Solid("302", "F004") + Solid("303", "0");
            text = text.Replace("2\nENTITIES\n", "2\nENTITIES\n" + solids);
            DxfDatabase db = DxfDatabase.Parse(text);
            db.File.SetSkippedHandles(Skipped);

            AssertHistories(db, "untouched");

            db.ModelSpace.First(e => e.Handle == "300").Color = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 2);
            AssertHistories(db, "after an edit");

            void AssertHistories(DxfDatabase drawing, string step)
            {
                string saved = Normal(Encoding.UTF8.GetString(SavedByDatabase(drawing)));
                Assert.Equal(saved, Saved(drawing.File, Skipped));
                Assert.Equal(saved, Normal(drawing.File.ToTextWithoutSkipped(Skipped)));
                string[] histories = saved
                    .Split(new[] { "100\nAcDb3dSolid\n350\n" }, StringSplitOptions.None)
                    .Skip(1)
                    .Select(part => part.Substring(0, part.IndexOf('\n')))
                    .ToArray();
                Assert.True(
                    histories.SequenceEqual(new[] { "0", "1F0", "F004", "0" }),
                    step + ": " + string.Join(" ", histories)
                );
            }
        }

        private static string Solid(string handle, string history) =>
            "0\n3DSOLID\n5\n"
            + handle
            + "\n330\n1F\n100\nAcDbEntity\n8\n0\n100\nAcDbModelerGeometry\n290\n1\n100\nAcDb3dSolid\n350\n"
            + history
            + "\n";

        [Fact]
        public void SkippedHandlesSetAgain_AreTheOnesTheNextSaveLeavesOut()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing());
            db.File.SetSkippedHandles(Skipped);
            db.ModelSpace.OfType<DxfLine>().First(l => l.Handle == "102").Color = DxfColor.FromColorIndex(
                DxfColorMethod.ByAci,
                2
            );
            AssertSaved(db, Skipped, "the first set");

            var other = new HashSet<ulong> { 0xF001UL };
            db.File.SetSkippedHandles(other);
            AssertSaved(db, other, "the second set");
            string saved = Saved(db.File, other);
            Assert.Contains("SKIP2", saved, StringComparison.Ordinal);
            Assert.DoesNotContain("SKIP1", saved, StringComparison.Ordinal);
        }

        [Fact]
        public void ASkippedHandleANewRecordHolds_IsLive_AndItsPointersStay()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing());
            var skipped = new HashSet<ulong> { 0xF001UL, 0xF002UL };
            db.File.SetSkippedHandles(skipped);
            AssertSaved(db, skipped, "untouched");
            Assert.DoesNotContain("SKIP2", Saved(db.File, skipped), StringComparison.Ordinal);

            // A drawing opened again holds 0xF002 in a record of its own: its dictionary entry stays.
            string text = Drawing().Replace("0\nXRECORD\n5\n1F1\n", "0\nXRECORD\n5\nF002\n");
            DxfDatabase revived = DxfDatabase.Parse(text);
            revived.File.SetSkippedHandles(skipped);
            AssertSaved(revived, skipped, "untouched, 0xF002 held");
            Assert.Contains("SKIP2", Saved(revived.File, skipped), StringComparison.Ordinal);

            revived.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)));
            AssertSaved(revived, skipped, "a line added");
        }

        [Fact]
        public void FiftyEditsOfALargeDrawingWithSkippedHandles_EachSaveTakesUnderOneMillisecond()
        {
            // 300 000 lines, the first save (which finds the records a pointer is taken out of) apart. Only the saves are timed,
            // not the lines added between them: a save walked every record twice and took about 2.7 ms, 0.14 s for the 50, and takes
            // 0.13 ms now. The best of 3 rounds is taken, and the limit leaves room for a machine busy with other work.
            DxfDatabase db = DxfDatabase.Parse(Drawing(300_000));
            db.File.SetSkippedHandles(Skipped);
            db.File.SaveWithoutSkipped(Stream.Null, Skipped);
            double best = double.MaxValue;
            for (int round = 0; round < 3; round++)
            {
                var watch = new System.Diagnostics.Stopwatch();
                for (int i = 0; i < 50; i++)
                {
                    db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, round, 0), new GeoPoint3(i, 5, 0)));
                    watch.Start();
                    db.File.SaveWithoutSkipped(Stream.Null, Skipped);
                    watch.Stop();
                }
                best = Math.Min(best, watch.Elapsed.TotalSeconds);
            }
            Assert.True(best < 0.05, $"50 saves took {best:0.000} s at the best of 3 rounds, the limit being 0.05 s.");
        }
    }
}
