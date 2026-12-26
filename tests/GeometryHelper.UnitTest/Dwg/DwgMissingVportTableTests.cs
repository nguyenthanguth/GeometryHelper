using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Drawings with no VPORT table or no TABLES section at all: DwgWriter writes the tables AutoCAD 2021 needs
    /// (including the VPORT control object and <c>*Active</c> record), and DwgReader accepts a DWG whose VPORT
    /// control object is missing, matching AutoCAD 2021.
    /// </summary>
    public class DwgMissingVportTableTests
    {
        private const string MinimalEntitiesOnlyDxf =
            "0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n0\nENDSEC\n0\nEOF\n";

        private const string MinimalHandledLineDxf =
            "0\nSECTION\n2\nENTITIES\n0\nLINE\n5\n100\n8\n0\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n0\nENDSEC\n0\nEOF\n";

        private static string StripVportTable(string dxf) =>
            Regex.Replace(dxf, @"(?s)0\r?\nTABLE\r?\n\s*2\r?\nVPORT\r?\n.*?0\r?\nENDTAB\r?\n", string.Empty);

        private static string EmptyVportTable(string dxf) =>
            Regex.Replace(
                dxf,
                @"(?s)(0\r?\nTABLE\r?\n\s*2\r?\nVPORT\r?\n.*?70\r?\n\s*)\d+(\r?\n).*?(0\r?\nENDTAB\r?\n)",
                "${1}0${2}${3}"
            );

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1021")]
        [InlineData("AC1015")]
        public void ATablesLessMinimalDxf_WrittenAsDwg_ReadsBackWithActiveVport(string version)
        {
            DxfDatabase db = DxfDatabase.Parse(MinimalEntitiesOnlyDxf);

            byte[] dwg = DwgWriter.ToDwg(db, version);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            DxfLine line = Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
            Assert.Equal(new GeoPoint3(0.0, 0.0, 0.0), line.StartPoint);
            Assert.Equal(new GeoPoint3(10.0, 0.0, 0.0), line.EndPoint);
            Assert.True(reopened.ViewportTable.Has("*Active"));
            DxfViewportTableRecord active = reopened.ViewportTable["*Active"];
            Assert.True(active.IconEnabled);
            Assert.True(active.IconAtOrigin);
        }

        [Fact]
        public void ATablesLessMinimalDxfWithHandledEntity_WrittenAsDwg_KeepsEntityAndActiveVport()
        {
            DxfDatabase db = DxfDatabase.Parse(MinimalHandledLineDxf);

            byte[] dwg = DwgWriter.ToDwg(db, "AC1032");
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            DxfLine line = Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
            Assert.Equal(new GeoPoint3(0.0, 0.0, 0.0), line.StartPoint);
            Assert.Equal(new GeoPoint3(10.0, 0.0, 0.0), line.EndPoint);
            Assert.True(reopened.ViewportTable.Has("*Active"));
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1021")]
        [InlineData("AC1015")]
        public void ADxfWithNoVportTable_WrittenAsDwg_WritesVportTableAndActiveRecord(string version)
        {
            var source = new DxfDatabase("AC1032");
            source.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(25, 0, 0)));
            DxfDatabase withoutVport = DxfDatabase.Parse(StripVportTable(source.ToText()));
            Assert.Empty(withoutVport.ViewportTable);

            byte[] dwg = DwgWriter.ToDwg(withoutVport, version);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.True(reopened.ViewportTable.Has("*Active"));
            DxfViewportTableRecord active = reopened.ViewportTable["*Active"];
            Assert.True(active.IconEnabled);
            Assert.True(active.IconAtOrigin);
            Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
        }

        [Fact]
        public void ADxfWithEmptyVportTable_WrittenAsDwg_WritesActiveRecordAsAutoCadDoes()
        {
            var source = new DxfDatabase("AC1032");
            DxfDatabase emptyVport = DxfDatabase.Parse(EmptyVportTable(source.ToText()));
            Assert.Empty(emptyVport.ViewportTable);

            byte[] dwg = DwgWriter.ToDwg(emptyVport, "AC1032");
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.True(reopened.ViewportTable.Has("*Active"));
            DxfViewportTableRecord active = reopened.ViewportTable["*Active"];
            Assert.True(active.IconEnabled);
            Assert.True(active.IconAtOrigin);
        }

        [Fact]
        public void ADwgWithoutAVportControlObject_IsAcceptedByDwgReader()
        {
            var source = new DxfDatabase("AC1032");
            source.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(1, 2, 0), new GeoPoint3(3, 4, 0)));
            byte[] dwg = DwgWriter.ToDwg(source, "AC1032");

            DwgContainer container = DwgContainer.Read(dwg);
            ulong vportTableHandle = DwgHeaderVariables.Read(container).Handle("_VPORTS");
            Assert.NotEqual(0UL, vportTableHandle);
            Assert.Equal(1, container.ObjectMap.RemoveAll(entry => entry.Key == vportTableHandle));

            byte[] dxf = DwgTranscoder.ToDxf(container);
            DxfDatabase reopened = DxfDatabase.Open(new MemoryStream(dxf, false));

            Assert.Empty(reopened.ViewportTable);
            DxfLine line = Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
            Assert.Equal(new GeoPoint3(1, 2, 0), line.StartPoint);
            Assert.Equal(new GeoPoint3(3, 4, 0), line.EndPoint);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        public void EnsureActive_OnTablesLessDxf_SavesUcsIconInBothDxfAndDwg(string dwgVersion)
        {
            DxfDatabase db = DxfDatabase.Parse(MinimalEntitiesOnlyDxf);
            Assert.Empty(db.ViewportTable);

            DxfViewportTableRecord active = db.ViewportTable.EnsureActive();
            active.IconEnabled = false;
            active.IconAtOrigin = false;

            string savedDxf = db.ToText();
            DxfDatabase reopenedDxf = DxfDatabase.Parse(savedDxf);
            Assert.True(reopenedDxf.ViewportTable.Has("*Active"));
            Assert.False(reopenedDxf.ViewportTable["*Active"].IconEnabled);
            Assert.False(reopenedDxf.ViewportTable["*Active"].IconAtOrigin);
            Assert.Single(reopenedDxf.ModelSpace.OfType<DxfLine>());

            byte[] dwg = DwgWriter.ToDwg(db, dwgVersion);
            DxfDatabase reopenedDwg = DwgReader.Open(new MemoryStream(dwg, false));
            Assert.True(reopenedDwg.ViewportTable.Has("*Active"));
            Assert.False(reopenedDwg.ViewportTable["*Active"].IconEnabled);
            Assert.False(reopenedDwg.ViewportTable["*Active"].IconAtOrigin);
            Assert.Single(reopenedDwg.ModelSpace.OfType<DxfLine>());
        }

        [Fact]
        public void EnsureActive_OnVportLessOrEmptyVportDxf_CreatesActiveAndSavesUcsIcon()
        {
            var source = new DxfDatabase("AC1032");
            foreach (string text in new[] { StripVportTable(source.ToText()), EmptyVportTable(source.ToText()) })
            {
                DxfDatabase db = DxfDatabase.Parse(text);
                Assert.False(db.ViewportTable.Has("*Active"));

                DxfViewportTableRecord active = db.ViewportTable.EnsureActive();
                active.IconEnabled = false;
                active.IconAtOrigin = false;

                DxfDatabase reopenedDxf = DxfDatabase.Parse(db.ToText());
                Assert.False(reopenedDxf.ViewportTable["*Active"].IconEnabled);
                Assert.False(reopenedDxf.ViewportTable["*Active"].IconAtOrigin);

                byte[] dwg = DwgWriter.ToDwg(db, "AC1032");
                DxfDatabase reopenedDwg = DwgReader.Open(new MemoryStream(dwg, false));
                Assert.False(reopenedDwg.ViewportTable["*Active"].IconEnabled);
                Assert.False(reopenedDwg.ViewportTable["*Active"].IconAtOrigin);
            }
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1018")]
        [InlineData("AC1015")]
        public void ADrawingWithoutStandardDimStyle_WrittenAsDwg_WritesIdenticalBytesAndDoesNotAddStandard(
            string version
        )
        {
            var source = new DxfDatabase("AC1032");
            source.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(50, 0, 0)));
            source.DimStyleTable["Standard"].Name = "CustomDim";
            string dxfText = source.ToText();

            DwgDrawing drawing = DwgDrawing.Parse(dxfText);
            Assert.Equal(0UL, drawing.HandleOf("DIMSTYLE", "Standard"));
            Assert.NotEqual(0UL, drawing.HandleOf("DIMSTYLE", "CustomDim"));
            int originalRecordCount = drawing.All.Count;
            ulong sourceHandseed = DwgRecord.Hex(drawing.HeaderText("HANDSEED", "0"));

            byte[] withoutSynthesis = DwgFileWriter.WriteWithoutSynthesis(DwgDrawing.Parse(dxfText), version);
            byte[] dwg = DwgFileWriter.Write(drawing, version, out _);
            Assert.Equal(withoutSynthesis, dwg);

            DwgContainer container = DwgContainer.Read(dwg);
            ulong writtenHandseed = DwgHeaderVariables.Read(container).Handle("HANDSEED");
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.False(reopened.DimStyleTable.Has("Standard"));
            Assert.True(reopened.DimStyleTable.Has("CustomDim"));
            Assert.Equal(source.DimStyleTable.Count(), reopened.DimStyleTable.Count());
            Assert.Equal(sourceHandseed, writtenHandseed);
            Assert.Equal(originalRecordCount, drawing.All.Count);
        }

        [Fact]
        public void AVportLessDrawingWithoutStandardDimStyle_WrittenAsDwg_AddsOnlyVportNotMissingDefaultRecords()
        {
            var source = new DxfDatabase("AC1032");
            source.DimStyleTable["Standard"].Name = "CustomDim";
            string dxfText = StripVportTable(source.ToText());

            byte[] dwg = DwgWriter.ToDwg(dxfText, "AC1032");
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.True(reopened.ViewportTable.Has("*Active"));
            Assert.False(reopened.DimStyleTable.Has("Standard"));
            Assert.True(reopened.DimStyleTable.Has("CustomDim"));
            Assert.Equal(source.DimStyleTable.Count(), reopened.DimStyleTable.Count());
        }

        [Fact]
        public void ANewDrawingAndSynthesisedActiveVport_ShareAutoCadCircleZoom1000()
        {
            string blank = new DxfDatabase("AC1032").ToText();
            DwgDrawing blankDrawing = DwgDrawing.Parse(blank);
            DwgRecord blankActive = blankDrawing.Find(blankDrawing.HandleOf("VPORT", "*Active"));
            Assert.Equal(1000, blankActive.Of("AcDbViewportTableRecord").Int(72));

            DxfDatabase minimal = DxfDatabase.Parse(MinimalEntitiesOnlyDxf);
            minimal.ViewportTable.EnsureActive();
            DwgDrawing ensuredDrawing = DwgDrawing.Parse(minimal.ToText());
            DwgRecord ensuredActive = Assert.Single(ensuredDrawing.Table("VPORT").Records);
            Assert.Equal(1000, ensuredActive.Of("AcDbViewportTableRecord").Int(72));

            byte[] dwg = DwgWriter.ToDwg(DxfDatabase.Parse(MinimalEntitiesOnlyDxf), "AC1032");
            DwgDrawing dwgDrawing = DwgDrawing.Parse(System.Text.Encoding.UTF8.GetString(DwgReader.ToDxf(dwg)));
            DwgRecord dwgActive = dwgDrawing.Find(dwgDrawing.HandleOf("VPORT", "*Active"));
            Assert.Equal(1000, dwgActive.Of("AcDbViewportTableRecord").Int(72));
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1021")]
        [InlineData("AC1015")]
        public void AnR12DxfWithHandledOwnerlessLine_WrittenAsDwg_KeepsLineAndActiveVport(string version)
        {
            const string R12Dxf =
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n9\n$HANDLING\n70\n1\n0\nENDSEC\n"
                + "0\nSECTION\n2\nTABLES\n"
                + "0\nTABLE\n2\nVPORT\n70\n0\n0\nENDTAB\n"
                + "0\nTABLE\n2\nLTYPE\n70\n1\n0\nLTYPE\n2\nCONTINUOUS\n70\n64\n3\nSolid line\n72\n65\n73\n0\n40\n0.0\n0\nENDTAB\n"
                + "0\nTABLE\n2\nLAYER\n70\n1\n0\nLAYER\n2\n0\n70\n64\n62\n7\n6\nCONTINUOUS\n0\nENDTAB\n"
                + "0\nTABLE\n2\nSTYLE\n70\n1\n0\nSTYLE\n2\nSTANDARD\n70\n0\n40\n0.0\n41\n1.0\n50\n0.0\n71\n0\n42\n2.5\n3\ntxt\n4\n\n0\nENDTAB\n"
                + "0\nTABLE\n2\nVIEW\n70\n0\n0\nENDTAB\n"
                + "0\nTABLE\n2\nUCS\n70\n0\n0\nENDTAB\n"
                + "0\nTABLE\n2\nAPPID\n70\n1\n0\nAPPID\n2\nACAD\n70\n64\n0\nENDTAB\n"
                + "0\nTABLE\n2\nDIMSTYLE\n70\n1\n0\nDIMSTYLE\n2\nSTANDARD\n70\n0\n0\nENDTAB\n"
                + "0\nENDSEC\n"
                + "0\nSECTION\n2\nBLOCKS\n0\nENDSEC\n"
                + "0\nSECTION\n2\nENTITIES\n"
                + "0\nLINE\n5\n42\n8\n0\n10\n1.0\n20\n2.0\n30\n0.0\n11\n15.0\n21\n25.0\n31\n0.0\n"
                + "0\nENDSEC\n0\nEOF\n";

            DxfDatabase db = DxfDatabase.Parse(R12Dxf);
            byte[] dwg = DwgWriter.ToDwg(db, version);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            DxfLine line = Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
            Assert.Equal(new GeoPoint3(1.0, 2.0, 0.0), line.StartPoint);
            Assert.Equal(new GeoPoint3(15.0, 25.0, 0.0), line.EndPoint);
            Assert.True(reopened.ViewportTable.Has("*Active"));
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1021")]
        [InlineData("AC1015")]
        public void ATablesLessDxfWithNonZeroLayers_WrittenAsDwg_CreatesLayersAndPreservesEntityLayers(string version)
        {
            const string Dxf =
                "0\nSECTION\n2\nENTITIES\n"
                + "0\nCIRCLE\n8\nWALL\n10\n5.0\n20\n5.0\n40\n2.0\n"
                + "0\nLINE\n8\nGRID\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n"
                + "0\nLINE\n8\nwall\n10\n0.0\n20\n1.0\n11\n10.0\n21\n1.0\n"
                + "0\nCIRCLE\n8\nDefpoints\n10\n1.0\n20\n1.0\n40\n0.5\n"
                + "0\nENDSEC\n0\nEOF\n";

            DxfDatabase db = DxfDatabase.Parse(Dxf);
            byte[] dwg = DwgWriter.ToDwg(db, version);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            string[] layers = reopened.LayerTable.Select(layer => layer.Name).ToArray();
            Assert.Equal(new[] { "0", "WALL", "GRID", "Defpoints" }, layers);
            Assert.False(reopened.LayerTable["Defpoints"].IsPlottable);

            DxfCircle[] circles = reopened.ModelSpace.OfType<DxfCircle>().ToArray();
            Assert.Equal(2, circles.Length);
            Assert.Equal("WALL", circles[0].Layer);
            Assert.Equal("Defpoints", circles[1].Layer);

            DxfLine[] lines = reopened.ModelSpace.OfType<DxfLine>().ToArray();
            Assert.Equal(2, lines.Length);
            Assert.Equal("GRID", lines[0].Layer);
            Assert.Equal("WALL", lines[1].Layer);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        public void ATablesLessDxfWithCustomTextStyle_WrittenAsDwg_CreatesStyleAndPreservesEntityStyle(string version)
        {
            const string Dxf =
                "0\nSECTION\n2\nENTITIES\n"
                + "0\nTEXT\n8\n0\n7\nROMANS\n10\n0.0\n20\n0.0\n40\n2.5\n1\nHello\n"
                + "0\nMTEXT\n8\n0\n7\nROMANS\n10\n0.0\n20\n5.0\n40\n2.5\n1\nWorld\n"
                + "0\nENDSEC\n0\nEOF\n";

            DxfDatabase db = DxfDatabase.Parse(Dxf);
            byte[] dwg = DwgWriter.ToDwg(db, version);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.Equal(new[] { "Standard", "ROMANS" }, reopened.TextStyleTable.Select(s => s.Name).ToArray());
            DxfDBText text = Assert.Single(reopened.ModelSpace.OfType<DxfDBText>());
            Assert.Equal("ROMANS", text.TextStyleName);
            DxfMText mtext = Assert.Single(reopened.ModelSpace.OfType<DxfMText>());
            Assert.Equal("ROMANS", mtext.TextStyleName);
        }

        [Fact]
        public void ATablesLessDxfWithUnknownLinetype_WrittenAsDwg_FallsBackToByLayerAsAutoCadDoes()
        {
            const string Dxf =
                "0\nSECTION\n2\nENTITIES\n"
                + "0\nLINE\n8\n0\n6\nDASHED\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n"
                + "0\nENDSEC\n0\nEOF\n";

            DxfDatabase db = DxfDatabase.Parse(Dxf);
            byte[] dwg = DwgWriter.ToDwg(db, "AC1032");
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.False(reopened.LinetypeTable.Has("DASHED"));
            DxfLine line = Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
            Assert.Equal("ByLayer", line.Linetype);
        }

        [Fact]
        public void ATablesLessDxfWithBlockEntityOnCustomLayer_WrittenAsDwg_CreatesBlockEntityLayer()
        {
            const string Dxf =
                "0\nSECTION\n2\nBLOCKS\n"
                + "0\nBLOCK\n8\n0\n2\nMyBlk\n70\n0\n10\n0.0\n20\n0.0\n30\n0.0\n"
                + "0\nCIRCLE\n8\nBLK_WALL\n10\n0.0\n20\n0.0\n40\n1.0\n"
                + "0\nENDBLK\n8\n0\n"
                + "0\nENDSEC\n"
                + "0\nSECTION\n2\nENTITIES\n"
                + "0\nLINE\n8\nENT_LAYER\n10\n0.0\n20\n0.0\n11\n5.0\n21\n0.0\n"
                + "0\nENDSEC\n0\nEOF\n";

            DxfDatabase db = DxfDatabase.Parse(Dxf);
            byte[] dwg = DwgWriter.ToDwg(db, "AC1032");
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.Equal(new[] { "0", "BLK_WALL", "ENT_LAYER" }, reopened.LayerTable.Select(l => l.Name).ToArray());
            Assert.True(reopened.BlockTable.Has("MyBlk"));
            DxfCircle blockCircle = Assert.IsType<DxfCircle>(Assert.Single(reopened.BlockTable["MyBlk"]));
            Assert.Equal("BLK_WALL", blockCircle.Layer);
            Assert.Equal(1.0, blockCircle.Radius);
            DxfLine line = Assert.IsType<DxfLine>(Assert.Single(reopened.ModelSpace));
            Assert.Equal("ENT_LAYER", line.Layer);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        public void AnR12DxfWithBlockAndInsert_WrittenAsDwg_PreservesBlockAndModelSpace(string version)
        {
            const string R12BlockDxf =
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1009\n0\nENDSEC\n"
                + "0\nSECTION\n2\nTABLES\n"
                + "0\nTABLE\n2\nLAYER\n70\n1\n0\nLAYER\n2\n0\n70\n0\n62\n7\n6\nCONTINUOUS\n0\nENDTAB\n"
                + "0\nENDSEC\n"
                + "0\nSECTION\n2\nBLOCKS\n"
                + "0\nBLOCK\n8\n0\n2\nBOLT\n70\n0\n10\n0.0\n20\n0.0\n30\n0.0\n"
                + "0\nCIRCLE\n8\n0\n10\n0.0\n20\n0.0\n30\n0.0\n40\n1.0\n"
                + "0\nENDBLK\n8\n0\n"
                + "0\nENDSEC\n"
                + "0\nSECTION\n2\nENTITIES\n"
                + "0\nINSERT\n8\n0\n2\nBOLT\n10\n10.0\n20\n10.0\n30\n0.0\n"
                + "0\nLINE\n8\n0\n10\n0.0\n20\n0.0\n30\n0.0\n11\n20.0\n21\n0.0\n31\n0.0\n"
                + "0\nENDSEC\n0\nEOF\n";

            DxfDatabase db = DxfDatabase.Parse(R12BlockDxf);
            byte[] dwg = DwgWriter.ToDwg(db, version);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.True(reopened.BlockTable.Has("BOLT"));
            DxfCircle boltCircle = Assert.IsType<DxfCircle>(Assert.Single(reopened.BlockTable["BOLT"]));
            Assert.Equal(new GeoPoint3(0.0, 0.0, 0.0), boltCircle.Center);
            Assert.Equal(1.0, boltCircle.Radius);

            DxfEntity[] modelEntities = reopened.ModelSpace.ToArray();
            Assert.Equal(2, modelEntities.Length);
            DxfBlockReference insert = Assert.IsType<DxfBlockReference>(modelEntities[0]);
            Assert.Equal("BOLT", insert.Name);
            Assert.Equal(new GeoPoint3(10.0, 10.0, 0.0), insert.Position);
            DxfLine line = Assert.IsType<DxfLine>(modelEntities[1]);
            Assert.Equal(new GeoPoint3(0.0, 0.0, 0.0), line.StartPoint);
            Assert.Equal(new GeoPoint3(20.0, 0.0, 0.0), line.EndPoint);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        public void ATablesLessDxfWithBlockAndInsert_WrittenAsDwg_PreservesBlockLayerAndModelSpace(string version)
        {
            const string Dxf =
                "0\nSECTION\n2\nBLOCKS\n"
                + "0\nBLOCK\n8\n0\n2\nMyBlk\n70\n0\n10\n0.0\n20\n0.0\n30\n0.0\n"
                + "0\nCIRCLE\n8\nBLK_WALL\n10\n0.0\n20\n0.0\n40\n1.0\n"
                + "0\nENDBLK\n8\n0\n"
                + "0\nENDSEC\n"
                + "0\nSECTION\n2\nENTITIES\n"
                + "0\nINSERT\n8\n0\n2\nMyBlk\n10\n10.0\n20\n10.0\n30\n0.0\n"
                + "0\nLINE\n8\nENT_LAYER\n10\n0.0\n20\n0.0\n11\n5.0\n21\n0.0\n"
                + "0\nENDSEC\n0\nEOF\n";

            DxfDatabase db = DxfDatabase.Parse(Dxf);
            byte[] dwg = DwgWriter.ToDwg(db, version);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.Equal(new[] { "0", "BLK_WALL", "ENT_LAYER" }, reopened.LayerTable.Select(l => l.Name).ToArray());
            Assert.True(reopened.BlockTable.Has("MyBlk"));
            DxfCircle blockCircle = Assert.IsType<DxfCircle>(Assert.Single(reopened.BlockTable["MyBlk"]));
            Assert.Equal("BLK_WALL", blockCircle.Layer);
            Assert.Equal(1.0, blockCircle.Radius);

            DxfEntity[] modelEntities = reopened.ModelSpace.ToArray();
            Assert.Equal(2, modelEntities.Length);
            DxfBlockReference insert = Assert.IsType<DxfBlockReference>(modelEntities[0]);
            Assert.Equal("MyBlk", insert.Name);
            Assert.Equal(new GeoPoint3(10.0, 10.0, 0.0), insert.Position);
            DxfLine line = Assert.IsType<DxfLine>(modelEntities[1]);
            Assert.Equal("ENT_LAYER", line.Layer);
        }

        [Fact]
        public void ADrawingWithExistingLayerTable_WrittenAsDwg_GetsTheLayerAnEntityNames()
        {
            var source = new DxfDatabase("AC1032");
            source.ModelSpace.AppendEntity(new DxfCircle(new GeoPoint3(5, 5, 0), new GeoVector3(0, 0, 1), 2));
            string dxfText = StripVportTable(source.ToText());
            int entitiesAt = dxfText.IndexOf("\nENTITIES\n", StringComparison.Ordinal);
            Assert.True(entitiesAt >= 0);
            dxfText =
                dxfText.Substring(0, entitiesAt)
                + Regex.Replace(dxfText.Substring(entitiesAt), @"(?m)^(\s*8\r?\n)0(\r?\n)", "${1}WALL${2}");

            Assert.False(DxfDatabase.Parse(dxfText).LayerTable.Has("WALL"));

            byte[] dwg = DwgWriter.ToDwg(dxfText, "AC1032");
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.True(reopened.ViewportTable.Has("*Active"));

            // As AutoCAD 2021 makes it reading the DXF: without it the circle had no layer, an error of AUDIT.
            Assert.True(reopened.LayerTable.Has("WALL"));
            Assert.Equal("WALL", Assert.Single(reopened.ModelSpace).Layer);
        }
    }
}
