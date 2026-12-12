using GeometryHelper.Tests;
using Xunit;

namespace GeometryHelper.TeklaConvert.UnitTest
{
    /// <summary>
    /// A type has one <c>summary</c> in the XML documentation, as in the core library.
    /// </summary>
    public class TypeSummaryTests
    {
        [Fact]
        public void EveryTypeOfTheTeklaLibrary_HasOneSummary()
        {
            Assert.Empty(TypeSummaries.TypesWithSeveral("GeometryHelper.TeklaConvert.xml"));
        }
    }
}
