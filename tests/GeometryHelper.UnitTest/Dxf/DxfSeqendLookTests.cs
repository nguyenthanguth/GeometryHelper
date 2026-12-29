using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The SEQEND of an INSERT with attributes and of an old polyline, which AutoCAD 2021 gives the current linetype and
    /// colour when it makes it (accoreconsole: CELTYPE DASHED and CECOLOR 1 gave 6 DASHED and 62 1; CELTYPE Continuous gave
    /// 6 Continuous; ByLayer gave no 6).
    /// </summary>
    public class DxfSeqendLookTests
    {
        private static string Seqend(DxfDatabase db) =>
            Records(db.ToText()).Single(r => r.StartsWith("  0\nSEQEND\n", StringComparison.Ordinal));

        private static DxfDatabase Drawing(string linetype, int colour)
        {
            var db = new DxfDatabase("AC1032");
            db.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = "DASHED" });
            db.Celtype = linetype;
            db.Cecolor = DxfColor.OfIndex(colour);
            return db;
        }

        private static void Insert(DxfDatabase db)
        {
            var block = new DxfBlockTableRecord { Name = "TB" };
            db.BlockTable.Add(block);
            var definition = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "x", "A", "A", null);
            block.AppendEntity(definition);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
            insert.AttributeCollection.AppendAttribute(attribute);
        }

        private static void Polyline(DxfDatabase db) =>
            db.ModelSpace.AppendEntity(
                new DxfPolyline2d(
                    DxfPoly2dType.SimplePoly,
                    new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0) },
                    0.0,
                    false,
                    0.0,
                    0.0,
                    null
                )
            );

        [Theory]
        [InlineData("insert", "DASHED", 1)]
        [InlineData("insert", "Continuous", 256)]
        [InlineData("polyline", "DASHED", 1)]
        [InlineData("polyline", "Continuous", 256)]
        public void TheSeqendTakesTheCurrentLinetypeAndColour(string what, string linetype, int colour)
        {
            DxfDatabase db = Drawing(linetype, colour);

            if (what == "insert")
            {
                Insert(db);
            }
            else
            {
                Polyline(db);
            }

            string end = Seqend(db);
            Assert.Contains("\n  6\n" + linetype + "\n", end, StringComparison.Ordinal);
            Assert.Equal(
                colour != 256,
                end.Contains("\n 62\n     " + colour + "\n") || end.Contains("\n 62\n" + colour + "\n")
            );
        }

        // A file may name a current linetype it has not: nothing is refused for that.
        [Theory]
        [InlineData("insert")]
        [InlineData("polyline")]
        public void ACurrentLinetypeTheDrawingHasNot_IsLeftOut(string what)
        {
            string text = Drawing("DASHED", 256).ToText().Replace("\r\n", "\n");
            DxfDatabase db = DxfDatabase.Parse(text.Replace("$CELTYPE\n  6\nDASHED", "$CELTYPE\n  6\nGONE"));
            Assert.Equal("GONE", db.Celtype);

            if (what == "insert")
            {
                Insert(db);
            }
            else
            {
                Polyline(db);
            }

            Assert.DoesNotContain("\n  6\n", Seqend(db), StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("insert")]
        [InlineData("polyline")]
        public void ByLayerWritesNeither(string what)
        {
            DxfDatabase db = Drawing("ByLayer", 256);

            if (what == "insert")
            {
                Insert(db);
            }
            else
            {
                Polyline(db);
            }

            string end = Seqend(db);
            Assert.DoesNotContain("\n  6\n", end, StringComparison.Ordinal);
            Assert.DoesNotContain("\n 62\n", end, StringComparison.Ordinal);
        }
    }
}
