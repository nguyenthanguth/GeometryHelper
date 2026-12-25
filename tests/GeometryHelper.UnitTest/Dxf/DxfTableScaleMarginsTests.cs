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
    /// The margins of a table scaled, as AutoCAD 2021's <c>SCALE</c> and <c>TransformBy</c> leave them: its own scaled, those
    /// of its style made its own and scaled, those its TABLECONTENT holds scaled; and left alone by a move, a mirror and
    /// <see cref="DxfEntity.GetTransformedCopy(GeoTransform3)"/>. The values are AutoCAD 2021's in its console.
    /// </summary>
    public class DxfTableScaleMarginsTests
    {
        private static DxfTable Table(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Single();

        /// <summary>A drawing of a table of 3 rows and 2 columns, its style of margins 1 and 0.8.</summary>
        private static DxfDatabase Styled(string version)
        {
            var db = new DxfDatabase(version);
            db.SetHeader("$MEASUREMENT", new DxfTypedValue(70, "1"));
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            db.TableStyleDictionary.SetAt(
                "Standard",
                new DxfTableStyle { HorizontalCellMargin = 1.0, VerticalCellMargin = 0.8 }
            );
            db.ModelSpace.AppendEntity(new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0));
            return db;
        }

        private static DxfDatabase Again(DxfDatabase db) => DxfDatabase.Parse(db.ToText());

        private static DxfDatabase ThroughDwg(DxfDatabase db)
        {
            string path = Path.GetTempFileName();

            try
            {
                DwgWriter.Write(db, path, db.Version);
                return DwgReader.Open(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static void AssertMargins(DxfTable table, double horizontal, double vertical)
        {
            Assert.Equal(horizontal, table.HorizontalCellMargin, 12);
            Assert.Equal(vertical, table.VerticalCellMargin, 12);
        }

        [Theory]
        [InlineData("AC1015", 2.0)]
        [InlineData("AC1021", 2.0)]
        [InlineData("AC1024", 0.5)]
        [InlineData("AC1032", 2.0)]
        public void ATableOfItsStylesMargins_IsGivenThemScaledAsItsOwn(string version, double scale)
        {
            DxfDatabase db = Styled(version);

            Table(db).TransformBy(GeoTransform3.Scaling(scale));

            foreach (DxfDatabase read in new[] { Again(db), ThroughDwg(db) })
            {
                AssertMargins(Table(read), scale * 1.0, scale * 0.8);
                Assert.Contains(DxfTableStyleOverride.HorizontalCellMargin, Table(read).TableStyleOverrides());
            }
        }

        [Fact]
        public void ATableOfItsOwnMargins_KeepsThemScaled_AndScaledAgainScalesThemAgain()
        {
            DxfDatabase db = Styled("AC1032");

            Table(db).TransformBy(GeoTransform3.Scaling(2.0));
            Table(db).TransformBy(GeoTransform3.Scaling(3.0));

            AssertMargins(Table(Again(db)), 6.0, 4.8);
        }

        [Fact]
        public void ATableMirroredAndScaled_ScalesItsMargins_AndOneMovedOrMirroredAlone_TakesNone()
        {
            DxfDatabase db = Styled("AC1032");
            DxfTable table = Table(db);

            table.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 0, 0)));
            table.TransformBy(GeoTransform3.Scaling(-1.0, 1.0, 1.0));

            Assert.Empty(table.TableStyleOverrides());
            table.TransformBy(GeoTransform3.Scaling(-2.0, 2.0, 2.0));
            AssertMargins(Table(Again(db)), 2.0, 1.6);
        }

        [Fact]
        public void ACopyOfGetTransformedCopy_KeepsItsMargins_AndTakesItsStylesHeightsScaled_AsAutoCadGivesIt()
        {
            // AutoCAD 2021's GetTransformedCopy by 0.5 wrote 93 7340032: the three heights, no margin.
            DxfDatabase db = Styled("AC1032");

            var copy = (DxfTable)Table(db).GetTransformedCopy(GeoTransform3.Scaling(0.5));
            db.ModelSpace.AppendEntity(copy);

            DxfTable read = Again(db).ModelSpace.OfType<DxfTable>().Last();
            AssertMargins(read, 1.0, 0.8);
            Assert.Equal(15.0, read.ColumnWidth(0));
            Assert.DoesNotContain(DxfTableStyleOverride.HorizontalCellMargin, read.TableStyleOverrides());
            Assert.Contains(DxfTableStyleOverride.TitleRowTextHeight, read.TableStyleOverrides());
        }

        [Fact]
        public void ACloneScaledBeforeItIsAdded_TakesTheMarginsOfItsOriginalsStyle()
        {
            DxfDatabase db = Styled("AC1032");

            var copy = (DxfTable)Table(db).Clone();
            copy.TransformBy(GeoTransform3.Scaling(2.0));
            db.ModelSpace.AppendEntity(copy);

            AssertMargins(Again(db).ModelSpace.OfType<DxfTable>().Last(), 2.0, 1.6);
        }

        [Fact]
        public void ATableOfAnInsertExplodedScaled_TakesItsStylesMarginsScaled()
        {
            // AutoCAD 2021's EXPLODE of an INSERT scaled 2 gave the table of its block margins of its own, twice the style's.
            DxfDatabase db = Styled("AC1032");
            var block = new DxfBlockTableRecord { Name = "HOLDS" };
            db.BlockTable.Add(block);
            block.AppendEntity(Table(db).Clone());
            var insert = new DxfBlockReference(GeoPoint3.Origin, block)
            {
                ScaleFactors = new GeoVector3(2.0, 2.0, 2.0),
            };
            db.ModelSpace.AppendEntity(insert);

            var part = (DxfTable)insert.Explode().Single();

            AssertMargins(part, 2.0, 1.6);
        }

        /// <summary>The margins of each CELLMARGIN block of the drawing's TABLECONTENT, the first two of each: above and below, left and right.</summary>
        private static List<string> ContentMargins(DxfDatabase db)
        {
            string content = Records(db.ToText())
                .Single(r => r.StartsWith("  0\nTABLECONTENT\n", StringComparison.Ordinal));
            string[] lines = content.Split('\n');
            var found = new List<string>();

            for (int i = 0; i + 5 < lines.Length; i += 2)
            {
                if (lines[i + 1] == "CELLMARGIN_BEGIN")
                {
                    found.Add(lines[i + 3] + " " + lines[i + 5]);
                }
            }

            return found;
        }

        [Fact]
        public void TheTableContentIsGivenTheMarginsScaled_WhichAutoCadReadsThemFrom_AndScaledAgainScalesThem()
        {
            // AutoCAD 2021 read a table with a TABLECONTENT by the margins of that, its own 40 and 41 aside.
            DxfDatabase db = Styled("AC1032");
            Table(db).SetCellState(1, 0, DxfCellState.ContentLocked);
            Assert.Empty(ContentMargins(db));

            Table(db).TransformBy(GeoTransform3.Scaling(2.0));
            Assert.Equal(new[] { "1.6 2.0" }, ContentMargins(db));

            Table(db).TransformBy(GeoTransform3.Scaling(2.0));
            Assert.Equal(new[] { "3.2 4.0" }, ContentMargins(db));

            // And the spacings with them, flagged (91 408576), as AutoCAD 2021 flags those it scales: its
            // Borders.Vertical.Margin read 1.08 for 0.18 scaled by 6.
            string content = Records(db.ToText())
                .Single(r => r.StartsWith("  0\nTABLECONTENT\n", StringComparison.Ordinal));
            Assert.Contains("\n408576\n", content);
            Assert.DoesNotContain("\n15360\n", content);
        }
    }
}
