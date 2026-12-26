using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An attribute of several lines of an INSERT exploded out of a mirrored one stays readable, as AutoCAD 2021's EXPLODE
    /// keeps it: its MTEXT turned over about its point, its attachment with it.
    /// </summary>
    public class DxfExplodeMirroredLinesAttributeTests
    {
        private static readonly Tolerance Tol = new Tolerance(1E-9, 1E-9);

        // A block A of an attribute of two lines at (1, 2), its MTEXT held at (1, 4), placed in a block B, B placed in model space with the factors.
        private static DxfAttributeReference Exploded(double x, double y)
        {
            var db = new DxfDatabase("AC1032");
            var a = new DxfBlockTableRecord { Name = "A" };
            db.BlockTable.Add(a);
            var definition = new DxfAttributeDefinition
            {
                Tag = "T",
                TextString = "v",
                Height = 2,
                Position = new GeoPoint3(1, 2, 0),
            };
            a.AppendEntity(definition);
            definition.IsMTextAttributeDefinition = true;
            DxfMText words = definition.MTextAttributeDefinition;
            words.Contents = "Ag\\PBBB";
            definition.MTextAttributeDefinition = words;

            var b = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(b);
            var inner = new DxfBlockReference(new GeoPoint3(0, 0, 0), a);
            b.AppendEntity(inner);
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(definition, inner.BlockTransform);
            inner.AttributeCollection.AppendAttribute(attribute);

            var top = new DxfBlockReference(new GeoPoint3(0, 0, 0), b);
            db.ModelSpace.AppendEntity(top);
            top.ScaleFactors = new GeoVector3(x, y, 1);
            var piece = (DxfBlockReference)top.Explode().Single();
            db.ModelSpace.AppendEntity(piece);
            return piece.AttributeCollection.Single();
        }

        [Theory]
        [InlineData(-1, 1, -1, 4, DxfAttachmentPoint.TopRight, DxfTextHorizontalMode.TextRight)]
        [InlineData(1, -1, 1, -4, DxfAttachmentPoint.BottomLeft, DxfTextHorizontalMode.TextLeft)]
        public void ItReadsAlongTheXAxisFromItsPointWithItsAttachmentTurnedOver(
            double x,
            double y,
            double atX,
            double atY,
            DxfAttachmentPoint attachment,
            DxfTextHorizontalMode horizontal
        )
        {
            DxfAttributeReference attribute = Exploded(x, y);
            DxfMText words = attribute.MTextAttribute;

            Assert.True(words.Location.IsEqualTo(new GeoPoint3(atX, atY, 0), Tol), words.Location.ToString());
            Assert.True(
                words.Direction.IsEqualTo(new GeoVector3(1, 0, 0), new Tolerance(1E-9, 1E-9)),
                words.Direction.ToString()
            );
            Assert.True(words.Normal.IsEqualTo(new GeoVector3(0, 0, 1), Tol), words.Normal.ToString());
            Assert.Equal(attachment, words.Attachment);
            Assert.Equal(horizontal, attribute.HorizontalMode);
        }
    }
}
