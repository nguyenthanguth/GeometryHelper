using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing of R12 written as a DWG: its records have no subclass markers, its tables may be empty. Written as they stood,
    /// AutoCAD 2021 found the dimensions gone, the INSERTs with extended data without a block (AUDIT: BTR Id invalid), and
    /// no ACAD application.
    /// </summary>
    public class DwgWriteR12Tests
    {
        private static string Pairs(string pairs) => pairs.Replace('|', '\n') + "\n";

        private static string Drawing()
        {
            var text = new StringBuilder();
            text.Append(Pairs("0|SECTION|2|HEADER|9|$ACADVER|1|AC1009|0|ENDSEC"));
            text.Append(
                Pairs(
                    "0|SECTION|2|TABLES|0|TABLE|2|LTYPE|70|1|0|LTYPE|2|CONTINUOUS|70|0|3|Solid line|72|65|73|0|40|0|0|ENDTAB|0|TABLE|2|LAYER|70|1|0|LAYER|5|2A|2|WALL|70|0|62|1|6|CONTINUOUS|0|ENDTAB"
                        + "|0|TABLE|2|STYLE|70|0|0|ENDTAB|0|TABLE|2|APPID|70|0|0|ENDTAB|0|ENDSEC"
                )
            );
            text.Append(
                Pairs(
                    "0|SECTION|2|BLOCKS|0|BLOCK|8|0|2|BOLT|70|0|10|0|20|0|3|BOLT|0|LINE|8|0|10|0|20|0|11|1|21|0|0|ENDBLK|8|0|0|ENDSEC"
                )
            );
            text.Append(Pairs("0|SECTION|2|ENTITIES"));
            text.Append(Pairs("0|INSERT|8|0|2|BOLT|10|5|20|6|1001|ACAD|1000|NOTE"));

            // Rotated, aligned, angular of two lines, diameter, radius, angular of three points and ordinate, by 70.
            for (int kind = 0; kind <= 6; kind++)
            {
                text.Append(
                    Pairs(
                        "0|DIMENSION|8|0|2|BOLT|10|100|20|50|30|0|11|50|21|50|31|0|70|"
                            + kind
                            + "|13|0|23|0|33|0|14|100|24|0|34|0|15|1|25|2|35|0|16|3|26|4|36|0|40|7"
                    )
                );
            }

            text.Append(Pairs("0|ENDSEC|0|EOF"));
            return text.ToString();
        }

        private static DxfDatabase Written()
        {
            byte[] dwg = DwgWriter.ToDwg(DxfDatabase.Parse(Drawing()), "AC1032");
            return DwgReader.Open(new System.IO.MemoryStream(dwg));
        }

        [Fact]
        public void EveryKindOfDimension_IsWritten()
        {
            DxfDimension[] dimensions = Written().ModelSpace.OfType<DxfDimension>().ToArray();

            Assert.Equal(
                new[]
                {
                    "DxfRotatedDimension",
                    "DxfAlignedDimension",
                    "DxfLineAngularDimension2",
                    "DxfDiametricDimension",
                    "DxfRadialDimension",
                    "DxfPoint3AngularDimension",
                    "DxfOrdinateDimension",
                },
                dimensions.Select(d => d.GetType().Name).ToArray()
            );
        }

        [Fact]
        public void AnInsertWithExtendedData_KeepsItsBlockAndPlace()
        {
            DxfBlockReference insert = Written().ModelSpace.OfType<DxfBlockReference>().Single();

            Assert.Equal("BOLT", insert.Name);
            Assert.Equal(5.0, insert.Position.X, 9);
            Assert.Equal(6.0, insert.Position.Y, 9);
        }

        // A record of R12 has a handle and no owner. The reader of a DWG gives a table's records their table whatever the file
        // says, so the owner is looked at where the writer keeps it, which no public member shows.
        [Fact]
        public void ARecordWithAHandleAndNoOwner_IsOwnedByItsTable()
        {
            Assembly library = typeof(DwgWriter).Assembly;
            const BindingFlags Any =
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            Type drawings = library.GetType("GeometryHelper.Dwg.DwgDrawing", true);
            object drawing = drawings
                .GetMethod("Parse", Any, null, new[] { typeof(string) }, null)
                .Invoke(null, new object[] { Drawing() });
            library
                .GetType("GeometryHelper.Dwg.DwgFileWriter", true)
                .GetMethods(Any)
                .Single(m => m.Name == "Write" && m.GetParameters().Length == 3)
                .Invoke(null, new[] { drawing, "AC1032", null });
            object table = drawings.GetMethod("Table", Any).Invoke(drawing, new object[] { "LAYER" });

            object Read(object of, string name) =>
                of.GetType().GetProperty(name, Any) is PropertyInfo property
                    ? property.GetValue(of)
                    : of.GetType().GetField(name, Any).GetValue(of);

            var records = ((IEnumerable)Read(table, "Records")).Cast<object>().ToList();

            Assert.NotEmpty(records);
            Assert.All(records, r => Assert.Equal(Read(table, "Handle"), Read(r, "Owner")));
        }

        [Fact]
        public void ADimensionThatGivesNoMeasurement_IsWrittenWithMinusOne()
        {
            DxfDatabase written = Written();

            Assert.All(written.ModelSpace.OfType<DxfDimension>(), d =>
                Assert.Equal(-1.0, double.Parse(written.File.ValueOf(d.Item, 42), CultureInfo.InvariantCulture), 9)
            );
        }

        // Only R12 is read as -1: a dimension with subclass markers and no group 42 is written as before.
        [Fact]
        public void ADimensionWithMarkersAndNoMeasurement_IsWrittenWithNought()
        {
            string text = Pairs(
                "0|SECTION|2|HEADER|9|$ACADVER|1|AC1015|0|ENDSEC|0|SECTION|2|ENTITIES"
                    + "|0|DIMENSION|5|100|100|AcDbEntity|8|0|100|AcDbDimension|2|*D1|10|100|20|50|30|0|11|50|21|50|31|0|70|32"
                    + "|100|AcDbAlignedDimension|13|0|23|0|33|0|14|100|24|0|34|0|100|AcDbRotatedDimension|0|ENDSEC|0|EOF"
            );
            byte[] dwg = DwgWriter.ToDwg(DxfDatabase.Parse(text), "AC1032");
            DxfDatabase written = DwgReader.Open(new System.IO.MemoryStream(dwg));

            DxfDimension dimension = written.ModelSpace.OfType<DxfDimension>().Single();

            Assert.Equal(0.0, double.Parse(written.File.ValueOf(dimension.Item, 42), CultureInfo.InvariantCulture), 9);
        }

        [Fact]
        public void TheApplicationAcadAndTheTextStyleStandard_AreThere()
        {
            DxfDatabase written = Written();

            Assert.Contains("ACAD", written.File.TableItems("APPID").Select(i => written.File.ValueOf(i, 2)));
            Assert.True(written.TextStyleTable.Has("Standard"));
        }
    }
}
