using System.Diagnostics;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The handle and the look of an ATTRIB, kept until its record is written: each read walked the record, 350 to 1,000 ns a
    /// time.
    /// </summary>
    public class DxfAttributeHandleSpeedTests
    {
        private static DxfAttributeReference[] Attributes(out DxfDatabase db)
        {
            db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);

            for (int i = 0; i < 3; i++)
            {
                block.AppendEntity(
                    new DxfAttributeDefinition(
                        new GeoPoint3(0, i * 3, 0),
                        "v",
                        "T" + i,
                        "",
                        db.TextStyleTable["Standard"]
                    )
                );
            }

            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);

            foreach (DxfAttributeDefinition definition in block.OfType<DxfAttributeDefinition>())
            {
                var attribute = new DxfAttributeReference();
                attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
                insert.AttributeCollection.AppendAttribute(attribute);
            }

            return insert.AttributeCollection.OfType<DxfAttributeReference>().ToArray();
        }

        [Fact]
        public void ThreeHundredThousandReadsOfAHandle_TakeAWalkOfTheRecordOnce()
        {
            DxfAttributeReference[] attributes = Attributes(out _);
            string[] handles = attributes.Select(a => a.Handle).ToArray();
            var watch = Stopwatch.StartNew();

            for (int i = 0; i < 300000; i++)
            {
                Assert.NotNull(attributes[i % 3].Handle);
            }

            Assert.True(watch.ElapsedMilliseconds < 60, watch.ElapsedMilliseconds + " ms");

            // Written, the look is read anew and the handle stays.
            attributes[1].ColorIndex = 3;
            Assert.Equal(3, attributes[1].ColorIndex);
            attributes[1].ColorIndex = 5;
            Assert.Equal(5, attributes[1].ColorIndex);
            attributes[1].TextString = "changed";
            Assert.Equal(handles, attributes.Select(a => a.Handle));
        }
    }
}
