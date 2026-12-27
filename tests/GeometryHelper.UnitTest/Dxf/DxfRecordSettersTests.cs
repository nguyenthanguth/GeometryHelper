using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The values of records and entities that AutoCAD 2021 sets and the library only read or refused: each set, saved and
    /// read back.
    /// </summary>
    public class DxfRecordSettersTests
    {
        private static DxfDatabase Read(DxfDatabase db) => DxfDatabase.Parse(db.ToText());

        [Theory]
        [InlineData(DxfLineWeight.ByLayer)]
        [InlineData(DxfLineWeight.ByBlock)]
        public void ALayersLineweight_TakesByLayerAndByBlock(DxfLineWeight weight)
        {
            var db = new DxfDatabase("AC1027");
            var layer = new DxfLayerTableRecord { Name = "L1", LineWeight = weight };
            db.LayerTable.Add(layer);

            Assert.Equal(weight, Read(db).LayerTable["L1"].LineWeight);
            layer.LineWeight = DxfLineWeight.ByLineWeightDefault;
            layer.LineWeight = weight;
            Assert.Equal(weight, Read(db).LayerTable["L1"].LineWeight);
        }

        // AutoCAD 2021 refuses a DXF with a style of shapes that has a name ("Invalid textstyle name for shapeFile"), and
        // one with a style of letters that has none: a style made of shapes is written without its name, which comes back.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATextStyle_IsMadeOfShapesWithoutItsName_AndBackWithIt(bool madeSo)
        {
            var db = new DxfDatabase("AC1027");
            var made = new DxfTextStyleTableRecord { Name = "S1", IsShapeFile = madeSo };
            db.TextStyleTable.Add(made);
            made.IsShapeFile = true;

            Assert.True(made.IsShapeFile);
            Assert.Equal(string.Empty, made.Name);
            DxfTextStyleTableRecord read = Read(db).TextStyleTable.Single(s => s.IsShapeFile);
            Assert.Equal(string.Empty, read.Name);
            // Read without a name, it has none to come back to.
            Assert.Throws<InvalidOperationException>(() => read.IsShapeFile = false);
            Assert.True(read.IsShapeFile);

            made.IsShapeFile = false;

            Assert.Equal("S1", made.Name);
            Assert.False(Read(db).TextStyleTable["S1"].IsShapeFile);
            made.IsShapeFile = true;
            Assert.Equal(string.Empty, made.Name);
        }

        [Fact]
        public void AStyleOfShapes_DoesNotComeBackToANameAnotherHasTaken()
        {
            var db = new DxfDatabase("AC1027");
            var made = new DxfTextStyleTableRecord { Name = "S1" };
            db.TextStyleTable.Add(made);
            made.IsShapeFile = true;
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "s1" });

            Assert.Throws<InvalidOperationException>(() => made.IsShapeFile = false);
            Assert.True(made.IsShapeFile);
        }

        [Fact]
        public void ALinetype_IsScaledToFitAndBack()
        {
            var db = new DxfDatabase("AC1027");
            var made = new DxfLinetypeTableRecord { Name = "LT1", IsScaledToFit = true };
            db.LinetypeTable.Add(made);

            Assert.True(Read(db).LinetypeTable["LT1"].IsScaledToFit);
            made.IsScaledToFit = false;
            Assert.False(Read(db).LinetypeTable["LT1"].IsScaledToFit);
            made.IsScaledToFit = true;
            Assert.True(made.IsScaledToFit);
        }

        [Fact]
        public void ATablesFlow_IsTurnedAndBack()
        {
            var db = new DxfDatabase("AC1027");
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 3, 4, 10.0, 40.0);
            db.ModelSpace.AppendEntity(table);

            table.FlowDirection = DxfFlowDirection.BottomToTop;
            Assert.Equal(DxfFlowDirection.BottomToTop, table.FlowDirection);
            Assert.Equal(DxfFlowDirection.BottomToTop, Read(db).ModelSpace.OfType<DxfTable>().Single().FlowDirection);
            table.FlowDirection = DxfFlowDirection.TopToBottom;
            Assert.Equal(DxfFlowDirection.TopToBottom, Read(db).ModelSpace.OfType<DxfTable>().Single().FlowDirection);
            Assert.Throws<ArgumentOutOfRangeException>(() => table.FlowDirection = DxfFlowDirection.LeftToRight);
        }

        [Fact]
        public void ALineBreak_IsTakenByAFileNameADescriptionAndDimpost()
        {
            var db = new DxfDatabase("AC1027");
            var style = new DxfTextStyleTableRecord { Name = "S1", FileName = "a\nb.shx" };
            var linetype = new DxfLinetypeTableRecord { Name = "LT1", Comments = "one\ntwo" };
            db.TextStyleTable.Add(style);
            db.LinetypeTable.Add(linetype);
            db.Dimpost = "a\nb";

            DxfDatabase read = Read(db);
            Assert.Equal("a\nb.shx", read.TextStyleTable["S1"].FileName);
            Assert.Equal("one\ntwo", read.LinetypeTable["LT1"].Comments);
            // As a DIMPOST AutoCAD wrote with a line break is read: in caret form.
            Assert.Equal("a^Jb", read.Dimpost);
            style.FileName = "c\nd.shx";
            linetype.Comments = "three\nfour";
            Assert.Equal("c\nd.shx", Read(db).TextStyleTable["S1"].FileName);
            Assert.Equal("three\nfour", Read(db).LinetypeTable["LT1"].Comments);
        }

        [Fact]
        public void ALineBreak_GoesThroughADwgToo()
        {
            var db = new DxfDatabase("AC1027");
            db.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "S1", FileName = "a\nb.shx" });
            db.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = "LT1", Comments = "one\ntwo" });
            var written = new MemoryStream();
            GeometryHelper.Dwg.DwgWriter.Write(db, written, "AC1027");
            written.Position = 0;
            DxfDatabase read = GeometryHelper.Dwg.DwgReader.Open(written);

            Assert.Equal("a\nb.shx", read.TextStyleTable["S1"].FileName);
            Assert.Equal("one\ntwo", read.LinetypeTable["LT1"].Comments);
        }

        [Theory]
        [InlineData(DxfFlowDirection.TopToBottom, DxfFlowDirection.TopToBottom)]
        [InlineData(DxfFlowDirection.ByStyle, DxfFlowDirection.ByStyle)]
        public void TheWordsOfAMultileader_KeepTheirFlowDirection(DxfFlowDirection set, DxfFlowDirection read)
        {
            var db = new DxfDatabase("AC1027");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            db.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());
            var leader = new DxfMLeader();
            db.ModelSpace.AppendEntity(leader);
            leader.MText = new DxfMText { Contents = "word", FlowDirection = DxfFlowDirection.TopToBottom };
            DxfMText words = leader.MText;
            words.FlowDirection = set;
            leader.MText = words;

            Assert.Equal(read, leader.MText.FlowDirection);
            Assert.Equal(read, Read(db).ModelSpace.OfType<DxfMLeader>().Single().MText.FlowDirection);
        }
    }
}
