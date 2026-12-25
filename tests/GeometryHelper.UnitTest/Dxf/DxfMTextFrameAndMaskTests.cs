using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The background mask and the text frame of an MTEXT, held to the records AutoCAD 2021 writes and to what it opens: it
    /// discards a drawing whose MTEXT has 63, 45 or 441 without a background, lacks them on a frame alone in R2018, or has
    /// flag 2 of group 90 without flag 1; and it reads the frame data of R2018 only of a drawing that names its maintenance
    /// release, 174.
    /// </summary>
    public class DxfMTextFrameAndMaskTests
    {
        private static readonly string[] Older = { "AC1018", "AC1021", "AC1024", "AC1027" };

        private static DxfDatabase Drawing(string version, out DxfMText text)
        {
            var db = new DxfDatabase(version);
            text = new DxfMText
            {
                Contents = "abc",
                TextHeight = 2.5,
                Width = 30.0,
            };
            db.ModelSpace.AppendEntity(text);
            return db;
        }

        /// <summary>The groups of the MTEXT's own in the saved text, those of a background alone, as <c>code=value</c>.</summary>
        private static string Fill(string dxf)
        {
            string record = Records(dxf).Single(r => r.StartsWith("  0\nMTEXT\n", StringComparison.Ordinal));
            string[] lines = record.Split('\n');
            var found = new List<string>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim(), System.Globalization.CultureInfo.InvariantCulture);

                if (code == 1001 || code == 101)
                {
                    break;
                }

                if (code == 90 || code == 63 || code == 45 || code == 441 || code == 421 || code == 431)
                {
                    found.Add(code + "=" + lines[i + 1].Trim());
                }
            }

            return string.Join(" ", found);
        }

        private static string Saved(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                return System.Text.Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
            }
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void AMaskSwitchedOffAgain_LeavesNoGroupOfItsOwn(string version)
        {
            DxfDatabase db = Drawing(version, out DxfMText text);

            text.BackgroundFill = true;
            text.BackgroundFillColor = DxfColor.OfRgb(0x0AC81E, "Green$Book", 102);
            text.BackgroundFill = false;

            Assert.Equal(string.Empty, Fill(db.ToText()));
        }

        [Fact]
        public void AMTextOfNoMask_IsGivenOne_InADrawingOfR2000()
        {
            DxfDatabase db = Drawing("AC1015", out DxfMText text);

            text.BackgroundFill = true;
            text.BackgroundFillColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 2);

            Assert.True(text.BackgroundFill);
            DxfMText again = DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfMText>().Single();
            Assert.True(again.BackgroundFill);
            Assert.Equal(2, (int)again.BackgroundFillColor.ColorIndex);
        }

        [Fact]
        public void AFrameSwitchedOffAgain_LeavesNoGroupOfItsOwn()
        {
            DxfDatabase db = Drawing("AC1032", out DxfMText text);

            text.ShowBorders = true;
            text.ShowBorders = false;

            Assert.Equal(string.Empty, Fill(db.ToText()));
        }

        [Theory]
        [InlineData("AC1018", "")]
        [InlineData("AC1027", "90=16")]
        [InlineData("AC1032", "90=16 63=1 45=2 441=0")]
        public void AMaskSwitchedOffUnderAFrame_LeavesWhatTheVersionHoldsOfAFrameAlone(string version, string expected)
        {
            DxfDatabase db = Drawing(version, out DxfMText text);

            text.BackgroundFill = true;
            text.BackgroundFillColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 1);
            text.BackgroundScaleFactor = 2.0;
            text.ShowBorders = true;
            text.BackgroundFill = false;

            string fill = Fill(db.ToText());
            Assert.Equal(expected.Split(' ').OrderBy(g => g), fill.Split(' ').OrderBy(g => g));
            Assert.True(text.ShowBorders);
            Assert.Equal(version != "AC1032", db.ToText().Contains("ACAD_MTEXT_TEXT_BORDERS_BEGIN"));
        }

        [Fact]
        public void TheColourOfTheDrawing_IsFlagsOneAndTwo_AndGoesWithTheMask()
        {
            // AutoCAD 2021 discards a drawing whose MTEXT has 90 of 2; its own has 3.
            DxfDatabase db = Drawing("AC1032", out DxfMText text);

            text.UseBackgroundColor = true;

            Assert.True(text.BackgroundFill);
            Assert.StartsWith("90=3 ", Fill(db.ToText()), StringComparison.Ordinal);

            text.BackgroundFill = false;

            Assert.False(text.UseBackgroundColor);
            Assert.Equal(string.Empty, Fill(db.ToText()));
        }

        [Fact]
        public void TheColourOfTheBackgroundTakenFromAFrameAlone_StaysByLayer_InR2018()
        {
            DxfDatabase db = Drawing("AC1032", out DxfMText text);
            text.ShowBorders = true;
            text.BackgroundFillColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 2);
            text.BackgroundFill = false;

            text.BackgroundFillColor = null;

            Assert.Equal("90=16 63=256 45=1.5 441=0", Fill(db.ToText()));
        }

        [Fact]
        public void AFrameAlone_SavedDownFromR2018_KeepsItsFlagAlone_AndSavedUpAgain_HasTheGroupsR2018Wants()
        {
            DxfDatabase db = Drawing("AC1032", out DxfMText text);
            text.ShowBorders = true;

            foreach (string version in Older)
            {
                string older = Saved(db, version);
                bool flagged = version == "AC1027";
                Assert.Equal(flagged ? "90=16" : string.Empty, Fill(older));
                Assert.Contains("ACAD_MTEXT_TEXT_BORDERS_BEGIN", older, StringComparison.Ordinal);
                Assert.True(DxfDatabase.Parse(older).ModelSpace.OfType<DxfMText>().Single().ShowBorders);
                DxfDatabase newer = DxfDatabase.Parse(Saved(DxfDatabase.Parse(older), "AC1032"));
                Assert.True(newer.ModelSpace.OfType<DxfMText>().Single().ShowBorders);
                Assert.Equal("90=16 63=256 45=1.5 441=0", Fill(newer.ToText()));
                Assert.DoesNotContain("ACAD_MTEXT_TEXT_BORDERS", newer.ToText(), StringComparison.Ordinal);
            }
        }

        [Fact]
        public void AFrame_SavedAsR2000_IsTheExtendedDataAutoCADWritesOfIt_AndNoBackground()
        {
            DxfDatabase db = Drawing("AC1032", out DxfMText text);
            text.ShowBorders = true;

            string old = Saved(db, "AC1015");

            Assert.Contains(
                "1000\nACAD_MTEXT_TEXT_BORDERS_BEGIN\n1070\n80\n1070\n16\n1070\n46\n1040\n1.5\n1070\n81\n1070\n1\n"
                    + "1000\nACAD_MTEXT_TEXT_BORDERS_END\n",
                Trimmed(old),
                StringComparison.Ordinal
            );
            Assert.DoesNotContain("ACAD_MTEXT_BBRT", old, StringComparison.Ordinal);
            Assert.True(DxfDatabase.Parse(old).ModelSpace.OfType<DxfMText>().Single().ShowBorders);
        }

        [Fact]
        public void AMaskAndFrame_SavedAsR2000_IsTheDataOfEach_TheBackgroundWithoutTheFrameFlag()
        {
            DxfDatabase db = Drawing("AC1032", out DxfMText text);
            text.BackgroundFill = true;
            text.ShowBorders = true;

            string old = Trimmed(Saved(db, "AC1015"));

            Assert.Contains("ACAD_MTEXT_BBRT\n1070\n91\n1071\n1\n", old, StringComparison.Ordinal);
            Assert.Contains("ACAD_MTEXT_TEXT_BORDERS_BEGIN", old, StringComparison.Ordinal);
        }

        private static string Trimmed(string dxf) => string.Join("\n", dxf.Split('\n').Select(l => l.Trim()));

        /// <summary>An MTEXT of R2007 as AutoCAD saves one with a frame: its border a polyline its extended data name.</summary>
        private static DxfDatabase FramedByAutoCad(out DxfMText text)
        {
            var db = new DxfDatabase("AC1021");
            var border = new DxfPolyline { Closed = true };
            border.AddVertexAt(0, new GeoPoint2(-1, 1), 0, 0, 0);
            border.AddVertexAt(1, new GeoPoint2(31, 1), 0, 0, 0);
            border.AddVertexAt(2, new GeoPoint2(31, -5), 0, 0, 0);
            db.ModelSpace.AppendEntity(border);
            text = new DxfMText { Contents = "abc", TextHeight = 2.5 };
            db.ModelSpace.AppendEntity(text);
            text.XData = new[]
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "ACAD_MTEXT_TEXT_BORDERS_BEGIN"),
                new DxfTypedValue(1070, "80"),
                new DxfTypedValue(1070, "16"),
                new DxfTypedValue(1070, "46"),
                new DxfTypedValue(1040, "1.5"),
                new DxfTypedValue(1070, "81"),
                new DxfTypedValue(1070, "1"),
                new DxfTypedValue(1070, "5"),
                new DxfTypedValue(1005, border.Handle),
                new DxfTypedValue(1000, "ACAD_MTEXT_TEXT_BORDERS_END"),
            };
            return db;
        }

        [Fact]
        public void AFrameAutoCADKeepsInExtendedData_IsRead_AndKeptAsItStands()
        {
            DxfDatabase db = FramedByAutoCad(out DxfMText text);
            string before = db.ToText();

            Assert.True(text.ShowBorders);
            text.ShowBorders = true;

            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AFrameAutoCADKeepsInExtendedData_SwitchedOff_TakesTheDataAndTheBorderWithIt()
        {
            DxfDatabase db = FramedByAutoCad(out DxfMText text);

            text.ShowBorders = false;

            Assert.False(text.ShowBorders);
            Assert.DoesNotContain("ACAD_MTEXT_TEXT_BORDERS", db.ToText(), StringComparison.Ordinal);
            Assert.Empty(db.ModelSpace.OfType<DxfPolyline>());
        }

        [Fact]
        public void TheScaleOfAMaskUnderSuchAFrame_IsWrittenIntoItsExtendedDataToo()
        {
            DxfDatabase db = FramedByAutoCad(out DxfMText text);

            text.BackgroundFill = true;
            text.BackgroundScaleFactor = 2.0;

            Assert.Contains(
                "1070\n46\n1040\n2\n",
                Trimmed(db.ToText().Replace("\r\n", "\n")),
                StringComparison.Ordinal
            );
        }

        [Fact]
        public void ADwgOfR2018_NamesItsMaintenanceReleaseWhereAutoCADReadsItBeforeAFrame()
        {
            // Bytes 0x3C and 0x40 of the file header: without the first, AutoCAD 2021 opens no drawing with a frame alone
            // (ErrorStatus 53).
            DxfDatabase db = Drawing("AC1032", out DxfMText text);
            text.ShowBorders = true;

            byte[] dwg = Dwg(db);

            Assert.Equal(174, BitConverter.ToInt32(dwg, 0x3C));
            Assert.Equal(174, BitConverter.ToInt32(dwg, 0x40));
        }

        [Fact]
        public void ADwgOfR2018AsAutoCADSavesOne_GivesADxfTheMaintenanceReleaseAutoCADWrites()
        {
            // AutoCAD 2021 leaves byte 0x0B of a DWG of R2018 nought and writes $ACADMAINTVER 174 in a DXF of it; with nought
            // it discards a DXF whose MTEXT has a frame alone.
            DxfDatabase db = Drawing("AC1032", out DxfMText text);
            text.ShowBorders = true;
            byte[] dwg = Dwg(db);
            dwg[0x0B] = 0;

            using (var stream = new MemoryStream(dwg))
            {
                DxfDatabase read = DwgReader.Open(stream);

                Assert.Equal(174, read.LastSavedAsMaintenanceVersion);
                Assert.True(read.ModelSpace.OfType<DxfMText>().Single().ShowBorders);
            }
        }

        [Fact]
        public void AFramedMTextAppendedToADrawingOfR2018_HasItNameItsMaintenanceRelease()
        {
            var db = new DxfDatabase("AC1032");

            db.ModelSpace.AppendEntity(new DxfMText { Contents = "abc", ShowBorders = true });

            Assert.Equal(174, db.LastSavedAsMaintenanceVersion);
        }

        [Fact]
        public void AFrameSavedUpToR2018FromADrawingThatNamesNoRelease_NamesIt()
        {
            DxfDatabase db = Drawing("AC1027", out DxfMText text);
            text.ShowBorders = true;

            DxfDatabase newer = DxfDatabase.Parse(Saved(db, "AC1032"));

            Assert.Equal(174, newer.LastSavedAsMaintenanceVersion);
        }

        [Fact]
        public void AFrameGivenInADrawingOfR2018ThatNamesNoRelease_NamesIt()
        {
            DxfDatabase db = Drawing("AC1032", out DxfMText text);
            db.SetHeader("$ACADMAINTVER", new DxfTypedValue(90, "0"));

            text.ShowBorders = true;

            Assert.Equal(174, db.LastSavedAsMaintenanceVersion);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheColumnsOfAnMTextOfR2018_GoThroughADwg(bool manual)
        {
            // AutoCAD 2021 found 4 errors in the DWG of each MTEXT in columns written as of none.
            DxfDatabase db = Drawing("AC1032", out DxfMText text);

            if (manual)
            {
                text.SetDynamicColumns(30.0, 5.0, false);
                text.ColumnCount = 2;
                text.SetColumnHeight(0, 12.0);
                text.SetColumnHeight(1, 8.0);
            }
            else
            {
                text.SetStaticColumns(30.0, 5.0, 2);
            }

            using (var stream = new MemoryStream(Dwg(db)))
            {
                DxfMText read = DwgReader.Open(stream).ModelSpace.OfType<DxfMText>().Single();

                // Not the 44, 72 and 73 of the object embedded for the columns: 30, 2 and 0 of static ones.
                Assert.Equal(DxfFlowDirection.ByStyle, read.FlowDirection);
                Assert.Equal(1.0, read.LineSpacingFactor);
                Assert.Equal(text.ColumnType, read.ColumnType);
                Assert.Equal(2, read.ColumnCount);
                Assert.Equal(30.0, read.ColumnWidth);
                Assert.Equal(5.0, read.ColumnGutterWidth);
                Assert.Equal(manual ? 12.0 : text.GetColumnHeight(0), read.GetColumnHeight(0));
            }
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        public void AFrameGivenInNoFile_AppendedToAnOlderDrawing_IsKeptInItsExtendedData(string version)
        {
            var db = new DxfDatabase(version);
            var text = new DxfMText { Contents = "abc", ShowBorders = true };

            db.ModelSpace.AppendEntity(text);

            Assert.Equal(string.Empty, Fill(db.ToText()));
            Assert.True(text.ShowBorders);
            Assert.Contains("ACAD_MTEXT_TEXT_BORDERS_BEGIN", db.ToText(), StringComparison.Ordinal);
        }

        [Fact]
        public void AFrameAutoCADKeepsInExtendedData_SavedAsR2018_IsTheFlag_AndItsBorderGoes()
        {
            // AutoCAD 2021 opened the R2018 DXF that still had the data with no frame.
            DxfDatabase db = FramedByAutoCad(out _);

            DxfDatabase newer = DxfDatabase.Parse(Saved(db, "AC1032"));

            Assert.Equal("90=16 63=256 45=1.5 441=0", Fill(newer.ToText()));
            Assert.Empty(newer.ModelSpace.OfType<DxfPolyline>());
            Assert.DoesNotContain("ACAD_MTEXT_TEXT_BORDERS", newer.ToText(), StringComparison.Ordinal);
        }

        [Fact]
        public void TheMaskOfAnMTextInColumnsOfR2000_SavedAsR2018_StandsBeforeItsEmbeddedObject()
        {
            // AutoCAD 2021 discarded the drawing whose 90, 63, 45 and 441 came after the object (101).
            DxfDatabase db = Drawing("AC1032", out DxfMText text);
            text.SetStaticColumns(30.0, 5.0, 2);
            text.BackgroundFill = true;

            string newer = Saved(DxfDatabase.Parse(Saved(db, "AC1015")), "AC1032");
            string record = Records(newer).First(r => r.StartsWith("  0\nMTEXT\n", StringComparison.Ordinal));

            int fill = record.IndexOf("\n 90\n", StringComparison.Ordinal);
            int embedded = record.IndexOf("\n101\n", StringComparison.Ordinal);
            Assert.InRange(fill, 0, embedded);
        }

        [Fact]
        public void TheMaskOfAnMTextOfR2000_SavedAsADwgOfR2018_IsItsGroupsThere()
        {
            DxfDatabase db = Drawing("AC1032", out DxfMText text);
            text.BackgroundFill = true;
            DxfDatabase old = DxfDatabase.Parse(Saved(db, "AC1015"));

            using (var stream = new MemoryStream(Dwg(old)))
            {
                DxfDatabase read = DwgReader.Open(stream);

                Assert.True(read.ModelSpace.OfType<DxfMText>().Single().BackgroundFill);
            }
        }

        private static byte[] Dwg(DxfDatabase db)
        {
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream);
                return stream.ToArray();
            }
        }
    }
}
