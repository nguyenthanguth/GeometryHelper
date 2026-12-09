using System;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfTextStyleTableRecord.PriorSize"/> (DXF group 42, DWG <c>lastHeight</c>): initialized from
    /// <see cref="DxfTextStyleTableRecord.TextSize"/> when fixed (&gt; 0) else <c>$TEXTSIZE</c> as AutoCAD 2021 does,
    /// editable with finite positive validation, preserved across DXF and DWG versions, and leaving untouched files byte-identical.
    /// </summary>
    public class DxfTextStylePriorSizeTests
    {
        private static readonly string[] DxfVersions =
        {
            "AC1009",
            "AC1015",
            "AC1018",
            "AC1021",
            "AC1024",
            "AC1027",
            "AC1032",
        };

        private static readonly string[] DwgVersions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        [Fact]
        public void AddTextStyle_StartsPriorSizeFromFixedHeightOrDatabaseTextsize()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            db.Textsize = 7.5;

            var fixedFive = new DxfTextStyleTableRecord
            {
                Name = "S_FIX5",
                FileName = "txt.shx",
                TextSize = 5.0,
            };
            Assert.Equal(5.0, fixedFive.PriorSize);
            db.TextStyleTable.Add(fixedFive);
            Assert.Equal(5.0, fixedFive.PriorSize);

            var variable = new DxfTextStyleTableRecord
            {
                Name = "S_VAR",
                FileName = "txt.shx",
                TextSize = 0.0,
            };
            Assert.Equal(2.5, variable.PriorSize);
            db.TextStyleTable.Add(variable);
            Assert.Equal(7.5, variable.PriorSize);

            var explicitPrior = new DxfTextStyleTableRecord
            {
                Name = "S_EXPLICIT",
                FileName = "txt.shx",
                TextSize = 0.0,
                PriorSize = 4.25,
            };
            Assert.Equal(4.25, explicitPrior.PriorSize);
            db.TextStyleTable.Add(explicitPrior);
            Assert.Equal(4.25, explicitPrior.PriorSize);

            // Setting PriorSize explicitly to 2.5 on a detached style keeps 2.5 even when $TEXTSIZE differs.
            var explicitDefault = new DxfTextStyleTableRecord
            {
                Name = "S_EXPLICIT_25",
                FileName = "txt.shx",
                TextSize = 0.0,
                PriorSize = 2.5,
            };
            db.TextStyleTable.Add(explicitDefault);
            Assert.Equal(2.5, explicitDefault.PriorSize);

            DxfDatabase reread = DxfDatabase.Parse(db.ToText());
            Assert.Equal(5.0, reread.TextStyleTable["S_FIX5"].PriorSize);
            Assert.Equal(7.5, reread.TextStyleTable["S_VAR"].PriorSize);
            Assert.Equal(4.25, reread.TextStyleTable["S_EXPLICIT"].PriorSize);
            Assert.Equal(2.5, reread.TextStyleTable["S_EXPLICIT_25"].PriorSize);
        }

        [Fact]
        public void PriorSizeSetter_UpdatesGroup42_RejectsNonPositiveOrNonFinite_AndRefusesErased()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfTextStyleTableRecord standard = db.TextStyleTable["Standard"];

            standard.PriorSize = 10.0;
            Assert.Equal(10.0, standard.PriorSize);

            string saved = db.ToText();
            OnlyTheseChanged(DxfFileEzdxfDrawings.R2018, saved, "29");
            Assert.Equal(10.0, DxfDatabase.Parse(saved).TextStyleTable["Standard"].PriorSize);

            foreach (
                double bad in new[] { 0.0, -0.0, -2.5, double.NaN, double.PositiveInfinity, double.NegativeInfinity }
            )
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => standard.PriorSize = bad);
                var detached = new DxfTextStyleTableRecord { Name = "DET" };
                Assert.Throws<ArgumentOutOfRangeException>(() => detached.PriorSize = bad);
            }

            var removable = new DxfTextStyleTableRecord { Name = "TEMP_STYLE" };
            db.TextStyleTable.Add(removable);
            removable.Erase();
            Assert.Throws<InvalidOperationException>(() => removable.PriorSize = 6.0);
        }

        [Fact]
        public void PriorSize_RoundTripsAcrossAllDxfAndDwgVersions()
        {
            DxfDatabase source = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            source.Textsize = 8.5;
            source.TextStyleTable["Standard"].PriorSize = 10.0;
            source.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "S_FIX5", TextSize = 5.0 });
            source.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "S_VAR" });

            foreach (string version in DxfVersions)
            {
                using (var stream = new MemoryStream())
                {
                    source.Save(stream, version);
                    stream.Position = 0;
                    DxfDatabase read = DxfDatabase.Open(stream);
                    Assert.Equal(10.0, read.TextStyleTable["Standard"].PriorSize, 12);
                    Assert.Equal(5.0, read.TextStyleTable["S_FIX5"].PriorSize, 12);
                    Assert.Equal(8.5, read.TextStyleTable["S_VAR"].PriorSize, 12);
                }
            }

            foreach (string version in DwgVersions)
            {
                using (var stream = new MemoryStream())
                {
                    DwgWriter.Write(source, stream, version);
                    stream.Position = 0;
                    DxfDatabase read = DwgReader.Open(stream);
                    Assert.Equal(10.0, read.TextStyleTable["Standard"].PriorSize, 12);
                    Assert.Equal(5.0, read.TextStyleTable["S_FIX5"].PriorSize, 12);
                    Assert.Equal(8.5, read.TextStyleTable["S_VAR"].PriorSize, 12);
                }
            }
        }

        [Fact]
        public void UntouchedFile_SettingSamePriorSize_KeepsExactBytes()
        {
            foreach (
                string text in new[]
                {
                    DxfFileEzdxfDrawings.R12,
                    DxfFileEzdxfDrawings.R2000,
                    DxfFileEzdxfDrawings.R2018,
                }
            )
            {
                byte[] original = Encoding.UTF8.GetBytes(text);
                using (var input = new MemoryStream(original))
                using (var output = new MemoryStream())
                {
                    DxfDatabase db = DxfDatabase.Open(input);

                    foreach (DxfTextStyleTableRecord style in db.TextStyleTable)
                    {
                        if (style.PriorSize > 0.0)
                        {
                            style.PriorSize = style.PriorSize;
                        }
                    }

                    db.Save(output);
                    Assert.Equal(original, output.ToArray());
                }
            }
        }
    }
}
