using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A body whose count of records holds while its pointers do not: two records swapped, or a pointer to a record of
    /// another kind, past the end, back to its own record or to another of the same kind. AutoCAD 2021 does not open the
    /// DWG such a body is written to, or opens it without the body, so it is left out.
    /// </summary>
    public class DwgSatPointersTests
    {
        private static DxfDatabase Key(string name) =>
            DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key(name), false));

        // The first body of a drawing: the head of its SAT and its records, each ending in its hash.
        private static (List<string> Head, List<string> Records) Body(string name)
        {
            var lines = new List<string>();
            string line = string.Empty;
            string[] text = Key(name).ToText().Replace("\r", string.Empty).Split('\n');
            bool body = false;

            for (int i = 0; i + 1 < text.Length; i += 2)
            {
                string code = text[i].Trim();

                if (code == "0" || code == "100")
                {
                    if (body && lines.Count > 0)
                    {
                        break;
                    }

                    body = text[i + 1] == "AcDbModelerGeometry";
                }
                else if (body && (code == "1" || code == "3"))
                {
                    line += string.Concat(
                        text[i + 1].Replace("^ ", "^").Select(c => c > 32 && c < 127 ? (char)(159 - c) : c)
                    );

                    if (code == "1")
                    {
                        lines.Add(line);
                        line = string.Empty;
                    }
                }
            }

            List<string> records = string.Join("\n", lines.Skip(3))
                .Split('#')
                .Select(r => r.Trim())
                .Where(r => r.Length > 0)
                .Select(r => r + " #")
                .ToList();
            return (lines.Take(3).ToList(), records);
        }

        private static List<string> Lines(List<string> head, List<string> records) =>
            head.Concat(string.Join("\n", records).Split('\n')).ToList();

        private static string NameOf(string record) => record.Split(' ')[0];

        // The number of the n-th record of a name, counted from nought.
        private static int Find(List<string> records, string name, int n = 0) =>
            Enumerable.Range(0, records.Count).Where(i => NameOf(records[i]) == name).ElementAt(n);

        private static int[] Pointers(string record) =>
            Regex.Matches(record, @"\$(-?\d+)").Cast<Match>().Select(m => int.Parse(m.Groups[1].Value)).ToArray();

        // The record with its k-th pointer naming another number.
        private static string Aimed(string record, int k, int to)
        {
            Match pointer = Regex.Matches(record, @"\$-?\d+")[k];
            return record.Substring(0, pointer.Index) + "$" + to + record.Substring(pointer.Index + pointer.Length);
        }

        private static bool Written(List<string> head, List<string> records) =>
            DwgSat.ToSab(Lines(head, records), AcisFormat.For("AC1024"), null) != null;

        // The pointers of a face: its attribute, its pattern, the next face, its loop, its shell, its subshell, its surface.
        [Theory]
        [InlineData("face", 2, "null")] // the chain of faces cut short
        [InlineData("face", 3, "other")] // a loop that is another face's
        [InlineData("face", 4, "edge")] // a record of another kind
        [InlineData("face", 6, "past")]
        [InlineData("face", 6, "self")]
        [InlineData("face", 6, "null")]
        [InlineData("face", 0, "other")] // the attribute of another face
        [InlineData("coedge", 2, "other")] // the next coedge of another loop
        [InlineData("coedge", 4, "other")] // a partner of another edge
        [InlineData("coedge", 5, "other")] // another edge
        [InlineData("edge", 4, "other")] // a coedge of another edge
        [InlineData("edge", 2, "other")] // a vertex the loop does not pass
        [InlineData("vertex", 2, "self")]
        [InlineData("body", 2, "self")]
        public void APointerToTheWrongRecord_IsRefused(string name, int pointer, string to)
        {
            (List<string> head, List<string> records) = Body("acis_AC1024");
            Assert.True(Written(head, records));
            int at = Find(records, name);
            int[] held = Pointers(records[at]);
            int target =
                to == "null" ? -1
                : to == "past" ? records.Count + 3
                : to == "self" ? at
                : to == "edge" ? Find(records, "edge")
                // Another record of the kind the pointer holds, one that is not next to this record in any way.
                : Enumerable
                    .Range(0, records.Count)
                    .Last(i => i != held[pointer] && i != at && NameOf(records[i]) == NameOf(records[held[pointer]]));
            records[at] = Aimed(records[at], pointer, target);

            Assert.False(Written(head, records), name + " " + pointer + " " + to);
        }

        [Fact]
        public void TwoRecordsSwapped_AreRefused()
        {
            (List<string> head, List<string> records) = Body("acis_AC1024");
            int one = Find(records, "vertex");
            int other = Find(records, "loop");
            (records[one], records[other]) = (records[other], records[one]);

            Assert.False(Written(head, records));
        }

        // The coedge an edge names says it has no partner while the other coedge of the edge still names it: AutoCAD 2021
        // does not open the DWG.
        [Fact]
        public void APartnerThatNamesNoneInReturn_IsRefused()
        {
            (List<string> head, List<string> records) = Body("acis_AC1024");
            // The pointers of an edge: its attribute, its pattern, two vertices, its coedge and its curve.
            int coedge = Pointers(records[Find(records, "edge")])[4];
            Assert.True(Pointers(records[coedge])[4] >= 0);
            records[coedge] = Aimed(records[coedge], 4, -1);

            Assert.False(Written(head, records));
        }

        // AutoCAD 2021 opens a body whose vertex names another record as its edge, with the same volume: it is not refused.
        [Fact]
        public void AVertexThatNamesAnotherEdge_IsStillWritten()
        {
            (List<string> head, List<string> records) = Body("acis_AC1024");
            int vertex = Find(records, "vertex");
            int held = Pointers(records[vertex])[2];
            records[vertex] = Aimed(
                records[vertex],
                2,
                Enumerable.Range(0, records.Count).Last(i => i != held && NameOf(records[i]) == "edge")
            );

            Assert.True(Written(head, records));
        }

        // A shell may hold its faces in a subshell. AutoCAD 2021 keeps such a body through its own save, a box 30 by 20 by
        // 10 of volume 6 000 here, so its loops are not left unreached: it is written.
        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ASabWhoseFacesHangFromASubshell_IsInTheDwg(string version)
        {
            var written = new MemoryStream();

            DwgWriter.Write(Key("subshell_AC1032"), written, version);

            written.Position = 0;
            Assert.Single(DwgReader.Open(written).ModelSpace, e => e.DxfName == "3DSOLID");
        }

        // A DWG of R2000 keeps the SAT text of a drawing of R2000 as it is, so the body is asked there too: the surface of its
        // first face aimed at the body leaves that body (the REGION) out. AutoCAD 2021 does not open the
        // DWG that holds it.
        [Fact]
        public void ASatOfR2000WithAPointerAstray_IsLeftOutOfTheDwg()
        {
            string text = Key("solids_AC1015").ToText().Replace("\r", string.Empty);
            int Solids(DxfDatabase database)
            {
                var written = new MemoryStream();
                DwgWriter.Write(database, written, "AC1015");
                written.Position = 0;
                return DwgReader.Open(written).ModelSpace.Count(e => e.DxfName == "3DSOLID" || e.DxfName == "REGION");
            }

            // A character but a space stands in DXF as 159 less it, and the caret that gives as a caret and a space.
            string Turned(string line) => string.Concat(line.Select(c => c > 32 && c < 127 ? (char)(159 - c) : c));

            var lines = text.Split('\n').ToList();
            int at = Enumerable
                .Range(0, lines.Count - 1)
                .First(i =>
                    lines[i].Trim() == "1" && Turned(lines[i + 1]).StartsWith("face ", StringComparison.Ordinal)
                );
            string face = Turned(lines[at + 1].Replace("^ ", "^"));
            Match surface = Regex.Matches(face, @"\$-?\d+").Cast<Match>().Last();
            face = face.Substring(0, surface.Index) + "$0" + face.Substring(surface.Index + surface.Length);
            lines[at + 1] = Turned(face).Replace("^", "^ ");
            int sound = Solids(DxfDatabase.Parse(text));

            Assert.True(sound > 1);
            Assert.Equal(sound - 1, Solids(DxfDatabase.Parse(string.Join("\n", lines))));
        }

        // So is one that has lost its last records, whose pointers then run past the end: AutoCAD 2021 does not open that
        // DWG either.
        [Fact]
        public void ASatOfR2000CutShort_IsLeftOutOfTheDwg()
        {
            string text = Key("solids_AC1015").ToText().Replace("\r", string.Empty);
            int Bodies(DxfDatabase database)
            {
                var written = new MemoryStream();
                DwgWriter.Write(database, written, "AC1015");
                written.Position = 0;
                return DwgReader.Open(written).ModelSpace.Count(e => e.DxfName == "3DSOLID" || e.DxfName == "REGION");
            }

            var lines = text.Split('\n').ToList();
            int first = lines.FindIndex(l => l == "AcDbModelerGeometry");
            // The groups 1 of its SAT stand one after another; the first code past them ends the text.
            int end = Enumerable
                .Range(first + 1, lines.Count - first - 2)
                .First(i => i % 2 == 0 && lines[i].Trim() == "1");

            while (lines[end].Trim() == "1" || lines[end].Trim() == "3")
            {
                end += 2;
            }

            int sound = Bodies(DxfDatabase.Parse(text));
            // The last four lines of the first body's SAT, each a code and its value.
            lines.RemoveRange(end - 8, 8);

            Assert.True(sound > 1);
            Assert.Equal(sound - 1, Bodies(DxfDatabase.Parse(string.Join("\n", lines))));
        }

        // The SAB a drawing of R2013 and later holds goes into a DWG as it is, so it is asked there too: a pointer past the
        // end leaves that body out, and the others are in the DWG.
        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ASabWithAPointerAstray_IsLeftOutOfTheDwg(string version)
        {
            string text = Key("acis_AC1032").ToText().Replace("\r", string.Empty);
            int Solids(DxfDatabase database)
            {
                var written = new MemoryStream();
                DwgWriter.Write(database, written, version);
                written.Position = 0;
                return DwgReader.Open(written).ModelSpace.Count(e => e.DxfName == "3DSOLID");
            }

            int sound = Solids(DxfDatabase.Parse(text));
            var lines = text.Split('\n').ToList();
            // The data of the first 3DSOLID: the record of the data store that names its handle (320), then its hex (310).
            string handle = DxfDatabase.Parse(text).ModelSpace.First(e => e.DxfName == "3DSOLID").Handle;
            int named = Enumerable.Range(0, lines.Count - 1).First(i => lines[i] == "320" && lines[i + 1] == handle);
            int first = lines.FindIndex(named + 2, l => l.Trim() == "310") + 1;
            string hex = lines[first] + lines[first + 2];
            // Tag 0C and four bytes is a pointer; the first one naming a record is aimed far past the last.
            Match pointer = Regex.Matches(hex, "0C[0-9A-F]{2}000000").Cast<Match>().First(m => m.Index % 2 == 0);
            string aimed = hex.Substring(0, pointer.Index) + "0C00700000" + hex.Substring(pointer.Index + 10);
            lines[first] = aimed.Substring(0, lines[first].Length);
            lines[first + 2] = aimed.Substring(lines[first].Length);

            Assert.Equal(sound - 1, Solids(DxfDatabase.Parse(string.Join("\n", lines))));
        }
    }
}
