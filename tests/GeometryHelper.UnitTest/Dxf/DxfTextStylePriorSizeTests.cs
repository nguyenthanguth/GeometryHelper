using System;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfTextStyleTableRecord.PriorSize"/> (DXF group 42, DWG <c>lastHeight</c>): initialized from
    /// <see cref="DxfTextStyleTableRecord.TextSize"/> when fixed (&gt; 0) else <c>$TEXTSIZE</c> as AutoCAD 2021 does,
    /// editable with finite positive validation, preserved across DXF and DWG versions, and leaving untouched files byte-identical.
    /// </summary>
    public class DxfTextStylePriorSizeTests
    {
        private static readonly string[] DxfVersions =
        {
            "AC1009",
            "AC1015",
            "AC1018",
            "AC1021",
            "AC1024",
            "AC1027",
            "AC1032",
        };

        private static readonly string[] DwgVersions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        [Fact]
        public void AddTextStyle_StartsPriorSizeFromFixedHeightOrDatabaseTextsize()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            db.Textsize = 7.5;

            var fixedFive = new DxfTextStyleTableRecord
            {
                Name = "S_FIX5",
                FileName = "txt.shx",
                TextSize = 5.0,
            };
            Assert.Equal(5.0, fixedFive.PriorSize);
            db.TextStyleTable.Add(fixedFive);
            Assert.Equal(5.0, fixedFive.PriorSize);

            var variable = new DxfTextStyleTableRecord
            {
                Name = "S_VAR",
                FileName = "txt.shx",
                TextSize = 0.0,
            };
            Assert.Equal(2.5, variable.PriorSize);
            db.TextStyleTable.Add(variable);
            Assert.Equal(7.5, variable.PriorSize);

            var explicitPrior = new DxfTextStyleTableRecord
            {
                Name = "S_EXPLICIT",
                FileName = "txt.shx",
                TextSize = 0.0,
                PriorSize = 4.25,
            };
            Assert.Equal(4.25, explicitPrior.PriorSize);
            db.TextStyleTable.Add(explicitPrior);
            Assert.Equal(4.25, explicitPrior.PriorSize);

            // Setting PriorSize explicitly to 2.5 on a detached style keeps 2.5 even when $TEXTSIZE differs.
            var explicitDefault = new DxfTextStyleTableRecord
            {
                Name = "S_EXPLICIT_25",
                FileName = "txt.shx",
                TextSize = 0.0,
                PriorSize = 2.5,
            };
            db.TextStyleTable.Add(explicitDefault);
            Assert.Equal(2.5, explicitDefault.PriorSize);

            DxfDatabase reread = DxfDatabase.Parse(db.ToText());
            Assert.Equal(5.0, reread.TextStyleTable["S_FIX5"].PriorSize);
            Assert.Equal(7.5, reread.TextStyleTable["S_VAR"].PriorSize);
            Assert.Equal(4.25, reread.TextStyleTable["S_EXPLICIT"].PriorSize);
            Assert.Equal(2.5, reread.TextStyleTable["S_EXPLICIT_25"].PriorSize);
        }

        [Fact]
        public void PriorSizeSetter_UpdatesGroup42_RejectsNonPositiveOrNonFinite_AndRefusesErased()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfTextStyleTableRecord standard = db.TextStyleTable["Standard"];

            standard.PriorSize = 10.0;
            Assert.Equal(10.0, standard.PriorSize);

            string saved = db.ToText();
            OnlyTheseChanged(DxfFileEzdxfDrawings.R2018, saved, "29");
            Assert.Equal(10.0, DxfDatabase.Parse(saved).TextStyleTable["Standard"].PriorSize);

            foreach (
                double bad in new[] { 0.0, -0.0, -2.5, double.NaN, double.PositiveInfinity, double.NegativeInfinity }
            )
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => standard.PriorSize = bad);
                var detached = new DxfTextStyleTableRecord { Name = "DET" };
                Assert.Throws<ArgumentOutOfRangeException>(() => detached.PriorSize = bad);
            }

            var removable = new DxfTextStyleTableRecord { Name = "TEMP_STYLE" };
            db.TextStyleTable.Add(removable);
            removable.Erase();
            Assert.Throws<InvalidOperationException>(() => removable.PriorSize = 6.0);
        }

        [Fact]
        public void PriorSize_RoundTripsAcrossAllDxfAndDwgVersions()
        {
            DxfDatabase source = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            source.Textsize = 8.5;
            source.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "S_FIX5", TextSize = 5.0 });
            source.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "S_VAR" });
            source.TextStyleTable["Standard"].PriorSize = 10.0;

            foreach (string version in DxfVersions)
            {
                using (var stream = new MemoryStream())
                {
                    source.Save(stream, version);
                    stream.Position = 0;
                    DxfDatabase read = DxfDatabase.Open(stream);
                    Assert.Equal(10.0, read.Textsize, 12);
                    Assert.Equal(10.0, read.TextStyleTable["Standard"].PriorSize, 12);
                    Assert.Equal(5.0, read.TextStyleTable["S_FIX5"].PriorSize, 12);
                    Assert.Equal(8.5, read.TextStyleTable["S_VAR"].PriorSize, 12);
                }
            }

            foreach (string version in DwgVersions)
            {
                using (var stream = new MemoryStream())
                {
                    DwgWriter.Write(source, stream, version);
                    stream.Position = 0;
                    DxfDatabase read = DwgReader.Open(stream);
                    Assert.Equal(10.0, read.Textsize, 12);
                    Assert.Equal(10.0, read.TextStyleTable["Standard"].PriorSize, 12);
                    Assert.Equal(5.0, read.TextStyleTable["S_FIX5"].PriorSize, 12);
                    Assert.Equal(8.5, read.TextStyleTable["S_VAR"].PriorSize, 12);
                }
            }
        }

        [Fact]
        public void UntouchedFile_SettingSamePriorSize_KeepsExactBytes()
        {
            foreach (
                string text in new[]
                {
                    DxfFileEzdxfDrawings.R12,
                    DxfFileEzdxfDrawings.R2000,
                    DxfFileEzdxfDrawings.R2018,
                }
            )
            {
                byte[] original = Encoding.UTF8.GetBytes(text);
                using (var input = new MemoryStream(original))
                using (var output = new MemoryStream())
                {
                    DxfDatabase db = DxfDatabase.Open(input);

                    foreach (DxfTextStyleTableRecord style in db.TextStyleTable)
                    {
                        if (style.PriorSize > 0.0)
                        {
                            style.PriorSize = style.PriorSize;
                        }
                    }

                    db.Save(output);
                    Assert.Equal(original, output.ToArray());
                }
            }
        }

        [Fact]
        public void SettingDatabaseTextsize_UpdatesCurrentStylePriorSize_WithoutTouchingOtherStyles()
        {
            // Measured in AutoCAD 2021 (accoreconsole, probe-style + DXFOUT):
            // Step 1: TEXTSTYLE=Standard (40=0, 42=2.5), (setvar "TEXTSIZE" 7.5) -> $TEXTSIZE=7.5, Standard 42=7.5.
            // Step 2B: TEXTSTYLE=S_VAR1 (40=0, 42=7.5), (setvar "TEXTSIZE" 12.0) -> $TEXTSIZE=12.0, S_VAR1 42=12.0, Standard 42=7.5.
            // Step 7A: TEXTSTYLE=S_FIX5 (40=5.0, 42=5.0), (setvar "TEXTSIZE" 8.0) -> $TEXTSIZE=8.0, S_FIX5 40=5.0 42=8.0.
            foreach (
                string text in new[]
                {
                    DxfFileEzdxfDrawings.R12,
                    DxfFileEzdxfDrawings.R2000,
                    DxfFileEzdxfDrawings.R2018,
                }
            )
            {
                DxfDatabase db = DxfDatabase.Parse(text);
                db.Textsize = 7.5;
                Assert.Equal(7.5, db.TextStyleTable["Standard"].PriorSize, 12);

                db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "S_VAR1", FileName = "txt.shx" });
                Assert.Equal(7.5, db.TextStyleTable["S_VAR1"].PriorSize, 12);

                db.Textstyle = "S_VAR1";
                db.Textsize = 12.0;
                Assert.Equal(12.0, db.TextStyleTable["S_VAR1"].PriorSize, 12);
                Assert.Equal(7.5, db.TextStyleTable["Standard"].PriorSize, 12);

                db.TextStyleTable.Add(
                    new DxfTextStyleTableRecord
                    {
                        Name = "S_FIX5",
                        FileName = "txt.shx",
                        TextSize = 5.0,
                    }
                );
                db.Textstyle = "S_FIX5";
                Assert.Equal(5.0, db.Textsize, 12);

                db.Textsize = 8.0;
                Assert.Equal(5.0, db.TextStyleTable["S_FIX5"].TextSize, 12);
                Assert.Equal(8.0, db.TextStyleTable["S_FIX5"].PriorSize, 12);
                Assert.Equal(12.0, db.TextStyleTable["S_VAR1"].PriorSize, 12);
                Assert.Equal(7.5, db.TextStyleTable["Standard"].PriorSize, 12);

                DxfDatabase reread = DxfDatabase.Parse(db.ToText());
                Assert.Equal("S_FIX5", reread.Textstyle);
                Assert.Equal(8.0, reread.Textsize, 12);
                Assert.Equal(5.0, reread.TextStyleTable["S_FIX5"].TextSize, 12);
                Assert.Equal(8.0, reread.TextStyleTable["S_FIX5"].PriorSize, 12);
                Assert.Equal(12.0, reread.TextStyleTable["S_VAR1"].PriorSize, 12);
                Assert.Equal(7.5, reread.TextStyleTable["Standard"].PriorSize, 12);
            }
        }

        [Fact]
        public void SwitchingDatabaseTextstyle_SyncsTextsizeFromSelectedStylePriorSize()
        {
            // Measured in AutoCAD 2021 (accoreconsole, probe-style + DXFOUT):
            // Step 3A: S_VAR1 (42=12.0) current -> (setvar "TEXTSTYLE" "Standard") where Standard 42=7.5 -> $TEXTSIZE=7.5.
            // Step 8A: (setvar "TEXTSTYLE" "S_VAR1") where S_VAR1 42=15.5 -> $TEXTSIZE=15.5.
            // Step 8B: (setvar "TEXTSTYLE" "S_FIX5") where S_FIX5 40=5.0 42=8.0 -> $TEXTSIZE=8.0 (group 42, not group 40).
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            db.Textsize = 7.5;
            db.TextStyleTable.Add(
                new DxfTextStyleTableRecord
                {
                    Name = "S_VAR1",
                    FileName = "txt.shx",
                    PriorSize = 15.5,
                }
            );
            db.TextStyleTable.Add(
                new DxfTextStyleTableRecord
                {
                    Name = "S_FIX5",
                    FileName = "txt.shx",
                    TextSize = 5.0,
                    PriorSize = 8.0,
                }
            );

            db.Textstyle = "S_VAR1";
            Assert.Equal(15.5, db.Textsize, 12);

            db.Textstyle = "S_FIX5";
            Assert.Equal(8.0, db.Textsize, 12);

            db.Textstyle = "Standard";
            Assert.Equal(7.5, db.Textsize, 12);

            // Case-insensitive lookup stores the table's canonical spelling (AutoCAD 2021: (setvar "TEXTSTYLE" "standard") -> "Standard") and syncs $TEXTSIZE.
            db.Textstyle = "s_var1";
            Assert.Equal("S_VAR1", db.Textstyle);
            Assert.Equal(15.5, db.Textsize, 12);

            DxfDatabase reread = DxfDatabase.Parse(db.ToText());
            Assert.Equal("S_VAR1", reread.Textstyle);
            Assert.Equal(15.5, reread.Textsize, 12);
        }

        [Fact]
        public void SettingPriorSizeOnCurrentStyle_UpdatesDatabaseTextsize_WhileNonCurrentAndTextSizeLeaveItAlone()
        {
            // Measured in AutoCAD 2021 (accoreconsole, probe-style entmod + DXFOUT):
            // Step 10A: TEXTSTYLE=Standard (40=0, 42=6.0), $TEXTSIZE=6.0, S_ENT (40=0, 42=6.0).
            // Step 10B: entmod non-current S_ENT 40->7.0 -> S_ENT 42 stays 6.0, $TEXTSIZE stays 6.0.
            // Step 10C: entmod non-current S_ENT 42->11.0 -> S_ENT 42=11.0, $TEXTSIZE stays 6.0.
            // Step 10D: entmod current Standard 42->13.0 -> Standard 42=13.0 AND $TEXTSIZE=13.0.
            // Step 10E: entmod current Standard 40->3.5 -> Standard 40=3.5, Standard 42 stays 13.0, $TEXTSIZE stays 13.0.
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            db.Textsize = 6.0;
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "S_ENT", FileName = "txt.shx" });

            DxfTextStyleTableRecord standard = db.TextStyleTable["Standard"];
            DxfTextStyleTableRecord other = db.TextStyleTable["S_ENT"];

            other.TextSize = 7.0;
            Assert.Equal(6.0, other.PriorSize, 12);
            Assert.Equal(6.0, db.Textsize, 12);

            other.PriorSize = 11.0;
            Assert.Equal(11.0, other.PriorSize, 12);
            Assert.Equal(6.0, db.Textsize, 12);

            standard.PriorSize = 13.0;
            Assert.Equal(13.0, standard.PriorSize, 12);
            Assert.Equal(13.0, db.Textsize, 12);

            standard.TextSize = 3.5;
            Assert.Equal(3.5, standard.TextSize, 12);
            Assert.Equal(13.0, standard.PriorSize, 12);
            Assert.Equal(13.0, db.Textsize, 12);

            DxfDatabase reread = DxfDatabase.Parse(db.ToText());
            Assert.Equal(13.0, reread.Textsize, 12);
            Assert.Equal(3.5, reread.TextStyleTable["Standard"].TextSize, 12);
            Assert.Equal(13.0, reread.TextStyleTable["Standard"].PriorSize, 12);
            Assert.Equal(7.0, reread.TextStyleTable["S_ENT"].TextSize, 12);
            Assert.Equal(11.0, reread.TextStyleTable["S_ENT"].PriorSize, 12);
        }

        [Fact]
        public void SettingPriorSizeOnCurrentStyle_WithoutHeaderSection_UpdatesStyleWithoutThrowing()
        {
            string headerless = string.Join(
                "\n",
                "0",
                "SECTION",
                "2",
                "TABLES",
                "0",
                "TABLE",
                "2",
                "STYLE",
                "70",
                "1",
                "0",
                "STYLE",
                "2",
                "Standard",
                "70",
                "0",
                "40",
                "0.0",
                "41",
                "1.0",
                "50",
                "0.0",
                "71",
                "0",
                "42",
                "2.5",
                "3",
                "txt",
                "4",
                "",
                "0",
                "ENDTAB",
                "0",
                "ENDSEC",
                "0",
                "SECTION",
                "2",
                "ENTITIES",
                "0",
                "ENDSEC",
                "0",
                "EOF",
                ""
            );

            DxfDatabase db = DxfDatabase.Parse(headerless);
            db.TextStyleTable["Standard"].PriorSize = 9.0;
            Assert.Equal(9.0, db.TextStyleTable["Standard"].PriorSize, 12);
            Assert.Equal(9.0, DxfDatabase.Parse(db.ToText()).TextStyleTable["Standard"].PriorSize, 12);
        }

        [Fact]
        public void UntouchedFile_SettingSameTextsizeAndTextstyle_KeepsExactBytes()
        {
            foreach (
                string text in new[]
                {
                    DxfFileEzdxfDrawings.R12,
                    DxfFileEzdxfDrawings.R2000,
                    DxfFileEzdxfDrawings.R2018,
                }
            )
            {
                byte[] original = Encoding.UTF8.GetBytes(text);
                using (var input = new MemoryStream(original))
                using (var output = new MemoryStream())
                {
                    DxfDatabase db = DxfDatabase.Open(input);
                    db.Textsize = db.Textsize;
                    db.Textstyle = db.Textstyle;
                    db.Save(output);
                    Assert.Equal(original, output.ToArray());
                }
            }
        }

        private static string OutOfStepR2018() =>
            DxfFileEzdxfDrawings
                .R2018.Replace("$TEXTSIZE\n 40\n2.5\n", "$TEXTSIZE\n 40\n10.0\n")
                .Replace(" 42\n2.5\n", " 42\n7.5\n");

        [Fact]
        public void OutOfStepFile_SettingSameTextsize_BringsCurrentStylePriorSizeIntoStep()
        {
            // Measured in AutoCAD 2021 (accoreconsole, probe-style3):
            // Input DXF with $TEXTSIZE=10.0 and Standard 40=0 42=7.5 opens in AutoCAD as TEXTSIZE=7.500000 STD_42=7.500000
            // because AutoCAD derives TEXTSIZE from the current style's group 42; GeometryHelper leaves an opened file
            // untouched on read (10.0 / 7.5), and setting Textsize=10.0 brings Standard group 42 to 10.0.
            string outOfStep = OutOfStepR2018();
            DxfDatabase db = DxfDatabase.Parse(outOfStep);
            Assert.Equal(10.0, db.Textsize, 12);
            Assert.Equal(7.5, db.TextStyleTable["Standard"].PriorSize, 12);
            Assert.Equal(outOfStep, db.ToText());

            db.Textsize = 10.0;
            Assert.Equal(10.0, db.Textsize, 12);
            Assert.Equal(10.0, db.TextStyleTable["Standard"].PriorSize, 12);

            DxfDatabase reread = DxfDatabase.Parse(db.ToText());
            Assert.Equal(10.0, reread.Textsize, 12);
            Assert.Equal(10.0, reread.TextStyleTable["Standard"].PriorSize, 12);
        }

        [Fact]
        public void OutOfStepFile_SettingSamePriorSizeOnCurrentStyle_BringsTextsizeIntoStep()
        {
            DxfDatabase db = DxfDatabase.Parse(OutOfStepR2018());
            Assert.Equal(10.0, db.Textsize, 12);
            Assert.Equal(7.5, db.TextStyleTable["Standard"].PriorSize, 12);

            db.TextStyleTable["Standard"].PriorSize = 7.5;
            Assert.Equal(7.5, db.Textsize, 12);
            Assert.Equal(7.5, db.TextStyleTable["Standard"].PriorSize, 12);

            DxfDatabase reread = DxfDatabase.Parse(db.ToText());
            Assert.Equal(7.5, reread.Textsize, 12);
            Assert.Equal(7.5, reread.TextStyleTable["Standard"].PriorSize, 12);
        }

        [Fact]
        public void OutOfStepFile_SettingSameTextstyle_BringsTextsizeIntoStepAndCanonicalizesCase()
        {
            DxfDatabase dbExact = DxfDatabase.Parse(OutOfStepR2018());
            dbExact.Textstyle = "Standard";
            Assert.Equal("Standard", dbExact.Textstyle);
            Assert.Equal(7.5, dbExact.Textsize, 12);

            DxfDatabase dbLower = DxfDatabase.Parse(OutOfStepR2018());
            dbLower.Textstyle = "standard";
            Assert.Equal("Standard", dbLower.Textstyle);
            Assert.Equal(7.5, dbLower.Textsize, 12);

            DxfDatabase reread = DxfDatabase.Parse(dbLower.ToText());
            Assert.Equal("Standard", reread.Textstyle);
            Assert.Equal(7.5, reread.Textsize, 12);
        }

        [Fact]
        public void HeaderlessFile_WithUppercaseStandard_SettingSameTextstyle_DoesNotThrowAndChangesNothing()
        {
            string headerless = string.Join(
                "\n",
                "0",
                "SECTION",
                "2",
                "TABLES",
                "0",
                "TABLE",
                "2",
                "STYLE",
                "70",
                "2",
                "0",
                "STYLE",
                "2",
                "STANDARD",
                "70",
                "0",
                "40",
                "0.0",
                "41",
                "1.0",
                "50",
                "0.0",
                "71",
                "0",
                "42",
                "2.5",
                "3",
                "txt",
                "4",
                "",
                "0",
                "STYLE",
                "2",
                "OTHER",
                "70",
                "0",
                "40",
                "0.0",
                "41",
                "1.0",
                "50",
                "0.0",
                "71",
                "0",
                "42",
                "4.0",
                "3",
                "txt",
                "4",
                "",
                "0",
                "ENDTAB",
                "0",
                "ENDSEC",
                "0",
                "SECTION",
                "2",
                "ENTITIES",
                "0",
                "ENDSEC",
                "0",
                "EOF",
                ""
            );

            DxfDatabase db = DxfDatabase.Parse(headerless);
            db.Textstyle = db.Textstyle;
            Assert.Equal(headerless, db.ToText());

            db.Textstyle = "STANDARD";
            Assert.Equal(headerless, db.ToText());

            // Switching to a different style on a headerless file still throws because no HEADER holds $TEXTSTYLE.
            Assert.Throws<InvalidOperationException>(() => db.Textstyle = "OTHER");
        }

        [Fact]
        public void ErasedStyle_SettingSamePriorSize_ReturnsEarlyWithoutThrowingOrChangingFile()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var erased = new DxfTextStyleTableRecord { Name = "ERASED_SAME", PriorSize = 3.0 };
            db.TextStyleTable.Add(erased);
            erased.Erase();
            string before = db.ToText();

            erased.PriorSize = 3.0;
            Assert.Equal(3.0, erased.PriorSize, 12);
            Assert.Equal(before, db.ToText());

            // Changing to a different value on an erased style still throws.
            Assert.Throws<InvalidOperationException>(() => erased.PriorSize = 6.0);
        }
    }
}
