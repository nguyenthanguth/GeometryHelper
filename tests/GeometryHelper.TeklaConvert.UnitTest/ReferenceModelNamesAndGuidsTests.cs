using System;
using System.Collections.Generic;
using GeometryHelper.TeklaConvert;
using Tekla.Structures.Model;
using Xunit;

namespace GeometryHelper.TeklaConvert.UnitTest
{
    /// <summary>
    /// The parts of <see cref="ReferenceModelConvert.GetDisplayFileName"/> and
    /// <see cref="ReferenceModelObjectConvert.GetIfcGuids"/> that need no running Tekla: the name taken from the path,
    /// and the answers of Tekla put back at the objects they belong to.
    /// </summary>
    public class ReferenceModelNamesAndGuidsTests
    {
        [Theory]
        [InlineData(@".\IFC\B5F_steel_BF.ifc", "B5F_steel_BF.ifc")]
        [InlineData(@"D:\Tekla\Models\New model\IFC\steel_BF - Copy.ifc", "steel_BF - Copy.ifc")]
        [InlineData("out.ifc", "out.ifc")]
        [InlineData(@"  .\IFC\out.ifc  ", "out.ifc")]
        public void TheDisplayFileName_IsTheFileNameOfTheFileTheUserAdded(string filename, string expected)
        {
            Assert.Equal(expected, ReferenceModelConvert.ToDisplayFileName(filename));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(@".\IFC\")]
        public void NoFileName_GivesNoDisplayName(string filename)
        {
            Assert.Null(ReferenceModelConvert.ToDisplayFileName(filename));
        }

        [Fact]
        public void GetDisplayFileName_OfNoReferenceModel_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => ((ReferenceModel)null).GetDisplayFileName());
        }

        [Fact]
        public void TheAnswersOfTekla_AreCleanedAndPutAtThePositionsOfTheObjectsAskedAbout()
        {
            // Objects 0 and 3 were not asked about (null ones), and the third has no GlobalId.
            string[] guids = new string[5];

            bool placed = ReferenceModelObjectConvert.PlaceGuids(
                new[] { " 2OK7YqI$92Uh_3Uv8dnYh8 ", "", "0abc" },
                new[] { 1, 2, 4 },
                guids
            );

            Assert.True(placed);
            Assert.Equal(new[] { null, "2OK7YqI$92Uh_3Uv8dnYh8", null, null, "0abc" }, guids);
        }

        [Theory]
        [InlineData(1, 2)]
        [InlineData(3, 2)]
        [InlineData(0, 2)]
        public void ANumberOfAnswersThatIsNotTheNumberAsked_PlacesNothing_AndSaysSoForTheCallerToAskOneByOne(
            int answers,
            int asked
        )
        {
            var values = new List<string>();
            for (int i = 0; i < answers; i++)
            {
                values.Add("guid" + i);
            }

            var positions = new List<int>();
            for (int i = 0; i < asked; i++)
            {
                positions.Add(i);
            }

            string[] guids = new string[asked];

            Assert.False(ReferenceModelObjectConvert.PlaceGuids(values, positions, guids));
            Assert.False(ReferenceModelObjectConvert.PlaceGuids(null, positions, guids));
            Assert.All(guids, guid => Assert.Null(guid));
        }

        [Theory]
        [InlineData("  abc  ", "abc")]
        [InlineData("abc", "abc")]
        [InlineData("", null)]
        [InlineData("   ", null)]
        [InlineData(null, null)]
        public void AGuidIsTrimmed_AndABlankOneIsNone(string value, string expected)
        {
            Assert.Equal(expected, ReferenceModelObjectConvert.CleanGuid(value));
        }

        [Fact]
        public void GetIfcGuids_OfNoCollection_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => ((IEnumerable<ReferenceModelObject>)null).GetIfcGuids());
        }

        [Fact]
        public void GetIfcGuids_OfNoObjects_OrOfNullObjects_AsksNothingOfTekla()
        {
            Assert.Empty(new ReferenceModelObject[0].GetIfcGuids());
            Assert.Equal(new string[] { null, null }, new ReferenceModelObject[] { null, null }.GetIfcGuids());
        }
    }
}
