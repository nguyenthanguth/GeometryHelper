using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Whether a drawing holds an attribute of several lines, asked before each step of an undo list: the records as read are
    /// looked into once and remembered, and what is remembered must follow every change.
    /// </summary>
    public class DxfEmbeddedMTextRememberedTests
    {
        private static DxfMText Lines() =>
            new DxfMText
            {
                Contents = "M20\\Pgrade 8.8",
                Location = new GeoPoint3(0, -1, 0),
                TextHeight = 0.5,
            };

        private static DxfAttributeDefinition Mark(DxfDatabase db) =>
            db.BlockTable["BOLT"].OfType<DxfAttributeDefinition>().Single();

        private static bool Holds(DxfDatabase db) => db.File.HasEmbeddedMTextAttribute();

        [Fact]
        public void AnAttributeOfSeveralLinesAddedTakenOutErasedAndBroughtBack_IsSaidAtOnce()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            Assert.False(Holds(db));

            Mark(db).MTextAttributeDefinition = Lines();
            Assert.True(Holds(db));

            Mark(db).IsMTextAttributeDefinition = false;
            Assert.False(Holds(db));

            Mark(db).MTextAttributeDefinition = Lines();
            DxfAttributeDefinition mark = Mark(db);
            mark.Erase();
            Assert.False(Holds(db));

            db.UneraseObjects(new DxfEntity[] { mark });
            Assert.True(Holds(db));
        }

        [Fact]
        public void OneOfTheRecordsAsRead_IsNoLongerSaidOnceChangedOrErased_AndIsAgainWhenBroughtBack()
        {
            DxfDatabase made = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            Mark(made).MTextAttributeDefinition = Lines();
            string text = made.ToText();

            DxfDatabase db = DxfDatabase.Parse(text);
            Assert.True(Holds(db));
            Mark(db).IsMTextAttributeDefinition = false;
            Assert.False(Holds(db));

            db = DxfDatabase.Parse(text);
            Assert.True(Holds(db));
            DxfAttributeDefinition mark = Mark(db);
            mark.Erase();
            Assert.False(Holds(db));
            db.UneraseObjects(new DxfEntity[] { mark });
            Assert.True(Holds(db));

            // A record put before it, and one of the same block taken on as a copy.
            db = DxfDatabase.Parse(text);
            Assert.True(Holds(db));
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)));
            db.BlockTable["BOLT"].AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)));
            Assert.True(Holds(db));
        }

        [Fact]
        public void ACopyAppended_AndACopyOfTheDrawing_AreSaidToo()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            Mark(db).MTextAttributeDefinition = Lines();
            DxfDatabase other = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            Assert.False(Holds(other));

            other.ModelSpace.AppendEntity((DxfAttributeDefinition)Mark(db).Clone());

            Assert.True(Holds(other));
            Assert.True(Holds(DxfDatabase.Parse(other.ToText())));
        }
    }
}
