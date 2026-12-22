using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    public class DwgTableSuppressedRowTests
    {
        /// <summary>A drawing of one table that leaves its title, its header or both out of its own.</summary>
        private static DxfDatabase LeftOut(bool title, bool header)
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfTable(GeoPoint3.Origin, 4, 3, 10.0, 30.0));
            int flags = (title ? 0 : 1) | (header ? 0 : 2);
            string text = db.ToText().Replace("\r\n", "\n");
            const string none = " 93\n        0\n 94\n        0\n 95\n        0\n 96\n        0\n";
            int at = text.IndexOf(
                " 93\n",
                text.IndexOf("100\nAcDbTable\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            int end = text.IndexOf("141\n", at, StringComparison.Ordinal);
            string own =
                none.Replace(" 93\n        0\n", $" 93\n        {flags}\n")
                + (title ? "" : "280\n     1\n")
                + (header ? "" : "281\n     1\n");
            db = DxfDatabase.Parse(text.Substring(0, at) + own + text.Substring(end));
            DxfTable table = db.ModelSpace.OfType<DxfTable>().Single();
            Assert.Equal((!title, !header), (table.IsTitleSuppressed, table.IsHeaderSuppressed));
            return db;
        }

        /// <summary>
        /// The same through a DXF of R2007, which holds the table's own 280 as AutoCAD 2021 writes it: the version of the
        /// table's data, a 280 of R2010, is the first group of the table alone.
        /// </summary>
        [Theory]
        [InlineData("AC1015", false, false)]
        [InlineData("AC1018", false, false)]
        [InlineData("AC1021", true, false)]
        [InlineData("AC1021", false, true)]
        [InlineData("AC1021", false, false)]
        public void TheTitleAndHeaderATableLeavesOut_StayLeftOutInADxfOfAnOlderVersion(
            string version,
            bool title,
            bool header
        )
        {
            var stream = new MemoryStream();
            LeftOut(title, header).Save(stream, version);
            stream.Position = 0;
            DxfTable back = DxfDatabase
                .Parse(System.Text.Encoding.UTF8.GetString(stream.ToArray()))
                .ModelSpace.OfType<DxfTable>()
                .Single();

            Assert.Equal((!title, !header), (back.IsTitleSuppressed, back.IsHeaderSuppressed));
        }

        /// <summary>
        /// A table that leaves its title, its header or both out of its own, as AutoCAD 2021 writes it in DXF (93 1, 2 or 3,
        /// then 280 and 281), keeps that through DWG, where the rows' cell styles say it.
        /// </summary>
        [Theory]
        [InlineData("AC1021", true, false)]
        [InlineData("AC1021", false, true)]
        [InlineData("AC1021", false, false)]
        [InlineData("AC1024", true, false)]
        [InlineData("AC1024", false, true)]
        [InlineData("AC1024", false, false)]
        [InlineData("AC1032", true, true)]
        [InlineData("AC1032", true, false)]
        [InlineData("AC1032", false, true)]
        [InlineData("AC1032", false, false)]
        public void TheTitleAndHeaderATableLeavesOut_StayLeftOutThroughDwg(string version, bool title, bool header)
        {
            DxfDatabase db = LeftOut(title, header);

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfTable back = DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single();

            Assert.Equal((!title, !header), (back.IsTitleSuppressed, back.IsHeaderSuppressed));
        }

        /// <summary>A table that says of its own that its header is shown (93 2, 281 0) shows it through DWG.</summary>
        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void AHeaderATableSaysItShows_IsShownThroughDwg(string version)
        {
            string text = LeftOut(true, false).ToText().Replace("\r\n", "\n");
            Assert.Contains("281\n     1\n", text);
            DxfDatabase db = DxfDatabase.Parse(text.Replace("281\n     1\n", "281\n     0\n"));
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;

            Assert.False(DwgReader.Open(stream).ModelSpace.OfType<DxfTable>().Single().IsHeaderSuppressed);
        }

        public static TheoryData<bool, bool, int, int> StylesAndOwnValues()
        {
            var data = new TheoryData<bool, bool, int, int>();

            foreach (bool styleTitle in new[] { false, true })
            {
                foreach (bool styleHeader in new[] { false, true })
                {
                    foreach (int ownTitle in new[] { -1, 0, 1 })
                    {
                        foreach (int ownHeader in new[] { -1, 0, 1 })
                        {
                            data.Add(styleTitle, styleHeader, ownTitle, ownHeader);
                        }
                    }
                }
            }

            return data;
        }

        /// <summary>
        /// A row is left out where the table says 1 or its table style leaves it out, an own 0 not bringing it back, as
        /// AutoCAD 2021 reads the DXF of each of these (measured on four styles, the table's own 280 and 281 absent, 0 and 1);
        /// a DWG of each version keeps that.
        /// </summary>
        /// <param name="styleTitle">Whether the style leaves the title out.</param>
        /// <param name="styleHeader">Whether the style leaves the header out.</param>
        /// <param name="ownTitle">The table's own 280; -1 for none.</param>
        /// <param name="ownHeader">The table's own 281; -1 for none.</param>
        [Theory]
        [MemberData(nameof(StylesAndOwnValues))]
        public void WhatTheStyleAndTheTableLeaveOut_StaysLeftOutThroughDwg(
            bool styleTitle,
            bool styleHeader,
            int ownTitle,
            int ownHeader
        )
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            var style = new DxfTableStyle { IsTitleSuppressed = styleTitle, IsHeaderSuppressed = styleHeader };
            db.TableStyleDictionary.SetAt("GH", style);
            var table = new DxfTable(GeoPoint3.Origin, 4, 3, 10.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.TableStyle = style;

            // The table's own flags (93) and values, which AutoCAD 2021 writes before the heights.
            int flags = (ownTitle < 0 ? 0 : 1) | (ownHeader < 0 ? 0 : 2);
            string text = db.ToText().Replace("\r\n", "\n");
            int at = text.IndexOf(
                " 93\n",
                text.IndexOf("100\nAcDbTable\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            int end = text.IndexOf("141\n", at, StringComparison.Ordinal);
            string own =
                $" 93\n        {flags}\n 94\n        0\n 95\n        0\n 96\n        0\n"
                + (ownTitle < 0 ? "" : $"280\n     {ownTitle}\n")
                + (ownHeader < 0 ? "" : $"281\n     {ownHeader}\n");
            db = DxfDatabase.Parse(text.Substring(0, at) + own + text.Substring(end));
            (bool, bool) expected = (styleTitle || ownTitle == 1, styleHeader || ownHeader == 1);
            DxfTable read = db.ModelSpace.OfType<DxfTable>().Single();
            Assert.Equal(expected, (read.IsTitleSuppressed, read.IsHeaderSuppressed));
            var wrong = new List<string>();

            foreach (string version in new[] { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" })
            {
                var stream = new MemoryStream();
                DwgWriter.Write(db, stream, version);
                stream.Position = 0;
                DxfDatabase opened = DwgReader.Open(stream);
                DxfTable back = opened.ModelSpace.OfType<DxfTable>().Single();

                if ((back.IsTitleSuppressed, back.IsHeaderSuppressed) != expected)
                {
                    wrong.Add($"{version} {(back.IsTitleSuppressed, back.IsHeaderSuppressed)}");
                }

                // Before R2010 the table's own title bit holds its value, which AutoCAD 2021 reads over the style's: a
                // title the style leaves out takes no own 280 of 0.
                if (string.CompareOrdinal(version, "AC1024") < 0 && styleTitle && ownTitle == 0)
                {
                    string[] lines = opened.ToText().Replace("\r\n", "\n").Split('\n');
                    int from = Array.IndexOf(lines, "AcDbTable");

                    while (lines[from - 1].Trim() != "100")
                    {
                        from = Array.IndexOf(lines, "AcDbTable", from + 1);
                    }

                    int flag = from + 1;

                    while (lines[flag].Trim() != "93")
                    {
                        flag += 2;
                    }

                    string value = lines[flag + 1];

                    if ((int.Parse(value, CultureInfo.InvariantCulture) & 1) != 0)
                    {
                        wrong.Add($"{version} own title 93 {value.Trim()}");
                    }
                }
            }

            Assert.Empty(wrong);
        }
    }
}
