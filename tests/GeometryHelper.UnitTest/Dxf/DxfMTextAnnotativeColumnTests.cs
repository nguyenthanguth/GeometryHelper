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
    }
}
