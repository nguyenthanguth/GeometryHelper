using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The unit of a block in R2000 and R2004, which have no group for it: AutoCAD 2021 keeps it in the extended data of the
    /// BLOCK_RECORD, <c>ACAD</c> <c>DesignCenter Data { 1070 1, 1070 unit }</c>, and keeps none for a unit of 0.
    /// </summary>
    /// <remarks>
    /// blockunits_AC1015 is AutoCAD 2021's R2000 DXF of four blocks made under INSUNITS 4 (MM), 0 (NONE), 1 (IN) and 6 (M), each
    /// of a line 100 long, MM and IN inserted into the drawing in millimetres.
    /// </remarks>
    public class DxfBlockUnitsOfOlderVersionsTests
    {
        private static DxfDatabase AutoCads() =>
            DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("blockunits_AC1015"), false));

        private static DxfDatabase WithABlock(string version, DxfUnits units)
        {
            var db = new DxfDatabase(version);
            var block = new DxfBlockTableRecord { Name = "PLATE", Units = units };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));
            return db;
        }

        [Fact]
        public void TheUnitsAutoCadKeepsInAnR2000Drawing_AreRead()
        {
            DxfDatabase db = AutoCads();

            Assert.Equal(DxfUnits.Millimeters, db.BlockTable["MM"].Units);
            Assert.Equal(DxfUnits.Undefined, db.BlockTable["NONE"].Units);
            Assert.Equal(DxfUnits.Inches, db.BlockTable["IN"].Units);
            Assert.Equal(DxfUnits.Meters, db.BlockTable["M"].Units);
        }

        [Fact]
        public void A1070InBracesWithinTheData_IsNotTakenForTheUnit()
        {
            // The rule of the version converter: the second 1070 of the data itself.
            string text = WithABlock("AC1015", DxfUnits.Millimeters).ToText();
            string nested = System.Text.RegularExpressions.Regex.Replace(
                text,
                @"(DesignCenter Data\r?\n\s*1002\r?\n\{(\r?\n))",
                "${1}1002${2}{${2}1070${2}9${2}1070${2}9${2}1002${2}}${2}"
            );
            Assert.NotEqual(text, nested);

            DxfDatabase db = DxfDatabase.Open(new MemoryStream(System.Text.Encoding.ASCII.GetBytes(nested)));

            Assert.Equal(DxfUnits.Millimeters, db.BlockTable["PLATE"].Units);
        }

        [Fact]
        public void ReadingAndSettingTheSameUnit_ChangesNothing()
        {
            DxfDatabase db = AutoCads();
            string text = db.ToText();

            foreach (DxfBlockTableRecord block in db.BlockTable)
            {
                block.Units = block.Units;
            }

            Assert.Equal(text, db.ToText());
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void ABlockMadeInCodeWithAUnit_KeepsItInDxfAndDwg(string version)
        {
            DxfDatabase db = WithABlock(version, DxfUnits.Millimeters);

            Assert.Equal(DxfUnits.Millimeters, db.BlockTable["PLATE"].Units);
            Assert.Equal(
                new[] { "1001 ACAD", "1000 DesignCenter Data", "1002 {", "1070 1", "1070 4", "1002 }" },
                db.BlockTable["PLATE"].GetXDataForApplication("ACAD").Select(g => g.TypeCode + " " + g.Value.Trim())
            );
            Assert.Equal(DxfUnits.Millimeters, Opened(Saved(db)).BlockTable["PLATE"].Units);

            var dwg = new MemoryStream(DwgWriter.ToDwg(db, version), false);
            Assert.Equal(DxfUnits.Millimeters, DwgReader.Open(dwg).BlockTable["PLATE"].Units);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void AUnitSetInAnOlderDrawing_IsChangedAndTakenOut(string version)
        {
            DxfDatabase db = WithABlock(version, DxfUnits.Undefined);
            DxfBlockTableRecord block = db.BlockTable["PLATE"];
            string none = db.ToText();

            block.Units = DxfUnits.Inches;
            Assert.Equal(DxfUnits.Inches, block.Units);

            block.Units = DxfUnits.Meters;
            Assert.Equal(DxfUnits.Meters, block.Units);
            Assert.Single(block.GetXDataForApplication("ACAD"), g => g.Value == "DesignCenter Data");

            block.Units = DxfUnits.Undefined;
            Assert.Equal(DxfUnits.Undefined, block.Units);
            Assert.Null(block.GetXDataForApplication("ACAD"));
            Assert.DoesNotContain("DesignCenter", db.ToText(), StringComparison.Ordinal);
        }

        [Fact]
        public void OtherDataOfAcad_StaysBesideTheUnit()
        {
            DxfDatabase db = WithABlock("AC1015", DxfUnits.Millimeters);
            DxfBlockTableRecord block = db.BlockTable["PLATE"];
            block.XData = block.XData.Concat(new[] { new DxfTypedValue(1000, "kept") }).ToArray();

            block.Units = DxfUnits.Meters;

            Assert.Contains(block.GetXDataForApplication("ACAD"), g => g.Value == "kept");
            Assert.Equal(DxfUnits.Meters, block.Units);
        }

        [Theory]
        [InlineData("AC1015", "AC1021")]
        [InlineData("AC1015", "AC1032")]
        [InlineData("AC1018", "AC1027")]
        [InlineData("AC1018", "AC1032")]
        public void ABlockOfAnOlderDrawing_SavedInALaterVersion_KeepsItsUnit(string version, string later)
        {
            DxfDatabase db = WithABlock(version, DxfUnits.Millimeters);

            foreach (byte[] dwg in new[] { DwgWriter.ToDwg(db, later), DwgWriter.ToDwg(db.ToText(), later) })
            {
                DxfBlockTableRecord block = DwgReader.Open(new MemoryStream(dwg, false)).BlockTable["PLATE"];

                Assert.Equal(DxfUnits.Millimeters, block.Units);
                Assert.Null(block.GetXDataForApplication("ACAD"));
            }

            var dxf = new MemoryStream();
            db.Save(dxf, later);
            DxfBlockTableRecord saved = Opened(dxf.ToArray()).BlockTable["PLATE"];
            Assert.Equal(DxfUnits.Millimeters, saved.Units);
            Assert.Null(saved.GetXDataForApplication("ACAD"));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void ABlockNotToBeExploded_StaysSoThroughAnOlderDwg(string version)
        {
            DxfDatabase db = WithABlock("AC1032", DxfUnits.Undefined);
            db.BlockTable["PLATE"].Explodable = false;

            DxfDatabase older = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, version), false));
            DxfDatabase again = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(older, "AC1032"), false));

            Assert.False(again.BlockTable["PLATE"].Explodable);
        }

        [Fact]
        public void AnR12Drawing_HoldsNoUnit()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R12);

            Assert.Throws<InvalidOperationException>(() => db.BlockTable["BOLT"].Units = DxfUnits.Meters);
            Assert.Equal(DxfUnits.Undefined, db.BlockTable["BOLT"].Units);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void ABlockOfAnotherDrawing_InsertedIntoAnOlderOne_KeepsItsUnit(string version)
        {
            DxfDatabase source = WithABlock("AC1032", DxfUnits.Millimeters);
            source.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), source.BlockTable["PLATE"]));
            source.Insunits = DxfUnits.Inches;
            var db = new DxfDatabase(version);

            db.Insert(GeoTransform3.Identity, source, true);
            db.Insert("WHOLE", source, true);

            Assert.Equal(DxfUnits.Millimeters, db.BlockTable["PLATE"].Units);
            Assert.Equal(DxfUnits.Inches, db.BlockTable["WHOLE"].Units);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void ADrawingWithNoTableOfBlockRecords_TakesABlockWithoutItsUnit(string version)
        {
            DxfDatabase source = WithABlock("AC1032", DxfUnits.Millimeters);
            source.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), source.BlockTable["PLATE"]));
            source.Insunits = DxfUnits.Inches;
            DxfDatabase db = DxfDatabase.Parse(
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\n"
                    + version
                    + "\n0\nENDSEC\n0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLAYER\n70\n1\n0\nLAYER\n2\n0\n70\n0\n62\n7\n6\nCONTINUOUS\n"
                    + "0\nENDTAB\n0\nENDSEC\n0\nSECTION\n2\nBLOCKS\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n"
            );

            db.Insert(GeoTransform3.Identity, source, true);
            db.Insert("WHOLE", source, true);
            db.BlockTable.Add(new DxfBlockTableRecord { Name = "MADE", Units = DxfUnits.Meters });

            Assert.Single(db.BlockTable["PLATE"].OfType<DxfLine>());
            Assert.Single(db.BlockTable["WHOLE"].OfType<DxfBlockReference>());
            Assert.Equal(DxfUnits.Undefined, db.BlockTable["PLATE"].Units);
            Assert.Equal(DxfUnits.Undefined, db.BlockTable["WHOLE"].Units);
            Assert.Equal(DxfUnits.Undefined, db.BlockTable["MADE"].Units);
        }
    }
}
