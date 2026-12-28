using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A reference x bound into a drawing that has its own layer x|WALL, linetype x|DASHED and text style x|NOTE: AutoCAD 2021
    /// keeps the reference's objects on those, bound and inserted (-XREF Bind with BINDTYPE 0 and 1), and makes no
    /// x$0$WALL.
    /// </summary>
    public class DxfXrefBindOwnBarTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheDrawingsOwnRecordsOfTheReferencesName_TakeItsObjects(bool insert)
        {
            var referenced = new DxfDatabase("AC1032");
            var dashed = new DxfLinetypeTableRecord { Name = "DASHED" };
            referenced.LinetypeTable.Add(dashed);
            referenced.LayerTable.Add(
                new DxfLayerTableRecord
                {
                    Name = "WALL",
                    ColorIndex = 1,
                    LinetypeName = "DASHED",
                }
            );
            referenced.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "NOTE" });
            var block = new DxfBlockTableRecord { Name = "B" };
            referenced.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)) { Layer = "WALL" });
            referenced.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)) { Layer = "WALL", Linetype = "DASHED" }
            );
            referenced.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(0, 5, 0),
                    TextString = "n",
                    Height = 2.5,
                    Layer = "WALL",
                    TextStyleName = "NOTE",
                }
            );
            referenced.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 20, 0), block));

            var db = new DxfDatabase("AC1032");
            var layer = new DxfLayerTableRecord { Name = "l", ColorIndex = 3 };
            db.LayerTable.Add(layer);
            var linetype = new DxfLinetypeTableRecord { Name = "t" };
            db.LinetypeTable.Add(linetype);
            var style = new DxfTextStyleTableRecord { Name = "s" };
            db.TextStyleTable.Add(style);
            layer.Name = "x|WALL";
            linetype.Name = "x|DASHED";
            style.Name = "x|NOTE";
            DxfBlockTableRecord x = db.AttachXref("x.dxf", "x");
            db.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, x));

            db.BindXref(x, referenced, insert);

            DxfEntity[] bound = x.Cast<DxfEntity>().ToArray();
            Assert.All(bound.Take(2), e => Assert.Equal("x|WALL", e.Layer));
            Assert.Equal("x|DASHED", bound[0].Linetype);
            Assert.Equal("x|NOTE", Assert.IsType<DxfDBText>(bound[1]).TextStyleName);
            Assert.Equal(3, db.LayerTable["x|WALL"].ColorIndex);
            Assert.False(db.LayerTable.Has("x$0$WALL"));
            Assert.False(db.LayerTable.Has("WALL"));
            Assert.False(db.LinetypeTable.Has("x$0$DASHED"));
            Assert.False(db.TextStyleTable.Has("x$0$NOTE"));
            string placed = insert ? "B" : "x$0$B";
            Assert.Equal("x|WALL", db.BlockTable[placed].Cast<DxfEntity>().Single().Layer);
        }

        /// <summary>
        /// AutoCAD 2021 attached and bound a reference into a drawing with its own layers x|0 and x|Defpoints and linetype
        /// x|Continuous: the reference's lines stayed on 0 and Defpoints, Continuous.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheRecordsEveryDrawingHas_StayTheDrawings(bool insert)
        {
            var referenced = new DxfDatabase("AC1032");
            referenced.LayerTable.Add(new DxfLayerTableRecord { Name = "Defpoints" });
            referenced.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)) { Layer = "0", Linetype = "Continuous" }
            );
            referenced.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 1, 0), new GeoPoint3(1, 1, 0))
                {
                    Layer = "Defpoints",
                    Linetype = "ByBlock",
                }
            );

            var db = new DxfDatabase("AC1032");

            foreach (string name in new[] { "0", "Defpoints" })
            {
                var layer = new DxfLayerTableRecord { Name = "l" };
                db.LayerTable.Add(layer);
                layer.Name = "x|" + name;
            }

            foreach (string name in new[] { "Continuous", "ByBlock" })
            {
                var linetype = new DxfLinetypeTableRecord { Name = "t" };
                db.LinetypeTable.Add(linetype);
                linetype.Name = "x|" + name;
            }

            DxfBlockTableRecord x = db.AttachXref("x.dxf", "x");
            db.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, x));

            db.BindXref(x, referenced, insert);

            Assert.Equal(
                new[] { ("0", "Continuous"), ("Defpoints", "ByBlock") },
                x.Cast<DxfEntity>().Select(e => (e.Layer, e.Linetype)).ToArray()
            );
        }
    }
}
