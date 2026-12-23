using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Where the sub-units (DIMALTMZF, DIMALTMZS, DIMMZF, DIMMZS) and DIMTALN are kept, as AutoCAD 2021 keeps them: in the
    /// fields of a DWG of R2010 on, in a dimension's overrides 295 to 298, and DIMTALN in the data of its own application;
    /// never as groups of a DIMSTYLE record of a DXF, which AutoCAD refuses.
    /// </summary>
    public class DxfDimSubUnitStoreTests
    {
        private static DxfDimStyleTableRecord Style() =>
            new DxfDimStyleTableRecord
            {
                Name = "GH",
                Dimmzf = 20.0,
                Dimmzs = "ov",
                Dimaltmzf = 30.0,
                Dimaltmzs = "ovalt",
                Dimtaln = 1,
            };

        private static DxfDatabase Drawing(out DxfDimStyleTableRecord style)
        {
            var database = new DxfDatabase("AC1027");
            style = Style();
            database.DimStyleTable.Add(style);
            return database;
        }

        private static void Append(DxfDatabase database, DxfDimension dimension)
        {
            var picture = new DxfBlockTableRecord { Name = "*D" };
            database.BlockTable.Add(picture);
            dimension.DimBlock = picture;
            database.ModelSpace.AppendEntity(dimension);
        }

        private static DxfDatabase Dxf(DxfDatabase database)
        {
            var stream = new MemoryStream();
            database.Save(stream);
            return DxfDatabase.Open(new MemoryStream(stream.ToArray(), false));
        }

        private static DxfDatabase Dwg(DxfDatabase database, string version = "AC1027")
        {
            var stream = new MemoryStream();
            DwgWriter.Write(database, stream, version);
            return DwgReader.Open(new MemoryStream(stream.ToArray(), false));
        }

        private static void AssertKept(DxfDimStyleTableRecord style)
        {
            Assert.Equal(20.0, style.Dimmzf);
            Assert.Equal("ov", style.Dimmzs);
            Assert.Equal(30.0, style.Dimaltmzf);
            Assert.Equal("ovalt", style.Dimaltmzs);
            Assert.Equal(1, style.Dimtaln);
        }

        [Theory]
        // A DWG before R2010 has no field for them: it says so.
        [InlineData("AC1015")]
        [InlineData("AC1024")]
        public void ADwgBeforeR2010_SaysTheSubUnitsAreLeftOut(string version)
        {
            DxfDatabase database = Drawing(out _);
            database.Dimmzs = "cm";

            DwgWriter.ToDwg(database, version, out IDictionary<string, int> leftOut);

            if (version == "AC1024")
            {
                Assert.False(leftOut.ContainsKey("DIMSTYLE SUB-UNITS"));
                Assert.False(leftOut.ContainsKey("HEADER SUB-UNITS"));
            }
            else
            {
                Assert.Equal(1, leftOut["DIMSTYLE SUB-UNITS"]);
                Assert.Equal(1, leftOut["HEADER SUB-UNITS"]);
            }
        }

        /// <summary>The group codes of the record of the style GH, from its name on, without its extended data.</summary>
        private static List<string> Groups(string text)
        {
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            int at = Array.IndexOf(lines, "AcDbDimStyleTableRecord");

            while (lines[at + 2] != "GH")
            {
                at = Array.IndexOf(lines, "AcDbDimStyleTableRecord", at + 1);
            }

            var codes = new List<string>();

            for (int i = at + 3; i + 1 < lines.Length && lines[i].Trim() != "0" && lines[i].Trim() != "1001"; i += 2)
            {
                codes.Add(lines[i].Trim());
            }

            return codes;
        }

        [Fact]
        public void AStyleWithNone_ReadsAutoCadsOwn()
        {
            var style = new DxfDimStyleTableRecord();

            Assert.Equal(100.0, style.Dimmzf);
            Assert.Equal(string.Empty, style.Dimmzs);
            Assert.Equal(100.0, style.Dimaltmzf);
            Assert.Equal(string.Empty, style.Dimaltmzs);
            Assert.Equal(0, style.Dimtaln);
        }

        [Fact]
        public void AStyleMadeInCode_KeepsThemThroughADxf_WithNoGroupAutoCadRefuses()
        {
            DxfDatabase database = Drawing(out DxfDimStyleTableRecord style);
            AssertKept(style);

            DxfDatabase back = Dxf(database);

            AssertKept(back.DimStyleTable["GH"]);
            List<string> groups = Groups(back.ToText());
            Assert.DoesNotContain("295", groups);
            Assert.DoesNotContain("296", groups);
            Assert.DoesNotContain("297", groups);
            Assert.DoesNotContain("298", groups);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ADwg_KeepsAStylesSubUnitsInItsFields_AndReadsThemBack(string version)
        {
            DxfDatabase back = Dwg(Drawing(out _), version);

            AssertKept(back.DimStyleTable["GH"]);
            Assert.DoesNotContain("297", Groups(back.ToText()));
            AssertKept(Dwg(back, version).DimStyleTable["GH"]);
            AssertKept(Dxf(back).DimStyleTable["GH"]);
        }

        [Fact]
        public void TheDataOfAcad_KeepsNothingElseOfADwg()
        {
            DxfDatabase database = Drawing(out DxfDimStyleTableRecord style);
            style.XData = style
                .XData.Concat(new[] { new DxfTypedValue(1001, "GH_APP"), new DxfTypedValue(1000, "mine") })
                .ToList();

            DxfDimStyleTableRecord back = Dwg(database).DimStyleTable["GH"];

            AssertKept(back);
            Assert.Equal("mine", back.GetXDataForApplication("GH_APP")[1].Value);
            Assert.Equal(1, back.XData.Count(v => v.TypeCode == 1001 && v.Value == "ACAD"));
            Assert.Equal(1, back.XData.Count(v => v.TypeCode == 1070 && v.Value == "297"));
        }

        [Fact]
        public void ADimensionReadsItsStyles_AndOverridesThemIn295To298_ThroughDxfAndDwg()
        {
            DxfDatabase database = Drawing(out _);
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(0.5, 0, 0),
                new GeoPoint3(0, 1, 0),
                string.Empty,
                database.DimStyleTable["GH"]
            );
            Append(database, dimension);
            Assert.Equal(20.0, dimension.Dimmzf);
            Assert.Equal(1, dimension.Dimtaln);

            dimension.Dimzin = 4;
            dimension.Dimmzf = 1000.0;
            dimension.Dimmzs = "mm";
            dimension.Dimaltmzf = 7.0;
            dimension.Dimaltmzs = "x";
            dimension.Dimtaln = 0;

            foreach (DxfDatabase back in new[] { Dxf(database), Dwg(database) })
            {
                var read = back.ModelSpace.OfType<DxfRotatedDimension>().Single();
                Assert.Equal(1000.0, read.Dimmzf);
                Assert.Equal("mm", read.Dimmzs);
                Assert.Equal(7.0, read.Dimaltmzf);
                Assert.Equal("x", read.Dimaltmzs);
                Assert.Equal(0, read.Dimtaln);
                Assert.Equal("500.0000mm", read.FormatMeasurement(0.5, string.Empty));
                Assert.Equal(1000.0, read.GetDimstyleData().Dimmzf);
            }

            Assert.True(dimension.SetFromStyle());
            Assert.Equal(20.0, dimension.Dimmzf);
            Assert.Equal("ov", dimension.Dimmzs);
            Assert.Equal(1, dimension.Dimtaln);
        }

        [Fact]
        public void SetDimstyleData_GivesADimensionThemAsOverrides()
        {
            var database = new DxfDatabase("AC1027");
            var dimension = new DxfRotatedDimension();
            Append(database, dimension);

            dimension.SetDimstyleData(Style());

            Assert.Equal(20.0, dimension.Dimmzf);
            Assert.Equal("ovalt", dimension.Dimaltmzs);
            Assert.Equal(1, dimension.Dimtaln);
        }

        [Fact]
        public void TheHeadersSubUnits_AreKeptThroughDxfAndDwg_AndWrittenOnlyWhenGiven()
        {
            var database = new DxfDatabase("AC1027");
            Assert.DoesNotContain("$DIMMZF", Dwg(database).ToText());

            database.Dimmzf = 20.0;
            database.Dimmzs = "ov";
            database.Dimaltmzf = 30.0;
            database.Dimaltmzs = "ovalt";

            foreach (DxfDatabase back in new[] { Dxf(database), Dwg(database) })
            {
                Assert.Equal(20.0, back.Dimmzf);
                Assert.Equal("ov", back.Dimmzs);
                Assert.Equal(30.0, back.Dimaltmzf);
                Assert.Equal("ovalt", back.Dimaltmzs);
                Assert.Equal(20.0, back.GetDimstyleData().Dimmzf);
            }
        }

        [Fact]
        public void AFileOlderThanR2010_RefusesThem()
        {
            var database = new DxfDatabase("AC1021");
            var style = new DxfDimStyleTableRecord { Name = "GH" };
            database.DimStyleTable.Add(style);

            Assert.Throws<InvalidOperationException>(() => style.Dimmzf = 20.0);
            Assert.Throws<InvalidOperationException>(() => database.Dimmzs = "cm");
            Assert.Throws<ArgumentOutOfRangeException>(() => new DxfDimStyleTableRecord().Dimmzf = double.NaN);
        }
    }
}
