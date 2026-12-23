using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The numbers of an ACDBASSOCPERSSUBENTMANAGER go from a DWG to a DWG: one reading fewer than the file holds made
    /// AutoCAD 2021 refuse the drawing (ErrorStatus=53) after a save.
    /// </summary>
    public class DwgPersSubentManagerTests
    {
        [Theory]
        // As AutoCAD 2021's DXF gives them for a BOX with its history, and for an extruded surface that was offset.
        [InlineData("2 3 0 2 1 0 1 1 1 1 0")]
        [InlineData(
            "2 3 0 2 4 1 9 0 6 3 2 2 2 2 2 20 0 0 0 1 1 1000000000 1001 4 1 1000000000 51001 1 1000000000 151001 0 4 1 2 3 4 1 4 0"
        )]
        public void EveryNumberOfTheFile_IsWrittenAndReadAgain(string numbers)
        {
            byte[] dwg = DwgWriter.ToDwg(With(numbers.Split(' ')), "AC1032");

            Assert.Equal(numbers.Split(' '), Numbers(DwgReader.ToDxf(dwg)));
        }

        // The drawing of the test data with four solids, its manager's numbers (groups 90) replaced by those given.
        private static string With(string[] numbers)
        {
            string[] lines = Text(DwgReader.ToDxf(DwgAnswerKey.Dwg("acis_AC1032"))).Replace("\r\n", "\n").Split('\n');
            var made = new List<string>();
            bool inside = false;
            bool put = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0")
                {
                    inside = lines[i + 1].Trim() == "ACDBASSOCPERSSUBENTMANAGER";
                }

                if (inside && lines[i].Trim() == "90")
                {
                    if (!put)
                    {
                        put = true;
                        made.AddRange(numbers.SelectMany(n => new[] { "90", n }));
                    }

                    continue;
                }

                made.Add(lines[i]);
                made.Add(lines[i + 1]);
            }

            return string.Join("\r\n", made) + "\r\n";
        }

        private static string Text(byte[] dxf) => System.Text.Encoding.UTF8.GetString(dxf);

        private static string[] Numbers(byte[] dxf) =>
            Assert
                .Single(DwgAnswerKey.Parse(dxf), r => r.Type == "ACDBASSOCPERSSUBENTMANAGER")
                .Groups.Where(g => g.Key == 90)
                .Select(g => g.Value.Trim())
                .ToArray();
    }
}
