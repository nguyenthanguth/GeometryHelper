using GeometryHelper.IfcConvert.Core;
using Xunit;

namespace GeometryHelper.IfcConvert.UnitTest
{
    /// <summary>
    /// <see cref="IfcConvertOptions.CreateTeklaDefault"/> is what <c>GeometryHelper.TeklaConvert</c> reads <c>null</c> options
    /// as: the parts of an assembly kept, openings uncut, and nothing else different from a new instance.
    /// </summary>
    public class CreateTeklaDefaultTests
    {
        [Fact]
        public void CreateTeklaDefault_KeepsAggregatedPartsAndLeavesOpeningsUncut()
        {
            IfcConvertOptions options = IfcConvertOptions.CreateTeklaDefault();

            Assert.True(options.IncludeAggregatedParts);
            Assert.False(options.ApplyVoids);
        }

        [Fact]
        public void CreateTeklaDefault_DiffersFromANewInstanceInAggregatedPartsAlone()
        {
            IfcConvertOptions tekla = IfcConvertOptions.CreateTeklaDefault();
            IfcConvertOptions plain = new IfcConvertOptions();

            Assert.NotEqual(plain.IncludeAggregatedParts, tekla.IncludeAggregatedParts);

            tekla.IncludeAggregatedParts = plain.IncludeAggregatedParts;
            Assert.Equal(plain.GetCacheKey(), tekla.GetCacheKey());
            Assert.Equal(plain.IncludeNonPhysicalProducts, tekla.IncludeNonPhysicalProducts);
            Assert.Equal(plain.CoordinateSpace, tekla.CoordinateSpace);
            Assert.Equal(plain.TargetUnit, tekla.TargetUnit);
            Assert.Empty(tekla.SkipNames);
            Assert.Empty(tekla.OnlyNames);
        }

        [Fact]
        public void CreateTeklaDefault_IsANewInstanceEachTime()
        {
            IfcConvertOptions first = IfcConvertOptions.CreateTeklaDefault();
            first.ApplyVoids = true;
            first.SkipNames.Add("Bolt assembly");

            IfcConvertOptions second = IfcConvertOptions.CreateTeklaDefault();

            Assert.NotSame(first, second);
            Assert.False(second.ApplyVoids);
            Assert.Empty(second.SkipNames);
        }
    }
}
