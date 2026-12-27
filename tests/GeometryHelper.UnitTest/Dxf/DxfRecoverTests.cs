using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfDatabase.Recover(Stream, out DxfRepairReport)"/> and <see cref="DxfDatabase.Audit"/>: a sound drawing built in
    /// code, saved, damaged in its text in exactly one way, and recovered; the report names the damage, the other entities are
    /// as they were, and the drawing saved after is opened by <see cref="DxfDatabase.Open(Stream)"/> and recovered with nothing
    /// more to repair.
    /// </summary>
    public class DxfRecoverTests
    {
        /// <summary>
        /// A drawing of R2018: a block DOOR of a line 900 long and a circle of radius 25, inserted 12 times 1 000 apart, each
        /// INSERT with an attribute; a HATCH over a square of 30, a LWPOLYLINE of four vertices, a 2D POLYLINE of three, a TEXT,
        /// an aligned dimension and three LINEs, 500 long, at y = 1 100, 1 200 and 1 300.
        /// </summary>
        private static string Sound()
        {
            var db = new DxfDatabase("AC1032");
            var door = new DxfBlockTableRecord { Name = "DOOR" };
            db.BlockTable.Add(door);
            door.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(900, 0, 0)));
            door.AppendEntity(new DxfCircle(new GeoPoint3(450, 0, 0), new GeoVector3(0, 0, 1), 25));

            for (int i = 0; i < 12; i++)
            {
                var insert = new DxfBlockReference(new GeoPoint3(1000 * i, 0, 0), door);
                db.ModelSpace.AppendEntity(insert);
                insert.AttributeCollection.AppendAttribute(
                    new DxfAttributeReference(new GeoPoint3(1000 * i, 100, 0), "D" + i, "MARK", null)
                );
            }

            var hatch = new DxfHatch();
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "ANSI31");
            hatch.AppendLoop(
                DxfHatchLoopTypes.External,
                new[] { new GeoPoint2(0, 500), new GeoPoint2(30, 500), new GeoPoint2(30, 530), new GeoPoint2(0, 530) },
                null
            );
            db.ModelSpace.AppendEntity(hatch);
            var polyline = new DxfPolyline();

            for (int i = 0; i < 4; i++)
            {
                polyline.AddVertexAt(i, new GeoPoint2(100 * i, 800), 0, 0, 0);
            }

            db.ModelSpace.AppendEntity(polyline);
            db.ModelSpace.AppendEntity(
                new DxfPolyline2d(
                    DxfPoly2dType.SimplePoly,
                    new[] { new GeoPoint3(0, 900, 0), new GeoPoint3(50, 900, 0), new GeoPoint3(50, 950, 0) },
                    0,
                    false,
                    0,
                    0,
                    new[] { 0.0, 0.0, 0.0 }
                )
            );
            db.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(0, 1000, 0),
                    Height = 2.5,
                    TextString = "PLAN",
                }
            );
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 1070, 0), new GeoPoint3(100, 1070, 0)));
            db.ModelSpace.AppendEntity(
                new DxfAlignedDimension(
                    new GeoPoint3(0, 1050, 0),
                    new GeoPoint3(100, 1050, 0),
                    new GeoPoint3(50, 1070, 0),
                    string.Empty,
                    null
                )
                {
                    DimBlock = picture,
                }
            );

            for (int i = 1; i <= 3; i++)
            {
                db.ModelSpace.AppendEntity(
                    new DxfLine(new GeoPoint3(0, 1000 + 100 * i, 0), new GeoPoint3(500, 1000 + 100 * i, 0))
                );
            }

            return db.ToText();
        }

        private static DxfDatabase Recovered(string text, out DxfRepairReport report) =>
            Recovered(Encoding.UTF8.GetBytes(text), out report);

        private static DxfDatabase Recovered(byte[] bytes, out DxfRepairReport report)
        {
            using (var stream = new MemoryStream(bytes))
            {
                return DxfDatabase.Recover(stream, out report);
            }
        }

        /// <summary>The index of the n-th record of a type, from 0: the LINEs 0 and 1 are those of the blocks DOOR and *D1, 2 to 4 those of model space.</summary>
        private static int Nth(List<string> records, string type, int nth = 0)
        {
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i].StartsWith("  0\n" + type + "\n", StringComparison.Ordinal) && nth-- == 0)
                {
                    return i;
                }
            }

            throw new InvalidOperationException("No such record.");
        }

        /// <summary>A record with the first group of a code given another value, or taken out where the value is null.</summary>
        private static string Group(string record, int code, string value)
        {
            string line = "\n" + code.ToString().PadLeft(3) + "\n";
            int at = record.IndexOf(line, StringComparison.Ordinal);
            int end = record.IndexOf('\n', at + line.Length);
            return value == null
                ? record.Remove(at, end - at)
                : record.Substring(0, at + line.Length) + value + record.Substring(end);
        }

        private static string ValueOf(string record, int code)
        {
            string line = "\n" + code.ToString().PadLeft(3) + "\n";
            int at = record.IndexOf(line, StringComparison.Ordinal) + line.Length;
            return record.Substring(at, record.IndexOf('\n', at) - at);
        }

        private static string Damaged(Func<List<string>, List<string>> damage) =>
            string.Concat(damage(Records(Sound())));

        private static List<DxfEntity> Model(DxfDatabase db) => db.ModelSpace.Cast<DxfEntity>().ToList();

        /// <summary>
        /// The entities of the sound drawing are all there but those left out: the 12 INSERTs of DOOR with an attribute each, the
        /// hatch, the polylines of four and three vertices, the text, the dimension and the lines; the block DOOR of two.
        /// </summary>
        private static void Intact(DxfDatabase db, int inserts = 12, int lines = 3, int vertices2d = 3)
        {
            List<DxfEntity> model = Model(db);
            Assert.Equal(inserts, model.OfType<DxfBlockReference>().Count());
            Assert.All(model.OfType<DxfBlockReference>().Where(i => i.Name == "DOOR"), i =>
                Assert.Single(i.AttributeCollection)
            );
            Assert.Single(model.OfType<DxfHatch>());
            Assert.Equal(4, Assert.Single(model.OfType<DxfPolyline>()).NumberOfVertices);
            Assert.Equal(vertices2d, Assert.Single(model.OfType<DxfPolyline2d>()).Count());
            Assert.Single(model.OfType<DxfDBText>());
            Assert.Equal(
                lines,
                model.OfType<DxfLine>().Count(l => Math.Abs(l.EndPoint.X - l.StartPoint.X - 500) < 1E-9)
            );
            Assert.Equal(2, db.BlockTable["DOOR"].Cast<object>().Count());
        }

        /// <summary>The drawing saved is opened as it is, and recovered with nothing more to repair.</summary>
        private static void Rereads(DxfDatabase db, params DxfRepairKind[] stillFound)
        {
            byte[] saved = Saved(db);
            Opened(saved);
            Recovered(saved, out DxfRepairReport again);
            Assert.Equal(stillFound, again.Repairs.Select(r => r.Kind).ToArray());
        }

        private static DxfRepair Only(DxfRepairReport report, DxfRepairKind kind)
        {
            DxfRepair repair = Assert.Single(report.Repairs);
            Assert.Equal(kind, repair.Kind);
            Assert.True(repair.IsFixed, repair.Message);
            return repair;
        }

        [Fact]
        public void ASoundDrawing_IsRecoveredWithNoRepair_AndItsOwnBytes()
        {
            string text = Sound();
            Assert.Equal(text, string.Concat(Records(text)));

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Empty(report.Repairs);
            Assert.Equal("No errors found.", report.Summary);
            Assert.Equal(Encoding.UTF8.GetBytes(text), Saved(db));
            Intact(db);
            Assert.Empty(db.Audit(false).Repairs);
        }

        [Fact]
        public void ALineThatIsNotAGroupCode_IsLeftOut_AndTheNextReadAsTheCode()
        {
            string text = Damaged(r =>
            {
                int line = Nth(r, "LINE", 1);
                r[line] = r[line].Replace("100\nAcDbLine\n", "100\nAcDbLine\nnot a code\n");
                return r;
            });
            Assert.Throws<FormatException>(() => Opened(Encoding.UTF8.GetBytes(text)));

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            DxfRepair repair = Only(report, DxfRepairKind.BadGroupCode);
            Assert.Equal(
                "Line " + repair.Line + " is not a group code ('not a code'); it was left out.",
                repair.Message
            );
            Assert.Equal("not a code", text.Replace("\r", string.Empty).Split('\n')[repair.Line - 1]);
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void AFileCutShortAfterACode_IsClosedWithItsEndsecAndEof_TheEntitiesBeforeTheCutKept()
        {
            string sound = Sound();
            int cut = sound.LastIndexOf("100\nAcDbLine\n", StringComparison.Ordinal) + "100\nAcDbLine\n 10\n".Length;
            string text = sound.Substring(0, cut);
            Assert.Throws<FormatException>(() => Opened(Encoding.UTF8.GetBytes(text)));

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                new[] { DxfRepairKind.MissingValue, DxfRepairKind.Truncated, DxfRepairKind.MissingSection },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Equal(2, report.FixedCount);
            Assert.Equal(
                "The file has no OBJECTS section, though its records are of R13 or later: what it held is lost, and a save puts the section in with what AutoCAD needs of it.",
                report.Repairs[2].Message
            );
            Assert.False(report.Repairs[2].IsFixed);

            // The last LINE stands with no point, read as a line from the origin: the two before it are whole.
            Assert.Equal(3, Model(db).OfType<DxfLine>().Count());
            Intact(db, lines: 2);
            Rereads(db);
        }

        [Fact]
        public void EntitiesOutsideEverySection_AreMovedIntoEntities_AndGivenHandles()
        {
            string text = "  0\nLINE\n  8\n0\n 10\n0\n 20\n1400\n 30\n0\n 11\n500\n 21\n1400\n 31\n0\n" + Sound();
            Assert.Throws<FormatException>(() => Opened(Encoding.UTF8.GetBytes(text)));

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                new[] { DxfRepairKind.SectionStructure, DxfRepairKind.MissingHandle },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Equal(
                "The LINE on line 1 stands in no section; it was moved into ENTITIES.",
                report.Repairs[0].Message
            );
            Assert.Equal(report.Count, report.FixedCount);
            Intact(db, lines: 4);
            Rereads(db);
        }

        [Fact]
        public void SectionsOutOfOrder_ArePutInAutoCadsOrder()
        {
            string text = Damaged(r =>
            {
                int tables = Nth(r, "SECTION", 2);
                int end = r.FindIndex(tables, s => s.StartsWith("  0\nENDSEC\n", StringComparison.Ordinal));
                List<string> moved = r.GetRange(tables, end - tables + 1);
                r.RemoveRange(tables, moved.Count);
                r.InsertRange(Nth(r, "SECTION", 4), moved);
                return r;
            });

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                "The sections are not in AutoCAD's order; they were put as HEADER, CLASSES, TABLES, BLOCKS, ENTITIES, OBJECTS.",
                Only(report, DxfRepairKind.SectionOrder).Message
            );
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void ASectionWithNoEndsec_IsClosedWhereTheNextOpens()
        {
            string text = Damaged(r =>
            {
                r.RemoveAt(
                    r.FindIndex(Nth(r, "SECTION", 3), s => s.StartsWith("  0\nENDSEC\n", StringComparison.Ordinal))
                );
                return r;
            });
            Assert.Throws<FormatException>(() => Opened(Encoding.UTF8.GetBytes(text)));

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.StartsWith(
                "The section BLOCKS opened on line ",
                Only(report, DxfRepairKind.SectionStructure).Message
            );
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void AFileWithNoHeaderAndNoEntities_IsGivenBoth()
        {
            string text = Damaged(r =>
            {
                foreach (int nth in new[] { 4, 0 })
                {
                    int at = Nth(r, "SECTION", nth);
                    r.RemoveRange(
                        at,
                        r.FindIndex(at, s => s.StartsWith("  0\nENDSEC\n", StringComparison.Ordinal)) - at + 1
                    );
                }

                return r;
            });

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                new[] { DxfRepairKind.MissingSection, DxfRepairKind.MissingSection, DxfRepairKind.HandseedTooLow },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Equal("The file has no ENTITIES section; an empty one was added.", report.Repairs[0].Message);
            Assert.Equal(
                "The file has no HEADER, though its records are of R13 or later; one naming R2000 (AC1015) was added.",
                report.Repairs[1].Message
            );
            Assert.Equal("AC1015", db.Version);
            Assert.Empty(Model(db));
            Assert.Equal(2, db.BlockTable["DOOR"].Cast<object>().Count());
            Rereads(db);
        }

        [Fact]
        public void LinesEndedByACarriageReturnAlone_AreReadAsLines()
        {
            byte[] bytes = Encoding.UTF8.GetBytes(Sound().Replace("\n", "\r"));
            Assert.Throws<FormatException>(() => Opened(bytes));

            DxfDatabase db = Recovered(bytes, out DxfRepairReport report);

            Only(report, DxfRepairKind.LineEnds);
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void AFileWithItsMarkOfUtf8AndCrLf_KeepsBothThroughARepair()
        {
            string text = Damaged(r =>
                {
                    int line = Nth(r, "LINE", 0);
                    r[line] = r[line].Replace("100\nAcDbLine\n", "100\nAcDbLine\n#\n");
                    return r;
                })
                .Replace("\n", "\r\n");
            byte[] bytes = new byte[] { 0xEF, 0xBB, 0xBF }
                .Concat(Encoding.UTF8.GetBytes(text))
                .ToArray();

            DxfDatabase db = Recovered(bytes, out DxfRepairReport report);

            Only(report, DxfRepairKind.BadGroupCode);
            byte[] saved = Saved(db);
            Assert.Equal(
                new byte[] { 0xEF, 0xBB, 0xBF, (byte)' ', (byte)' ', (byte)'0', (byte)'\r', (byte)'\n' },
                saved.Take(8).ToArray()
            );
            Assert.DoesNotContain("\r\n#\r\n", Encoding.UTF8.GetString(saved));
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void AFileOfR2018WrittenInLatin1_IsReadInItsCodePageAndWrittenAsUtf8()
        {
            string text = Damaged(r =>
            {
                int line = Nth(r, "LINE", 2);
                r[line] = Group(r[line], 8, "Außen");
                return r;
            });
            byte[] bytes = Encoding.GetEncoding(28591).GetBytes(text);
            Assert.False(Opened(bytes).LayerTable.Has("Außen"));

            DxfDatabase db = Recovered(bytes, out DxfRepairReport report);

            Assert.Equal(
                new[] { DxfRepairKind.Encoding, DxfRepairKind.MissingLayer },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Equal(
                "The file is of AC1032, whose text is UTF-8, but 1 of its values are not UTF-8; they were read in the code page ISO-8859-1 and written as UTF-8.",
                report.Repairs[0].Message
            );
            Assert.True(db.LayerTable.Has("Außen"));
            Assert.Equal("Außen", Model(db).OfType<DxfLine>().First().Layer);
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void AFileOfR2000WhoseHeaderNamesACodePageNoDxfCanBeIn_IsReadAsAnsi1252()
        {
            var made = new DxfDatabase("AC1015");
            made.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(500, 0, 0)) { Layer = "Außen" }
            );
            Encoding latin1 = Encoding.GetEncoding(28591);
            byte[] bytes = latin1.GetBytes(latin1.GetString(Saved(made)).Replace("ANSI_1252", "ANSI_1200"));
            Assert.Throws<FormatException>(() => Opened(bytes));

            DxfDatabase db = Recovered(bytes, out DxfRepairReport report);

            Assert.StartsWith(
                "The file could not be read in the code page its header names (",
                Only(report, DxfRepairKind.Encoding).Message
            );
            Assert.Equal("Außen", Assert.Single(Model(db).OfType<DxfLine>()).Layer);
            Rereads(db);
        }

        [Fact]
        public void AHandleTwoRecordsHave_IsGivenAgainToTheLater_ItsVerticesPointedAtIt()
        {
            string lwpolyline = null;
            string text = Damaged(r =>
            {
                lwpolyline = ValueOf(r[Nth(r, "LWPOLYLINE")], 5);
                int polyline = Nth(r, "POLYLINE");
                string old = ValueOf(r[polyline], 5);

                for (int i = polyline; i < polyline + 5; i++)
                {
                    r[i] = r[i]
                        .Replace("\n  5\n" + old + "\n", "\n  5\n" + lwpolyline + "\n")
                        .Replace("\n330\n" + old + "\n", "\n330\n" + lwpolyline + "\n");
                }

                return r;
            });

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                new[]
                {
                    DxfRepairKind.DuplicateHandle,
                    DxfRepairKind.BadOwner,
                    DxfRepairKind.BadOwner,
                    DxfRepairKind.BadOwner,
                    DxfRepairKind.BadOwner,
                },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.StartsWith("The handle " + lwpolyline + " of the POLYLINE on line ", report.Repairs[0].Message);
            Assert.Equal(lwpolyline, Assert.Single(Model(db).OfType<DxfPolyline>()).Handle);
            Assert.NotEqual(lwpolyline, Assert.Single(Model(db).OfType<DxfPolyline2d>()).Handle);
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void ARecordWithNoHandle_AndAHandseedTooLow_AreGivenNewOnes()
        {
            string text = Damaged(r =>
            {
                int line = Nth(r, "LINE", 4);
                r[line] = Group(r[line], 5, null);
                int header = Nth(r, "SECTION", 0);
                r[header] = r[header]
                    .Replace(
                        "$HANDSEED\n  5\n"
                            + ValueOf(
                                r[header].Substring(r[header].IndexOf("$HANDSEED", StringComparison.Ordinal) - 1),
                                5
                            ),
                        "$HANDSEED\n  5\n1"
                    );
                return r;
            });

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                new[] { DxfRepairKind.MissingHandle, DxfRepairKind.HandseedTooLow },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.StartsWith(
                "The $HANDSEED 1 of the header is not above every handle of the file",
                report.Repairs[1].Message
            );
            Assert.Equal(3, Model(db).OfType<DxfLine>().Select(l => l.Handle).Distinct().Count());
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void AnOwnerThatNamesNothing_IsSetToModelSpace()
        {
            string text = Damaged(r =>
            {
                int line = Nth(r, "LINE", 3);
                r[line] = Group(r[line], 330, "FFFFF");
                return r;
            });

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.EndsWith(
                "names as its owner the handle FFFFF, which no record has; it now names "
                    + db.ModelSpace.Handle
                    + ", its BLOCK_RECORD.",
                Only(report, DxfRepairKind.BadOwner).Message
            );
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void ABlockWithNoEndblk_AndAPolylineAndAnInsertWithNoSeqend_AreClosed()
        {
            string text = Damaged(r =>
            {
                r.RemoveAt(Nth(r, "SEQEND", 12));
                r.RemoveAt(Nth(r, "SEQEND", 0));
                r.RemoveAt(
                    r.FindIndex(Nth(r, "BLOCK", 2), s => s.StartsWith("  0\nENDBLK\n", StringComparison.Ordinal))
                );
                return r;
            });

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                new[] { DxfRepairKind.MissingEndBlk, DxfRepairKind.MissingSeqEnd, DxfRepairKind.MissingSeqEnd },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.StartsWith("The BLOCK DOOR on line ", report.Repairs[0].Message);
            Assert.EndsWith("has no SEQEND after its attributes; one was written.", report.Repairs[1].Message);
            Assert.EndsWith("has no SEQEND after its vertices; one was written.", report.Repairs[2].Message);
            Intact(db);
            Rereads(db);
        }

        [Fact]
        public void CountsOfVerticesAndPathsThatAreWrong_AreSetToTheParts()
        {
            string text = Damaged(r =>
            {
                r[Nth(r, "LWPOLYLINE")] = Group(r[Nth(r, "LWPOLYLINE")], 90, "7");
                r[Nth(r, "HATCH")] = Group(r[Nth(r, "HATCH")], 91, "3");
                return r;
            });

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                new[] { DxfRepairKind.WrongLoopCount, DxfRepairKind.WrongVertexCount },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.EndsWith(" counts 7 vertices and has 4; the count was set to 4.", report.Repairs[1].Message);
            Assert.Equal(1, Assert.Single(Model(db).OfType<DxfHatch>()).NumberOfLoops);
            Intact(db);
            Rereads(db);

            // An open drawing is audited the same: found, then fixed in place.
            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));
            Assert.Equal(
                new[] { DxfRepairKind.WrongLoopCount, DxfRepairKind.WrongVertexCount },
                open.Audit(false).Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Equal(2, open.Audit(true).FixedCount);
            Assert.Empty(open.Audit(false).Repairs);
        }

        [Fact]
        public void ANumberThatIsNoNumber_IsReadAsTheNumberItBeginsWith_AndANumberNotFinite_LeavesItsEntityOut()
        {
            string text = Damaged(r =>
            {
                r[Nth(r, "LINE", 2)] = Group(r[Nth(r, "LINE", 2)], 11, "500mm");
                r[Nth(r, "LINE", 3)] = Group(r[Nth(r, "LINE", 3)], 10, "NaN");
                r[Nth(r, "VERTEX", 1)] = Group(r[Nth(r, "VERTEX", 1)], 20, "1.#INF");
                return r;
            });

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                new[] { DxfRepairKind.NonFiniteNumber, DxfRepairKind.BadNumber, DxfRepairKind.NonFiniteNumber },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Equal(2, report.ErasedCount);
            Assert.Equal(DxfRepairAction.Erased, report.Repairs[0].Action);
            Assert.Equal(DxfRepairAction.Fixed, report.Repairs[1].Action);
            Assert.Equal(DxfRepairAction.Erased, report.Repairs[2].Action);
            Assert.EndsWith("is no number, '500mm'; it was read as 500.", report.Repairs[1].Message);
            Assert.EndsWith(
                "has a number that is not finite, 'NaN' in its group 10; it was left out.",
                report.Repairs[2].Message
            );
            Intact(db, lines: 2, vertices2d: 2);
            Rereads(db);
        }

        [Fact]
        public void AnAuditThatFixesNothing_LeavesAnEntityOfANumberNotFiniteWhereItIs_AndAnAuditThatFixes_ErasesIt()
        {
            string text = Damaged(r =>
            {
                r[Nth(r, "LINE", 3)] = Group(r[Nth(r, "LINE", 3)], 10, "NaN");
                return r;
            });
            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));
            string before = open.ToText();
            int lines = Model(open).OfType<DxfLine>().Count(l => !l.IsErased);

            DxfRepairReport found = open.Audit(false);

            Assert.Equal(DxfRepairKind.NonFiniteNumber, Assert.Single(found.Repairs).Kind);
            Assert.False(found.Repairs[0].IsFixed);
            Assert.True(found.Repairs[0].IsFixable);
            Assert.Equal(DxfRepairAction.Reported, found.Repairs[0].Action);
            Assert.Equal("LINE", found.Repairs[0].ObjectType);
            Assert.Equal(0, found.ErasedCount);
            Assert.Equal(before, open.ToText());
            Assert.Equal(lines, Model(open).OfType<DxfLine>().Count(l => !l.IsErased));

            DxfRepairReport fixedReport = open.Audit(true);

            Assert.True(fixedReport.Repairs[0].IsFixed);
            Assert.True(fixedReport.Repairs[0].IsFixable);
            Assert.Equal(DxfRepairAction.Erased, fixedReport.Repairs[0].Action);
            Assert.Equal("LINE", fixedReport.Repairs[0].ObjectType);
            Assert.Equal(1, fixedReport.FixedCount);
            Assert.Equal(1, fixedReport.ErasedCount);
            Assert.Equal(lines - 1, Model(open).OfType<DxfLine>().Count(l => !l.IsErased));
            Assert.Empty(open.Audit(false).Repairs);
        }

        [Fact]
        public void NamesTheTablesLack_AreAdded_AnInsertOfNoBlockAndAnUnknownTypeKept()
        {
            string text = Damaged(r =>
            {
                r[Nth(r, "LINE", 2)] = Group(r[Nth(r, "LINE", 2)], 8, "WALLS");
                r[Nth(r, "LINE", 3)] = Group(r[Nth(r, "LINE", 3)], 8, "WALLS")
                    .Replace("100\nAcDbEntity\n", "100\nAcDbEntity\n  6\nDASHED2\n");
                r[Nth(r, "TEXT")] = r[Nth(r, "TEXT")].Replace("100\nAcDbText\n", "100\nAcDbText\n  7\nROMANS\n");
                r[Nth(r, "DIMENSION")] = Group(r[Nth(r, "DIMENSION")], 3, "ARCH");
                r[Nth(r, "INSERT", 11)] = Group(r[Nth(r, "INSERT", 11)], 2, "WINDOW");
                r[Nth(r, "LINE", 4)] = r[Nth(r, "LINE", 4)].Replace("  0\nLINE\n", "  0\nFOOBAR\n");
                return r;
            });
            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));
            string before = open.ToText();
            Assert.Equal(6, open.Audit(false).Count);
            Assert.Equal(before, open.ToText());

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            DxfRepairKind[] kinds =
            {
                DxfRepairKind.MissingBlock,
                DxfRepairKind.UnknownEntity,
                DxfRepairKind.MissingTextStyle,
                DxfRepairKind.MissingDimStyle,
                DxfRepairKind.MissingLayer,
                DxfRepairKind.MissingLinetype,
            };
            Assert.Equal(kinds, report.Repairs.Select(r => r.Kind).ToArray());
            Assert.Equal(4, report.FixedCount);
            Assert.StartsWith("The layer WALLS, named by 2 entities (the first: the LINE ", report.Repairs[4].Message);
            Assert.True(
                db.LayerTable.Has("WALLS")
                    && db.LinetypeTable.Has("DASHED2")
                    && db.TextStyleTable.Has("ROMANS")
                    && db.DimStyleTable.Has("ARCH")
            );
            Assert.Equal("FOOBAR", Assert.Single(Model(db).OfType<DxfUnknownEntity>()).DxfName);
            Intact(db, lines: 2);
            Rereads(db, DxfRepairKind.MissingBlock, DxfRepairKind.UnknownEntity);
        }

        [Fact]
        public void BrokenEntriesOfADictionary_AreTakenOut()
        {
            string text = Damaged(r =>
            {
                int root = Nth(r, "DICTIONARY", 0);
                r[root] = r[root]
                    .Replace(
                        "  3\nACAD_GROUP\n350\n" + ValueOf(r[root], 350) + "\n",
                        "  3\nACAD_GROUP\n350\nZZ\n  3\nLOST\n"
                    );
                return r;
            });

            DxfDatabase db = Recovered(text, out DxfRepairReport report);

            Assert.Equal(
                new[] { DxfRepairKind.BrokenDictionaryEntry, DxfRepairKind.BrokenDictionaryEntry },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.StartsWith(
                "The entry LOST with no pointer after it stands in the dictionary ",
                report.Repairs[0].Message
            );
            Assert.StartsWith(
                "The entry ACAD_GROUP that points at 'ZZ', which is not a handle, stands in the dictionary ",
                report.Repairs[1].Message
            );
            Assert.DoesNotContain("ACAD_GROUP", db.ToText());
            Intact(db);
            Rereads(db);
        }

        private static void SetHandseed(List<string> records, string seed)
        {
            int header = Nth(records, "SECTION", 0);
            string current = ValueOf(
                records[header].Substring(records[header].IndexOf("$HANDSEED", StringComparison.Ordinal) - 1),
                5
            );
            records[header] = records[header].Replace("$HANDSEED\n  5\n" + current, "$HANDSEED\n  5\n" + seed);
        }

        [Fact]
        public void DictionaryEntriesPointingAtMissingHandles_AreFoundAndRemovedByAudit()
        {
            string xrecHandle = "EEE1";
            string text = Damaged(r =>
            {
                SetHandseed(r, "FFFF");

                int root = Nth(r, "DICTIONARY", 0);
                r[root] = r[root] + "  3\nBAD_ROOT\n350\nFAB1\n";

                int groupDict = Nth(r, "DICTIONARY", 1);
                string groupDictHandle = ValueOf(r[groupDict], 5);
                r[groupDict] =
                    r[groupDict]
                    + "  3\nGOOD_ENTRY\n350\n"
                    + xrecHandle
                    + "\n  3\nBAD_GRP\n350\nFACE\n  3\nBAD_HARD\n360\nFAB2\n  3\nZERO_GRP\n350\n0\n";

                int plotDict = Nth(r, "ACDBDICTIONARYWDFLT", 0);
                int marker = r[plotDict].IndexOf("100\nAcDbDictionaryWithDefault\n", StringComparison.Ordinal);
                r[plotDict] =
                    r[plotDict].Substring(0, marker) + "  3\nBAD_WDF\n350\nFAB0\n" + r[plotDict].Substring(marker);

                int objectsEnd = r.Count - 2;
                r.Insert(
                    objectsEnd,
                    "  0\nXRECORD\n  5\n"
                        + xrecHandle
                        + "\n330\n"
                        + groupDictHandle
                        + "\n100\nAcDbXrecord\n280\n1\n  1\nkeep\n"
                );
                return r;
            });

            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));
            string before = open.ToText();

            DxfRepairReport found = open.Audit(false);

            Assert.Equal(5, found.Count);
            Assert.Equal(0, found.FixedCount);
            Assert.Equal(0, found.ErasedCount);
            Assert.All(found.Repairs, r => Assert.Equal(DxfRepairKind.BrokenDictionaryEntry, r.Kind));
            Assert.All(found.Repairs, r => Assert.Equal(DxfRepairAction.Reported, r.Action));
            Assert.All(found.Repairs, r => Assert.True(r.IsFixable));
            Assert.All(found.Repairs, r => Assert.False(r.IsFixed));
            Assert.Contains(found.Repairs, r =>
                r.ObjectType == "DICTIONARY" && r.EntryName == "BAD_GRP" && r.TargetHandle == "FACE"
            );
            Assert.Contains(found.Repairs, r =>
                r.ObjectType == "DICTIONARY" && r.EntryName == "ZERO_GRP" && r.TargetHandle == "0"
            );
            Assert.Contains(found.Repairs, r =>
                r.ObjectType == "ACDBDICTIONARYWDFLT" && r.EntryName == "BAD_WDF" && r.TargetHandle == "FAB0"
            );
            Assert.Equal(before, open.ToText());

            DxfRepairReport fixedReport = open.Audit(true);

            Assert.Equal(5, fixedReport.Count);
            Assert.Equal(5, fixedReport.FixedCount);
            Assert.Equal(0, fixedReport.ErasedCount);
            Assert.All(fixedReport.Repairs, r => Assert.Equal(DxfRepairKind.BrokenDictionaryEntry, r.Kind));
            Assert.All(fixedReport.Repairs, r => Assert.Equal(DxfRepairAction.EntryRemoved, r.Action));
            Assert.All(fixedReport.Repairs, r => Assert.True(r.IsFixed));

            string after = open.ToText();
            Assert.DoesNotContain("BAD_ROOT", after);
            Assert.DoesNotContain("BAD_GRP", after);
            Assert.DoesNotContain("BAD_HARD", after);
            Assert.DoesNotContain("ZERO_GRP", after);
            Assert.DoesNotContain("BAD_WDF", after);
            Assert.Contains("GOOD_ENTRY", after);

            Assert.Empty(open.Audit(false).Repairs);
            Intact(open);
            Rereads(open);
        }

        [Fact]
        public void AnAuditThatFixes_RepairsDuplicateHandlesAndOwnedFollowersInPlace()
        {
            string lwpolyline = null;
            string text = Damaged(r =>
            {
                lwpolyline = ValueOf(r[Nth(r, "LWPOLYLINE")], 5);
                int polyline = Nth(r, "POLYLINE");
                string old = ValueOf(r[polyline], 5);

                for (int i = polyline; i < polyline + 5; i++)
                {
                    r[i] = r[i]
                        .Replace("\n  5\n" + old + "\n", "\n  5\n" + lwpolyline + "\n")
                        .Replace("\n330\n" + old + "\n", "\n330\n" + lwpolyline + "\n");
                }

                return r;
            });

            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));
            DxfPolyline2d poly = Assert.Single(Model(open).OfType<DxfPolyline2d>());
            Assert.Equal(lwpolyline, poly.Handle);
            string before = open.ToText();

            DxfRepairReport found = open.Audit(false);

            Assert.Equal(
                new[]
                {
                    DxfRepairKind.DuplicateHandle,
                    DxfRepairKind.BadOwner,
                    DxfRepairKind.BadOwner,
                    DxfRepairKind.BadOwner,
                    DxfRepairKind.BadOwner,
                },
                found.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Equal(0, found.FixedCount);
            Assert.Equal(0, found.ErasedCount);
            Assert.All(found.Repairs, r => Assert.True(r.IsFixable));
            Assert.All(found.Repairs, r => Assert.Equal(DxfRepairAction.Reported, r.Action));
            Assert.Equal("POLYLINE", found.Repairs[0].ObjectType);
            Assert.Equal(lwpolyline, found.Repairs[0].Handle);
            Assert.Equal(before, open.ToText());

            DxfRepairReport fixedReport = open.Audit(true);

            Assert.Equal(5, fixedReport.Count);
            Assert.Equal(5, fixedReport.FixedCount);
            Assert.Equal(0, fixedReport.ErasedCount);
            Assert.All(fixedReport.Repairs, r => Assert.Equal(DxfRepairAction.Fixed, r.Action));
            Assert.Equal(lwpolyline, Assert.Single(Model(open).OfType<DxfPolyline>()).Handle);
            Assert.NotEqual(lwpolyline, poly.Handle);
            Assert.Equal(poly.Handle, fixedReport.Repairs[0].TargetHandle);
            Assert.Empty(open.Audit(false).Repairs);
            Intact(open);
            Rereads(open);
        }

        [Fact]
        public void AnAuditThatFixes_RepairsMissingHandleAndLowHandseedInPlace()
        {
            string text = Damaged(r =>
            {
                int line = Nth(r, "LINE", 4);
                r[line] = Group(r[line], 5, null);
                SetHandseed(r, "1");
                return r;
            });

            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));
            string before = open.ToText();

            DxfRepairReport found = open.Audit(false);

            Assert.Equal(
                new[] { DxfRepairKind.MissingHandle, DxfRepairKind.HandseedTooLow },
                found.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Equal(0, found.FixedCount);
            Assert.Equal(0, found.ErasedCount);
            Assert.All(found.Repairs, r => Assert.True(r.IsFixable));
            Assert.Equal("LINE", found.Repairs[0].ObjectType);
            Assert.Equal("1", found.Repairs[1].TargetHandle);
            Assert.Equal(before, open.ToText());

            DxfRepairReport fixedReport = open.Audit(true);

            Assert.Equal(2, fixedReport.Count);
            Assert.Equal(2, fixedReport.FixedCount);
            Assert.Equal(0, fixedReport.ErasedCount);
            Assert.All(fixedReport.Repairs, r => Assert.Equal(DxfRepairAction.Fixed, r.Action));
            Assert.NotNull(fixedReport.Repairs[0].TargetHandle);
            Assert.Equal(
                3,
                Model(open).OfType<DxfLine>().Select(l => l.Handle).Where(h => h != null).Distinct().Count()
            );
            Assert.NotEqual("1", open.Handseed);
            Assert.Empty(open.Audit(false).Repairs);
            Intact(open);
            Rereads(open);
        }

        [Fact]
        public void AnAuditThatFixes_RepairsBadOwnerInPlace_AndLeavesOrphanObjectUnfixed()
        {
            string text = Damaged(r =>
            {
                SetHandseed(r, "FFFF");
                int line = Nth(r, "LINE", 3);
                r[line] = Group(r[line], 330, "FFFFF");
                int objectsEnd = r.Count - 2;
                r.Insert(objectsEnd, "  0\nDICTIONARY\n  5\nEEE2\n330\nDEAD\n100\nAcDbDictionary\n281\n1\n");
                return r;
            });

            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));
            string before = open.ToText();

            DxfRepairReport found = open.Audit(false);

            Assert.Equal(
                new[] { DxfRepairKind.BadOwner, DxfRepairKind.BadOwner },
                found.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Equal(0, found.FixedCount);
            Assert.True(found.Repairs[0].IsFixable);
            Assert.False(found.Repairs[1].IsFixable);
            Assert.Equal("FFFFF", found.Repairs[0].TargetHandle);
            Assert.Equal("DEAD", found.Repairs[1].TargetHandle);
            Assert.Equal(before, open.ToText());

            DxfRepairReport fixedReport = open.Audit(true);

            Assert.Equal(2, fixedReport.Count);
            Assert.Equal(1, fixedReport.FixedCount);
            Assert.Equal(0, fixedReport.ErasedCount);
            Assert.True(fixedReport.Repairs[0].IsFixed);
            Assert.Equal(DxfRepairAction.Fixed, fixedReport.Repairs[0].Action);
            Assert.False(fixedReport.Repairs[1].IsFixed);
            Assert.Equal(DxfRepairAction.Reported, fixedReport.Repairs[1].Action);

            DxfRepairReport after = open.Audit(false);
            DxfRepair remaining = Assert.Single(after.Repairs);
            Assert.Equal(DxfRepairKind.BadOwner, remaining.Kind);
            Assert.Equal("EEE2", remaining.Handle);
            Assert.False(remaining.IsFixable);
            Intact(open);
        }

        [Fact]
        public void AnAuditThatFixes_ReportsErasedCount_AndFixesStructuralAndDictionaryFaultsTogether()
        {
            string text = Damaged(r =>
            {
                SetHandseed(r, "1");
                r[Nth(r, "LINE", 2)] = Group(r[Nth(r, "LINE", 2)], 5, null);
                r[Nth(r, "LINE", 3)] = Group(r[Nth(r, "LINE", 3)], 330, "FFFFF");
                r[Nth(r, "LINE", 4)] = Group(r[Nth(r, "LINE", 4)], 10, "NaN");
                int groupDict = Nth(r, "DICTIONARY", 1);
                r[groupDict] = r[groupDict] + "  3\nBAD_GRP\n350\nFACE\n";
                return r;
            });

            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));

            DxfRepairReport found = open.Audit(false);
            Assert.Equal(5, found.Count);
            Assert.Equal(0, found.FixedCount);
            Assert.Equal(0, found.ErasedCount);
            Assert.All(found.Repairs, r => Assert.True(r.IsFixable));

            DxfRepairReport fixedReport = open.Audit(true);
            Assert.Equal(5, fixedReport.Count);
            Assert.Equal(5, fixedReport.FixedCount);
            Assert.Equal(1, fixedReport.ErasedCount);
            Assert.Single(fixedReport.Repairs, r => r.Action == DxfRepairAction.Erased);
            Assert.Single(fixedReport.Repairs, r => r.Action == DxfRepairAction.EntryRemoved);
            Assert.Equal(3, fixedReport.Repairs.Count(r => r.Action == DxfRepairAction.Fixed));

            Assert.Empty(open.Audit(false).Repairs);
            Intact(open, lines: 2);
            Rereads(open);
        }

        [Fact]
        public void AnAuditThatFixes_RepairsDictionaryWithMissingHandle_DimstyleMissingHandle_LayerBadOwner_AndPreEditedEntity()
        {
            string text = Damaged(r =>
            {
                int dimstyle = Nth(r, "DIMSTYLE", 0);
                r[dimstyle] = Group(r[dimstyle], 105, null);

                int layer = Nth(r, "LAYER", 0);
                r[layer] = Group(r[layer], 330, "FFFFF");

                int line = Nth(r, "LINE", 3);
                r[line] = Group(r[line], 330, "FFFFE");

                int groupDict = Nth(r, "DICTIONARY", 1);
                r[groupDict] = Group(r[groupDict], 5, null) + "  3\nBAD_GRP\n350\nFACE\n";
                return r;
            });

            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));

            // Pre-edit the bad-owner LINE so its DxfItem holds a live Piece before Audit(true) runs.
            DxfLine editedLine = Model(open).OfType<DxfLine>().ElementAt(1);
            editedLine.ColorIndex = 1;

            DxfRepairReport fixedReport = open.Audit(true);

            Assert.Contains(fixedReport.Repairs, r =>
                r.Kind == DxfRepairKind.MissingHandle && r.ObjectType == "DIMSTYLE" && r.IsFixed
            );
            Assert.Contains(fixedReport.Repairs, r =>
                r.Kind == DxfRepairKind.BadOwner && r.ObjectType == "LAYER" && r.IsFixed
            );
            Assert.Contains(fixedReport.Repairs, r =>
                r.Kind == DxfRepairKind.BadOwner && r.ObjectType == "LINE" && r.IsFixed
            );
            Assert.Contains(fixedReport.Repairs, r =>
                r.Kind == DxfRepairKind.MissingHandle && r.ObjectType == "DICTIONARY" && r.IsFixed
            );
            Assert.Contains(fixedReport.Repairs, r =>
                r.Kind == DxfRepairKind.BrokenDictionaryEntry
                && r.EntryName == "BAD_GRP"
                && r.TargetHandle == "FACE"
                && r.Action == DxfRepairAction.EntryRemoved
            );
            Assert.Equal(1, editedLine.ColorIndex);
            Assert.DoesNotContain("BAD_GRP", open.ToText());

            Assert.Empty(open.Audit(false).Repairs);
            Intact(open);
            Rereads(open);
        }

        [Fact]
        public void DictionaryEntryPointingAtDwgObjectOfUnreadClass_IsKeptByAudit_WhileTrulyMissingHandleIsRemoved()
        {
            byte[] dwg = BuildR2000DwgWithUnreadClass(
                "EEE1",
                "SKIPPED_OBJ",
                out List<string> recs,
                out int groupDict,
                out string groupHandle
            );

            // 1. Only the skipped-class entry: DwgReader leaves UNREADX out, and Audit finds 0 errors and keeps the
            //    entry through both the stream and path overloads of DwgReader.Open.
            DxfDatabase opened = DwgReader.Open(new MemoryStream(dwg, false));
            Assert.DoesNotContain("\nUNREADX\n", opened.ToText());
            Assert.Contains("SKIPPED_OBJ", opened.ToText());
            Assert.Empty(opened.Audit(false).Repairs);
            Assert.Empty(opened.Audit(true).Repairs);
            Assert.Contains("SKIPPED_OBJ", opened.ToText());

            string pathDir = Path.Combine(Path.GetTempPath(), "ghfu14-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(pathDir);
            try
            {
                string dwgPath = Path.Combine(pathDir, "unread.dwg");
                File.WriteAllBytes(dwgPath, dwg);
                DxfDatabase openedByPath = DwgReader.Open(dwgPath);
                Assert.DoesNotContain("\nUNREADX\n", openedByPath.ToText());
                Assert.Contains("SKIPPED_OBJ", openedByPath.ToText());
                Assert.Empty(openedByPath.Audit(false).Repairs);
                Assert.Empty(openedByPath.Audit(true).Repairs);
                Assert.Contains("SKIPPED_OBJ", openedByPath.ToText());
            }
            finally
            {
                if (Directory.Exists(pathDir))
                {
                    Directory.Delete(pathDir, true);
                }
            }

            // 2. Same DWG with a second entry ("MISSING_OBJ" -> EEE2) whose object is absent from the DWG's object map:
            //    Audit flags and removes only MISSING_OBJ while keeping SKIPPED_OBJ.
            string absentHandle = "EEE2";
            recs[groupDict] = recs[groupDict] + "  3\nMISSING_OBJ\n350\n" + absentHandle + "\n";
            recs.Insert(
                recs.Count - 2,
                "  0\nXRECORD\n  5\n"
                    + absentHandle
                    + "\n330\n"
                    + groupHandle
                    + "\n100\nAcDbXrecord\n280\n1\n  1\ngone\n"
            );
            byte[] dwgWithMissing = DwgWriter.ToDwg(string.Concat(recs), "AC1015");
            RenameR2000DwgClass(dwgWithMissing, "XRECORD", "UNREADX");

            DwgContainer container = DwgContainer.Read(dwgWithMissing);
            Assert.Equal(1, container.ObjectMap.RemoveAll(pair => pair.Key == 0xEEE2UL));
            byte[] dxfBytes = DwgTranscoder.ToDxfBuffer(container, out int dxfLen, out HashSet<ulong> skipped);
            DxfDatabase openedWithMissing = DxfDatabase.Open(dxfBytes, dxfLen);
            openedWithMissing.File.SetSkippedHandles(skipped);

            DxfRepairReport found = openedWithMissing.Audit(false);
            DxfRepair one = Assert.Single(found.Repairs);
            Assert.Equal(DxfRepairKind.BrokenDictionaryEntry, one.Kind);
            Assert.Equal("MISSING_OBJ", one.EntryName);
            Assert.Equal(absentHandle, one.TargetHandle);
            Assert.Equal(DxfRepairAction.Reported, one.Action);
            Assert.True(one.IsFixable);

            DxfRepairReport repaired = openedWithMissing.Audit(true);
            DxfRepair fixedOne = Assert.Single(repaired.Repairs);
            Assert.Equal("MISSING_OBJ", fixedOne.EntryName);
            Assert.Equal(DxfRepairAction.EntryRemoved, fixedOne.Action);
            Assert.True(fixedOne.IsFixed);

            string after = openedWithMissing.ToText();
            Assert.Contains("SKIPPED_OBJ", after);
            Assert.DoesNotContain("MISSING_OBJ", after);
            Assert.Empty(openedWithMissing.Audit(false).Repairs);
        }

        [Fact]
        public void DwgWithUnreadClassObject_SavedAsDxf_AuditsCleanOnReopen_WithoutChangingInMemoryDrawing()
        {
            byte[] dwg = BuildR2000DwgWithUnreadClass("EEE1", "SKIPPED_OBJ", out _, out _, out _);
            DxfDatabase opened = DwgReader.Open(new MemoryStream(dwg, false));
            string inMemoryBefore = opened.ToText();
            Assert.Contains("SKIPPED_OBJ", inMemoryBefore);
            Assert.Empty(opened.Audit(false).Repairs);

            // Save as DXF (default stream twice, explicit same-version, cross-version AC1032): every reopened DXF
            // audits 0 and repeated saves produce identical bytes.
            byte[] firstSave;
            using (var saved = new MemoryStream())
            {
                opened.Save(saved);
                firstSave = saved.ToArray();
                saved.Position = 0;
                DxfDatabase reopened = DxfDatabase.Open(saved);
                Assert.Empty(reopened.Audit(false).Repairs);
                Assert.DoesNotContain("SKIPPED_OBJ", reopened.ToText());
            }

            using (var savedAgain = new MemoryStream())
            {
                opened.Save(savedAgain);
                Assert.Equal(firstSave, savedAgain.ToArray());
            }

            using (var savedSame = new MemoryStream())
            {
                opened.Save(savedSame, "AC1015");
                savedSame.Position = 0;
                DxfDatabase reopened = DxfDatabase.Open(savedSame);
                Assert.Empty(reopened.Audit(false).Repairs);
                Assert.DoesNotContain("SKIPPED_OBJ", reopened.ToText());
            }

            using (var savedUpgraded = new MemoryStream())
            {
                opened.Save(savedUpgraded, "AC1032");
                savedUpgraded.Position = 0;
                DxfDatabase reopened = DxfDatabase.Open(savedUpgraded);
                Assert.Empty(reopened.Audit(false).Repairs);
                Assert.DoesNotContain("SKIPPED_OBJ", reopened.ToText());
            }

            // In-memory drawing is never modified by saving as DXF.
            Assert.Equal(inMemoryBefore, opened.ToText());
            Assert.Empty(opened.Audit(false).Repairs);

            // Editing after a save invalidates the completion cache: the edit is saved while skipped entries stay omitted.
            opened.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 0, 0)));
            using (var savedAfterEdit = new MemoryStream())
            {
                opened.Save(savedAfterEdit);
                savedAfterEdit.Position = 0;
                DxfDatabase reopened = DxfDatabase.Open(savedAfterEdit);
                Assert.Empty(reopened.Audit(false).Repairs);
                Assert.DoesNotContain("SKIPPED_OBJ", reopened.ToText());
                Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
            }

            Assert.Contains("SKIPPED_OBJ", opened.ToText());

            // Path overloads (DwgReader.Open(path) -> Save(path) -> DxfDatabase.Open(path)) behave identically.
            string dir = Path.Combine(Path.GetTempPath(), "ghfu21-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string dwgPath = Path.Combine(dir, "unread.dwg");
                string dxfPath = Path.Combine(dir, "unread.dxf");
                File.WriteAllBytes(dwgPath, dwg);
                DxfDatabase fromPath = DwgReader.Open(dwgPath);
                fromPath.Save(dxfPath);
                DxfDatabase reopenedFromPath = DxfDatabase.Open(dxfPath);
                Assert.Empty(reopenedFromPath.Audit(false).Repairs);
                Assert.DoesNotContain("SKIPPED_OBJ", reopenedFromPath.ToText());
                Assert.Contains("SKIPPED_OBJ", fromPath.ToText());
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
        }

        [Fact]
        public void DwgWithUnreadClassAndTrulyMissingEntry_SavedAsDxf_OmitsOnlySkippedEntry()
        {
            BuildR2000DwgWithUnreadClass(
                "EEE1",
                "SKIPPED_OBJ",
                out List<string> recs,
                out int groupDict,
                out string groupHandle
            );
            string absentHandle = "EEE2";
            recs[groupDict] = recs[groupDict] + "  3\nMISSING_OBJ\n350\n" + absentHandle + "\n";
            recs.Insert(
                recs.Count - 2,
                "  0\nXRECORD\n  5\n"
                    + absentHandle
                    + "\n330\n"
                    + groupHandle
                    + "\n100\nAcDbXrecord\n280\n1\n  1\ngone\n"
            );
            byte[] dwg = DwgWriter.ToDwg(string.Concat(recs), "AC1015");
            RenameR2000DwgClass(dwg, "XRECORD", "UNREADX");

            DwgContainer container = DwgContainer.Read(dwg);
            Assert.Equal(1, container.ObjectMap.RemoveAll(pair => pair.Key == 0xEEE2UL));
            byte[] dxfBytes = DwgTranscoder.ToDxfBuffer(container, out int dxfLen, out HashSet<ulong> skipped);
            DxfDatabase opened = DxfDatabase.Open(dxfBytes, dxfLen);
            opened.File.SetSkippedHandles(skipped);

            using (var saved = new MemoryStream())
            {
                opened.Save(saved);
                saved.Position = 0;
                DxfDatabase reopened = DxfDatabase.Open(saved);
                DxfRepair finding = Assert.Single(reopened.Audit(false).Repairs);
                Assert.Equal(DxfRepairKind.BrokenDictionaryEntry, finding.Kind);
                Assert.Equal("MISSING_OBJ", finding.EntryName);
                Assert.Equal(absentHandle, finding.TargetHandle);
            }

            // In-memory drawing still holds both entries until Audit(true) is called.
            Assert.Contains("SKIPPED_OBJ", opened.ToText());
            Assert.Contains("MISSING_OBJ", opened.ToText());
        }

        [Fact]
        public void DrawingWithoutSkippedObjects_SavedAsDxf_KeepsIdenticalBytes()
        {
            var made = new DxfDatabase("AC1032");
            made.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            byte[] dxfOriginal;
            using (var ms = new MemoryStream())
            {
                made.Save(ms);
                dxfOriginal = ms.ToArray();
            }

            DxfDatabase fromDxf = DxfDatabase.Open(new MemoryStream(dxfOriginal, false));
            using (var ms = new MemoryStream())
            {
                fromDxf.Save(ms);
                Assert.Equal(dxfOriginal, ms.ToArray());
            }

            byte[] dwgClean = DwgWriter.ToDwg(made, "AC1032");
            DxfDatabase fromDwg = DwgReader.Open(new MemoryStream(dwgClean, false));
            byte[] transcoded = Encoding.UTF8.GetBytes(fromDwg.ToText());
            using (var ms = new MemoryStream())
            {
                fromDwg.Save(ms);
                Assert.Equal(transcoded, ms.ToArray());
            }
        }

        [Fact]
        public void ObjectOwnedBySkippedDwgHandle_GivesNoBadOwnerInAudit_WhileTrulyMissingOwnerStillReportsBadOwner()
        {
            BuildR2000DwgWithUnreadClass("EEE1", "SKIPPED_OBJ", out List<string> recs, out _, out _);

            // Add an extension DICTIONARY EEE3 whose owner (group 330) is the skipped object EEE1.
            recs.Insert(recs.Count - 2, "  0\nDICTIONARY\n  5\nEEE3\n330\nEEE1\n100\nAcDbDictionary\n281\n1\n");
            byte[] dwg = DwgWriter.ToDwg(string.Concat(recs), "AC1015");
            RenameR2000DwgClass(dwg, "XRECORD", "UNREADX");

            DxfDatabase opened = DwgReader.Open(new MemoryStream(dwg, false));
            string openedLf = opened.ToText().Replace("\r\n", "\n");
            Assert.DoesNotContain("0\nUNREADX\n", openedLf);
            Assert.Contains("5\nEEE3\n330\nEEE1\n", openedLf);
            Assert.Empty(opened.Audit(false).Repairs);
            Assert.Empty(opened.Audit(true).Repairs);

            // Negative control: a second DICTIONARY EEE4 owned by truly missing EEE2 (absent from the DWG object map)
            // still reports BadOwner while EEE3 owned by skipped EEE1 is accepted as live.
            recs.Insert(
                recs.Count - 2,
                "  0\nXRECORD\n  5\nEEE2\n330\n"
                    + ValueOf(recs[Nth(recs, "DICTIONARY", 1)], 5)
                    + "\n100\nAcDbXrecord\n280\n1\n  1\ngone\n"
            );
            recs.Insert(recs.Count - 2, "  0\nDICTIONARY\n  5\nEEE4\n330\nEEE2\n100\nAcDbDictionary\n281\n1\n");
            byte[] dwgWithMissing = DwgWriter.ToDwg(string.Concat(recs), "AC1015");
            RenameR2000DwgClass(dwgWithMissing, "XRECORD", "UNREADX");

            DwgContainer container = DwgContainer.Read(dwgWithMissing);
            Assert.Equal(1, container.ObjectMap.RemoveAll(pair => pair.Key == 0xEEE2UL));
            byte[] dxfBytes = DwgTranscoder.ToDxfBuffer(container, out int dxfLen, out HashSet<ulong> skipped);
            DxfDatabase openedWithMissing = DxfDatabase.Open(dxfBytes, dxfLen);
            openedWithMissing.File.SetSkippedHandles(skipped);

            DxfRepair finding = Assert.Single(openedWithMissing.Audit(false).Repairs);
            Assert.Equal(DxfRepairKind.BadOwner, finding.Kind);
            Assert.Equal("EEE4", finding.Handle);
            Assert.Equal("EEE2", finding.TargetHandle);
        }

        [Fact]
        public void DwgWithReactorAndXData1005ToSkippedHandle_SavedAsDxf_DropsReactorAndNoughtsTheData()
        {
            var made = new DxfDatabase("AC1015");
            var lineSolo = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            var lineMixed = new DxfLine(new GeoPoint3(0, 5, 0), new GeoPoint3(10, 5, 0));
            made.ModelSpace.AppendEntity(lineSolo);
            made.ModelSpace.AppendEntity(lineMixed);
            lineSolo.XData = new[] { new DxfTypedValue(1001, "TESTAPP"), new DxfTypedValue(1005, "EEE1") };
            string soloHandle = lineSolo.Handle;
            string mixedHandle = lineMixed.Handle;

            string dxf = made.ToText();
            if (!dxf.Contains("\nXRECORD\n"))
            {
                int classesEnd = dxf.IndexOf(
                    "  0\nENDSEC\n",
                    dxf.IndexOf("  2\nCLASSES\n", StringComparison.Ordinal),
                    StringComparison.Ordinal
                );
                dxf = dxf.Insert(
                    classesEnd,
                    "  0\nCLASS\n  1\nXRECORD\n  2\nAcDbXrecord\n  3\nObjectDBX Classes\n 90\n0\n280\n0\n281\n0\n"
                );
            }

            List<string> recs = Records(dxf);
            int groupDict = Nth(recs, "DICTIONARY", 1);
            string groupHandle = ValueOf(recs[groupDict], 5);
            SetHandseed(recs, "FFFF");
            recs[groupDict] = recs[groupDict] + "  3\nSKIPPED_OBJ\n350\nEEE1\n";
            recs.Insert(
                recs.Count - 2,
                "  0\nXRECORD\n  5\nEEE1\n330\n" + groupHandle + "\n100\nAcDbXrecord\n280\n1\n  1\ndata\n"
            );

            // Inject {ACAD_REACTORS on lineSolo (only EEE1 -> whole brace group must be dropped) and on lineMixed
            // (EEE1 + live groupHandle -> only 330 EEE1 dropped, brace group and live reactor kept).
            int soloIdx = recs.FindIndex(r =>
                r.StartsWith("  0\nLINE\n", StringComparison.Ordinal) && ValueOf(r, 5) == soloHandle
            );
            int mixedIdx = recs.FindIndex(r =>
                r.StartsWith("  0\nLINE\n", StringComparison.Ordinal) && ValueOf(r, 5) == mixedHandle
            );
            Assert.True(soloIdx >= 0 && mixedIdx >= 0);
            recs[soloIdx] = recs[soloIdx]
                .Replace(
                    "  5\n" + soloHandle + "\n",
                    "  5\n" + soloHandle + "\n102\n{ACAD_REACTORS\n330\nEEE1\n102\n}\n"
                );
            recs[mixedIdx] = recs[mixedIdx]
                .Replace(
                    "  5\n" + mixedHandle + "\n",
                    "  5\n" + mixedHandle + "\n102\n{ACAD_REACTORS\n330\nEEE1\n330\n" + groupHandle + "\n102\n}\n"
                );

            byte[] dwg = DwgWriter.ToDwg(string.Concat(recs), "AC1015");
            RenameR2000DwgClass(dwg, "XRECORD", "UNREADX");

            DxfDatabase opened = DwgReader.Open(new MemoryStream(dwg, false));
            string inMemoryBefore = opened.ToText();
            string inMemoryLf = inMemoryBefore.Replace("\r\n", "\n");
            Assert.Contains("102\n{ACAD_REACTORS\n330\nEEE1\n", inMemoryLf);
            Assert.Contains("1005\nEEE1\n", inMemoryLf);
            Assert.Empty(opened.Audit(false).Repairs);

            byte[] savedFirst;
            using (var ms = new MemoryStream())
            {
                opened.Save(ms);
                savedFirst = ms.ToArray();
            }

            // Saving a second time writes identical bytes.
            using (var ms2 = new MemoryStream())
            {
                opened.Save(ms2);
                Assert.Equal(savedFirst, ms2.ToArray());
            }

            foreach (string targetVersion in new[] { null, "AC1015", "AC1032" })
            {
                using (var ms = new MemoryStream())
                {
                    if (targetVersion == null)
                    {
                        opened.Save(ms);
                    }
                    else
                    {
                        opened.Save(ms, targetVersion);
                    }

                    ms.Position = 0;
                    DxfDatabase reopened = DxfDatabase.Open(ms);
                    Assert.Empty(reopened.Audit(false).Repairs);

                    string savedLf = reopened.ToText().Replace("\r\n", "\n");
                    Assert.DoesNotContain("SKIPPED_OBJ", savedLf);
                    Assert.DoesNotContain("330\nEEE1\n", savedLf);
                    // AutoCAD 2021's AUDIT calls a handle of extended data that names nothing an error: nought is written.
                    Assert.DoesNotContain("1005\nEEE1\n", savedLf);
                    Assert.Contains("1005\n0\n", savedLf);

                    List<DxfLine> lines = reopened.ModelSpace.OfType<DxfLine>().ToList();
                    Assert.Equal(2, lines.Count);
                    Assert.Empty(lines[0].GetPersistentReactorIds());
                    Assert.Contains(lines[0].XData, tv => tv.TypeCode == 1005 && tv.Value == "0");

                    string keptReactor = Assert.Single(lines[1].GetPersistentReactorIds());
                    Assert.Equal(groupHandle, keptReactor, ignoreCase: true);

                    // The solo line's empty {ACAD_REACTORS} brace group was dropped completely; the mixed line keeps its brace group.
                    Assert.DoesNotContain(reopened.File.GroupsOf(lines[0].Item), g =>
                        g.TypeCode == 102 && g.Value == "{ACAD_REACTORS"
                    );
                    Assert.Contains(reopened.File.GroupsOf(lines[1].Item), g =>
                        g.TypeCode == 102 && g.Value == "{ACAD_REACTORS"
                    );
                }
            }

            // In-memory drawing is never modified by saving.
            Assert.Equal(inMemoryBefore, opened.ToText());
            Assert.Empty(opened.Audit(false).Repairs);
        }

        private static byte[] BuildR2000DwgWithUnreadClass(
            string xrecHandle,
            string entryName,
            out List<string> recs,
            out int groupDict,
            out string groupHandle
        )
        {
            // Build an AC1015 drawing with a custom XRECORD referenced from ACAD_GROUP, write to DWG, then rename the
            // XRECORD class in the DWG's CLASSES section to an unread class name of the same length ("UNREADX") so
            // DwgReader genuinely skips decoding that object while keeping its handle in the DWG object map.
            var made = new DxfDatabase("AC1015");
            string dxf = made.ToText();
            if (!dxf.Contains("\nXRECORD\n"))
            {
                int classesEnd = dxf.IndexOf(
                    "  0\nENDSEC\n",
                    dxf.IndexOf("  2\nCLASSES\n", StringComparison.Ordinal),
                    StringComparison.Ordinal
                );
                dxf = dxf.Insert(
                    classesEnd,
                    "  0\nCLASS\n  1\nXRECORD\n  2\nAcDbXrecord\n  3\nObjectDBX Classes\n 90\n0\n280\n0\n281\n0\n"
                );
            }

            recs = Records(dxf);
            groupDict = Nth(recs, "DICTIONARY", 1);
            groupHandle = ValueOf(recs[groupDict], 5);
            SetHandseed(recs, "FFFF");
            recs[groupDict] = recs[groupDict] + "  3\n" + entryName + "\n350\n" + xrecHandle + "\n";
            recs.Insert(
                recs.Count - 2,
                "  0\nXRECORD\n  5\n" + xrecHandle + "\n330\n" + groupHandle + "\n100\nAcDbXrecord\n280\n1\n  1\ndata\n"
            );

            byte[] dwg = DwgWriter.ToDwg(string.Concat(recs), "AC1015");
            RenameR2000DwgClass(dwg, "XRECORD", "UNREADX");
            return dwg;
        }

        [Fact]
        public void MissingTableNameWithInvalidCharacters_ReportsIsFixableFalseBeforeFixing()
        {
            string text = Damaged(r =>
            {
                int line = Nth(r, "LINE", 2);
                r[line] = Group(r[line], 8, "BAD*LAYER");
                return r;
            });

            DxfDatabase open = Opened(Encoding.UTF8.GetBytes(text));
            DxfRepairReport found = open.Audit(false);
            DxfRepair repair = Assert.Single(found.Repairs);
            Assert.Equal(DxfRepairKind.MissingLayer, repair.Kind);
            Assert.False(repair.IsFixable);
            Assert.False(repair.IsFixed);
            Assert.Equal(DxfRepairAction.Reported, repair.Action);

            DxfRepairReport attempted = open.Audit(true);
            DxfRepair still = Assert.Single(attempted.Repairs);
            Assert.False(still.IsFixable);
            Assert.False(still.IsFixed);
            Assert.Equal(DxfRepairAction.Reported, still.Action);
        }

        private static void RenameR2000DwgClass(byte[] dwg, string oldName, string newName)
        {
            // R2000 section locator table starts at 0x15: count (4 bytes), then 9-byte entries (id, seeker, size).
            // Section 1 is CLASSES: 16-byte sentinel, 4-byte dataSize, bit-packed classes, 2-byte CRC16, 16-byte end.
            int count = BitConverter.ToInt32(dwg, 0x15);
            int seeker = -1;

            for (int i = 0; i < count; i++)
            {
                int at = 0x19 + i * 9;
                if (dwg[at] == 1)
                {
                    seeker = BitConverter.ToInt32(dwg, at + 1);
                    break;
                }
            }

            Assert.True(seeker > 0);
            int dataSize = BitConverter.ToInt32(dwg, seeker + 16);
            DwgContainer container = DwgContainer.Read(dwg);
            List<DwgClass> classes = DwgClass.ReadAll(container.Classes, container.Version);

            var writer = new DwgBitWriter();
            bool renamed = false;

            foreach (DwgClass cls in classes)
            {
                bool match = Encoding.ASCII.GetString(cls.DxfName) == oldName;
                byte[] dxfName = match ? Encoding.ASCII.GetBytes(newName) : cls.DxfName;
                renamed |= match;
                writer.BitShort(cls.Number);
                writer.BitShort(cls.ProxyFlags);
                writer.Text(cls.Application);
                writer.Text(cls.CppName);
                writer.Text(dxfName);
                writer.Bit(cls.WasZombie);
                writer.BitShort(cls.IsEntity ? 0x1F2 : 0x1F3);
            }

            Assert.True(renamed);
            byte[] encoded = writer.ToArray();
            Assert.Equal(dataSize, encoded.Length);
            Buffer.BlockCopy(encoded, 0, dwg, seeker + 20, dataSize);

            int crc = DwgCrc.Of(dwg, seeker + 16, 4 + dataSize, DwgCrc.Seed);
            dwg[seeker + 20 + dataSize] = (byte)(crc & 0xFF);
            dwg[seeker + 20 + dataSize + 1] = (byte)((crc >> 8) & 0xFF);
        }

        [Fact]
        public void BytesThatAreNoDxf_GiveAnEmptyDrawing_AndABinaryDxfIsRefused()
        {
            DxfDatabase db = Recovered(
                Encoding.ASCII.GetBytes("This is a letter,\nnot a drawing.\n"),
                out DxfRepairReport report
            );

            Assert.Equal(
                new[]
                {
                    DxfRepairKind.BadGroupCode,
                    DxfRepairKind.Unreadable,
                    DxfRepairKind.Truncated,
                    DxfRepairKind.MissingSection,
                },
                report.Repairs.Select(r => r.Kind).ToArray()
            );
            Assert.Empty(Model(db));
            Rereads(db);

            Assert.Throws<FormatException>(() =>
                Recovered(Encoding.ASCII.GetBytes("AutoCAD Binary DXF\r\n\u001a\0"), out _)
            );
            Assert.Throws<ArgumentNullException>(() => DxfDatabase.Recover((string)null, out _));
        }
    }
}
