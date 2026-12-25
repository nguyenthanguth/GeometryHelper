using System;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The annotation scale the pattern lines of an annotative HATCH are of: AutoCAD 2021 writes to a DXF the lines of the
    /// scale of CANNOSCALE, which need not be the hatch's default.
    /// </summary>
    public class DxfHatchPatternScaleTests
    {
        private static DxfDatabase Made()
        {
            var database = new DxfDatabase("AC1027");
            DxfObjectContextCollection scales = database.ObjectContextManager.GetContextCollection(
                "ACDB_ANNOTATIONSCALES"
            );
            scales.AddContext(
                new DxfAnnotationScale
                {
                    Name = "1:2",
                    PaperUnits = 1,
                    DrawingUnits = 2,
                }
            );
            scales.AddContext(
                new DxfAnnotationScale
                {
                    Name = "1:10",
                    PaperUnits = 1,
                    DrawingUnits = 10,
                }
            );
            database.Cannoscale = "1:2";
            var hatch = new DxfHatch();
            hatch.AppendLoop(
                new DxfHatchLoop(
                    DxfHatchLoopTypes.External,
                    new object[] { new GeoCircle3(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 200) }
                )
            );
            database.ModelSpace.AppendEntity(hatch);
            hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "ANSI31");
            hatch.SetPatternDefinitions(
                new[] { new DxfPatternDefinition(Math.PI / 4, 0, 0, -2.245, 2.245, new double[0]) }
            );
            hatch.Annotative = DxfAnnotativeStates.True;
            hatch.AddContext(scales.GetContext("1:10"));
            return database;
        }

        private static DxfHatch Hatch(DxfDatabase database) => database.ModelSpace.OfType<DxfHatch>().Single();

        [Fact]
        public void TheLinesOfAHatchAreOfItsDefaultScale()
        {
            Assert.Equal("1:2", Hatch(Made()).PatternDefinitionsScale.Name);
        }

        [Fact]
        public void TheLinesAHatchHoldsOfAnotherScaleAreOfThatScale()
        {
            DxfDatabase database = Made();
            DxfPatternDefinition line = Hatch(database).GetPatternDefinitionAt(0);
            string[] text = database.ToText().Replace("\r\n", "\n").Split('\n');

            // The HATCH's own lines made those of 1:10, five times as far apart, as AutoCAD writes them at CANNOSCALE 1:10.
            int start = Array.FindIndex(text, l => l == "AcDbHatch");

            foreach (string code in new[] { " 45", " 46" })
            {
                int at = Array.FindIndex(text, start, l => l == code) + 1;
                double value = double.Parse(text[at], CultureInfo.InvariantCulture) * 5;
                text[at] = value.ToString("R", CultureInfo.InvariantCulture);
            }

            DxfHatch read = Hatch(DxfDatabase.Parse(string.Join("\n", text)));

            Assert.Equal(line.OffsetY * 5, read.GetPatternDefinitionAt(0).OffsetY, 9);
            Assert.Equal("1:10", read.PatternDefinitionsScale.Name);
        }

        [Fact]
        public void LinesOfNoScaleSayNone()
        {
            DxfHatch hatch = Hatch(Made());
            hatch.SetPatternDefinitions(new[] { new DxfPatternDefinition(0, 0, 0, 0, 7, new double[0]) });
            var plain = new DxfHatch();

            Assert.Null(hatch.PatternDefinitionsScale);
            Assert.Null(plain.PatternDefinitionsScale);
        }
    }
}
