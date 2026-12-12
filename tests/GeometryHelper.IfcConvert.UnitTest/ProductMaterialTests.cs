using System.Linq;
using GeometryHelper.IfcConvert.Models;
using Xunit;

namespace GeometryHelper.IfcConvert.UnitTest
{
    /// <summary>
    /// <c>GetMaterials</c> reads what <c>IfcRelAssociatesMaterial</c> gives a product: a material, a list, a layer set,
    /// a profile set or a constituent set, with the usages that point at them.
    /// </summary>
    [Collection("IfcEngine")]
    public class ProductMaterialTests
    {
        private const string Beam = "0000000000000000000002";

        // IFC4: a beam, the steel S355, and a profile HEA 200 (a rectangle stands in for the shape).
        private static string Ifc4(string associations) =>
            IfcTestFile.CommonHeader()
            + @"
#24=IFCLOCALPLACEMENT($,#8);
#25=IFCBEAM('"
            + Beam
            + @"',$,'Beam',$,$,#24,$,$,$);
#30=IFCMATERIAL('S355',$,'Steel');
#31=IFCMATERIAL('Paint',$,$);
#40=IFCRECTANGLEPROFILEDEF(.AREA.,'HEA 200',$,200.,100.);
"
            + associations;

        private static string Associate(string related, string material, string id = "0000000000000000000010") =>
            $"#90=IFCRELASSOCIATESMATERIAL('{id}',$,$,$,({related}),{material});\n";

        [Fact]
        public void APlainMaterial_GivesItsNameAndCategory()
        {
            IfcTestFile.Run(Ifc4(Associate("#25", "#30")), cache =>
            {
                IfcProductMaterial steel = Assert.Single(cache.GetMaterials(Beam));

                Assert.Equal("S355", steel.Name);
                Assert.Equal("Steel", steel.Category);
                Assert.Empty(steel.SetName);
                Assert.Empty(steel.PartName);
                Assert.Empty(steel.ProfileName);
            });
        }

        [Fact]
        public void AProfileSet_GivesTheProfileNameOfEachProfile_AlsoThroughItsUsage()
        {
            string profiles =
                "#41=IFCMATERIALPROFILE('Whole',$,#30,#40,$,$);\n"
                + "#42=IFCMATERIALPROFILESET('HEA200',$,(#41),$);\n"
                + "#43=IFCMATERIALPROFILESETUSAGE(#42,$,$);\n";

            foreach (string select in new[] { "#42", "#43" })
            {
                IfcTestFile.Run(Ifc4(profiles + Associate("#25", select)), cache =>
                {
                    IfcProductMaterial steel = Assert.Single(cache.GetMaterials(Beam));

                    Assert.Equal("S355", steel.Name);
                    Assert.Equal("HEA200", steel.SetName);
                    Assert.Equal("Whole", steel.PartName);
                    Assert.Equal("HEA 200", steel.ProfileName);
                });
            }
        }

        [Fact]
        public void ALayerSet_GivesOneMaterialForEachLayerThatHasOne_AlsoThroughItsUsage()
        {
            // The middle layer is an air gap: it has no material.
            string layers =
                "#41=IFCMATERIALLAYER(#30,12.,$,'Outer',$,$,$);\n"
                + "#42=IFCMATERIALLAYER($,50.,$,'Gap',$,$,$);\n"
                + "#43=IFCMATERIALLAYER(#31,100.,$,'Inner',$,$,$);\n"
                + "#44=IFCMATERIALLAYERSET((#41,#42,#43),'Wall build-up',$);\n"
                + "#45=IFCMATERIALLAYERSETUSAGE(#44,.AXIS2.,.POSITIVE.,0.,$);\n";

            foreach (string select in new[] { "#44", "#45" })
            {
                IfcTestFile.Run(Ifc4(layers + Associate("#25", select)), cache =>
                {
                    var materials = cache.GetMaterials(Beam);

                    Assert.Equal(new[] { "S355", "Paint" }, materials.Select(m => m.Name));
                    Assert.Equal(new[] { "Outer", "Inner" }, materials.Select(m => m.PartName));
                    Assert.All(materials, m => Assert.Equal("Wall build-up", m.SetName));
                    Assert.All(materials, m => Assert.Empty(m.ProfileName));
                });
            }
        }

        [Fact]
        public void AConstituentSet_GivesOneMaterialForEachConstituent()
        {
            string constituents =
                "#41=IFCMATERIALCONSTITUENT('Flange',$,#30,$,$);\n"
                + "#42=IFCMATERIALCONSTITUENT('Coating',$,#31,$,$);\n"
                + "#43=IFCMATERIALCONSTITUENTSET('Painted steel',$,(#41,#42));\n";

            IfcTestFile.Run(Ifc4(constituents + Associate("#25", "#43")), cache =>
            {
                var materials = cache.GetMaterials(Beam);

                Assert.Equal(new[] { "S355", "Paint" }, materials.Select(m => m.Name));
                Assert.Equal(new[] { "Flange", "Coating" }, materials.Select(m => m.PartName));
                Assert.All(materials, m => Assert.Equal("Painted steel", m.SetName));
            });
        }

        [Fact]
        public void AMaterialList_GivesItsMaterialsInOrder()
        {
            IfcTestFile.Run(Ifc4("#41=IFCMATERIALLIST((#31,#30));\n" + Associate("#25", "#41")), cache =>
                Assert.Equal(new[] { "Paint", "S355" }, cache.GetMaterials(Beam).Select(m => m.Name))
            );
        }

        [Fact]
        public void AnIfc2x3MaterialLayerSet_IsReadToo()
        {
            string model =
                IfcTestFile.CommonHeader()
                + @"
#24=IFCLOCALPLACEMENT($,#8);
#25=IFCBEAM('"
                + Beam
                + @"',$,'Beam',$,$,#24,$,$,$);
#30=IFCMATERIAL('Concrete');
#41=IFCMATERIALLAYER(#30,200.,$);
#44=IFCMATERIALLAYERSET((#41),'Slab');
#45=IFCMATERIALLAYERSETUSAGE(#44,.AXIS3.,.POSITIVE.,0.);
"
                + Associate("#25", "#45");

            IfcTestFile.Run(
                model,
                cache =>
                {
                    IfcProductMaterial concrete = Assert.Single(cache.GetMaterials(Beam));

                    Assert.Equal("Concrete", concrete.Name);
                    Assert.Empty(concrete.Category);
                    Assert.Equal("Slab", concrete.SetName);
                },
                "IFC2X3"
            );
        }

        [Fact]
        public void TheMaterialOfTheType_IsGivenOnlyWhereTheProductHasNoneOfItsOwn()
        {
            string type =
                "#50=IFCBEAMTYPE('0000000000000000000021',$,'BeamType',$,$,$,$,$,$,.BEAM.);\n"
                + "#51=IFCRELDEFINESBYTYPE('0000000000000000000022',$,$,$,(#25),#50);\n"
                + "#52=IFCRELASSOCIATESMATERIAL('0000000000000000000023',$,$,$,(#50),#30);\n";

            // No material of its own: the type's.
            IfcTestFile.Run(Ifc4(type), cache => Assert.Equal("S355", Assert.Single(cache.GetMaterials(Beam)).Name));

            // One of its own: only that.
            IfcTestFile.Run(Ifc4(type + Associate("#25", "#31")), cache =>
                Assert.Equal("Paint", Assert.Single(cache.GetMaterials(Beam)).Name)
            );
        }

        [Fact]
        public void NoMaterial_AnUnknownProduct_AndNoId_GiveAnEmptyList()
        {
            IfcTestFile.Run(Ifc4(string.Empty), cache =>
            {
                Assert.Empty(cache.GetMaterials(Beam));
                Assert.Empty(cache.GetMaterials("no-such-product"));
                Assert.Empty(cache.GetMaterials(null));
            });
        }
    }
}
