using GeometryHelper.IfcConvert.Core;
using Xunit;

namespace GeometryHelper.IfcConvert.UnitTest
{
    /// <summary>
    /// <see cref="IfcConvertOptions.TeklaDefault"/> is what <c>GeometryHelper.TeklaConvert</c> reads <c>null</c> options
    /// as: the parts of an assembly kept, openings uncut, and nothing else different from a new instance.
    /// </summary>
    public class TeklaDefaultOptionsTests
    {
        [Fact]
        public void TeklaDefault_KeepsAggregatedPartsAndLeavesOpeningsUncut()
        {
            IfcConvertOptions options = IfcConvertOptions.TeklaDefault;

            Assert.True(options.IncludeAggregatedParts);
            Assert.False(options.ApplyVoids);
        }

        [Fact]
        public void TeklaDefault_DiffersFromANewInstanceInAggregatedPartsAlone()
        {
            IfcConvertOptions tekla = IfcConvertOptions.TeklaDefault;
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
        public void TeklaDefault_IsANewInstanceEachTime()
        {
            IfcConvertOptions first = IfcConvertOptions.TeklaDefault;
            first.ApplyVoids = true;
            first.SkipNames.Add("Bolt assembly");

            IfcConvertOptions second = IfcConvertOptions.TeklaDefault;

            Assert.NotSame(first, second);
            Assert.False(second.ApplyVoids);
            Assert.Empty(second.SkipNames);
        }
    }
}
