using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The annotation scales of a DWG of R2000, R2004 and R2007: the context data were written from R2010 only, so that a
    /// drawing of an earlier version saved again in its version lost them.
    /// </summary>
    public class DwgAnnotationScaleOlderVersionTests
    {
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        public void TheScalesOfAnnotativeObjects_AreWrittenInADwgOfAnOlderVersion(string version)
        {
            var db = new DxfDatabase("AC1032");
            DxfObjectContextCollection scales = db.ObjectContextManager.GetContextCollection(
                DxfObjectContextManager.AnnotationScales
            );

            foreach ((string name, double drawing) in new[] { ("1:1", 1.0), ("1:50", 50.0) })
            {
                if (!scales.HasContext(name))
                {
                    scales.AddContext(
                        new DxfAnnotationScale
                        {
                            Name = name,
                            PaperUnits = 1.0,
                            DrawingUnits = drawing,
                        }
                    );
                }
            }

            db.Cannoscale = "1:1";
            var entities = new DxfEntity[]
            {
                new DxfMText
                {
                    Location = new GeoPoint3(10, 30, 0),
                    TextHeight = 2.5,
                    Contents = "words",
                    Width = 40.0,
                },
                new DxfAttributeDefinition
                {
                    Position = new GeoPoint3(10, 50, 0),
                    Height = 2.5,
                    Tag = "TAG",
                    TextString = "value",
                },
            };

            foreach (DxfEntity entity in entities)
            {
                db.ModelSpace.AppendEntity(entity);
                entity.Annotative = DxfAnnotativeStates.True;
                entity.AddContext(scales.GetContext("1:50"));
            }

            byte[] dwg = DwgWriter.ToDwg(db, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            DxfDatabase again = DwgReader.Open(new MemoryStream(dwg));

            foreach (DxfEntity entity in entities)
            {
                var read = (DxfEntity)again.GetObject(entity.Handle);
                Assert.Equal(new[] { "1:1", "1:50" }, read.GetContexts().Select(c => c.Name));
            }
        }

        // A TEXT's context too.
        [Fact]
        public void TheScaleOfATextOfADrawingOfR2007_IsWrittenInItsDwg()
        {
            (DxfDatabase db, DxfDBText text) = AnnotativeText("AC1021");
            string[] written = text.GetContexts().Select(c => c.Name).ToArray();

            byte[] dwg = DwgWriter.ToDwg(db, "AC1021", out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            var read = (DxfEntity)DwgReader.Open(new MemoryStream(dwg)).GetObject(text.Handle);
            Assert.Contains("1:50", written);
            Assert.Equal(written, read.GetContexts().Select(c => c.Name));
        }

        // And saved down from a newer drawing, as AutoCAD 2021 keeps it saving a DWG of R2000.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        public void TheScaleOfATextSavedDown_IsKeptInTheDxfAndTheDwg(string version)
        {
            (DxfDatabase db, DxfDBText text) = AnnotativeText("AC1032");
            string[] written = text.GetContexts().Select(c => c.Name).ToArray();
            var dxf = new MemoryStream();

            db.Save(dxf, version);
            byte[] dwg = DwgWriter.ToDwg(db, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            Assert.Contains("1:50", written);

            foreach (
                DxfDatabase again in new[]
                {
                    DxfDatabase.Parse(Encoding.ASCII.GetString(dxf.ToArray())),
                    DwgReader.Open(new MemoryStream(dwg)),
                }
            )
            {
                var read = (DxfEntity)again.GetObject(text.Handle);
                Assert.Equal(written, read.GetContexts().Select(c => c.Name));
            }
        }

        private static (DxfDatabase, DxfDBText) AnnotativeText(string version)
        {
            var db = new DxfDatabase(version);
            DxfObjectContextCollection scales = db.ObjectContextManager.GetContextCollection(
                DxfObjectContextManager.AnnotationScales
            );
            scales.AddContext(
                new DxfAnnotationScale
                {
                    Name = "1:1",
                    PaperUnits = 1.0,
                    DrawingUnits = 1.0,
                }
            );
            db.Cannoscale = "1:1";
            scales.AddContext(
                new DxfAnnotationScale
                {
                    Name = "1:50",
                    PaperUnits = 1.0,
                    DrawingUnits = 50.0,
                }
            );
            var text = new DxfDBText
            {
                Position = new GeoPoint3(10, 10, 0),
                Height = 2.5,
                TextString = "text",
            };
            db.ModelSpace.AppendEntity(text);
            text.Annotative = DxfAnnotativeStates.True;
            text.AddContext(scales.GetContext("1:50"));
            return (db, text);
        }
    }
}
