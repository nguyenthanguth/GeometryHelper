using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    public class DxfDimStyleListSixTests
    {
        // The names the head of the DIMSTYLE table lists, in its order.
        private static string[] Listed(DxfDatabase db)
        {
            string[] lines = db.ToText().Replace("\r\n", "\n").Split('\n');
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var listed = new List<string>();
            string record = null;
            string handle = null;
            bool head = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1].Trim();

                if (code == "0")
                {
                    record = value;
                    head = false;
                }
                else if (record == "DIMSTYLE" && code == "105")
                {
                    handle = value;
                }
                else if (record == "DIMSTYLE" && code == "2")
                {
                    names[handle] = value;
                }
                else if (code == "100" && value == "AcDbDimStyleTable")
                {
                    head = true;
                }
                else if (head && code == "340")
                {
                    listed.Add(value);
                }
            }

            return listed.Select(h => names[h]).ToArray();
        }

        // As AutoCAD 2021 lists them after -DIMSTYLE Save of L1 to L8, one by one.
        [Fact]
        public void TheSixNewestStylesAreListed()
        {
            var db = new DxfDatabase("AC1032");

            for (int i = 1; i <= 8; i++)
            {
                db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "L" + i });
            }

            Assert.Equal(new[] { "L8", "L7", "L6", "L5", "L4", "L3" }, Listed(db));
            Assert.Equal(10, db.DimStyleTable.Count());
        }

        // AutoCAD 2021 takes the seventh of a longer list out for each style it puts first.
        [Fact]
        public void ALongerListKeepsItsLength()
        {
            var db = new DxfDatabase("AC1032");

            for (int i = 1; i <= 6; i++)
            {
                db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "L" + i });
            }

            string text = db.ToText().Replace("\r\n", "\n");
            int count = text.IndexOf("AcDbDimStyleTable\n 71\n", StringComparison.Ordinal);
            string standard = db.DimStyleTable["Standard"].Handle;
            int first = text.IndexOf("340\n", count, StringComparison.Ordinal);
            string longer =
                text.Substring(0, count)
                + "AcDbDimStyleTable\n 71\n     7\n340\n"
                + standard
                + "\n"
                + text.Substring(first);
            DxfDatabase read = DxfDatabase.Parse(longer);

            read.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "N" });

            Assert.Equal(new[] { "N", "Standard", "L6", "L5", "L4", "L3", "L1" }, Listed(read));
        }
    }
}
