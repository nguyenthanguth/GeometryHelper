using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The objects of a DWG that are broken, and the entities that are not read, are named by class and count: on the
    /// drawing, in what a DWG saved of it leaves out and in what a save in a version tells.
    /// </summary>
    public class DwgBrokenObjectTests
    {
        // A drawing of R2000, whose objects stand in the file as they are, with the data of its one line spoilt.
        private static byte[] WithABrokenLine()
        {
            DxfDatabase db = DxfDatabase.Parse(
                "0\nSECTION\n2\nENTITIES\n0\nLINE\n8\n0\n10\n0\n20\n0\n11\n30\n21\n20\n"
                    + "0\nCIRCLE\n8\n0\n10\n5\n20\n5\n40\n2\n0\nENDSEC\n0\nEOF\n"
            );
            byte[] dwg = DwgWriter.ToDwg(db, "AC1015");
            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg));
            ulong line = Convert.ToUInt64(((DxfEntity)read.ModelSpace.Single(o => o is DxfLine)).Handle, 16);
            long at = DwgContainer.Read(dwg).ObjectMap.Single(p => p.Key == line).Value;
            dwg[at + 8] ^= 0xFF;
            return dwg;
        }

        [Fact]
        public void ABrokenObject_IsNamedOnTheDrawingAndWhereverItIsLeftOut()
        {
            DxfDatabase db = DwgReader.Open(new MemoryStream(WithABrokenLine()));

            Assert.Equal("LINE 1", Named(db.BrokenObjects));
            Assert.Single(db.ModelSpace);
            DwgWriter.ToDwg(db, "AC1032", out IDictionary<string, int> leftOut);
            Assert.Equal(1, leftOut["LINE"]);

            using (var saved = new MemoryStream())
            {
                IReadOnlyList<string> told = db.Save(saved, "AC1015");
                Assert.Contains("Broken objects of the DWG are left out: LINE 1.", string.Join(" ", told));
            }
        }

        [Fact]
        public void AWholeDrawing_HasNoBrokenObjects()
        {
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("surfaces_AC1032")));

            Assert.Empty(db.BrokenObjects);
            Assert.Empty(db.UnreadEntityCounts);
        }

        [Fact]
        public void TheEntitiesNotRead_AreCountedByClass()
        {
            // Two lofts of R2010 whose ACIS data has no form in DXF yet.
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("surfaceoptions_AC1024")));

            Assert.Equal("LOFTEDSURFACE 2", Named(db.UnreadEntityCounts));
        }

        private static string Named(IReadOnlyDictionary<string, int> counts) =>
            string.Join(", ", counts.Select(p => p.Key + " " + p.Value));
    }
}
