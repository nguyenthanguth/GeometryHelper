using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for audit71 drawing properties (SummaryInfo) rows 2, 3, 7, 10 and 13, pinning AutoCAD 2021
    /// headless <c>accoreconsole</c> transcripts across DXF and DWG round trips (R2000, R2004, R2010 and R2018).
    /// </summary>
    public class DwgSummaryInfoAudit71Tests
    {
        private static byte[] WrittenDwg(DxfDatabase database, string version)
        {
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(database, stream, version);
                return stream.ToArray();
            }
        }

        private static string SavedDxfText(DxfDatabase database, string version)
        {
            using (var stream = new MemoryStream())
            {
                database.Save(stream, version);
                stream.Position = 0;
                return DxfDatabase.Open(stream).ToText();
            }
        }

        private static DxfDatabaseSummaryInfo Audit71FullInfo() =>
            new DxfDatabaseSummaryInfoBuilder
            {
                Title = "HdrTitle",
                Subject = "HdrSubject",
                Author = "HdrAuthor",
                Keywords = "HdrKeywords",
                Comments = "HdrComments",
                LastSavedBy = "HdrLastSaved",
                RevisionNumber = "Rev2",
                HyperlinkBase = "https://example.com/base/",
                CustomPropertyTable =
                {
                    new KeyValuePair<string, string>("PropA", "ValA"),
                    new KeyValuePair<string, string>("PropB", "ValB"),
                },
            }.ToDatabaseSummaryInfo();

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void Row2_LastSavedBy_IsReadAndWrittenInHeaderAndSurvivesDxfAndDwgRoundTrip(string version)
        {
            // AutoCAD 2021 (02e-result.utf8.txt): $LASTSAVEDBY = HdrLastSaved after $COMMENTS is read into
            // SummaryInfo.LastSavedBy and exported before $REVISIONNUMBER.
            var db = new DxfDatabase(version);
            DxfDatabaseSummaryInfo info = Audit71FullInfo();
            db.SummaryInfo = info;

            string text = db.ToText().Replace("\r\n", "\n");
            Assert.Contains(
                "  9\n$COMMENTS\n  1\nHdrComments\n  9\n$LASTSAVEDBY\n  1\nHdrLastSaved\n  9\n$REVISIONNUMBER\n  1\nRev2\n",
                text,
                StringComparison.Ordinal
            );

            DxfDatabase dxfBack = DxfDatabase.Parse(text);
            Assert.Equal("HdrLastSaved", dxfBack.SummaryInfo.LastSavedBy);
            Assert.Equal(info, dxfBack.SummaryInfo);

            DxfDatabase dwgBack = DwgReader.Open(new MemoryStream(WrittenDwg(db, version), false));
            Assert.Equal("HdrLastSaved", dwgBack.SummaryInfo.LastSavedBy);
            Assert.Equal(info, dwgBack.SummaryInfo);
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void Row3_ConvertingR2004PlusToR2000_MovesSummaryInfoToDwgpropsInDxfAndDwg(string sourceVersion)
        {
            // AutoCAD 2021 (02c-out-r2000.dxf): saving R2004+ as R2000 removes $TITLE..$CUSTOMPROPERTY from HEADER
            // and writes the DWGPROPS XRECORD in NAMEDOBJDICT.
            var db = new DxfDatabase(sourceVersion);
            DxfDatabaseSummaryInfo info = Audit71FullInfo();
            db.SummaryInfo = info;

            string r2000Dxf = SavedDxfText(db, "AC1015");
            Assert.DoesNotContain("$TITLE", r2000Dxf, StringComparison.Ordinal);
            Assert.DoesNotContain("$SUBJECT", r2000Dxf, StringComparison.Ordinal);
            Assert.DoesNotContain("$AUTHOR", r2000Dxf, StringComparison.Ordinal);
            Assert.DoesNotContain("$KEYWORDS", r2000Dxf, StringComparison.Ordinal);
            Assert.DoesNotContain("$COMMENTS", r2000Dxf, StringComparison.Ordinal);
            Assert.DoesNotContain("$LASTSAVEDBY", r2000Dxf, StringComparison.Ordinal);
            Assert.DoesNotContain("$REVISIONNUMBER", r2000Dxf, StringComparison.Ordinal);
            Assert.DoesNotContain("$CUSTOMPROPERTYTAG", r2000Dxf, StringComparison.Ordinal);
            Assert.DoesNotContain("$CUSTOMPROPERTY", r2000Dxf, StringComparison.Ordinal);
            Assert.Contains("DWGPROPS COOKIE", r2000Dxf, StringComparison.Ordinal);
            Assert.Equal(info, DxfDatabase.Parse(r2000Dxf).SummaryInfo);

            byte[] r2000Dwg = WrittenDwg(db, "AC1015");
            Assert.Null(DwgContainer.Read(r2000Dwg).SummaryInfo);
            DxfDatabase dwgBack = DwgReader.Open(new MemoryStream(r2000Dwg, false));
            Assert.Equal(info, dwgBack.SummaryInfo);
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void Row3_ConvertingR2000ToR2004Plus_MovesDwgpropsToHeaderAndDwgSummarySection(string targetVersion)
        {
            // AutoCAD 2021 (02-r2000-to-r2018.dxf): saving R2000 with DWGPROPS as R2004+ moves all properties into
            // HEADER after $DWGCODEPAGE (and AcDb:SummaryInfo in DWG) and removes DWGPROPS.
            var r2000 = new DxfDatabase("AC1015");
            DxfDatabaseSummaryInfo info = Audit71FullInfo();
            r2000.SummaryInfo = info;

            string upgradedDxf = SavedDxfText(r2000, targetVersion);
            Assert.DoesNotContain("DWGPROPS", upgradedDxf, StringComparison.Ordinal);
            Assert.Contains("$TITLE", upgradedDxf, StringComparison.Ordinal);
            Assert.Contains("$CUSTOMPROPERTYTAG", upgradedDxf, StringComparison.Ordinal);
            Assert.Equal(info, DxfDatabase.Parse(upgradedDxf).SummaryInfo);

            byte[] upgradedDwg = WrittenDwg(r2000, targetVersion);
            Assert.NotNull(DwgContainer.Read(upgradedDwg).SummaryInfo);
            DxfDatabase dwgBack = DwgReader.Open(new MemoryStream(upgradedDwg, false));
            Assert.DoesNotContain("DWGPROPS", dwgBack.ToText(), StringComparison.Ordinal);
            Assert.Equal(info, dwgBack.SummaryInfo);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void Row7_SummaryInfoSpecialCharacters_SurviveDxfAndRepeatedDwgRoundTrips(string version)
        {
            // AutoCAD 2021 (01-special.utf8.txt, 01-out-r2018.dxf, 01-out-r2000.dxf): ^ -> ^ , tab -> ^I, CRLF -> ^M^J
            // in DXF, decoded back to logical characters without doubling carets across DWG round trips.
            var db = new DxfDatabase(version);
            DxfDatabaseSummaryInfo info = new DxfDatabaseSummaryInfoBuilder
            {
                Title = "Plan^1",
                Subject = "a^b\tc",
                Comments = "Line1\r\nLine2\ta^b",
                LastSavedBy = "User^A",
                RevisionNumber = "Rev^2",
                CustomPropertyTable = { new KeyValuePair<string, string>("Key^1", "Val^1\tend") },
            }.ToDatabaseSummaryInfo();
            db.SummaryInfo = info;

            string dxfText = db.ToText();
            Assert.Contains("a^ b^Ic", dxfText, StringComparison.Ordinal);
            Assert.Contains("Line1^M^JLine2^Ia^ b", dxfText, StringComparison.Ordinal);
            Assert.Equal(info, DxfDatabase.Parse(dxfText).SummaryInfo);

            DxfDatabase dwgOnce = DwgReader.Open(new MemoryStream(WrittenDwg(db, version), false));
            Assert.Equal(info, dwgOnce.SummaryInfo);

            DxfDatabase dwgTwice = DwgReader.Open(new MemoryStream(WrittenDwg(dwgOnce, version), false));
            Assert.Equal(info, dwgTwice.SummaryInfo);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void Row7_XData1000WithCaretEscapes_SurvivesRepeatedDwgRoundTripsWithoutDoubling(string version)
        {
            // AutoCAD 2021 (01-out-r2018.dxf:2360): XDATA 1000 holds caret-escaped DXF text "a^ b^Ic" for "a^b\tc".
            var db = new DxfDatabase(version);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.XData = new[] { new DxfTypedValue(1001, "XCARET"), new DxfTypedValue(1000, "a^ b^Ic") };

            DxfDatabase dwgOnce = DwgReader.Open(new MemoryStream(WrittenDwg(db, version), false));
            DxfLine lineOnce = dwgOnce.ModelSpace.OfType<DxfLine>().Single();
            Assert.Equal("a^ b^Ic", lineOnce.XData.Single(g => g.TypeCode == 1000).Value);

            DxfDatabase dwgTwice = DwgReader.Open(new MemoryStream(WrittenDwg(dwgOnce, version), false));
            DxfLine lineTwice = dwgTwice.ModelSpace.OfType<DxfLine>().Single();
            Assert.Equal("a^ b^Ic", lineTwice.XData.Single(g => g.TypeCode == 1000).Value);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void Row10_MultilineComments_AreAllowedByBuilderAndRoundTripInDxfAndDwg(string version)
        {
            // AutoCAD 2021 (07-multiline-comments.utf8.txt, 07-out.dxf:20): $COMMENTS holds "Line1^M^JLine2" -> "Line1\r\nLine2".
            var builder = new DxfDatabaseSummaryInfoBuilder { Comments = "Line1\r\nLine2" };
            Assert.Throws<ArgumentException>(() => builder.Title = "two\nlines");

            var db = new DxfDatabase(version);
            db.SummaryInfo = builder.ToDatabaseSummaryInfo();

            string dxfText = db.ToText();
            Assert.Contains("Line1^M^JLine2", dxfText, StringComparison.Ordinal);
            Assert.Equal("Line1\r\nLine2", DxfDatabase.Parse(dxfText).SummaryInfo.Comments);

            DxfDatabase dwgBack = DwgReader.Open(new MemoryStream(WrittenDwg(db, version), false));
            Assert.Equal("Line1\r\nLine2", dwgBack.SummaryInfo.Comments);
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void Row13a_DwgSummaryInfo_PreservesLeadingAndTrailingSpaces(string version)
        {
            // AutoCAD 2021 (01-special.utf8.txt): [Title]="  Plan A  ", [LastSavedBy]="  Saved User  ".
            var db = new DxfDatabase(version);
            db.SummaryInfo = new DxfDatabaseSummaryInfoBuilder
            {
                Title = "  Plan A  ",
                LastSavedBy = "  Saved User  ",
            }.ToDatabaseSummaryInfo();

            DxfDatabase dwgBack = DwgReader.Open(new MemoryStream(WrittenDwg(db, version), false));
            Assert.Equal("  Plan A  ", dwgBack.SummaryInfo.Title);
            Assert.Equal("  Saved User  ", dwgBack.SummaryInfo.LastSavedBy);
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void Row13b_DwgSummaryInfoHyperlinkBase_IsReadWhenHeaderHyperlinkBaseIsEmpty(string version)
        {
            // DWG whose header HYPERLINKBASE is empty while AcDb:SummaryInfo.Texts[7] carries the hyperlink base.
            var emptyBaseDb = new DxfDatabase(version);
            emptyBaseDb.SummaryInfo = new DxfDatabaseSummaryInfoBuilder { Title = "T" }.ToDatabaseSummaryInfo();
            byte[] emptyDwg = WrittenDwg(emptyBaseDb, version);

            var withBaseDb = new DxfDatabase(version);
            withBaseDb.SummaryInfo = new DxfDatabaseSummaryInfoBuilder
            {
                Title = "T",
                HyperlinkBase = "https://a.example/",
            }.ToDatabaseSummaryInfo();
            byte[] withBaseDwg = WrittenDwg(withBaseDb, version);

            DwgContainer container = DwgContainer.Read(emptyDwg);
            container.SummaryInfo = DwgContainer.Read(withBaseDwg).SummaryInfo;

            byte[] dxf = DwgTranscoder.ToDxf(container);
            DxfDatabase back = DxfDatabase.Open(new MemoryStream(dxf, false));
            Assert.Equal("https://a.example/", back.HyperlinkBase);
            Assert.Equal("https://a.example/", back.SummaryInfo.HyperlinkBase);
        }

        [Fact]
        public void Round3_R2018WithHeaderTitleAndStaleDwgProps_DwgAndDxfOutputsAgree()
        {
            // Round 2 review item 1: a drawing of R2018 whose header holds $TITLE and an empty $HYPERLINKBASE while a
            // stale DWGPROPS still sits in the named object dictionary. The DWG writer took the title from the header
            // but the hyperlink base from DWGPROPS ("stale-hb"), where the DXF file has no hyperlink base. The header
            // wins in both files, as AutoCAD 2021 reads a drawing of R2004 or later, and DWGPROPS is not looked at.
            var r2000 = new DxfDatabase("AC1015");
            r2000.SummaryInfo = new DxfDatabaseSummaryInfoBuilder
            {
                Title = "Stale",
                HyperlinkBase = "stale-hb",
            }.ToDatabaseSummaryInfo();
            string text = r2000
                .ToText()
                .Replace("\r\n", "\n")
                .Replace("$ACADVER\n  1\nAC1015\n", "$ACADVER\n  1\nAC1032\n")
                .Replace("$HYPERLINKBASE\n  1\nstale-hb\n", "$HYPERLINKBASE\n  1\n\n");
            DxfDatabase source = DxfDatabase.Parse(text);
            source.SetHeader("$TITLE", new DxfTypedValue(1, "HeaderTitle"));
            Assert.True(source.NamedObjectsDictionary.Contains("DWGPROPS"));

            DxfDatabase fromDwg = DwgReader.Open(new MemoryStream(WrittenDwg(source, "AC1032"), false));
            DxfDatabase fromDxf = DxfDatabase.Parse(SavedDxfText(source, "AC1032"));

            Assert.Equal("HeaderTitle", fromDxf.GetHeader("$TITLE")[0].Value);
            Assert.Equal("HeaderTitle", fromDwg.SummaryInfo.Title);
            Assert.Equal(fromDxf.HyperlinkBase, fromDwg.HyperlinkBase);
            Assert.Equal(string.Empty, fromDwg.HyperlinkBase);
            Assert.Equal(string.Empty, fromDwg.SummaryInfo.HyperlinkBase);
        }

        [Fact]
        public void Round2_R2000WithMTextColumnXDataAndDwgProps_WrittenToAC1032Dwg_KeepsMTextDirectionAndSummaryInfo()
        {
            // Round 2 review item 1: R2000 drawing with an MTEXT carrying ACAD_MTEXT_COLUMN_INFO XDATA plus DWGPROPS
            // written to AC1032 DWG must not go through ParseConverted (which corrupts MTEXT Direction to (0, 10, 0)),
            // while still moving DWGPROPS into AcDb:SummaryInfo and omitting DWGPROPS from the R2018 DWG.
            var r2000 = new DxfDatabase("AC1015");
            DxfDatabaseSummaryInfo info = Audit71FullInfo();
            r2000.SummaryInfo = info;

            var mtext = new DxfMText
            {
                Location = new GeoPoint3(0.0, 10.0, 0.0),
                Contents = "HdrTitle",
                TextHeight = 2.5,
                Width = 100.0,
            };
            r2000.ModelSpace.AppendEntity(mtext);
            mtext.XData = new[]
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "ACAD_MTEXT_COLUMN_INFO_BEGIN"),
                new DxfTypedValue(1070, "75"),
                new DxfTypedValue(1070, "2"),
                new DxfTypedValue(1070, "79"),
                new DxfTypedValue(1070, "0"),
                new DxfTypedValue(1070, "76"),
                new DxfTypedValue(1070, "1"),
                new DxfTypedValue(1070, "78"),
                new DxfTypedValue(1070, "0"),
                new DxfTypedValue(1070, "48"),
                new DxfTypedValue(1040, "100.0"),
                new DxfTypedValue(1070, "49"),
                new DxfTypedValue(1040, "12.5"),
                new DxfTypedValue(1070, "50"),
                new DxfTypedValue(1070, "1"),
                new DxfTypedValue(1040, "0.0"),
                new DxfTypedValue(1000, "ACAD_MTEXT_COLUMN_INFO_END"),
            };

            byte[] dwg = WrittenDwg(r2000, "AC1032");
            DxfDatabase back = DwgReader.Open(new MemoryStream(dwg, false));

            DxfMText readMText = Assert.Single(back.ModelSpace.OfType<DxfMText>());
            Assert.Equal(1.0, readMText.Direction.X, 6);
            Assert.Equal(0.0, readMText.Direction.Y, 6);
            Assert.Equal(0.0, readMText.Direction.Z, 6);
            Assert.Equal(info, back.SummaryInfo);
            Assert.False(back.NamedObjectsDictionary.Contains("DWGPROPS"));
        }

        [Fact]
        public void Round2_WriteSummaryToHeader_WithEmptyLastSavedBy_KeepsExistingLastSavedBy()
        {
            // Round 2 review item 2: setting SummaryInfo with empty LastSavedBy on an R2004+ drawing keeps an
            // existing $LASTSAVEDBY variable in the header instead of deleting it.
            var db = new DxfDatabase("AC1032");
            db.SetHeader("$LASTSAVEDBY", new DxfTypedValue(1, "ezdxf"));
            db.SummaryInfo = new DxfDatabaseSummaryInfoBuilder
            {
                Title = "Plate B-12",
                LastSavedBy = string.Empty,
            }.ToDatabaseSummaryInfo();

            DxfDatabase back = DxfDatabase.Parse(db.ToText());
            Assert.Equal("ezdxf", back.SummaryInfo.LastSavedBy);
            Assert.Equal("Plate B-12", back.SummaryInfo.Title);
        }

        [Fact]
        public void Round2_DimpostAndDimapost_StayInFileForm_WhileProjectNameAndStyleSheetDecodeCarets()
        {
            // Round 2 review items 3 & 7: Dimpost/Dimapost keep file form (matching DxfDimStyleTableRecord across
            // GetDimstyleData/SetDimstyleData), while ProjectName/HyperlinkBase/StyleSheet/Menu decode/encode carets.
            var db = new DxfDatabase("AC1032");
            db.Dimpost = "x^ y";
            db.Dimapost = "a^b";
            Assert.Equal("x^ y", db.Dimpost);
            Assert.Equal("a^b", db.Dimapost);
            Assert.Contains("$DIMPOST\n  1\nx^ y\n", db.ToText().Replace("\r\n", "\n"), StringComparison.Ordinal);

            DxfDimStyleTableRecord style = db.GetDimstyleData();
            Assert.Equal("x^ y", style.Dimpost);
            Assert.Equal("a^b", style.Dimapost);
            db.SetDimstyleData(style);
            Assert.Equal("x^ y", db.Dimpost);
            Assert.Equal("a^b", db.Dimapost);

            db.ProjectName = "Proj^1\tA";
            db.StyleSheet = "mono^1.ctb";
            db.HyperlinkBase = "https://a^b.example/";
            DxfDatabase roundTrip = DxfDatabase.Parse(db.ToText());
            Assert.Equal("Proj^1\tA", roundTrip.ProjectName);
            Assert.Equal("mono^1.ctb", roundTrip.StyleSheet);
            Assert.Equal("https://a^b.example/", roundTrip.HyperlinkBase);
        }
    }
}
