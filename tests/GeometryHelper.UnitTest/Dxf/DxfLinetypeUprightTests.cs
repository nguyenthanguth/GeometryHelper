using System;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The upright flag of the text of a complex linetype (flag 8 of group 74, the U of <c>U=0.0</c> in acad.lin): AutoCAD 2021
    /// writes GAS_LINE's gap as <c>74 10</c>, a text (2) kept upright (8). It is kept when the dash is changed and written
    /// again, read from a file, and set by a linetype file's U.
    /// </summary>
    public class DxfLinetypeUprightTests
    {
        private static DxfLinetypeTableRecord Gas(DxfTextStyleTableRecord style)
        {
            var gas = new DxfLinetypeTableRecord { Name = "GH_GAS", NumDashes = 3 };
            gas.SetDashLengthAt(0, 0.5);
            gas.SetDashLengthAt(1, -0.2);
            gas.SetTextAt(1, "GAS");
            gas.SetShapeStyleAt(1, style);
            gas.SetShapeScaleAt(1, 0.1);
            gas.SetShapeOffsetAt(1, new GeoVector2(-0.1, -0.05));
            gas.SetDashLengthAt(2, -0.25);
            return gas;
        }

        private static string Gas74(string saved) =>
            Records(saved)
                .Single(r => r.Contains("\nGH_GAS\n"))
                .Split(new[] { "\n 74\n" }, StringSplitOptions.None)[2]
                .Split('\n')[0];

        [Fact]
        public void ADashOfADxfWith74Of10_KeepsItsUprightFlag_WhenAnotherValueOfTheDashChanges()
        {
            DxfDatabase made = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            made.LinetypeTable.Add(Gas(made.TextStyleTable["Standard"]));
            string text = made.ToText().Replace(" 74\n2\n 75\n0\n", " 74\n10\n 75\n0\n");
            DxfDatabase db = DxfDatabase.Parse(text);
            DxfLinetypeTableRecord gas = db.LinetypeTable["GH_GAS"];

            // AutoCAD's own record, as it is written.
            Assert.Equal("10", Gas74(db.ToText()));

            gas.SetShapeScaleAt(1, 0.2);
            gas.SetTextAt(1, "HW");

            Assert.Equal("10", Gas74(db.ToText()));
            Assert.True(gas.ShapeIsUprightAt(1));
            Assert.False(gas.ShapeIsUcsOrientedAt(1));
        }

        [Fact]
        public void AnUprightText_IsWrittenAs74Of10_AndReadBack_WithOrWithoutTheAbsoluteFlag()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            DxfLinetypeTableRecord gas = Gas(db.TextStyleTable["Standard"]);
            db.LinetypeTable.Add(gas);
            Assert.False(gas.ShapeIsUprightAt(1));

            gas.SetShapeIsUprightAt(1, true);

            Assert.Equal("10", Gas74(db.ToText()));
            DxfLinetypeTableRecord read = DxfDatabase.Parse(db.ToText()).LinetypeTable["GH_GAS"];
            Assert.True(read.ShapeIsUprightAt(1));
            Assert.False(read.ShapeIsUcsOrientedAt(1));
            Assert.False(read.ShapeIsUprightAt(0));

            gas.SetShapeIsUcsOrientedAt(1, true);
            Assert.Equal("11", Gas74(db.ToText()));

            gas.SetShapeIsUprightAt(1, false);
            Assert.Equal("3", Gas74(db.ToText()));
        }

        [Fact]
        public void ALinetypeFileWithU_LoadsAnUprightText()
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-upright-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                string path = Path.Combine(folder, "gh.lin");
                File.WriteAllText(
                    path,
                    "*GAS_LINE,Gas line ----GAS----\r\nA,.5,-.2,[\"GAS\",STANDARD,S=.1,U=0.0,X=-0.1,Y=-.05],-.25\r\n"
                        + "*TURNED,Turned\r\nA,.5,[\"T\",STANDARD,R=11,S=.2],-.25\r\n",
                    Encoding.ASCII
                );
                DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());

                db.LoadLineTypeFile("GAS_LINE", path);
                db.LoadLineTypeFile("TURNED", path);

                DxfDatabase read = DxfDatabase.Parse(db.ToText());
                Assert.True(read.LinetypeTable["GAS_LINE"].ShapeIsUprightAt(1));
                Assert.False(read.LinetypeTable["GAS_LINE"].ShapeIsUcsOrientedAt(1));
                Assert.False(read.LinetypeTable["TURNED"].ShapeIsUprightAt(1));
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
