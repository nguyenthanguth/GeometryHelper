using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The side face of the extrusion of a spline, <c>sumsur</c> from ACIS 4.00 to a later version, is not lost between
    /// R2000 and the later versions, and the DWG reader reads a solid whose entity holds the curves drawn on its faces too.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made the files of two solids: an open spline closed by a line extruded 25, and a closed spline
    /// extruded 30. The entities of extrusions_AC1032.dwg and extrusions_AC1024.dwg hold the curves of the side faces after
    /// their wireframe; extrusions_AC1015.dxf holds the solids as SAT of 4.00.
    /// </remarks>
    public class DwgExtrusionBodiesTests
    {
        private static DxfDatabase OfR2018() =>
            DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("extrusions_AC1032"), false));

        private static DxfDatabase OfR2000() =>
            DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("extrusions_AC1015"), false));

        private static int Solids(DxfDatabase database) => Regex.Matches(database.ToText(), "\n3DSOLID\r?\n").Count;

        private static void BothAreWritten(DxfDatabase source, string version)
        {
            byte[] dwg = DwgWriter.ToDwg(source, version, out IDictionary<string, int> leftOut);

            Assert.False(leftOut.ContainsKey("3DSOLID"));
            Assert.Equal(2, Solids(DwgReader.Open(new MemoryStream(dwg, false))));

            var saved = new MemoryStream();
            source.Save(saved, version);
            Assert.Equal(2, Solids(DxfDatabase.Open(new MemoryStream(saved.ToArray(), false))));
        }

        [Fact]
        public void ADwgOfR2018_ReadsBothExtrusions() => Assert.Equal(2, Solids(OfR2018()));

        [Fact]
        public void ADwgOfR2010_ReadsBothExtrusions() =>
            Assert.Equal(2, Solids(DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("extrusions_AC1024"), false))));

        // The curves of the silhouettes are ACIS data without a body: no record of their own beside the solid's.
        [Fact]
        public void ADwgOfR2018_GivesEachBodyOneRecordOfItsData()
        {
            string text = Encoding.UTF8.GetString(DwgReader.ToDxf(DwgAnswerKey.Dwg("extrusions_AC1032")));
            var handles = new List<string>();

            foreach (Match one in Regex.Matches(text, "\nAcDbDs::ID\r?\n280\r?\n *10\r?\n320\r?\n([0-9A-F]+)"))
            {
                handles.Add(one.Groups[1].Value);
            }

            Assert.Equal(3, handles.Count); // two solids and a region
            Assert.Distinct(handles);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        public void ExtrusionsOfR2018_AreWrittenToAnOlderVersion(string version) => BothAreWritten(OfR2018(), version);

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ExtrusionsOfR2000_AreWrittenToALaterVersion(string version) => BothAreWritten(OfR2000(), version);
    }
}
