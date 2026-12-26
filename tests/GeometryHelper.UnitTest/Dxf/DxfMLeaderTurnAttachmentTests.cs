using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The leaders of a MULTILEADER turned to meet its words from the other sides, where AutoCAD 2021 puts them: words 10 wide
    /// and 2 high with their top left corner at the origin, a landing gap of 0.5 and a dogleg of 4.
    /// </summary>
    public class DxfMLeaderTurnAttachmentTests
    {
        private static DxfMLeader Leader(double arrowX, double arrowY)
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            db.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());
            var leader = new DxfMLeader();
            db.ModelSpace.AppendEntity(leader);
            leader.LandingGap = 0.5;
            leader.DoglegLength = 4.0;
            leader.EnableDogleg = true;
            leader.SetTextAttachmentType(
                DxfTextAttachmentType.AttachmentMiddleOfTop,
                DxfLeaderDirectionType.LeftLeader
            );
            leader.SetTextAttachmentType(
                DxfTextAttachmentType.AttachmentMiddleOfTop,
                DxfLeaderDirectionType.RightLeader
            );
            leader.MText = new DxfMText
            {
                Contents = "ABC",
                TextHeight = 2.0,
                Location = new GeoPoint3(0.0, 0.0, 0.0),
            };
            leader.AddLeaderLine(new GeoPoint3(arrowX, arrowY, 0.0));
            return leader;
        }

        // The number of the first group of a code after a marker of the context data.
        private static double Number(DxfEntity entity, string marker, int code)
        {
            List<DxfTypedValue> groups = entity.Item.File.TailOf(entity.Item, 0);
            int start = groups.FindIndex(g => g.Value.Trim() == marker);
            string value = groups.Skip(start + 1).First(g => g.TypeCode == code).Value;
            return double.Parse(value.Trim(), CultureInfo.InvariantCulture);
        }

        private static void At(DxfEntity entity, string marker, int code, double x, double y)
        {
            Assert.Equal(x, Number(entity, marker, code), 9);
            Assert.Equal(y, Number(entity, marker, code + 10), 9);
        }

        [Fact]
        public void From_below_the_leader_ends_under_the_words_and_they_are_held_on_their_left()
        {
            DxfMLeader leader = Leader(-30.0, -20.0);

            leader.TurnTextAttachment(DxfTextAttachmentDirection.AttachmentVertical, 10.0, 2.0);

            Assert.Equal(1.0, Number(leader, "LEADER{", 271));
            At(leader, "LEADER{", 10, 5.0, -2.5);
            At(leader, "LEADER{", 11, 1.0, 0.0);
            At(leader, "CONTEXT_DATA{", 10, 5.0, -2.5);
            At(leader, "CONTEXT_DATA{", 12, 0.0, 0.0);
            Assert.Equal(0.0, Number(leader, "CONTEXT_DATA{", 176));
        }

        [Fact]
        public void From_above_the_leader_ends_over_the_words_and_they_are_held_on_their_right()
        {
            DxfMLeader leader = Leader(40.0, 30.0);

            leader.TurnTextAttachment(DxfTextAttachmentDirection.AttachmentVertical, 10.0, 2.0);

            At(leader, "LEADER{", 10, 5.0, 0.5);
            At(leader, "LEADER{", 11, -1.0, 0.0);
            At(leader, "CONTEXT_DATA{", 10, 5.0, -2.5);
            At(leader, "CONTEXT_DATA{", 12, 10.0, 0.0);
            Assert.Equal(2.0, Number(leader, "CONTEXT_DATA{", 176));
            Assert.Equal(3.0, Number(leader, "CONTEXT_DATA{", 171));
        }

        [Fact]
        public void Turned_back_the_base_stays_beside_the_left_of_the_words_though_the_leader_stands_on_their_right()
        {
            DxfMLeader leader = Leader(40.0, 30.0);
            leader.TurnTextAttachment(DxfTextAttachmentDirection.AttachmentVertical, 10.0, 2.0);

            leader.TurnTextAttachment(DxfTextAttachmentDirection.AttachmentHorizontal, 10.0, 2.0);

            Assert.Equal(0.0, Number(leader, "LEADER{", 271));
            At(leader, "LEADER{", 10, 14.5, -1.0);
            At(leader, "LEADER{", 11, -1.0, 0.0);
            At(leader, "CONTEXT_DATA{", 10, -0.5, -1.0);
            At(leader, "CONTEXT_DATA{", 12, 10.0, 0.0);
            Assert.Equal(2.0, Number(leader, "CONTEXT_DATA{", 176));
        }
    }
}
