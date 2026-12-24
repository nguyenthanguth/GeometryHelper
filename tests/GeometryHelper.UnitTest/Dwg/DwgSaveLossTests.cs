using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// No entity vanishes from a DWG without a word: what the converter to the version takes out is counted in the writer's
    /// <c>leftOut</c>, as the DXF save to that version names it.
    /// </summary>
    public class DwgSaveLossTests
    {
        // The solids of acis_AC1032 as R2000 writes them, SAT text, with the first line of one of them spoilt, so that no
        // later version has a form for it.
        private static DxfDatabase WithASolidNoLaterVersionHolds()
        {
            var saved = new MemoryStream();
            DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("acis_AC1032"), false)).Save(saved, "AC1015");
            string text = Encoding.UTF8.GetString(saved.ToArray());
            var head = new Regex(
                "(\\n3DSOLID\\r?\\n[\\s\\S]*?\\nAcDbModelerGeometry\\r?\\n[\\s\\S]*?\\n  1\\r?\\n)[^\\r\\n]*"
            );
            Assert.Matches(head, text);
            return DxfDatabase.Parse(head.Replace(text, "${1}x", 1));
        }

        private static int Solids(DxfDatabase database) => Regex.Matches(database.ToText(), "\n3DSOLID\r?\n").Count;

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ASolidTheVersionCannotHold_IsCountedInLeftOut_WhereItIsNotWritten(string version)
        {
            DxfDatabase source = WithASolidNoLaterVersionHolds();
            int before = Solids(source);

            foreach (bool asText in new[] { false, true })
            {
                IDictionary<string, int> leftOut;
                byte[] dwg = asText
                    ? DwgWriter.ToDwg(source.ToText(), version, out leftOut)
                    : DwgWriter.ToDwg(source, version, out leftOut);
                int after = Solids(DwgReader.Open(new MemoryStream(dwg, false)));

                leftOut.TryGetValue("3DSOLID", out int named);
                Assert.Equal(before, after + named);
                Assert.Equal(1, named);
            }
        }
    }
}
