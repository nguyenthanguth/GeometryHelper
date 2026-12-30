using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The plot style of an entity and of a drawing by its object, the preview picture of a drawing, and what a shade plot
    /// shades by, as AutoCAD 2021 writes and refuses them (probed in accoreconsole).
    /// </summary>
    public class DxfPlotStyleIdTests
    {
        // A drawing plotted by named plot styles, its names Normal, the default, and Custom.
        private static DxfDatabase Named(out DxfDBObject normal, out DxfDBObject custom)
        {
            var db = new DxfDatabase("AC1032");
            db.SetHeader("$PSTYLEMODE", new DxfTypedValue(290, "0"));
            DxfDBDictionary names = db.PlotStyleNameDictionary;
            normal = names.GetAt("Normal");
            custom = normal;
            return db;
        }

        private static DxfDatabase Saved(DxfDatabase db, bool dwg)
        {
            var stream = new MemoryStream();

            if (dwg)
            {
                DwgWriter.Write(db, stream);
                stream.Position = 0;
                return DwgReader.Open(stream);
            }

            db.Save(stream);
            return DxfDatabase.Open(new MemoryStream(stream.ToArray()));
        }

        private static DxfLine Line() => new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThePlotStyleOfAnEntity_IsWrittenAsAutoCadWritesIt(bool dwg)
        {
            DxfDatabase db = Named(out DxfDBObject normal, out _);
            Assert.False(db.PlotStyleMode);
            var lines = new[] { Line(), Line(), Line(), Line() };

            foreach (DxfLine line in lines)
            {
                db.ModelSpace.AppendEntity(line);
            }

            lines[1].PlotStyleNameId = new DxfPlotStyleDescriptor(null, DxfPlotStyleNameType.ByBlock);
            lines[2].PlotStyleNameId = new DxfPlotStyleDescriptor(normal, DxfPlotStyleNameType.ById);
            lines[3].PlotStyleNameId = new DxfPlotStyleDescriptor(null, DxfPlotStyleNameType.DictionaryDefault);
            DxfDatabase read = Saved(db, dwg);
            DxfPlotStyleDescriptor[] found = lines
                .Select(l => ((DxfLine)read.GetObject(l.Handle)).PlotStyleNameId)
                .ToArray();

            Assert.Equal(
                new[]
                {
                    DxfPlotStyleNameType.ByLayer,
                    DxfPlotStyleNameType.ByBlock,
                    DxfPlotStyleNameType.ById,
                    DxfPlotStyleNameType.ById,
                },
                found.Select(d => d.Type)
            );
            Assert.Equal(new[] { normal.Handle, normal.Handle }, found.Skip(2).Select(d => d.Id.Handle));

            // By layer again, the groups go.
            lines[2].PlotStyleNameId = new DxfPlotStyleDescriptor(null, DxfPlotStyleNameType.ById);
            Assert.Equal(DxfPlotStyleNameType.ByLayer, lines[2].PlotStyleNameId.Type);
            string text = db.ToText().Replace("\r\n", "\n");
            Assert.Contains("\n380\n1\n100\nAcDbLine\n", text.Replace("     1\n", "1\n"), StringComparison.Ordinal);
        }

        [Fact]
        public void AnEntityOfADrawingPlottedByColour_TakesNoPlotStyle_NorOneThatIsNoPlaceholder()
        {
            var colored = new DxfDatabase("AC1032");
            DxfLine line = Line();
            colored.ModelSpace.AppendEntity(line);
            Assert.Throws<InvalidOperationException>(() =>
                line.PlotStyleNameId = new DxfPlotStyleDescriptor(null, DxfPlotStyleNameType.ByBlock)
            );

            DxfDatabase db = Named(out _, out _);
            DxfLine named = Line();
            db.ModelSpace.AppendEntity(named);
            Assert.Throws<ArgumentException>(() =>
                named.PlotStyleNameId = new DxfPlotStyleDescriptor(db.LayerTable["0"], DxfPlotStyleNameType.ById)
            );
            Assert.Throws<ArgumentException>(() =>
                db.PlotStyleNameId = new DxfPlotStyleDescriptor(null, DxfPlotStyleNameType.ById)
            );
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ThePlotStyleOfTheDrawing_IsKeptByItsObject(bool dwg)
        {
            DxfDatabase db = Named(out DxfDBObject normal, out _);
            Assert.Equal(DxfPlotStyleNameType.ByLayer, db.PlotStyleNameId.Type);
            db.PlotStyleNameId = new DxfPlotStyleDescriptor(normal, DxfPlotStyleNameType.ById);
            DxfPlotStyleDescriptor read = Saved(db, dwg).PlotStyleNameId;

            Assert.Equal(DxfPlotStyleNameType.ById, read.Type);
            Assert.Equal(normal.Handle, read.Id.Handle);
        }

        // An 8-bit bitmap of 32 by 16 as AutoCAD keeps a thumbnail: its header, 256 colours and the rows.
        private static byte[] Picture()
        {
            var bytes = new byte[40 + 1024 + (32 * 16)];
            BitConverter.GetBytes(40).CopyTo(bytes, 0);
            BitConverter.GetBytes(32).CopyTo(bytes, 4);
            BitConverter.GetBytes(16).CopyTo(bytes, 8);
            BitConverter.GetBytes((short)1).CopyTo(bytes, 12);
            BitConverter.GetBytes((short)8).CopyTo(bytes, 14);

            for (int i = 40; i < bytes.Length; i++)
            {
                bytes[i] = (byte)(i * 7);
            }

            return bytes;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheThumbnail_IsSetChangedAndTakenOut(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            Assert.Null(db.ThumbnailBitmap);
            byte[] picture = Picture();
            db.ThumbnailBitmap = picture;

            Assert.Equal(picture, db.ThumbnailBitmap);
            DxfDatabase read = Saved(db, dwg);
            Assert.Equal(picture, read.ThumbnailBitmap);
            Assert.Equal(0, read.Audit(false).Count);

            // Changed in a drawing read, whose section is of the file.
            picture[picture.Length - 1] ^= 1;
            read.ThumbnailBitmap = picture;
            Assert.Equal(picture, Saved(read, dwg).ThumbnailBitmap);
            read.ThumbnailBitmap = null;
            Assert.Null(read.ThumbnailBitmap);
            Assert.Null(Saved(read, dwg).ThumbnailBitmap);

            db.ThumbnailBitmap = null;
            Assert.Null(Saved(db, dwg).ThumbnailBitmap);
        }

        [Fact]
        public void APictureThatIsNotOfEightBits_IsRefused()
        {
            var db = new DxfDatabase("AC1032");
            byte[] deep = Picture();
            deep[14] = 24;

            Assert.Throws<ArgumentException>(() => db.ThumbnailBitmap = deep);
            Assert.Throws<ArgumentException>(() => db.ThumbnailBitmap = new byte[] { 1, 2, 3 });
            Assert.Null(db.ThumbnailBitmap);
        }

        // R12 has no THUMBNAILIMAGE: a drawing of it saved in its own version would hold a section it cannot.
        [Fact]
        public void ADrawingOfR12_TakesNoThumbnail()
        {
            var stream = new MemoryStream();
            new DxfDatabase("AC1032").Save(stream, "AC1009");
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(stream.ToArray()));

            Assert.Throws<InvalidOperationException>(() => db.ThumbnailBitmap = Picture());
            db.ThumbnailBitmap = null;
            Assert.Null(db.ThumbnailBitmap);
        }

        // A drawing with a visual style, which the library makes none of: an XRECORD of its text made a VISUALSTYLE.
        private static DxfDatabase WithVisualStyle()
        {
            var db = new DxfDatabase("AC1032");
            var styles = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("ACAD_VISUALSTYLE", styles);
            ((DxfDBDictionary)db.NamedObjectsDictionary.GetAt("ACAD_VISUALSTYLE")).SetAt(
                "Conceptual",
                new DxfXrecord()
            );
            string handle = db.VisualStyleDictionary.GetAt("Conceptual").Handle;
            string text = db.ToText().Replace("\r\n", "\n");
            int record = text.IndexOf("\n  5\n" + handle + "\n", StringComparison.Ordinal);
            int at = text.LastIndexOf("\n  0\nXRECORD\n", record, StringComparison.Ordinal);
            int body = text.IndexOf("\n100\nAcDbXrecord\n", at, StringComparison.Ordinal);
            int end = text.IndexOf("\n  0\n", body, StringComparison.Ordinal);
            return DxfDatabase.Parse(
                text.Substring(0, at)
                    + text.Substring(at, body - at).Replace("XRECORD", "VISUALSTYLE")
                    + "\n100\nAcDbVisualStyle\n  2\nConceptual\n 70\n     9"
                    + text.Substring(end)
            );
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AShadePlotByAVisualStyle_IsWrittenWithItsObject(bool dwg)
        {
            DxfDatabase db = WithVisualStyle();
            DxfDBObject conceptual = db.VisualStyleDictionary.GetAt("Conceptual");
            DxfLayout layout = db.Layouts.First(l => l.LayoutName != "Model");
            layout.SetShadePlot(DxfPlotSettingsShadePlotType.VisualStyle, conceptual);
            DxfLayout read = Saved(db, dwg).Layouts.First(l => l.LayoutName == layout.LayoutName);

            Assert.Equal(DxfPlotSettingsShadePlotType.VisualStyle, read.ShadePlot);
            Assert.Equal(conceptual.Handle, read.ShadePlotId.Handle);

            layout.SetShadePlot(DxfPlotSettingsShadePlotType.Wireframe, conceptual);
            Assert.Equal(DxfPlotSettingsShadePlotType.Wireframe, layout.ShadePlot);
            Assert.Null(layout.ShadePlotId);
        }

        [Fact]
        public void AShadePlotWithNoObject_OrAVisualStyleThatIsNone_IsRefused()
        {
            var db = new DxfDatabase("AC1032");
            DxfLayout layout = db.Layouts.First(l => l.LayoutName != "Model");

            Assert.Throws<ArgumentException>(() => layout.SetShadePlot(DxfPlotSettingsShadePlotType.VisualStyle, null));
            Assert.Throws<ArgumentException>(() =>
                layout.SetShadePlot(DxfPlotSettingsShadePlotType.VisualStyle, db.LayerTable["0"])
            );
            Assert.Throws<ArgumentException>(() =>
                layout.SetShadePlot(DxfPlotSettingsShadePlotType.RenderPreset, null)
            );
        }
    }
}
