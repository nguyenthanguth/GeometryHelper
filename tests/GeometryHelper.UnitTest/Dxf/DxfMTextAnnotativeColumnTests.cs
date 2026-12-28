using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The columns of an annotative MTEXT, which AutoCAD 2021 keeps in the context of each scale and not in the MTEXT's record.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made anncolumns: 166 in three static columns 60 wide with a gutter of 10, given two of 70 and 14 at 1:2;
    /// 16D in dynamic columns of their own heights; 179 in static columns and not annotative. All at 1:1 and, the first three,
    /// at 1:2.
    /// </remarks>
    public class DxfMTextAnnotativeColumnTests
    {
        private static DxfDatabase Drawing() =>
            DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("anncolumns_AC1032")));

        private static DxfMText Text(DxfDatabase db, string handle) =>
            db.ModelSpace.OfType<DxfMText>().Single(t => t.Handle == handle);

        private static DxfDatabase Saved(DxfDatabase db, bool dwg) =>
            dwg
                ? DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, "AC1032", out _)))
                : DxfDatabase.Parse(db.ToText());

        // The records of one type of a DXF text, each its pairs of code and value.
        private static List<List<(string Code, string Value)>> Records(string dxf, string type)
        {
            string[] lines = dxf.Replace("\r", string.Empty).Split('\n');
            var records = new List<List<(string, string)>>();
            List<(string, string)> current = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    current = lines[i + 1].Trim() == type ? new List<(string, string)>() : null;

                    if (current != null)
                    {
                        records.Add(current);
                    }
                }
                else
                {
                    current?.Add((code, lines[i + 1].Trim()));
                }
            }

            return records;
        }

        // The columns each context of an MTEXT holds: scale 1:1 first, as the drawing lists them.
        private static List<string> Contexts(DxfDatabase db, DxfMText text) =>
            Records(db.ToText(), "ACDB_MTEXTOBJECTCONTEXTDATA_CLASS")
                // The context's point is the MTEXT's.
                .Where(c => Math.Abs(Number(c.First(g => g.Code == "11").Value) - text.Location.X) < 1E-6)
                .Select(c =>
                    string.Join(
                        " ",
                        c.SkipWhile(g => g.Code != "71")
                            .TakeWhile(g => g.Code != "1001")
                            .Select(g => g.Code + ":" + Number(g.Value).ToString("0.###"))
                    )
                )
                .ToList();

        private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheColumnsOfTheContextShown_AreRead(bool dwg)
        {
            DxfDatabase db = dwg ? Saved(Drawing(), true) : Drawing();

            DxfMText fixedCount = Text(db, "166");
            Assert.Equal(DxfColumnType.StaticColumns, fixedCount.ColumnType);
            Assert.Equal(3, fixedCount.ColumnCount);
            Assert.Equal(60.0, fixedCount.ColumnWidth, 9);
            Assert.Equal(10.0, fixedCount.ColumnGutterWidth, 9);
            Assert.False(fixedCount.ColumnAutoHeight);
            Assert.Equal(200.0, fixedCount.Width, 9);

            DxfMText filled = Text(db, "16D");
            Assert.Equal(DxfColumnType.DynamicColumns, filled.ColumnType);
            Assert.False(filled.ColumnAutoHeight);
            Assert.Equal(1, filled.ColumnCount);
            Assert.Equal(60.0, filled.ColumnWidth, 9);
            Assert.Equal(0.0, filled.GetColumnHeight(0), 9);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AColumnWidthSet_IsTheShownScalesAlone(bool dwg)
        {
            DxfDatabase db = Drawing();
            DxfMText text = Text(db, "166");

            text.ColumnWidth = 50.0;

            DxfDatabase again = Saved(db, dwg);
            DxfMText read = Text(again, "166");
            Assert.Equal(50.0, read.ColumnWidth, 9);
            Assert.Equal(170.0, read.Width, 9);
            Assert.Equal(3, read.ColumnCount);
            Assert.Equal(
                new[] { "71:1 72:3 44:50 45:10 73:0 74:0", "71:1 72:2 44:70 45:14 73:0 74:0" },
                Contexts(again, read)
            );
        }

        [Fact]
        public void TheRecordOfAnAnnotativeMText_IsGivenNoEmbeddedObject()
        {
            DxfDatabase db = Drawing();

            Text(db, "166").SetStaticColumns(40.0, 5.0, 4);

            var record = Records(db.ToText(), "MTEXT")[0];
            Assert.DoesNotContain(record, g => g.Code == "101");
            Assert.Equal(175.0, Text(db, "166").Width, 9);
        }

        [Fact]
        public void AScale_StretchesTheColumnsOfEveryScale()
        {
            DxfDatabase db = Drawing();
            DxfMText text = Text(db, "166");

            text.TransformBy(GeoTransform3.Scaling(2.0));

            Assert.Equal(120.0, text.ColumnWidth, 9);
            Assert.Equal(20.0, text.ColumnGutterWidth, 9);
            Assert.Equal(400.0, text.Width, 9);
            Assert.Equal(
                new[] { "71:1 72:3 44:120 45:20 73:0 74:0", "71:1 72:2 44:140 45:28 73:0 74:0" },
                Contexts(db, text)
            );
        }

        [Fact]
        public void ColumnsTakenOut_AreGoneFromTheShownScale()
        {
            DxfDatabase db = Drawing();

            Text(db, "166").ColumnType = DxfColumnType.NoColumns;

            Assert.Equal(DxfColumnType.NoColumns, Text(Saved(db, false), "166").ColumnType);
        }

        [Theory]
        [InlineData("166")]
        [InlineData("16D")]
        public void AnMTextTakenOutOfAnnotation_KeepsTheColumnsItShowed(string handle)
        {
            DxfDatabase db = Drawing();
            DxfMText text = Text(db, handle);
            DxfColumnType type = text.ColumnType;

            text.Annotative = DxfAnnotativeStates.False;

            DxfMText read = Text(Saved(db, false), handle);
            Assert.Equal(DxfAnnotativeStates.False, read.Annotative);
            Assert.Equal(type, read.ColumnType);
            Assert.Equal(60.0, read.ColumnWidth, 9);
            Assert.Equal(10.0, read.ColumnGutterWidth, 9);
        }

        [Fact]
        public void ColumnsOfAnMTextMadeAnnotative_GoIntoItsContext_AndScaleWithANewOne()
        {
            DxfDatabase db = Drawing();
            DxfMText text = Text(db, "179");
            var scale = (DxfAnnotationScale)
                db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").GetContext("1:2");

            text.Annotative = DxfAnnotativeStates.True;
            text.AddContext(scale);

            // AutoCAD 2021 holds 60 and 10 at 1:1 and, a scale of 1:2 added, 120 and 20 there.
            Assert.Equal(
                new[] { "71:1 72:3 44:60 45:10 73:0 74:0", "71:1 72:3 44:120 45:20 73:0 74:0" },
                Contexts(db, text)
            );
            Assert.Equal(DxfColumnType.StaticColumns, Text(Saved(db, false), "179").ColumnType);
        }

        // anncolumnshalf, made by AutoCAD 2021 at 1:2 and given 1:1: the default context is 1:2's and the one shown 1:1's. 155 is
        // in static columns, three of 60 at 1:2 and two of 45 with a gutter of 7 at 1:1. R2013 keeps those of 1:1 in the record.
        private static DxfDatabase Halved(string version) =>
            DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("anncolumnshalf_" + version)));

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void AColumnWidthSet_WhereTheScaleShownIsNotTheDefault_IsReadBack(string version)
        {
            DxfDatabase db = Halved(version);
            DxfMText text = Text(db, "155");
            Assert.Equal(45.0, text.ColumnWidth, 9);

            text.ColumnWidth = 50.0;

            Assert.Equal(50.0, text.ColumnWidth, 9);
            Assert.Equal(50.0, Text(Saved(db, false), "155").ColumnWidth, 9);
            Assert.Equal(2, text.ColumnCount);
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ColumnsTakenOut_WhereTheScaleShownIsNotTheDefault_AreGone(string version)
        {
            DxfDatabase db = Halved(version);

            Text(db, "155").ColumnType = DxfColumnType.NoColumns;

            Assert.Equal(DxfColumnType.NoColumns, Text(Saved(db, false), "155").ColumnType);
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void TheShownScaleErased_TheColumnsAreThoseOfTheScaleLeft(string version)
        {
            DxfDatabase db = Halved(version);
            DxfMText text = Text(db, "155");

            text.RemoveContext(
                (DxfAnnotationScale)
                    db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").GetContext("1:1")
            );

            Assert.Equal(3, text.ColumnCount);
            Assert.Equal(60.0, text.ColumnWidth, 9);
        }

        [Theory]
        [InlineData("AC1021", false)]
        [InlineData("AC1024", false)]
        [InlineData("AC1027", false)]
        [InlineData("AC1027", true)]
        public void SavedToAnOlderVersion_TheRecordHoldsTheColumnsShown(string version, bool dwg)
        {
            DxfDatabase db = Drawing();
            DxfDatabase again;

            if (dwg)
            {
                again = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, version, out _)));
            }
            else
            {
                var stream = new MemoryStream();
                db.Save(stream, version);
                again = DxfDatabase.Open(new MemoryStream(stream.ToArray()));
            }

            // AutoCAD 2021 saving as R2013 gives the record the column data of the scale shown.
            var record = Records(again.ToText(), "MTEXT")[0];
            Assert.Contains(record, g => g.Value == "ACAD_MTEXT_COLUMN_INFO_BEGIN");
            Assert.Equal(3, Text(again, "166").ColumnCount);
            Assert.Equal(60.0, Text(again, "166").ColumnWidth, 9);

            // The drawing saved is left as it was.
            Assert.DoesNotContain(Records(db.ToText(), "MTEXT")[0], g => g.Value == "ACAD_MTEXT_COLUMN_INFO_BEGIN");
        }

        [Fact]
        public void AnMTextOfAnOlderVersionTakenOutOfAnnotation_KeepsTheColumnsOfTheCurrentScale()
        {
            // Its record holds no column data: where the default scale is not the one shown, a save down writes none. AutoCAD 2021's
            // CHPROP Annotative No on this drawing, default scale 1:2 and CANNOSCALE 1:1, leaves two columns 45 wide, 97 in all.
            var stream = new MemoryStream();
            Halved("AC1032").Save(stream, "AC1027");
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(stream.ToArray()));

            Text(db, "155").Annotative = DxfAnnotativeStates.False;

            DxfMText read = Text(Saved(db, false), "155");
            Assert.Equal(DxfColumnType.StaticColumns, read.ColumnType);
            Assert.Equal(45.0, read.ColumnWidth, 9);
        }

        [Fact]
        public void AColumnOfNoHeightOfItsOwn_ReadFromADwg_IsNought()
        {
            // AutoCAD 2021's DWG holds such a height as less than nought, -280 for words 280 high, and its DXF writes 0.
            // The context of 15C (45 wide, reversed) is given -28 for its height of nought.
            DxfDatabase db = Halved("AC1032");
            string written = db.ToText().Replace("\r\n", "\n");
            int context = written.IndexOf("\n 45\n5.0\n 73\n     0\n 74\n     1\n 46\n0.0\n", StringComparison.Ordinal);
            Assert.True(context > 0, "The context of 15C as written.");
            int height = written.IndexOf(
                "\n0.0\n",
                written.IndexOf(" 46\n", context, StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            DxfDatabase held = DxfDatabase.Parse(written.Remove(height + 1, 3).Insert(height + 1, "-28.0"));
            Assert.Equal(-28.0, Text(held, "15C").GetColumnHeight(0), 9);

            Assert.Equal(0.0, Text(Saved(held, true), "15C").GetColumnHeight(0), 9);
        }
    }
}
