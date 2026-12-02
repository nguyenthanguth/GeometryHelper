using System;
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
    /// The layer Defpoints (any case) is never plotted, as AutoCAD 2021 refuses to read a drawing whose Defpoints is plotted
    /// ("Invalid AcDbLayerTableRecord plot flag for DEFPOINTS layer"): whether added for an entity, added through the layer
    /// table, switched on later, renamed to or from Defpoints, written through <see cref="DxfWriter"/> or
    /// <see cref="DwgWriter"/>, or opened from an existing DXF whose Defpoints says 290 = 1 or omits 290.
    /// </summary>
    public class DxfDefpointsLayerTests
    {
        private static string LayerRecord(string dxfText, string name) =>
            Records(dxfText)
                .Single(r =>
                    r.StartsWith("  0\nLAYER\n", StringComparison.Ordinal) && r.Contains("\n  2\n" + name + "\n")
                );

        [Fact]
        public void DefpointsAddedForAPoint_IsWrittenNotPlotted_AndAnotherLayerIsPlotted()
        {
            var db = new DxfDatabase("AC1027");
            db.ModelSpace.AppendEntity(new DxfDBPoint(new GeoPoint3(0, 0, 0)) { Layer = "Defpoints" });
            db.ModelSpace.AppendEntity(new DxfDBPoint(new GeoPoint3(1, 0, 0)) { Layer = "Steel" });

            DxfDatabase read = DxfDatabase.Parse(db.ToText());

            Assert.False(read.LayerTable["Defpoints"].IsPlottable);
            Assert.True(read.LayerTable["Steel"].IsPlottable);
            string defpoints = LayerRecord(db.ToText(), "Defpoints");
            Assert.Contains(" 70\n0\n 62\n7\n  6\nContinuous\n290\n0\n", defpoints, StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData("Defpoints")]
        [InlineData("DEFPOINTS")]
        [InlineData("defpoints")]
        public void DefpointsAddedToLayerTable_WithPlottingOn_IsWrittenWith290Zero_AndReadsBackNotPlotted(string name)
        {
            var db = new DxfDatabase("AC1032");
            var defpoints = new DxfLayerTableRecord { Name = name, IsPlottable = true };
            var steel = new DxfLayerTableRecord { Name = "Steel", IsPlottable = true };
            var notes = new DxfLayerTableRecord { Name = "Notes", IsPlottable = false };

            Assert.False(defpoints.IsPlottable);
            db.LayerTable.Add(defpoints);
            db.LayerTable.Add(steel);
            db.LayerTable.Add(notes);
            Assert.False(defpoints.IsPlottable);

            string saved = db.ToText();
            string record = LayerRecord(saved, name);
            Assert.Contains("\n290\n0\n", record, StringComparison.Ordinal);

            // Other layers keep their plot flag as before.
            Assert.DoesNotContain("\n290\n", LayerRecord(saved, "Steel"), StringComparison.Ordinal);
            Assert.Contains("\n290\n0\n", LayerRecord(saved, "Notes"), StringComparison.Ordinal);

            DxfDatabase read = DxfDatabase.Parse(saved);
            Assert.False(read.LayerTable[name].IsPlottable);
            Assert.True(read.LayerTable["Steel"].IsPlottable);
            Assert.False(read.LayerTable["Notes"].IsPlottable);

            DxfDocument doc = DxfReader.Parse(saved, new DxfReadOptions { Tolerance = Tolerance.Default });
            Assert.False(doc.GetLayer(name).IsPlotted);
            Assert.True(doc.GetLayer("Steel").IsPlotted);
        }

        [Fact]
        public void DefpointsAddedWithDefaultPlotted_OrWithPlotSetBeforeName_IsWrittenWith290Zero()
        {
            var db = new DxfDatabase("AC1027");
            var layer = new DxfLayerTableRecord { IsPlottable = true };
            layer.Name = "DEFPOINTS";
            Assert.False(layer.IsPlottable);

            db.LayerTable.Add(layer);
            string saved = db.ToText();

            Assert.Contains("\n290\n0\n", LayerRecord(saved, "DEFPOINTS"), StringComparison.Ordinal);
            Assert.False(DxfDatabase.Parse(saved).LayerTable["DEFPOINTS"].IsPlottable);
        }

        [Fact]
        public void Defpoints_SettingIsPlottableTrueLater_IsIgnored_AndLeavesDrawingUnchanged()
        {
            string before = DxfFileEzdxfDrawings.R2018;
            DxfDatabase db = DxfDatabase.Parse(before);
            DxfLayerTableRecord defpoints = db.LayerTable["Defpoints"];

            Assert.False(defpoints.IsPlottable);
            defpoints.IsPlottable = true;

            Assert.False(defpoints.IsPlottable);
            Assert.Equal(before, db.ToText());
            Assert.Contains("\n290\n0\n", LayerRecord(db.ToText(), "Defpoints"), StringComparison.Ordinal);
            Assert.False(DxfDatabase.Parse(db.ToText()).LayerTable["Defpoints"].IsPlottable);
        }

        [Fact]
        public void DefpointsInR12_IsNotPlotted_AndSettingIsPlottableChangesNothing()
        {
            string r12 = DxfFileEzdxfDrawings.R12;
            DxfDatabase db = DxfDatabase.Parse(r12);
            DxfLayerTableRecord defpoints = db.LayerTable["Defpoints"];

            Assert.False(defpoints.IsPlottable);
            defpoints.IsPlottable = true;
            defpoints.IsPlottable = false;

            Assert.False(defpoints.IsPlottable);
            Assert.Equal(r12, db.ToText());
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void Defpoints_ThroughDwgWriter_IsWrittenNotPlotted_AndOtherLayersUnchanged(string version)
        {
            var db = new DxfDatabase(version);
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "DEFPOINTS", IsPlottable = true });
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "Steel", IsPlottable = true });
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "NoPlot", IsPlottable = false });

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream, version);
                stream.Position = 0;
                DxfDatabase read = DwgReader.Open(stream);

                Assert.False(read.LayerTable["DEFPOINTS"].IsPlottable);
                Assert.True(read.LayerTable["Steel"].IsPlottable);
                Assert.False(read.LayerTable["NoPlot"].IsPlottable);
            }
        }

        [Fact]
        public void ExistingDxf_WithDefpoints290One_OrMissing290_IsWrittenBackWith290Zero_AndOtherLayersUnchanged()
        {
            string clean = DxfFileEzdxfDrawings.R2018;
            string withOne = clean.Replace(
                "Defpoints\n 70\n0\n 62\n7\n  6\nContinuous\n290\n0\n",
                "Defpoints\n 70\n0\n 62\n7\n  6\nContinuous\n290\n1\n"
            );
            Assert.NotEqual(clean, withOne);

            DxfDatabase fromOne = DxfDatabase.Parse(withOne);
            Assert.False(fromOne.LayerTable["Defpoints"].IsPlottable);
            string savedFromOne = fromOne.ToText();
            Assert.Contains("\n290\n0\n", LayerRecord(savedFromOne, "Defpoints"), StringComparison.Ordinal);
            Assert.Equal(clean, savedFromOne);

            // Also when 290 is omitted completely on DEFPOINTS in an R2000+ DXF.
            string without290 = clean.Replace(
                "Defpoints\n 70\n0\n 62\n7\n  6\nContinuous\n290\n0\n",
                "DEFPOINTS\n 70\n0\n 62\n7\n  6\nContinuous\n"
            );
            DxfDatabase fromMissing = DxfDatabase.Parse(without290);
            string defpointsHandle = fromMissing.LayerTable["DEFPOINTS"].Handle;
            Assert.False(fromMissing.LayerTable["DEFPOINTS"].IsPlottable);
            string savedFromMissing = fromMissing.ToText();
            Assert.Contains("\n290\n0\n", LayerRecord(savedFromMissing, "DEFPOINTS"), StringComparison.Ordinal);
            OnlyTheseChanged(without290, savedFromMissing, defpointsHandle);

            // Through DwgWriter as well, both from the opened database and from raw DXF text with 290 = 1.
            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(fromOne, stream, "AC1032");
                stream.Position = 0;
                Assert.False(DwgReader.Open(stream).LayerTable["Defpoints"].IsPlottable);
            }

            byte[] directDwg = DwgWriter.ToDwg(withOne, "AC1032");
            using (var stream = new MemoryStream(directDwg))
            {
                Assert.False(DwgReader.Open(stream).LayerTable["Defpoints"].IsPlottable);
            }
        }

        [Fact]
        public void DxfWriter_WithShapeOnDefpoints_Writes290Zero_AndSurvivesDwg()
        {
            string dxf = new DxfWriter()
                .Add(new GeoPoint2(0, 0), "DEFPOINTS")
                .Add(new GeoPoint2(10, 0), "Steel")
                .ToString();

            Assert.Contains("\n290\n0\n", LayerRecord(dxf, "DEFPOINTS"), StringComparison.Ordinal);
            Assert.DoesNotContain("\n290\n", LayerRecord(dxf, "Steel"), StringComparison.Ordinal);

            DxfDocument doc = DxfReader.Parse(dxf, new DxfReadOptions { Tolerance = Tolerance.Default });
            Assert.False(doc.GetLayer("DEFPOINTS").IsPlotted);
            Assert.True(doc.GetLayer("Steel").IsPlotted);

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(doc, stream, "AC1032");
                stream.Position = 0;
                DxfDatabase read = DwgReader.Open(stream);
                Assert.False(read.LayerTable["DEFPOINTS"].IsPlottable);
                Assert.True(read.LayerTable["Steel"].IsPlottable);
            }
        }

        [Fact]
        public void RenamingLayer_ToOrFromDefpoints_KeepsThePlotRule()
        {
            var db = new DxfDatabase("AC1032");
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "Temp", IsPlottable = true });
            Assert.True(db.LayerTable["Temp"].IsPlottable);

            // Renaming a plotted layer to Defpoints turns plotting off and writes 290 = 0.
            db.LayerTable["Temp"].Name = "DEFPOINTS";
            Assert.False(db.LayerTable["DEFPOINTS"].IsPlottable);
            string afterToDefpoints = db.ToText();
            Assert.Contains("\n290\n0\n", LayerRecord(afterToDefpoints, "DEFPOINTS"), StringComparison.Ordinal);
            Assert.False(DxfDatabase.Parse(afterToDefpoints).LayerTable["DEFPOINTS"].IsPlottable);

            // Renaming Defpoints to another name keeps 290 = 0, and plotting can now be turned back on.
            db.LayerTable["DEFPOINTS"].Name = "Points";
            Assert.False(db.LayerTable["Points"].IsPlottable);
            db.LayerTable["Points"].IsPlottable = true;
            Assert.True(db.LayerTable["Points"].IsPlottable);
            Assert.True(DxfDatabase.Parse(db.ToText()).LayerTable["Points"].IsPlottable);

            // Renaming that plotted layer back to Defpoints turns plotting off again.
            db.LayerTable["Points"].Name = "Defpoints";
            Assert.False(db.LayerTable["Defpoints"].IsPlottable);
            Assert.Contains("\n290\n0\n", LayerRecord(db.ToText(), "Defpoints"), StringComparison.Ordinal);
            Assert.False(DxfDatabase.Parse(db.ToText()).LayerTable["Defpoints"].IsPlottable);

            // In R12, renaming to Defpoints does not add group 290 (R12 has none).
            DxfDatabase r12 = DxfDatabase.Parse(DxfFileEzdxfDrawings.R12);
            r12.LayerTable["Defpoints"].Name = "Points";
            r12.LayerTable["steel"].Name = "Defpoints";
            Assert.False(r12.LayerTable["Defpoints"].IsPlottable);
            Assert.DoesNotContain("\n290\n", LayerRecord(r12.ToText(), "Defpoints"), StringComparison.Ordinal);
        }
    }
}
