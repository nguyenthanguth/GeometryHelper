using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The extents (42, 43) a DWG gives an MTEXT, which no DXF holds: read, kept beside the drawing and written into a DWG
    /// again while the words and the widths are as they were.
    /// </summary>
    public class DxfDwgMTextSizeTests
    {
        private const string Words = "Hello world\\PSecond line here";

        // A drawing read from a DWG whose one MTEXT the file gives 95 by 43.5, as no font would measure it.
        private static DxfDatabase Read(string version)
        {
            using (var written = new MemoryStream())
            {
                var db = new DxfDatabase("AC1032");
                var text = new DxfMText
                {
                    Contents = Words,
                    TextHeight = 10,
                    Width = 100,
                };
                db.ModelSpace.AppendEntity(text);
                db.File.MTextSizes = new Dictionary<ulong, DwgMTextSize>
                {
                    [Convert.ToUInt64(text.Handle, 16)] = new DwgMTextSize(
                        new[] { 43.5, 95.0, 100.0, 10.0, 0.0 },
                        Encoding.UTF8.GetBytes(Words),
                        Encoding.UTF8.GetString
                    ),
                };
                DwgWriter.Write(db, written, version);
                written.Position = 0;
                return DwgReader.Open(written);
            }
        }

        private static (double Width, double Height) Written(DxfDatabase db, string version)
        {
            using (var written = new MemoryStream())
            {
                DwgWriter.Write(db, written, version);
                written.Position = 0;
                DxfDatabase read = DwgReader.Open(written);

                if (read.File.MTextSizes == null)
                {
                    return (0.0, 0.0);
                }

                DwgMTextSize size = read.File.MTextSizes.Values.Single();
                return (size.ExtentsWidth, size.ExtentsHeight);
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ADwgSavedAgain_HoldsTheExtentsItWasReadWith(string version)
        {
            var db = Read(version);
            Assert.Equal((95.0, 43.5), Written(db, version));
        }

        [Fact]
        public void TheExtentsOfADwg_StayThroughAMoveAndADxfWrite()
        {
            var db = Read("AC1032");
            db.ModelSpace.OfType<DxfMText>().Single().Location = new GeoPoint3(5, 5, 0);
            db.Save(Stream.Null);
            Assert.Equal((95.0, 43.5), Written(db, "AC1024"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnMTextChanged_TakesItsNewMeasure(bool words)
        {
            var db = Read("AC1032");
            db.FontSearchPath = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            db.TextStyleTable["Standard"].FileName = "arial.ttf";
            DxfMText text = db.ModelSpace.OfType<DxfMText>().Single();

            if (words)
            {
                text.Contents = "Other";
            }
            else
            {
                text.Width = 40;
            }

            (double width, double height) = Written(db, "AC1032");
            Assert.True(width > 0.0 && height > 0.0);
            Assert.Equal(text.ActualWidth, width);
            Assert.Equal(text.ActualHeight, height);
        }
    }
}
