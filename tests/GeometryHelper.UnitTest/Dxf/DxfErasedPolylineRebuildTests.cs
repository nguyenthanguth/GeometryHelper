using System;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What AutoCAD 2021 does with an erased entity besides writing its values: a vertex put into a POLYLINE, a type given to
    /// it, and an entity made annotative or not. Brought back, the drawing is that changed while the entity stood.
    /// </summary>
    public class DxfErasedPolylineRebuildTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private static byte[] Bytes(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return stream.ToArray();
        }

        // The drawing from its classes on: the header holds the times of the saving.
        private static string Body(DxfDatabase db)
        {
            string text = Encoding.UTF8.GetString(Bytes(db));
            return text.Substring(text.IndexOf("CLASSES", StringComparison.Ordinal));
        }

        private static (DxfDatabase, DxfPolyline2d, DxfPolyline3d) Drawing()
        {
            var db = new DxfDatabase("AC1032");
            var flat = new DxfPolyline2d();
            db.ModelSpace.AppendEntity(flat);

            foreach (GeoPoint3 point in new[] { P(0, 0), P(10, 0), P(10, 10) })
            {
                flat.AppendVertex(new DxfVertex2d(point, 0, 0, 0, 0));
            }

            var spatial = new DxfPolyline3d(DxfPoly3dType.SimplePoly, new[] { P(0, 20), P(10, 20), P(10, 30) }, false);
            db.ModelSpace.AppendEntity(spatial);
            db.ModelSpace.AppendEntity(new DxfLine(P(50, 50), P(60, 50)));
            return (db, flat, spatial);
        }

        private static void Change(DxfPolyline2d flat, DxfPolyline3d spatial)
        {
            flat.AppendVertex(new DxfVertex2d(P(0, 10), 0, 0, 0, 0));
            flat.InsertVertexAt(null, new DxfVertex2d(P(-5, 0), 0, 0, 0, 0));
            spatial.AppendVertex(new DxfPolylineVertex3d(P(0, 30)));
            flat.PolyType = DxfPoly2dType.FitCurvePoly;
            spatial.ConvertToPolyType(DxfPoly3dType.CubicSplinePoly);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void VerticesAndATypeGivenToAnErasedPolyline_ComeBackWithIt(bool saved, bool straightened)
        {
            (DxfDatabase standing, DxfPolyline2d flat, DxfPolyline3d spatial) = Drawing();
            (DxfDatabase db, DxfPolyline2d gone, DxfPolyline3d goneToo) = Drawing();
            Change(flat, spatial);
            gone.Erase();
            goneToo.Erase();

            if (saved)
            {
                Bytes(db);
            }

            Change(gone, goneToo);

            if (straightened)
            {
                flat.PolyType = DxfPoly2dType.SimplePoly;
                spatial.Straighten();
                gone.PolyType = DxfPoly2dType.SimplePoly;
                goneToo.Straighten();
            }

            // Saved while erased: nothing of them.
            DxfDatabase without = DxfDatabase.Open(new MemoryStream(Bytes(db)));
            Assert.Single(without.ModelSpace);
            Assert.Equal(0, without.Audit(false).Count);

            flat.Erase();
            spatial.Erase();
            Bytes(standing);
            standing.UneraseObjects(new DxfEntity[] { flat, spatial });
            db.UneraseObjects(new DxfEntity[] { gone, goneToo });

            Assert.Equal(Body(standing), Body(db));
            Assert.Equal(0, DxfDatabase.Open(new MemoryStream(Bytes(db))).Audit(false).Count);
            Assert.Equal(
                straightened ? DxfPoly2dType.SimplePoly : DxfPoly2dType.FitCurvePoly,
                db.ModelSpace.OfType<DxfPolyline2d>().Single().PolyType
            );
        }

        private static DxfObjectContext Scale(DxfDatabase db) =>
            db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").GetContext("1:1");

        private static (DxfDatabase, DxfDBText, DxfDBText) Texts()
        {
            var db = new DxfDatabase("AC1032");
            db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1,
                        DrawingUnits = 1,
                    }
                );
            var on = new DxfDBText { TextString = "on", Height = 2.5 };
            var off = new DxfDBText
            {
                Position = P(0, 10),
                TextString = "off",
                Height = 2.5,
            };
            db.ModelSpace.AppendEntity(on);
            db.ModelSpace.AppendEntity(off);
            off.Annotative = DxfAnnotativeStates.True;
            return (db, on, off);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnErasedEntityMadeAnnotativeOrNot_ComesBackSo(bool saved)
        {
            (DxfDatabase db, DxfDBText on, DxfDBText off) = Texts();
            on.Erase();
            off.Erase();

            if (saved)
            {
                Bytes(db);
            }

            on.Annotative = DxfAnnotativeStates.True;
            off.Annotative = DxfAnnotativeStates.False;
            Assert.Equal(DxfAnnotativeStates.True, on.Annotative);
            Assert.Equal(DxfAnnotativeStates.False, off.Annotative);

            DxfDatabase without = DxfDatabase.Open(new MemoryStream(Bytes(db)));
            Assert.Empty(without.ModelSpace);
            Assert.Equal(0, without.Audit(false).Count);

            db.UneraseObjects(new DxfEntity[] { on, off });
            DxfDatabase back = DxfDatabase.Open(new MemoryStream(Bytes(db)));
            Assert.Equal(0, back.Audit(false).Count);
            DxfDBText[] texts = back.ModelSpace.OfType<DxfDBText>().ToArray();
            Assert.Equal(DxfAnnotativeStates.True, texts.Single(t => t.TextString == "on").Annotative);
            Assert.True(texts.Single(t => t.TextString == "on").HasContext(Scale(back)));
            Assert.Equal(DxfAnnotativeStates.False, texts.Single(t => t.TextString == "off").Annotative);
            Assert.False(texts.Single(t => t.TextString == "off").HasContext(Scale(back)));
        }

        [Fact]
        public void TheObjectsAnErasedHatchFollows_AreRefusedAsItIsErased()
        {
            var db = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            db.ModelSpace.AppendEntity(hatch);
            hatch.Erase();

            var refused = Assert.Throws<InvalidOperationException>(() =>
                hatch.SetAssociatedObjects(new DxfEntity[0][])
            );
            Assert.Contains("erased", refused.Message);
            Assert.DoesNotContain("add it to one", refused.Message);
        }
    }
}
