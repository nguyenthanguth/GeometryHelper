using System;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A record of the drawing's own may hold a | in its name, as AutoCAD 2021's setpropertyvalue gives a layer x|z (70 of
    /// 0): it is no reference's x, which its flag 16 says and not its name.
    /// </summary>
    public class DxfXrefBarNameTests
    {
        [Fact]
        public void ALayerOfTheDrawingsOwn_TakesANameWithABar_AndIsNoDependentOne()
        {
            DxfDatabase db = WithOwnBars(out _);

            Assert.False(db.LayerTable["x|z"].IsDependent);
            Assert.False(db.LinetypeTable["x|dash"].IsDependent);
            Assert.False(db.TextStyleTable["x|sty"].IsDependent);
            Assert.False(db.DimStyleTable["x|dim"].IsDependent);
            Assert.Equal("x|z", db.ModelSpace.Single().Layer);

            DxfLayerTableRecord layer = db.LayerTable["x|z"];
            layer.Name = "a||b";
            Assert.Equal("a||b", db.ModelSpace.Single().Layer);

            // AutoCAD takes no | at either end.
            Assert.Throws<ArgumentException>(() => layer.Name = "|a");
            Assert.Throws<ArgumentException>(() => layer.Name = "a|");
        }

        [Fact]
        public void DetachingTheReference_LeavesTheDrawingsOwnRecordsOfItsName()
        {
            DxfDatabase db = WithOwnBars(out DxfBlockTableRecord x);

            db.DetachXref(x);

            Assert.True(db.LayerTable.Has("x|z"));
            Assert.True(db.LinetypeTable.Has("x|dash"));
            Assert.True(db.TextStyleTable.Has("x|sty"));
            Assert.True(db.DimStyleTable.Has("x|dim"));
            Assert.False(db.LayerTable.Has("x|W"));
            Assert.Equal("x|z", db.ModelSpace.Single().Layer);
        }

        [Fact]
        public void BindingTheReference_LeavesTheDrawingsOwnRecordsOfItsName()
        {
            DxfDatabase db = WithOwnBars(out DxfBlockTableRecord x);
            var referenced = new DxfDatabase("AC1032");
            referenced.LayerTable.Add(new DxfLayerTableRecord { Name = "W" });

            db.BindXref(x, referenced, false);

            Assert.True(db.LayerTable.Has("x|z"));
            Assert.True(db.LayerTable.Has("x$0$W"));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ADwgKeepsTheBar_AndADxfTakesItOut_AsAutoCadOpensEach(string version)
        {
            DxfDatabase db = WithOwnBars(out DxfBlockTableRecord x);
            db.DetachXref(x);
            var dwg = new System.IO.MemoryStream();

            DwgWriter.Write(db, dwg, version);
            DxfDatabase read = DwgReader.Open(new System.IO.MemoryStream(dwg.ToArray()));

            Assert.True(read.LayerTable.Has("x|z"));
            Assert.False(read.LayerTable["x|z"].IsDependent);
            Assert.True(read.LinetypeTable.Has("x|dash"));
            Assert.True(read.TextStyleTable.Has("x|sty"));
            Assert.True(read.DimStyleTable.Has("x|dim"));
            Assert.Equal("x|z", read.ModelSpace.Single().Layer);

            var dxf = new System.IO.MemoryStream();
            db.Save(dxf);
            DxfDatabase text = DxfDatabase.Open(new System.IO.MemoryStream(dxf.ToArray()));
            Assert.True(text.LayerTable.Has("x_z"));
            Assert.Equal("x_z", text.ModelSpace.Single().Layer);
        }

        [Fact]
        public void DetachingTheReference_ThawsItsLayersInTheViewportsThatFrozeThem()
        {
            // The viewport kept the handle of x|W, at which AutoCAD 2021 audited "Frozen Layer Id Not Valid".
            DxfDatabase db = WithOwnBars(out DxfBlockTableRecord x);
            var viewport = new DxfViewport
            {
                CenterPoint = new GeoPoint3(100, 100, 0),
                Width = 150,
                Height = 100,
            };
            db.PaperSpace.AppendEntity(viewport);
            viewport.FreezeLayersInViewport(new[] { db.LayerTable["x|z"], db.LayerTable["x|W"] });
            string brought = db.LayerTable["x|W"].Handle;

            db.DetachXref(x);

            Assert.Equal("x|z", Assert.Single(viewport.GetFrozenLayers()).Name);
            var dxf = new System.IO.MemoryStream();
            db.Save(dxf);
            string text = System.Text.Encoding.ASCII.GetString(dxf.ToArray()).Replace("\r", "");
            Assert.DoesNotContain("331\n" + brought + "\n", text, StringComparison.Ordinal);
        }

        // A drawing with the reference x and the layer x|W it brought, and its own x|z, x|dash, x|sty and x|dim.
        private static DxfDatabase WithOwnBars(out DxfBlockTableRecord x)
        {
            var db = new DxfDatabase("AC1032");
            var layer = new DxfLayerTableRecord { Name = "L1" };
            db.LayerTable.Add(layer);
            var dashed = new DxfLinetypeTableRecord { Name = "DASH" };
            db.LinetypeTable.Add(dashed);
            var style = new DxfTextStyleTableRecord { Name = "S1" };
            db.TextStyleTable.Add(style);
            var dimensions = new DxfDimStyleTableRecord { Name = "D1" };
            db.DimStyleTable.Add(dimensions);
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)) { Layer = "L1" });
            layer.Name = "x|z";
            dashed.Name = "x|dash";
            style.Name = "x|sty";
            dimensions.Name = "x|dim";
            x = db.AttachXref("x.dxf", "x");
            var brought = new DxfLayerTableRecord { Name = "x|W" };
            brought.SetDependent(true, true);
            db.LayerTable.Add(brought);
            return db;
        }
    }
}
