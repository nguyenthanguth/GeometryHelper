using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A frame and a mask of an MTEXT taken from a drawing of one version into one of another, by every way there is, each in the
    /// form AutoCAD 2021 keeps them in that version (ghbg1: AutoCAD discards a drawing that holds another).
    /// </summary>
    public sealed class DxfMTextFrameFormTests
    {
        private static readonly string[] Versions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };
        private static readonly string[] Kinds = { "frame", "mask", "both" };

        public static IEnumerable<object[]> Pairs() =>
            from source in Versions
            from target in Versions
            select new object[] { source, target };

        [Theory]
        [MemberData(nameof(Pairs))]
        public void SavedInAnotherVersion_HoldsTheFormOfThatVersion(string source, string target)
        {
            var wrong = new List<string>();

            foreach (string kind in Kinds)
            {
                Check(wrong, Source(source, kind), source, target, kind, "save");
            }

            Assert.Empty(wrong);
        }

        [Theory]
        [MemberData(nameof(Pairs))]
        public void ClonedIntoADrawingOfAnotherVersion_HasTheFormOfThatVersion(string source, string target)
        {
            var wrong = new List<string>();

            foreach (string kind in Kinds)
            {
                DxfDatabase from = Source(source, kind);
                var to = new DxfDatabase(target);
                from.WblockCloneObjects(from.ModelSpace.ToList(), to.ModelSpace);
                Check(wrong, to, source, target, kind, "wblock");
            }

            Assert.Empty(wrong);
        }

        [Theory]
        [MemberData(nameof(Pairs))]
        public void InsertedIntoADrawingOfAnotherVersion_HasTheFormOfThatVersion(string source, string target)
        {
            var wrong = new List<string>();

            foreach (string kind in Kinds)
            {
                var to = new DxfDatabase(target);
                to.Insert(GeoTransform3.Identity, Source(source, kind), false);
                Check(wrong, to, source, target, kind, "insert");
            }

            Assert.Empty(wrong);
        }

        [Theory]
        [MemberData(nameof(Pairs))]
        public void BoundIntoADrawingOfAnotherVersion_HasTheFormOfThatVersion(string source, string target)
        {
            var wrong = new List<string>();

            foreach (string kind in Kinds)
            {
                var to = new DxfDatabase(target);
                DxfBlockTableRecord reference = to.AttachXref("x.dxf", "x");
                to.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, reference));
                to.BindXref(reference, Source(source, kind), false);
                Check(wrong, to, source, target, kind, "bind");
            }

            Assert.Empty(wrong);
        }

        [Theory]
        [MemberData(nameof(Pairs))]
        public void ACopyAppendedToADrawingOfAnotherVersion_HasTheFormOfThatVersion(string source, string target)
        {
            var wrong = new List<string>();

            foreach (string kind in Kinds)
            {
                DxfDatabase from = Source(source, kind);
                var to = new DxfDatabase(target);
                to.ModelSpace.AppendEntity(from.ModelSpace.OfType<DxfMText>().Single().Clone());
                Check(wrong, to, source, target, kind, "append", onlyMText: true);
            }

            Assert.Empty(wrong);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void MadeInCodeAndAppended_HasTheFormOfTheDrawing(string target)
        {
            var wrong = new List<string>();

            foreach (string kind in Kinds)
            {
                var to = new DxfDatabase(target);
                to.ModelSpace.AppendEntity(Text(kind));
                Check(wrong, to, "AC1032", target, kind, "new", onlyMText: true);
            }

            Assert.Empty(wrong);
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1027")]
        public void AFrameOfAnOlderDwg_StandsThroughTwoAndThreeSaves(string source)
        {
            DxfDatabase db = FromDwg(Source(source, "frame"), source);
            DxfDatabase second = FromDwg(db, "AC1032");
            DxfDatabase third = FromDwg(second, "AC1032");

            foreach (DxfDatabase read in new[] { second, third })
            {
                var wrong = new List<string>();
                Check(wrong, read, source, "AC1032", "frame", "dwg");
                Assert.Empty(wrong);
            }
        }

        [Theory]
        [InlineData("scale")]
        [InlineData("colour")]
        [InlineData("transparency")]
        public void AScaleColourOrTransparency_TurnsTheMaskOn(string set)
        {
            foreach (bool framed in new[] { false, true })
            {
                var db = new DxfDatabase("AC1032");
                var text = new DxfMText { Contents = "abc", TextHeight = 2.5 };
                db.ModelSpace.AppendEntity(text);
                text.ShowBorders = framed;

                if (set == "scale")
                {
                    text.BackgroundScaleFactor = 2.0;
                }
                else if (set == "colour")
                {
                    text.BackgroundFillColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3);
                }
                else
                {
                    text.BackgroundTransparency = new DxfTransparency(128);
                }

                Assert.True(text.BackgroundFill);
                Assert.Equal(framed, text.ShowBorders);
            }
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1021")]
        public void TheFrameTurnedOffOnACopy_LeavesTheBorderOfTheOriginal(string version)
        {
            DxfDatabase db = Framed(version, out DxfMText original, out DxfPolyline border);
            var copy = (DxfMText)original.Clone();
            db.ModelSpace.AppendEntity(copy);

            copy.ShowBorders = false;

            Assert.False(border.IsErased);
            Assert.True(original.ShowBorders);
        }

        [Fact]
        public void AFramedMTextClonedWithItsBorder_NamesTheCopyOfTheBorder()
        {
            DxfDatabase db = Framed("AC1027", out DxfMText original, out DxfPolyline border);
            var to = new DxfDatabase("AC1027");

            IReadOnlyList<DxfEntity> made = db.WblockCloneObjects(new DxfEntity[] { original, border }, to.ModelSpace);

            Assert.Contains(made[0].XData, v => v.TypeCode == 1005 && v.Value.Trim() == made[1].Handle);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1027")]
        public void ColumnsOfAnOlderDrawing_SavedAsADwgOfR2018_AreItsEmbeddedObject(string source)
        {
            // Passed through as the older data and linked MTEXTs, AutoCAD 2021 showed 14 columns for 7.
            var db = new DxfDatabase("AC1032");
            DxfMText text = Columns(db);
            db = DxfDatabase.Parse(Saved(db, source));

            string read = Saved(FromDwg(db, "AC1032"), "AC1032");

            Assert.DoesNotContain("ACAD_MTEXT_COLUMN", read, StringComparison.Ordinal);
            Assert.Single(Records(read), r => r[0].Value == "MTEXT");
            Assert.Contains(Records(read).Single(r => r[0].Value == "MTEXT"), g => g.Key == 101);
        }

        [Theory]
        [InlineData(" 72\n2\n", " 72\n2000000000\n")]
        [InlineData(" 72\n2\n", " 72\n-5\n")]
        [InlineData(" 72\n2\n", " 72\n0\n")]
        [InlineData(" 71\n1\n", " 71\n-1\n")]
        public void ColumnDataOfNoColumns_IsNotWrittenIntoADwg(string good, string bad)
        {
            // AutoCAD 2021 hangs over a count of 2 000 000 000 and refuses a type of -1.
            var db = new DxfDatabase("AC1032");
            Columns(db);
            string dxf = Saved(db, "AC1032");
            int at = dxf.IndexOf("Embedded Object", StringComparison.Ordinal);
            db = DxfDatabase.Parse(dxf.Substring(0, at) + dxf.Substring(at).Replace(good, bad));

            DxfMText read = FromDwg(db, "AC1032").ModelSpace.OfType<DxfMText>().Single();

            Assert.Equal(DxfColumnType.NoColumns, read.ColumnType);
        }

        [Fact]
        public void TheColourByLayerOfAMaskOfR2000_StaysByLayer()
        {
            // AutoCAD 2021 keeps it as 0xC0000000 in the extended data; it came out 0, BYBLOCK.
            var db = new DxfDatabase("AC1032");
            var text = new DxfMText { Contents = "abc", TextHeight = 2.5 };
            db.ModelSpace.AppendEntity(text);
            text.BackgroundFill = true;

            string old = Saved(db, "AC1015");
            DxfMText read = DxfDatabase
                .Parse(Saved(DxfDatabase.Parse(old), "AC1032"))
                .ModelSpace.OfType<DxfMText>()
                .Single();

            Assert.Contains("1071\n-1073741824\n", old.Replace(" ", string.Empty), StringComparison.Ordinal);
            Assert.Equal(256, read.BackgroundFillColor.ColorIndex);
        }

        private static DxfMText Columns(DxfDatabase db)
        {
            var text = new DxfMText
            {
                Contents = "word word word word word word word word",
                TextHeight = 2.5,
                Width = 30.0,
            };
            db.ModelSpace.AppendEntity(text);
            text.SetStaticColumns(30.0, 5.0, 2);
            return text;
        }

        /// <summary>A drawing before R2018 as AutoCAD saves a framed MTEXT: its extended data naming the border polyline.</summary>
        private static DxfDatabase Framed(string version, out DxfMText text, out DxfPolyline border)
        {
            var db = new DxfDatabase(version);
            border = new DxfPolyline { Closed = true };
            border.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            border.AddVertexAt(1, new GeoPoint2(5, 0), 0, 0, 0);
            border.AddVertexAt(2, new GeoPoint2(5, 5), 0, 0, 0);
            db.ModelSpace.AppendEntity(border);
            text = new DxfMText { Contents = "abc", TextHeight = 2.5 };
            db.ModelSpace.AppendEntity(text);
            text.ShowBorders = true;
            List<DxfTypedValue> data = text.XData.ToList();
            int end = data.FindIndex(v => v.Value == "ACAD_MTEXT_TEXT_BORDERS_END");
            data.InsertRange(end, new[] { new DxfTypedValue(1070, "5"), new DxfTypedValue(1005, border.Handle) });
            text.XData = data.ToArray();
            return db;
        }

        private static DxfMText Text(string kind)
        {
            var text = new DxfMText
            {
                Contents = "abc",
                TextHeight = 2.5,
                Width = 30.0,
            };

            // The frame alone of R2018 keeps the scale of a mask taken off.
            text.BackgroundFill = true;
            text.BackgroundScaleFactor = kind == "mask" ? 2.0 : 3.0;
            text.ShowBorders = kind != "mask";
            text.BackgroundFill = kind != "frame";
            return text;
        }

        /// <summary>A drawing of the version holding the text in model space and in a block, and as an ATTDEF and an ATTRIB.</summary>
        private static DxfDatabase Source(string version, string kind)
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(Text(kind));

            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            block.AppendEntity(Text(kind));
            var definition = new DxfAttributeDefinition { Tag = "T", Position = GeoPoint3.Origin };
            block.AppendEntity(definition);
            definition.MTextAttributeDefinition = Text(kind);

            var insert = new DxfBlockReference(GeoPoint3.Origin, block);
            db.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference { Tag = "T", Position = GeoPoint3.Origin };
            insert.AttributeCollection.AppendAttribute(attribute);
            attribute.MTextAttribute = Text(kind);

            return DxfDatabase.Parse(Saved(db, version));
        }

        private static string Saved(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                return System.Text.Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            }
        }

        private static DxfDatabase FromDwg(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream, version);
                stream.Position = 0;
                return DwgReader.Open(stream);
            }
        }

        private static List<List<KeyValuePair<int, string>>> Records(string dxf)
        {
            string[] lines = dxf.Split('\n');
            var records = new List<List<KeyValuePair<int, string>>>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim(), CultureInfo.InvariantCulture);

                if (code == 0)
                {
                    records.Add(new List<KeyValuePair<int, string>>());
                }

                records[records.Count - 1].Add(new KeyValuePair<int, string>(code, lines[i + 1].Trim()));
            }

            return records;
        }

        private static string Number(string value) =>
            double.Parse(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);

        /// <summary>The groups of the background among those from <paramref name="start"/> to the data, and the data's scales.</summary>
        private static string Form(List<KeyValuePair<int, string>> record, int start)
        {
            var found = new List<string>();
            int i = start;

            for (; i < record.Count && record[i].Key != 1001; i++)
            {
                int code = record[i].Key;

                if (code == 101 && i > start)
                {
                    break;
                }

                if (code == 90 || code == 45)
                {
                    found.Add(code + "=" + Number(record[i].Value));
                }
                else if (code == 63 || code == 441)
                {
                    found.Add(code.ToString(CultureInfo.InvariantCulture));
                }
            }

            string data = null;

            for (; i < record.Count; i++)
            {
                if (record[i].Value == "ACAD_MTEXT_TEXT_BORDERS_BEGIN" || record[i].Value == "ACAD_MTEXT_BBRT")
                {
                    data = record[i].Value.Contains("BBRT") ? "BBRT=" : "B=";
                }
                else if (data != null && record[i].Key == 1040)
                {
                    found.Add(data + Number(record[i].Value));
                    data = null;
                }
            }

            found.Sort(StringComparer.Ordinal);
            return string.Join(" ", found);
        }

        private static string Sorted(string form)
        {
            string[] parts = form.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            Array.Sort(parts, StringComparer.Ordinal);
            return string.Join(" ", parts);
        }

        /// <summary>The form AutoCAD 2021 saves an MTEXT of its own in (measured in accoreconsole, ghbg1).</summary>
        private static string OfText(string version, string kind, string scale)
        {
            string mask = "63 441 45=" + (kind == "mask" ? "2" : scale);

            switch (version)
            {
                case "AC1032":
                    return Sorted(
                        (
                            kind == "frame" ? "90=16 "
                            : kind == "mask" ? "90=1 "
                            : "90=17 "
                        ) + mask
                    );
                case "AC1027":
                    return Sorted(
                        kind == "frame" ? "90=16 B=" + scale
                        : kind == "mask" ? "90=1 " + mask
                        : "90=17 " + mask + " B=" + scale
                    );
                case "AC1015":
                    return Sorted(
                        kind == "frame" ? "B=" + scale
                        : kind == "mask" ? "BBRT=2"
                        : "BBRT=" + scale + " B=" + scale
                    );
                default:
                    return Sorted(
                        kind == "frame" ? "B=" + scale
                        : kind == "mask" ? "90=1 " + mask
                        : "90=1 " + mask + " B=" + scale
                    );
            }
        }

        /// <summary>
        /// The form of the MTEXT an attribute of several lines holds: in R2018 embedded in it, before that in the XRECORD
        /// <c>ACAD_MLATT</c>, which keeps no scale of a frame alone.
        /// </summary>
        private static string OfAttribute(string source, string version, string kind)
        {
            string scale =
                kind == "mask" ? "2"
                : kind == "frame" && source != "AC1032" ? "1.5"
                : "3";

            if (version == "AC1032")
            {
                return Sorted(
                    (
                        kind == "frame" ? "90=16 "
                        : kind == "mask" ? "90=1 "
                        : "90=17 "
                    )
                        + "63 441 45="
                        + scale
                );
            }

            return Sorted(kind == "frame" ? "90=16" : (kind == "mask" ? "90=1 " : "90=17 ") + "63 441 45=" + scale);
        }

        private static void Check(
            List<string> wrong,
            DxfDatabase db,
            string source,
            string target,
            string kind,
            string way,
            bool onlyMText = false
        )
        {
            List<List<KeyValuePair<int, string>>> records = Records(Saved(db, target));
            var seen = new Dictionary<string, int>();

            foreach (List<KeyValuePair<int, string>> record in records)
            {
                string type = record[0].Value;
                string expected;
                int start = 0;

                if (type == "MTEXT")
                {
                    expected = OfText(target, kind, "3");
                }
                else if (target == "AC1032" && (type == "ATTDEF" || type == "ATTRIB"))
                {
                    start = record.FindIndex(g => g.Key == 101);

                    if (start < 0)
                    {
                        continue;
                    }

                    expected = OfAttribute(source, target, kind);
                }
                else if (target != "AC1032" && type == "XRECORD")
                {
                    start = record.FindIndex(g => g.Key == 1 && g.Value == "Embedded Object");

                    if (start < 0)
                    {
                        continue;
                    }

                    type = "MLATT";
                    expected = OfAttribute(source, target, kind);
                }
                else
                {
                    continue;
                }

                seen[type] = seen.TryGetValue(type, out int count) ? count + 1 : 1;
                string form = Form(record, start);

                if (form != expected)
                {
                    wrong.Add($"{way} {source}->{target} {kind} {type}: '{form}' for '{expected}'");
                }
            }

            int attributes =
                target == "AC1032"
                    ? (seen.TryGetValue("ATTDEF", out int d) ? d : 0) + (seen.TryGetValue("ATTRIB", out int r) ? r : 0)
                : seen.TryGetValue("MLATT", out int x) ? x
                : 0;

            if (!onlyMText && (attributes != 2 || !seen.ContainsKey("MTEXT") || seen["MTEXT"] != 2))
            {
                wrong.Add(
                    $"{way} {source}->{target} {kind}: found "
                        + string.Join(
                            ",",
                            seen.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + " " + p.Value)
                        )
                );
            }
        }
    }
}
