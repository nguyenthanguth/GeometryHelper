using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A tag with a space in it, which AutoCAD 2021's <c>Tag</c> takes, as of <c>a b</c>.</summary>
    public class DxfAttributeTagSpaceTests
    {
        [Fact]
        public void ATagWithASpace_IsTakenAndKeptInTheFile()
        {
            var db = new DxfDatabase("AC1032");
            var definition = new DxfAttributeDefinition { Height = 2.5 };
            definition.Tag = "a b";
            db.ModelSpace.AppendEntity(definition);
            definition.Tag = "PART NO";

            DxfDatabase read = DxfDatabase.Parse(db.ToText());
            Assert.Equal("PART NO", read.ModelSpace.OfType<DxfAttributeDefinition>().Single().Tag);
        }

        [Fact]
        public void ATagOfTheConstructorsWithASpace_IsTaken()
        {
            var definition = new DxfAttributeDefinition(
                new GeoPoint3(0.0, 0.0, 0.0),
                "v",
                "a b",
                "p",
                (DxfTextStyleTableRecord)null
            );
            Assert.Equal("a b", definition.Tag);
        }

        [Theory]
        [InlineData("")]
        [InlineData("a\nb")]
        public void AnEmptyTagAndOneOfTwoLines_AreStillRefused(string tag)
        {
            var definition = new DxfAttributeDefinition();
            definition.Tag = "T";
            Assert.ThrowsAny<System.ArgumentException>(() => definition.Tag = tag);
        }
    }
}
