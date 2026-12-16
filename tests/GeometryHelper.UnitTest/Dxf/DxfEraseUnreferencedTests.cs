using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Layers and linetypes erased together where nothing refuses them, as erasing each by itself and leaving the ones it
    /// refuses does: the same records are left, in a file written the same, but the file is read once for the names its records
    /// draw with and once for the objects that point at them, not twice for each record (164 layers and 28 linetypes of a
    /// drawing of 608 000 records: 62 s one by one).
    /// </summary>
    public class DxfEraseUnreferencedTests
    {
        private static string Drawing(string text, bool dimensionStyles)
        {
            DxfDatabase db = DxfDatabase.Parse(text);

            for (int i = 0; i < 8; i++)
            {
                var dashed = new DxfLinetypeTableRecord
                {
                    Name = "GH_L" + i.ToString(CultureInfo.InvariantCulture),
                    NumDashes = 2,
                };
                dashed.SetDashLengthAt(0, 2);
                dashed.SetDashLengthAt(1, -1);
                db.LinetypeTable.Add(dashed);
            }

            // GH_Y0 is of no use and draws with GH_L0, so that both go; GH_Y1 has a line on it, which keeps it and GH_L1; a line
            // draws with GH_L2, the header with GH_L3; GH_L4 is for the dimension style to point at, GH_L5 and GH_L6 are
            // spare, and GH_Y2 and GH_Y3 are spare layers with none.
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "GH_Y0", LinetypeName = "GH_L0" });
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "GH_Y1", LinetypeName = "GH_L1" });
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "GH_Y2" });
            db.LayerTable.Add(new DxfLayerTableRecord { Name = "GH_Y3" });
            db.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)) { Layer = "GH_Y1", Linetype = "GH_L7" }
            );
            db.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(2, 2, 0)) { Linetype = "GH_L2" }
            );
            db.Celtype = "GH_L3";

            if (dimensionStyles)
            {
                db.DimStyleTable.Add(
                    new DxfDimStyleTableRecord { Name = "GH_S", Dimltype = db.LinetypeTable["GH_L4"] }
                );
            }

            return db.ToText();
        }

        [Fact]
        public void LayersAndLinetypesErasedTogether_LeaveTheFileAsErasedOneByOne()
        {
            foreach (
                KeyValuePair<string, bool> drawing in new[]
                {
                    new KeyValuePair<string, bool>(DxfFileEzdxfDrawings.R12, false),
                    new KeyValuePair<string, bool>(DxfFileEzdxfDrawings.R2000, false),
                    new KeyValuePair<string, bool>(DxfFileEzdxfDrawings.R2018, true),
                }
            )
            {
                string text = Drawing(drawing.Key, drawing.Value);
                DxfDatabase one = DxfDatabase.Parse(text);
                DxfDatabase together = DxfDatabase.Parse(text);
                int erasedOne = 0;
                int erasedTogether = 0;

                foreach (DxfDatabase db in new[] { one, together })
                {
                    // The layers and linetypes of the drawing too, 0, Defpoints, ByLayer and the rest AutoCAD keeps among them,
                    // one of them twice and one that is not of the drawing.
                    List<DxfLayerTableRecord> layers = db.LayerTable.ToList();
                    layers.Add(layers[layers.Count - 1]);
                    List<DxfLinetypeTableRecord> linetypes = db.LinetypeTable.ToList();
                    linetypes.Add(db.LinetypeTable["GH_L5"]);
                    linetypes.Add(new DxfLinetypeTableRecord { Name = "GH_L9" });

                    if (db == one)
                    {
                        foreach (DxfSymbolTableRecord record in layers.Cast<DxfSymbolTableRecord>().Concat(linetypes))
                        {
                            try
                            {
                                record.Erase();
                                erasedOne++;
                            }
                            catch (InvalidOperationException) { }
                        }
                    }
                    else
                    {
                        erasedTogether =
                            db.LayerTable.EraseUnreferenced(layers) + db.LinetypeTable.EraseUnreferenced(linetypes);
                    }
                }

                Assert.Equal(one.ToText(), together.ToText());
                Assert.Equal(erasedOne, erasedTogether);
                Assert.False(together.LayerTable.Has("GH_Y0"));
                Assert.False(together.LayerTable.Has("GH_Y2"));
                Assert.True(together.LayerTable.Has("GH_Y1"));
                Assert.True(together.LayerTable.Has("0"));

                // GH_L0 was drawn with by GH_Y0 alone, so it goes with it, as it would one by one in this order.
                Assert.False(together.LinetypeTable.Has("GH_L0"));
                Assert.False(together.LinetypeTable.Has("GH_L5"));
                Assert.False(together.LinetypeTable.Has("GH_L6"));
                Assert.True(together.LinetypeTable.Has("GH_L1"));
                Assert.True(together.LinetypeTable.Has("GH_L2"));
                Assert.True(together.LinetypeTable.Has("GH_L3"));
                Assert.True(together.LinetypeTable.Has("GH_L7"));
                Assert.Equal(drawing.Value, together.LinetypeTable.Has("GH_L4"));
                Assert.True(together.LinetypeTable.Has("Continuous"));
            }
        }

        [Fact]
        public void LayersErasedTogether_LeaveOneAViewportFreezesAndEraseTheRestAsOneByOneDoes()
        {
            foreach (
                KeyValuePair<string, string> drawing in new[]
                {
                    new KeyValuePair<string, string>(DxfObjectsEzdxfDrawings.R2000, "40"),
                    new KeyValuePair<string, string>(DxfObjectsEzdxfDrawings.R12, "35"),
                }
            )
            {
                DxfDatabase one = DxfDatabase.Parse(drawing.Key);
                DxfDatabase together = DxfDatabase.Parse(drawing.Key);
                int erasedOne = 0;
                int erasedTogether;
                var spares = new List<List<DxfLayerTableRecord>>();

                foreach (DxfDatabase db in new[] { one, together })
                {
                    var made = new List<DxfLayerTableRecord>();

                    for (int i = 0; i < 4; i++)
                    {
                        var spare = new DxfLayerTableRecord
                        {
                            Name = "GH_Spare" + i.ToString(CultureInfo.InvariantCulture),
                        };
                        db.LayerTable.Add(spare);
                        made.Add(spare);
                    }

                    DxfModel.ByHandle<DxfViewport>(db, drawing.Value).FreezeLayersInViewport(new[] { made[1] });
                    spares.Add(made);
                }

                foreach (DxfLayerTableRecord spare in spares[0])
                {
                    try
                    {
                        spare.Erase();
                        erasedOne++;
                    }
                    catch (InvalidOperationException) { }
                }

                erasedTogether = together.LayerTable.EraseUnreferenced(spares[1]);

                Assert.Equal(3, erasedOne);
                Assert.Equal(erasedOne, erasedTogether);
                Assert.Equal(one.ToText(), together.ToText());
                Assert.True(together.LayerTable.Has("GH_Spare1"));
                Assert.False(together.LayerTable.Has("GH_Spare0"));
                Assert.False(together.LayerTable.Has("GH_Spare3"));
            }
        }
    }
}
