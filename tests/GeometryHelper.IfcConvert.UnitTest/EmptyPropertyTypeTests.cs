using Xunit;

namespace GeometryHelper.IfcConvert.UnitTest
{
    /// <summary>
    /// A property with no value has no value type to read, so <c>IfcPropertyValue.TypeName</c> is what an IFC4 property
    /// template says it should be, and empty where nothing says, not the class name <c>IfcPropertySingleValue</c>.
    /// </summary>
    [Collection("IfcEngine")]
    public class EmptyPropertyTypeTests
    {
        private const string Beam = "0000000000000000000002";

        private static string Model(string template) =>
            IfcTestFile.CommonHeader()
            + @"
#24=IFCLOCALPLACEMENT($,#8);
#25=IFCBEAM('"
            + Beam
            + @"',$,'Beam',$,$,#24,$,$,$);
#30=IFCPROPERTYSINGLEVALUE('Span',$,$,$);
#31=IFCPROPERTYSINGLEVALUE('Grade',$,$,$);
#32=IFCPROPERTYSINGLEVALUE('Filled',$,IFCLABEL('x'),$);
#33=IFCPROPERTYSET('0000000000000000000020',$,'Pset_Custom',$,(#30,#31,#32));
#34=IFCRELDEFINESBYPROPERTIES('0000000000000000000021',$,$,$,(#25),#33);
"
            + template;

        private static string Template(string spanType) =>
            @"
#40=IFCSIMPLEPROPERTYTEMPLATE('0000000000000000000030',$,'Span',$,.P_SINGLEVALUE.,'"
            + spanType
            + @"',$,$,$,$,$,.READWRITE.);
#41=IFCSIMPLEPROPERTYTEMPLATE('0000000000000000000031',$,'Filled',$,.P_SINGLEVALUE.,'IfcBoolean',$,$,$,$,$,.READWRITE.);
#42=IFCPROPERTYSETTEMPLATE('0000000000000000000032',$,'Pset_Custom',$,.PSET_OCCURRENCEDRIVEN.,'IfcBeam',(#40,#41));
#43=IFCRELDEFINESBYTEMPLATE('0000000000000000000033',$,$,$,(#33),#42);
";

        [Fact]
        public void WithoutATemplate_TheTypeOfAnEmptyValueIsEmpty_NotTheClassName()
        {
            IfcTestFile.Run(Model(string.Empty), cache =>
            {
                var span = cache.GetProperty(Beam, "Pset_Custom", "Span");

                Assert.Null(span.Value);
                Assert.Empty(span.TypeName);
            });
        }

        [Fact]
        public void ATemplateThatListsTheProperty_GivesItsValueType_AsTheSchemaSpellsIt()
        {
            IfcTestFile.Run(Model(Template("IFCLENGTHMEASURE")), cache =>
            {
                Assert.Equal("IfcLengthMeasure", cache.GetProperty(Beam, "Pset_Custom", "Span").TypeName);

                // The template lists no 'Grade'.
                Assert.Empty(cache.GetProperty(Beam, "Pset_Custom", "Grade").TypeName);
            });
        }

        [Fact]
        public void ATemplateNamingATypeTheSchemaDoesNotKnow_GivesNone()
        {
            IfcTestFile.Run(Model(Template("IfcNoSuchMeasure")), cache =>
                Assert.Empty(cache.GetProperty(Beam, "Pset_Custom", "Span").TypeName)
            );
        }

        [Fact]
        public void AValueThatIsThere_KeepsItsOwnType()
        {
            IfcTestFile.Run(Model(Template("IfcBoolean")), cache =>
                Assert.Equal("IfcLabel", cache.GetProperty(Beam, "Pset_Custom", "Filled").TypeName)
            );
        }
    }
}
