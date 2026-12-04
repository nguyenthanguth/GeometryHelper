using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Drawings with no VPORT table or no TABLES section at all: DwgWriter writes the tables AutoCAD 2021 needs
    /// (including the VPORT control object and <c>*Active</c> record), and DwgReader accepts a DWG whose VPORT
    /// control object is missing, matching AutoCAD 2021.
    /// </summary>
    public class DwgMissingVportTableTests
    {
        private const string MinimalEntitiesOnlyDxf =
            "0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n0\nENDSEC\n0\nEOF\n";

        private const string MinimalHandledLineDxf =
            "0\nSECTION\n2\nENTITIES\n0\nLINE\n5\n100\n8\n0\n10\n0.0\n20\n0.0\n11\n10.0\n21\n0.0\n0\nENDSEC\n0\nEOF\n";

        private static string StripVportTable(string dxf) =>
            Regex.Replace(dxf, @"(?s)0\r?\nTABLE\r?\n\s*2\r?\nVPORT\r?\n.*?0\r?\nENDTAB\r?\n", string.Empty);

        private static string EmptyVportTable(string dxf) =>
            Regex.Replace(
                dxf,
                @"(?s)(0\r?\nTABLE\r?\n\s*2\r?\nVPORT\r?\n.*?70\r?\n\s*)\d+(\r?\n).*?(0\r?\nENDTAB\r?\n)",
                "${1}0${2}${3}"
            );

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1021")]
        [InlineData("AC1015")]
        public void ATablesLessMinimalDxf_WrittenAsDwg_ReadsBackWithActiveVport(string version)
        {
            DxfDatabase db = DxfDatabase.Parse(MinimalEntitiesOnlyDxf);

            byte[] dwg = DwgWriter.ToDwg(db, version);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.True(reopened.ViewportTable.Has("*Active"));
            DxfViewportTableRecord active = reopened.ViewportTable["*Active"];
            Assert.True(active.IconEnabled);
            Assert.True(active.IconAtOrigin);
        }

        [Fact]
        public void ATablesLessMinimalDxfWithHandledEntity_WrittenAsDwg_KeepsEntityAndActiveVport()
        {
            DxfDatabase db = DxfDatabase.Parse(MinimalHandledLineDxf);

            byte[] dwg = DwgWriter.ToDwg(db, "AC1032");
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            DxfLine line = Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
            Assert.Equal(new GeoPoint3(0.0, 0.0, 0.0), line.StartPoint);
            Assert.Equal(new GeoPoint3(10.0, 0.0, 0.0), line.EndPoint);
            Assert.True(reopened.ViewportTable.Has("*Active"));
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1021")]
        [InlineData("AC1015")]
        public void ADxfWithNoVportTable_WrittenAsDwg_WritesVportTableAndActiveRecord(string version)
        {
            var source = new DxfDatabase("AC1032");
            source.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(25, 0, 0)));
            DxfDatabase withoutVport = DxfDatabase.Parse(StripVportTable(source.ToText()));
            Assert.Empty(withoutVport.ViewportTable);

            byte[] dwg = DwgWriter.ToDwg(withoutVport, version);
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.True(reopened.ViewportTable.Has("*Active"));
            DxfViewportTableRecord active = reopened.ViewportTable["*Active"];
            Assert.True(active.IconEnabled);
            Assert.True(active.IconAtOrigin);
            Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
        }

        [Fact]
        public void ADxfWithEmptyVportTable_WrittenAsDwg_WritesActiveRecordAsAutoCadDoes()
        {
            var source = new DxfDatabase("AC1032");
            DxfDatabase emptyVport = DxfDatabase.Parse(EmptyVportTable(source.ToText()));
            Assert.Empty(emptyVport.ViewportTable);

            byte[] dwg = DwgWriter.ToDwg(emptyVport, "AC1032");
            DxfDatabase reopened = DwgReader.Open(new MemoryStream(dwg, false));

            Assert.True(reopened.ViewportTable.Has("*Active"));
            DxfViewportTableRecord active = reopened.ViewportTable["*Active"];
            Assert.True(active.IconEnabled);
            Assert.True(active.IconAtOrigin);
        }

        [Fact]
        public void ADwgWithoutAVportControlObject_IsAcceptedByDwgReader()
        {
            var source = new DxfDatabase("AC1032");
            source.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(1, 2, 0), new GeoPoint3(3, 4, 0)));
            byte[] dwg = DwgWriter.ToDwg(source, "AC1032");

            DwgContainer container = DwgContainer.Read(dwg);
            ulong vportTableHandle = DwgHeaderVariables.Read(container).Handle("_VPORTS");
            Assert.NotEqual(0UL, vportTableHandle);
            Assert.Equal(1, container.ObjectMap.RemoveAll(entry => entry.Key == vportTableHandle));

            byte[] dxf = DwgTranscoder.ToDxf(container);
            DxfDatabase reopened = DxfDatabase.Open(new MemoryStream(dxf, false));

            Assert.Empty(reopened.ViewportTable);
            DxfLine line = Assert.Single(reopened.ModelSpace.OfType<DxfLine>());
            Assert.Equal(new GeoPoint3(1, 2, 0), line.StartPoint);
            Assert.Equal(new GeoPoint3(3, 4, 0), line.EndPoint);
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        public void EnsureActive_OnTablesLessDxf_SavesUcsIconInBothDxfAndDwg(string dwgVersion)
        {
            DxfDatabase db = DxfDatabase.Parse(MinimalEntitiesOnlyDxf);
            Assert.Empty(db.ViewportTable);

            DxfViewportTableRecord active = db.ViewportTable.EnsureActive();
            active.IconEnabled = false;
            active.IconAtOrigin = false;

            string savedDxf = db.ToText();
            DxfDatabase reopenedDxf = DxfDatabase.Parse(savedDxf);
            Assert.True(reopenedDxf.ViewportTable.Has("*Active"));
            Assert.False(reopenedDxf.ViewportTable["*Active"].IconEnabled);
            Assert.False(reopenedDxf.ViewportTable["*Active"].IconAtOrigin);
            Assert.Single(reopenedDxf.ModelSpace.OfType<DxfLine>());

            byte[] dwg = DwgWriter.ToDwg(db, dwgVersion);
            DxfDatabase reopenedDwg = DwgReader.Open(new MemoryStream(dwg, false));
            Assert.True(reopenedDwg.ViewportTable.Has("*Active"));
            Assert.False(reopenedDwg.ViewportTable["*Active"].IconEnabled);
            Assert.False(reopenedDwg.ViewportTable["*Active"].IconAtOrigin);
        }

        [Fact]
        public void EnsureActive_OnVportLessOrEmptyVportDxf_CreatesActiveAndSavesUcsIcon()
        {
            var source = new DxfDatabase("AC1032");
            foreach (string text in new[] { StripVportTable(source.ToText()), EmptyVportTable(source.ToText()) })
            {
                DxfDatabase db = DxfDatabase.Parse(text);
                Assert.False(db.ViewportTable.Has("*Active"));

                DxfViewportTableRecord active = db.ViewportTable.EnsureActive();
                active.IconEnabled = false;
                active.IconAtOrigin = false;

                DxfDatabase reopenedDxf = DxfDatabase.Parse(db.ToText());
                Assert.False(reopenedDxf.ViewportTable["*Active"].IconEnabled);
                Assert.False(reopenedDxf.ViewportTable["*Active"].IconAtOrigin);

                byte[] dwg = DwgWriter.ToDwg(db, "AC1032");
                DxfDatabase reopenedDwg = DwgReader.Open(new MemoryStream(dwg, false));
                Assert.False(reopenedDwg.ViewportTable["*Active"].IconEnabled);
                Assert.False(reopenedDwg.ViewportTable["*Active"].IconAtOrigin);
            }
        }
    }
}
