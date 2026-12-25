using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A solid copied within its drawing does not share the original's history (its 350).</summary>
    public class DxfSolidHistoryCopyTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACopyWithinTheDrawing_NamesNoHistory(bool together)
        {
            string text = Encoding.UTF8.GetString(DwgAnswerKey.Key("acis_AC1032"));
            text = new Regex("(AcDb3dSolid\r?\n\\s*350\r?\n)0(\r?\n)").Replace(text, "${1}FFF0${2}", 1);
            DxfDatabase db = DxfDatabase.Parse(text);
            DxfEntity solid = db.ModelSpace.First(e => History(e) == "FFF0");

            DxfEntity copy;

            if (together)
            {
                copy = db.WblockCloneObjects(new[] { solid }, db.ModelSpace).Single();
            }
            else
            {
                copy = solid.Clone();
                db.ModelSpace.AppendEntity(copy);
            }

            Assert.Equal("0", History(copy));
            Assert.Equal("FFF0", History(solid));
        }

        private static string History(DxfEntity entity) =>
            entity is DxfUnknownEntity body && body.DxfName == "3DSOLID"
                ? body.Groups.FirstOrDefault(g => g.TypeCode == 350).Value
                : null;
    }
}
