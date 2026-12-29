using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The VPORT table: the snap and the grid of the <c>*Active</c> viewport, SNAPMODE, GRIDMODE, SNAPUNIT, GRIDUNIT, SNAPBASE,
    /// SNAPANG, SNAPSTYL, SNAPISOPAIR, GRIDDISPLAY and GRIDMAJOR as AutoCAD 2021 reads them from its groups, written in place
    /// and kept through a round trip.
    /// </summary>
    public class DxfViewportTableRecordTests
    {
        [Fact]
        public void TheActiveOfANewDrawing_GivesTheSnapAndGridAutoCad2021ReadsFromIt()
        {
            DxfViewportTableRecord active = new DxfDatabase("AC1032").ViewportTable["*Active"];

            Assert.Equal("*Active", active.Name);
            Assert.True(active.IconEnabled);
            Assert.True(active.IconAtOrigin);
            Assert.False(active.SnapEnabled);
            Assert.False(active.GridEnabled);
            Assert.Equal(new GeoVector2(10.0, 10.0), active.SnapIncrements);
            Assert.Equal(new GeoVector2(10.0, 10.0), active.GridIncrements);
            Assert.Equal(GeoPoint2.Origin, active.SnapBase);
            Assert.Equal(0.0, active.SnapAngle);
            Assert.False(active.IsometricSnapEnabled);
            Assert.Equal(0, active.SnapPair);

            // No group 60 or 61: AutoCAD 2021 read such a drawing with GRIDDISPLAY 3 and GRIDMAJOR 5.
            Assert.Equal(3, active.GridDisplay);
            Assert.Equal(5, active.GridMajor);
        }

        [Fact]
        public void SnapAndGridSet_AreWrittenInTheGroupsAutoCad2021ReadsThemFrom_AndARoundTripKeepsThemBitForBit()
        {
            var db = new DxfDatabase("AC1032");
            DxfViewportTableRecord active = db.ViewportTable["*Active"];
            double angle = Math.PI / 12.0;

            active.SnapEnabled = true;
            active.GridEnabled = true;
            active.SnapIncrements = new GeoVector2(2.5, 5.0);
            active.GridIncrements = new GeoVector2(10.0, 20.0);
            active.SnapBase = new GeoPoint2(1.0, 2.0);
            active.SnapAngle = angle;
            active.IsometricSnapEnabled = true;
            active.SnapPair = 2;
            active.GridDisplay = 5;
            active.GridMajor = 7;
            string saved = db.ToText();

            // The groups AutoCAD 2021 opened as SNAPMODE 1, GRIDMODE 1, SNAPUNIT (2.5, 5), GRIDUNIT (10, 20), SNAPBASE (1, 2),
            // SNAPANG 15 degrees, SNAPSTYL 1, SNAPISOPAIR 2, GRIDDISPLAY 5 and GRIDMAJOR 7.
            Assert.Contains("\n 13\n1\n 23\n2\n 14\n2.5\n 24\n5\n 15\n10\n 25\n20\n", saved, StringComparison.Ordinal);
            string vport = saved.Substring(saved.IndexOf("*Active", StringComparison.Ordinal), 900);
            Assert.Matches(@"\n 50\n1[45]\.?[0-9]*\n 51\n", vport);
            Assert.Contains("\n 75\n1\n 76\n1\n 77\n1\n 78\n2\n 60\n5\n 61\n7\n", vport, StringComparison.Ordinal);

            DxfDatabase again = DxfDatabase.Parse(saved);
            DxfViewportTableRecord read = again.ViewportTable["*ACTIVE"];
            Assert.True(read.SnapEnabled);
            Assert.True(read.GridEnabled);
            Assert.Equal(new GeoVector2(2.5, 5.0), read.SnapIncrements);
            Assert.Equal(new GeoVector2(10.0, 20.0), read.GridIncrements);
            Assert.Equal(new GeoPoint2(1.0, 2.0), read.SnapBase);
            Assert.Equal(
                BitConverter.DoubleToInt64Bits(active.SnapAngle),
                BitConverter.DoubleToInt64Bits(read.SnapAngle)
            );
            Assert.True(read.IsometricSnapEnabled);
            Assert.Equal(2, read.SnapPair);
            Assert.Equal(5, read.GridDisplay);
            Assert.Equal(7, read.GridMajor);
            Assert.Equal(saved, again.ToText());
        }

        [Fact]
        public void TheValuesTheViewportHas_ChangeNoByte_AndValuesAutoCadRefuses_AreRefused()
        {
            var db = new DxfDatabase("AC1032");
            DxfViewportTableRecord active = db.ViewportTable["*Active"];
            string before = db.ToText();

            active.IconEnabled = true;
            active.IconAtOrigin = true;
            active.SnapEnabled = false;
            active.GridEnabled = false;
            active.SnapIncrements = new GeoVector2(10.0, 10.0);
            active.GridIncrements = new GeoVector2(10.0, 10.0);
            active.SnapBase = GeoPoint2.Origin;
            active.SnapAngle = 0.0;
            active.SnapPair = 0;
            active.GridDisplay = 3;
            active.GridMajor = 5;
            Assert.Equal(before, db.ToText());

            Assert.Throws<ArgumentException>(() => active.SnapIncrements = new GeoVector2(0.0, 10.0));
            Assert.Throws<ArgumentException>(() => active.GridIncrements = new GeoVector2(-1.0, 10.0));
            Assert.Throws<ArgumentException>(() => active.SnapBase = new GeoPoint2(double.NaN, 0.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => active.SnapPair = 3);
            Assert.Throws<ArgumentOutOfRangeException>(() => active.GridMajor = 0);
            Assert.Equal(before, db.ToText());

            // GRIDUNIT of nought takes the snap's spacing, and is kept as such.
            active.GridIncrements = new GeoVector2(0.0, 0.0);
            Assert.Equal(
                new GeoVector2(0.0, 0.0),
                DxfDatabase.Parse(db.ToText()).ViewportTable["*Active"].GridIncrements
            );
        }

        [Fact]
        public void GridDisplayAndGridMajor_CameWithR2007_AndAreRefusedInADrawingOfR2000()
        {
            DxfViewportTableRecord active = new DxfDatabase("AC1015").ViewportTable["*Active"];

            active.GridEnabled = true;
            Assert.True(active.GridEnabled);
            Assert.Throws<InvalidOperationException>(() => active.GridDisplay = 1);
            Assert.Throws<InvalidOperationException>(() => active.GridMajor = 10);
        }

        [Theory]
        [InlineData("AC1032", false, false, 0)]
        [InlineData("AC1032", true, false, 1)]
        [InlineData("AC1032", false, true, 2)]
        [InlineData("AC1032", true, true, 3)]
        [InlineData("AC1021", false, false, 0)]
        [InlineData("AC1021", true, false, 1)]
        [InlineData("AC1021", false, true, 2)]
        [InlineData("AC1021", true, true, 3)]
        [InlineData("AC1015", false, false, 0)]
        [InlineData("AC1015", true, false, 1)]
        [InlineData("AC1015", false, true, 2)]
        [InlineData("AC1015", true, true, 3)]
        public void UcsIconBits_RoundTripThroughDxfAndDwg_AcrossVersions(
            string version,
            bool on,
            bool atOrigin,
            int expected74
        )
        {
            var db = new DxfDatabase(version);
            DxfViewportTableRecord active = db.ViewportTable["*Active"];
            active.IconEnabled = on;
            active.IconAtOrigin = atOrigin;

            string savedDxf = db.ToText();
            string vport = savedDxf.Substring(savedDxf.IndexOf("*Active", StringComparison.Ordinal), 900);
            Assert.Contains("\n 73\n1\n 74\n" + expected74 + "\n 75\n", vport, StringComparison.Ordinal);

            DxfDatabase fromDxf = DxfDatabase.Parse(savedDxf);
            DxfViewportTableRecord dxfActive = fromDxf.ViewportTable["*Active"];
            Assert.Equal(on, dxfActive.IconEnabled);
            Assert.Equal(atOrigin, dxfActive.IconAtOrigin);
            Assert.Equal(savedDxf, fromDxf.ToText());

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream);
                stream.Position = 0;
                DxfDatabase fromDwg = DwgReader.Open(stream);
                DxfViewportTableRecord dwgActive = fromDwg.ViewportTable["*Active"];
                Assert.Equal(on, dwgActive.IconEnabled);
                Assert.Equal(atOrigin, dwgActive.IconAtOrigin);
            }
        }

        [Fact]
        public void MissingGroup74InActiveVport_ReadsAndWritesUcsIcon1_AsAutoCad2021Does()
        {
            string dxf = new DxfDatabase("AC1032").ToText();
            int activeStart = dxf.IndexOf("*Active", StringComparison.Ordinal);
            string without74 =
                dxf.Substring(0, activeStart)
                + Regex.Replace(dxf.Substring(activeStart), @"(?m)^ 74\r?\n\s*3\r?\n", string.Empty, RegexOptions.None);
            DxfDatabase db = DxfDatabase.Parse(without74);
            DxfViewportTableRecord active = db.ViewportTable["*Active"];

            // AutoCAD 2021 opens a DXF *Active VPORT with no group 74 as UCSICON = 1 (On, not at origin)
            // and saves it to DWG with group 74 = 1.
            Assert.True(active.IconEnabled);
            Assert.False(active.IconAtOrigin);

            // Setting the values the getter already gives changes no byte.
            active.IconEnabled = true;
            active.IconAtOrigin = false;
            Assert.Equal(without74, db.ToText());

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream);
                stream.Position = 0;
                DxfDatabase read = DwgReader.Open(stream);
                DxfViewportTableRecord dwgActive = read.ViewportTable["*Active"];
                Assert.True(dwgActive.IconEnabled);
                Assert.False(dwgActive.IconAtOrigin);
            }

            // Setting IconAtOrigin inserts group 74 = 3 in place between 73 and 75.
            active.IconAtOrigin = true;
            string updated = db.ToText();
            string vport = updated.Substring(updated.IndexOf("*Active", StringComparison.Ordinal), 900);
            Assert.Contains("\n 73\n1\n 74\n3\n 75\n", vport, StringComparison.Ordinal);
        }

        private static DxfViewportTableRecord Tile(double left, double right)
        {
            return new DxfViewportTableRecord
            {
                Name = "Two",
                LowerLeftCorner = new GeoPoint2(left, 0),
                UpperRightCorner = new GeoPoint2(right, 1),
                Height = 200,
                Width = 300,
                CenterPoint = new GeoPoint2(50, 60),
                Target = new GeoPoint3(1, 2, 3),
                ViewDirection = new GeoVector3(1, -1, 1),
                ViewTwist = Math.PI / 6,
                LensLength = 35,
                FrontClipDistance = 5,
                BackClipDistance = -7,
                PerspectiveEnabled = true,
                FrontClipEnabled = true,
                BackClipEnabled = true,
                FrontClipAtEye = false,
                UcsFollowMode = true,
            };
        }

        private static void IsTheTile(DxfViewportTableRecord tile, double left)
        {
            Assert.Equal("Two", tile.Name);
            Assert.Equal(new GeoPoint2(left, 0), tile.LowerLeftCorner);
            Assert.Equal(200, tile.Height);
            Assert.Equal(300, tile.Width, 9);
            Assert.Equal(new GeoPoint2(50, 60), tile.CenterPoint);
            Assert.Equal(new GeoPoint3(1, 2, 3), tile.Target);
            Assert.Equal(new GeoVector3(1, -1, 1), tile.ViewDirection);
            Assert.Equal(Math.PI / 6, tile.ViewTwist, 12);
            Assert.Equal(35, tile.LensLength);
            Assert.Equal(5, tile.FrontClipDistance);
            Assert.Equal(-7, tile.BackClipDistance);
            Assert.True(tile.PerspectiveEnabled);
            Assert.True(tile.FrontClipEnabled);
            Assert.True(tile.BackClipEnabled);
            Assert.False(tile.FrontClipAtEye);
            Assert.True(tile.UcsFollowMode);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ATiledConfigurationMadeInCode_IsAddedToTheVportTable_AndComesBackFromDxfAndDwg(string version)
        {
            var db = new DxfDatabase(version);

            db.ViewportTable.Add(Tile(0, 0.5));
            db.ViewportTable.Add(Tile(0.5, 1));

            foreach (
                DxfDatabase read in new[]
                {
                    db,
                    Opened(Saved(db)),
                    DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, version, out _))),
                }
            )
            {
                DxfViewportTableRecord[] tiles = read.ViewportTable.Where(v => v.Name == "Two").ToArray();
                Assert.Equal(2, tiles.Length);
                IsTheTile(tiles[0], 0);
                IsTheTile(tiles[1], 0.5);
            }

            string text = db.ToText().Replace("\r\n", "\n");
            Assert.Contains(" 71\n31\n", text, StringComparison.Ordinal);
            Assert.Contains(" 41\n1.5\n", text, StringComparison.Ordinal);
        }

        [Fact]
        public void ASecondActive_IsAddedBesideTheFirst()
        {
            var db = new DxfDatabase("AC1032");

            db.ViewportTable.Add(
                new DxfViewportTableRecord { Name = "*Active", LowerLeftCorner = new GeoPoint2(0.5, 0) }
            );

            Assert.Equal(2, db.ViewportTable.Count(v => v.Name == "*Active"));
            Assert.Throws<ArgumentException>(() => db.ViewportTable.Add(new DxfViewportTableRecord { Name = "a|b*" }));
        }

        [Fact]
        public void TheWidthStays_WhereTheHeightIsSet_AsAutoCadKeepsIt()
        {
            DxfViewportTableRecord active = new DxfDatabase("AC1032").ViewportTable["*Active"];

            active.Height = 10;
            active.Width = 30;
            active.Height = 20;

            Assert.Equal(30, active.Width, 9);
            Assert.Throws<ArgumentException>(() => active.Height = 0);
            Assert.Throws<ArgumentException>(() => active.Width = -1);
            Assert.Throws<ArgumentException>(() => active.LensLength = 0);
            Assert.Throws<ArgumentException>(() => active.ViewDirection = new GeoVector3(0, 0, 0));
            Assert.Throws<ArgumentException>(() => active.CenterPoint = new GeoPoint2(double.NaN, 0));

            // AutoCAD 2021's AUDIT: "Tilemode Viewport Corners Invalid".
            Assert.Throws<ArgumentException>(() => active.LowerLeftCorner = new GeoPoint2(2, -1));
            var db = new DxfDatabase("AC1032");
            var inverted = new DxfViewportTableRecord { Name = "i", UpperRightCorner = new GeoPoint2(0, 0) };
            Assert.Throws<ArgumentException>(() => db.ViewportTable.Add(inverted));
        }

        [Fact]
        public void ANewViewportsGrid_IsAutoCad2021s_AndOneSetIsNotLeftOutOfAnOlderDrawing()
        {
            var db = new DxfDatabase("AC1032");
            db.ViewportTable.Add(new DxfViewportTableRecord { Name = "new" });

            // AutoCAD 2021 (review of G55) writes a new record 60 of 3 and 61 of 5; a DWG gave one of no 60 a 7.
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream, "AC1032");
                stream.Position = 0;
                DxfViewportTableRecord again = DwgReader.Open(stream).ViewportTable["new"];
                Assert.Equal(3, again.GridDisplay);
                Assert.Equal(5, again.GridMajor);
            }

            var old = new DxfDatabase("AC1018");
            var set = new DxfViewportTableRecord { Name = "set", GridMajor = 3 };
            Assert.Throws<InvalidOperationException>(() => old.ViewportTable.Add(set));
            Assert.False(old.ViewportTable.Has("set"));
        }
    }
}
