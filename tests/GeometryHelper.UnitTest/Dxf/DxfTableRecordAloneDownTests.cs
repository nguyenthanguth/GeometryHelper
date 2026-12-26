using System;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfTableRecordAloneDownTests
    {
        // A text of an ACAD_TABLE of R2018 alone, as a presenter gives one to DxfVersionConverter.Convert: no TABLES section, and
        // no record of the field its last cell shows.
        private static string Alone(out string field)
        {
            var db = new DxfDatabase("AC1032");
            var table = new DxfTable(new GeoPoint3(0, 0, 0), 3, 2, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetFieldCode(2, 1, 0, "%<\\AcVar Filename>%");
            string[] lines = db.ToText().Replace("\r\n", "\n").Split('\n');
            var text = new StringBuilder(
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1032\n0\nENDSEC\n0\nSECTION\n2\nENTITIES\n"
            );
            bool entities = false;
            bool inside = false;
            field = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                entities |= lines[i + 1] == "ENTITIES";

                if (lines[i].Trim() == "0")
                {
                    if (inside)
                    {
                        break;
                    }

                    inside = entities && lines[i + 1] == "ACAD_TABLE";
                }

                if (inside)
                {
                    field = lines[i].Trim() == "344" ? lines[i + 1].Trim() : field;
                    text.Append(lines[i]).Append('\n').Append(lines[i + 1]).Append('\n');
                }
            }

            return text.Append("0\nENDSEC\n0\nEOF\n").ToString();
        }

        [Theory]
        [InlineData(1015)]
        [InlineData(1018)]
        public void ACellsFieldKeepsItsHandleWhereTheTextHoldsTheTableAlone(int version)
        {
            string alone = Alone(out string field);
            Assert.NotNull(field);

            string down = DxfVersionConverter.Convert(alone, version, null).Replace("\r\n", "\n");

            Assert.Contains("\n344\n" + field + "\n", down, StringComparison.Ordinal);
        }
    }
}
