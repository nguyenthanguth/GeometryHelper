using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A copy into a drawing of R2000 of one whose colours are converted on the way keeps the materials of what it copies, as a
    /// copy that converts nothing keeps them.
    /// </summary>
    public class DxfCopyMaterialTests
    {
        [Theory]
        [InlineData("matvis_AC1021")]
        [InlineData("matvis_AC1032")]
        public void ACopyThatConvertsTheColours_KeepsTheMaterialsAsAPlainOne(string drawing)
        {
            (int plainMaterials, int plainPointers) = Copied(drawing, false);
            (int materials, int pointers) = Copied(drawing, true);

            Assert.NotEqual(0, plainPointers);
            Assert.Equal(plainMaterials, materials);
            Assert.Equal(plainPointers, pointers);
        }

        private static (int Materials, int Pointers) Copied(string drawing, bool coloured)
        {
            DxfDatabase source = DxfDatabase.Parse(Encoding.UTF8.GetString(DwgAnswerKey.Key(drawing)));

            if (coloured)
            {
                source.ModelSpace.First().Color = DxfColor.FromRgb(10, 20, 30);
            }

            var target = new DxfDatabase("AC1015");
            source.WblockCloneObjects(source.ModelSpace.ToList(), target.ModelSpace);
            string text = target.ToText();

            return (target.MaterialDictionary?.Count ?? 0, text.Split('\n').Count(line => line.Trim() == "347"));
        }
    }
}
