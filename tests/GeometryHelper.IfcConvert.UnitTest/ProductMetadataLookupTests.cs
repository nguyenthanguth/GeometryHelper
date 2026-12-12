using System.Linq;
using System.Text;
using GeometryHelper.IfcConvert.Models;
using Xunit;

namespace GeometryHelper.IfcConvert.UnitTest
{
    /// <summary>
    /// <c>GetProductMetadata</c> answers the products asked for by GlobalId, the records <c>GetProductCatalog</c> gives,
    /// without listing the whole model.
    /// </summary>
    [Collection("IfcEngine")]
    public class ProductMetadataLookupTests
    {
        private static string Id(int n) => "0000000000000000" + n.ToString("D6");

        // A beam, a column and a wall, with a tag on the beam and none on the others.
        private static readonly string Model =
            IfcTestFile.CommonHeader()
            + @"
#24=IFCLOCALPLACEMENT($,#8);
#25=IFCBEAM('"
            + Id(1)
            + @"',$,'B1',$,$,#24,$,'T-1',$);
#26=IFCCOLUMN('"
            + Id(2)
            + @"',$,'C1',$,$,#24,$,$,$);
#27=IFCWALL('"
            + Id(3)
            + @"',$,'W1',$,$,#24,$,$,$);
";

        [Fact]
        public void TheIdsAskedFor_AreAnsweredInTheOrderGiven_WithTheRecordsOfTheCatalog()
        {
            IfcTestFile.Run(Model, cache =>
            {
                var found = cache.GetProductMetadata(new[] { Id(3), Id(1) });

                Assert.Equal(new[] { Id(3), Id(1) }, found.Select(m => m.GlobalId));
                IfcProductMetadata beam = found[1];
                Assert.Equal("B1", beam.Name);
                Assert.Equal("IfcBeam", beam.IfcType);
                Assert.Equal("T-1", beam.Tag);

                IfcProductMetadata inCatalog = cache.GetProductCatalog().Single(m => m.GlobalId == Id(1));
                Assert.Equal(inCatalog.ToString(), beam.ToString());
                Assert.Equal(inCatalog.Tag, beam.Tag);
            });
        }

        [Fact]
        public void AnIdTheFileDoesNotHold_ABlankOne_AndARepeat_AreLeftOut()
        {
            IfcTestFile.Run(Model, cache =>
            {
                var found = cache.GetProductMetadata(new[] { Id(2), "no-such-product", null, " ", Id(2), Id(1) });

                Assert.Equal(new[] { Id(2), Id(1) }, found.Select(m => m.GlobalId));
            });
        }

        [Fact]
        public void NoIds_GiveAnEmptyList()
        {
            IfcTestFile.Run(Model, cache =>
            {
                Assert.Empty(cache.GetProductMetadata((System.Collections.Generic.IEnumerable<string>)null));
                Assert.Empty(cache.GetProductMetadata(new string[0]));
            });
        }

        [Fact]
        public void OneId_GivesItsRecord_AndAnUnknownOneNull()
        {
            IfcTestFile.Run(Model, cache =>
            {
                Assert.Equal("C1", cache.GetProductMetadata(Id(2)).Name);
                Assert.Null(cache.GetProductMetadata("no-such-product"));
                Assert.Null(cache.GetProductMetadata((string)null));
            });
        }

        [Fact]
        public void ThirtyOutOfAThousandProducts_AreFoundWithoutTheCatalog()
        {
            var data = new StringBuilder(IfcTestFile.CommonHeader()).AppendLine("#24=IFCLOCALPLACEMENT($,#8);");
            for (int i = 0; i < 1000; i++)
            {
                data.AppendLine($"#{100 + i}=IFCBEAM('{Id(i)}',$,'Beam {i}',$,$,#24,$,$,$);");
            }

            IfcTestFile.Run(data.ToString(), cache =>
            {
                string[] wanted = Enumerable.Range(0, 30).Select(i => Id(i * 33)).ToArray();

                var found = cache.GetProductMetadata(wanted);

                Assert.Equal(wanted, found.Select(m => m.GlobalId));
                Assert.Equal("Beam 33", found[1].Name);
            });
        }
    }
}
