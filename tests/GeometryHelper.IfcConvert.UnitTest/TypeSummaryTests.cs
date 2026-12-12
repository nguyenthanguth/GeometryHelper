using GeometryHelper.Tests;
using Xunit;

namespace GeometryHelper.IfcConvert.UnitTest
{
    /// <summary>
    /// A type has one <c>summary</c> in the XML documentation, as in the core library.
    /// </summary>
    public class TypeSummaryTests
    {
        [Fact]
        public void EveryTypeOfTheIfcLibrary_HasOneSummary()
        {
            Assert.Empty(TypeSummaries.TypesWithSeveral("GeometryHelper.IfcConvert.xml"));
        }
    }
}
