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
    /// What is set on an object before it is added and was lost as it was added, and what a DWG cannot keep, which the save
    /// says: AutoCAD 2021 keeps a multileader's ExtendLeaderToText set false before it is added, and a table's title and
    /// header set shown; its own DWG of R2007 reads a multileader style's vertical text attachment back horizontal.
    /// </summary>
    public class DxfSetBeforeAddingAndSaidLostTests
    {
        private static DxfDatabase Drawing(string version = "AC1032")
        {
            var db = new DxfDatabase(version);

            foreach (string name in new[] { "ACAD_MLEADERSTYLE", "ACAD_PLOTSETTINGS", "ACAD_TABLESTYLE" })
            {
                if (!db.NamedObjectsDictionary.Contains(name))
                {
                    db.NamedObjectsDictionary.SetAt(name, new DxfDBDictionary());
                }
            }

            if (!db.TableStyleDictionary.Contains("Standard"))
            {
                db.TableStyleDictionary.SetAt("Standard", new DxfTableStyle());
            }

            return db;
        }

        private static DxfDatabase Read(DxfDatabase db, bool dwg)
        {
            using (var stream = new MemoryStream())
            {
                if (dwg)
                {
                    DwgWriter.Write(db, stream, db.Version);
                }
                else
                {
                    db.Save(stream, db.Version);
                }

                stream.Position = 0;
                return dwg ? DwgReader.Open(stream) : DxfDatabase.Open(stream);
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ExtendLeaderToTextSetBeforeTheMultileaderIsAdded_IsKept(bool set)
        {
            DxfDatabase db = Drawing();
            var leader = new DxfMLeader();
            leader.ExtendLeaderToText = set;
            Assert.Equal(set, leader.ExtendLeaderToText);

            db.ModelSpace.AppendEntity(leader);

            Assert.Equal(set, leader.ExtendLeaderToText);
            Assert.Equal(set, Read(db, true).ModelSpace.OfType<DxfMLeader>().Single().ExtendLeaderToText);
        }

        [Fact]
        public void ExtendLeaderToTextNeverSet_IsOnAsAutoCADsNewOne()
        {
            DxfDatabase db = Drawing();
            var leader = new DxfMLeader();

            db.ModelSpace.AppendEntity(leader);

            Assert.True(leader.ExtendLeaderToText);
        }

        [Theory]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void ATitleAndHeaderSetShownBeforeTheTableIsAdded_AreShownOverItsStyle(string version)
        {
            DxfDatabase db = Drawing(version);
            var style = (DxfTableStyle)db.TableStyleDictionary["Standard"];
            style.IsTitleSuppressed = true;
            style.IsHeaderSuppressed = true;
            var table = new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0);
            table.IsTitleSuppressed = false;
            table.IsHeaderSuppressed = false;

            db.ModelSpace.AppendEntity(table);

            // A DWG of R2007 keeps the title shown over its style, not the header: that of a table already added neither.
            foreach (DxfDatabase read in new[] { db, Read(db, false), Read(db, version != "AC1021") })
            {
                DxfTable back = read.ModelSpace.OfType<DxfTable>().Single();
                Assert.False(back.IsTitleSuppressed);
                Assert.False(back.IsHeaderSuppressed);
                Assert.Equal(DxfRowType.TitleRow, back.RowType(0));
                Assert.Equal(DxfRowType.HeaderRow, back.RowType(1));
            }
        }

        [Fact]
        public void ATitleSetShownBeforeAdding_OverAStyleInADrawingBeforeR2007_IsRefusedInWords_NothingAdded()
        {
            DxfDatabase db = Drawing("AC1018");
            ((DxfTableStyle)db.TableStyleDictionary["Standard"]).IsTitleSuppressed = true;
            var table = new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0);
            table.IsTitleSuppressed = false;

            var refused = Assert.Throws<InvalidOperationException>(() => db.ModelSpace.AppendEntity(table));

            Assert.Contains("R2007", refused.Message, StringComparison.Ordinal);
            Assert.Empty(db.ModelSpace.OfType<DxfTable>());
        }

        [Theory]
        [InlineData("AC1021", true)]
        [InlineData("AC1032", false)]
        public void ADwgBeforeR2010_SaysItKeepsNoHeaderShownOverItsStyle(string version, bool lost)
        {
            DxfDatabase db = Drawing(version);
            ((DxfTableStyle)db.TableStyleDictionary["Standard"]).IsHeaderSuppressed = true;
            var table = new DxfTable(GeoPoint3.Origin, 3, 2, 10.0, 30.0);
            table.IsHeaderSuppressed = false;
            db.ModelSpace.AppendEntity(table);

            Assert.Equal(
                lost,
                Said(db, version).IndexOf("TABLE header shown over its style 1", StringComparison.Ordinal) >= 0
            );
        }

        [Theory]
        [InlineData("AC1015", true)]
        [InlineData("AC1021", true)]
        [InlineData("AC1024", false)]
        [InlineData("AC1032", false)]
        public void ADwgBeforeR2010_SaysItKeepsNoStylesVerticalTextAttachment(string version, bool lost)
        {
            DxfDatabase db = Drawing(version);
            var style = new DxfMLeaderStyle();
            db.MLeaderStyleDictionary.SetAt("VERT", style);
            style.TextAttachmentDirection = DxfTextAttachmentDirection.AttachmentVertical;

            Assert.Equal(
                lost,
                Said(db, version).IndexOf("MLEADERSTYLE vertical text attachment 1", StringComparison.Ordinal) >= 0
            );
        }

        [Theory]
        [InlineData("AC1015", "PV", false)]
        [InlineData("AC1018", "PV", false)]
        [InlineData("AC1032", "PV", false)]
        [InlineData("AC1015", "NONE", false)]
        [InlineData("AC1018", "NONE", true)]
        [InlineData("AC1032", "NONE", true)]
        public void ADwgFromR2004_SaysItKeepsNoNameOfAViewTheDrawingHasNot(string version, string view, bool lost)
        {
            DxfDatabase db = Drawing(version);
            db.ViewTable.Add(new DxfViewTableRecord { Name = "PV" });
            var setup = new DxfPlotSettings();
            db.PlotSettingsDictionary.SetAt("S1", setup);
            setup.PlotViewName = view;

            Assert.Equal(lost, Said(db, version).IndexOf("name of a view to plot 1", StringComparison.Ordinal) >= 0);
            Assert.Equal(
                lost ? string.Empty : view,
                ((DxfPlotSettings)Read(db, true).PlotSettingsDictionary["S1"]).PlotViewName
            );
        }

        private static string Said(DxfDatabase db, string version)
        {
            string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".dwg");

            try
            {
                return string.Join("\n", db.Save(path, version));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
