using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing of true colours brought into one of R2000, which has none, by <c>Insert</c>, the <c>Insert</c> of a block and
    /// <see cref="DxfDatabase.WblockCloneObjects"/>: taken as it is saved to R2000, a colour as the nearest of the index, as
    /// AutoCAD 2021's SAVEAS writes it in a DXF of 2000 (a line of 10,20,31 … of the index 172, no 420 anywhere). They threw.
    /// </summary>
    public class DxfInsertTrueColourTests
    {
        public static IEnumerable<object[]> Ways() =>
            new[] { new object[] { "insert" }, new object[] { "block" }, new object[] { "clone" } };

        private static DxfDatabase Source()
        {
            var db = new DxfDatabase("AC1032");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "RED", Color = DxfColor.FromRgb(200, 10, 30) });
            db.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0))
                {
                    Color = DxfColor.FromRgb(255, 128, 0),
                    Transparency = new DxfTransparency((byte)127),
                }
            );

            var hatch = new DxfHatch();
            hatch.AppendLoop(
                new DxfHatchLoop(
                    DxfHatchLoopTypes.External,
                    new object[]
                    {
                        new GeoLine3(new GeoPoint3(0, 5, 0), new GeoPoint3(10, 5, 0)),
                        new GeoLine3(new GeoPoint3(10, 5, 0), new GeoPoint3(10, 15, 0)),
                        new GeoLine3(new GeoPoint3(10, 15, 0), new GeoPoint3(0, 5, 0)),
                    }
                )
            );
            db.ModelSpace.AppendEntity(hatch);
            hatch.SetGradient(DxfGradientPatternType.PreDefinedGradient, "LINEAR");
            hatch.SetGradientColors(
                new[]
                {
                    new DxfGradientColor(DxfColor.FromRgb(10, 200, 30), 0f),
                    new DxfGradientColor(DxfColor.FromRgb(250, 250, 0), 1f),
                }
            );

            var block = new DxfBlockTableRecord { Name = "PART" };
            db.BlockTable.Add(block);
            block.AppendEntity(
                new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 5)
                {
                    Color = DxfColor.FromRgb(10, 200, 30),
                    Layer = "RED",
                }
            );
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(50, 0, 0), block));

            var table = new DxfTable(new GeoPoint3(0, 60, 0), 2, 2, 5, 20);
            db.ModelSpace.AppendEntity(table);
            table.SetBackgroundColor(0, 0, DxfColor.FromRgb(1, 2, 3));
            return db;
        }

        private static DxfDatabase Brought(DxfDatabase source, DxfDatabase target, string way)
        {
            switch (way)
            {
                case "insert":
                    target.Insert(GeoTransform3.Identity, source, true);
                    break;
                case "block":
                    target.Insert("GIVEN", source, true);
                    break;
                default:
                    source.WblockCloneObjects(source.ModelSpace.ToList(), target.ModelSpace);
                    break;
            }

            return target;
        }

        private static List<DxfEntity> Held(DxfDatabase db, string way) =>
            way == "block" ? db.BlockTable["GIVEN"].ToList() : db.ModelSpace.ToList();

        // The group codes of the entity records of the text.
        private static IEnumerable<int> EntityCodes(string text) =>
            Records(text)
                .Where(r => HandleOf(r) != null && !r.Contains("AcDbVisualStyle") && !r.Contains("AcDbViewport"))
                .SelectMany(r => r.Replace("\r\n", "\n").Split('\n').Where((line, i) => i % 2 == 0))
                .Select(line => int.TryParse(line.Trim(), out int code) ? code : 0);

        [Theory]
        [MemberData(nameof(Ways))]
        public void IntoR2000_TheColoursAreTheNearestOfTheIndex(string way)
        {
            DxfDatabase source = Source();
            string before = source.ToText();

            DxfDatabase target = Brought(source, new DxfDatabase("AC1015"), way);

            Assert.Equal(before, source.ToText());
            DxfLine line = Held(target, way).OfType<DxfLine>().Single();
            Assert.Equal(30, line.ColorIndex);
            Assert.DoesNotContain(EntityCodes(target.ToText()), code => code >= 420 && code <= 440);
            Assert.Equal(3, Held(target, way).Count(e => e is DxfHatch || e is DxfTable || e is DxfBlockReference));
            Assert.Single(target.BlockTable["PART"].OfType<DxfCircle>());
            Assert.Contains(target.CopyWarnings, w => w.Contains("AC1015"));
            Assert.Equal(Held(target, way).Count, Held(DxfDatabase.Parse(target.ToText()), way).Count);
        }

        [Theory]
        [MemberData(nameof(Ways))]
        public void IntoR2004_TheColoursStandAsTheyWere(string way)
        {
            DxfDatabase target = Brought(Source(), new DxfDatabase("AC1018"), way);

            DxfLine line = Held(target, way).OfType<DxfLine>().Single();
            Assert.Equal(0xFF8000, line.Color.ColorValue);
            Assert.Empty(target.CopyWarnings);
        }

        [Fact]
        public void ALayerAlone_IsNoCauseToSayAnything()
        {
            var source = new DxfDatabase("AC1032");
            source.LayerTable.Add(new DxfLayerTableRecord { Name = "RED", Color = DxfColor.FromRgb(200, 10, 30) });
            source.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)) { Layer = "RED" }
            );
            var target = new DxfDatabase("AC1015");

            target.Insert(GeoTransform3.Identity, source, true);

            Assert.True(target.LayerTable["RED"].Color.IsByAci);
            Assert.Empty(target.CopyWarnings);
        }

        // A DXF of R2004 as other programs write one: its two lines of no handle, or both of one handle.
        private static DxfDatabase Handles(string handle)
        {
            string Line(string colour, string x) =>
                "0\nLINE\n"
                + handle
                + "100\nAcDbEntity\n8\n0\n420\n"
                + colour
                + "\n100\nAcDbLine\n10\n"
                + x
                + "\n20\n0\n30\n0\n11\n"
                + x
                + "\n21\n10\n31\n0\n";

            return DxfDatabase.Parse(
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1018\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n"
                    + Line("16744448", "1")
                    + Line("255", "2")
                    + "0\nENDSEC\n0\nEOF\n"
            );
        }

        [Theory]
        [InlineData("")]
        [InlineData("5\n1F\n")]
        public void OfASourceWithNoHandles_OrOneHandleTwice_TheEntityGivenIsTheOneCopied(string handle)
        {
            DxfDatabase source = Handles(handle);
            DxfLine second = source.ModelSpace.OfType<DxfLine>().Last();
            var target = new DxfDatabase("AC1015");

            source.WblockCloneObjects(new[] { second }, target.ModelSpace);

            DxfLine copy = target.ModelSpace.OfType<DxfLine>().Single();
            Assert.Equal(2.0, copy.StartPoint.X, 9);
            Assert.Equal(5, copy.ColorIndex);
        }

        [Fact]
        public void AColourSetBetweenTwoCopies_IsSeenByTheSecond()
        {
            var source = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            source.ModelSpace.AppendEntity(line);
            var target = new DxfDatabase("AC1015");
            source.WblockCloneObjects(new[] { line }, target.ModelSpace);

            line.Color = DxfColor.FromRgb(255, 128, 0);
            source.WblockCloneObjects(new[] { line }, target.ModelSpace);

            Assert.Equal(30, target.ModelSpace.OfType<DxfLine>().Last().ColorIndex);
        }
    }
}
