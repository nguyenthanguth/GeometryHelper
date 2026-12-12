using GeometryHelper.Tests;
using Xunit;

namespace GeometryHelper.UnitTest.Common
{
    /// <summary>
    /// A type has one <c>summary</c> and at most one <c>remarks</c> in the XML documentation. A partial type that carried a <c>summary</c> on each of
    /// its files had several, and IntelliSense showed the first it met: <c>GeoLine2</c> read "Whether a segment touches
    /// another shape", which is the line of one of its files, and <c>DxfDatabase</c> had 19.
    /// </summary>
    public class TypeSummaryTests
    {
        [Fact]
        public void EveryTypeOfTheLibrary_HasOneSummary()
        {
            Assert.Empty(TypeSummaries.TypesWithSeveral("GeometryHelper.xml"));
        }

        [Fact]
        public void EveryTypeOfTheLibrary_HasAtMostOneRemarks()
        {
            Assert.Empty(TypeSummaries.TypesWithSeveralRemarks("GeometryHelper.xml"));
        }
    }
}
