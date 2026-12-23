using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>A leader whose note was erased: <see cref="DxfLeader.Annotation"/> reads none, and setting none takes the handle out.</summary>
    public class DxfLeaderErasedNoteTests
    {
        [Fact]
        public void SettingNoAnnotation_AfterTheNoteWasErased_TakesTheHandleOut()
        {
            var database = new DxfDatabase("AC1032");
            var note = new DxfMText
            {
                Contents = "Note",
                Location = new GeoPoint3(5, 5, 0),
                TextHeight = 2.5,
            };
            database.ModelSpace.AppendEntity(note);
            var leader = new DxfLeader();
            leader.AppendVertex(GeoPoint3.Origin);
            leader.AppendVertex(new GeoPoint3(5, 5, 0));
            database.ModelSpace.AppendEntity(leader);
            leader.Annotation = note;
            string handle = note.Handle;
            note.Erase();

            leader.Annotation = null;

            Assert.Equal(DxfAnnotationType.NoAnnotation, leader.AnnoType);
            string written = database.ToText();
            int at = written.IndexOf("\nLEADER\n", System.StringComparison.Ordinal);
            string record = written.Substring(
                at,
                written.IndexOf("\n  0\n", at + 8, System.StringComparison.Ordinal) - at
            );
            Assert.DoesNotContain("340\n" + handle + "\n", record);
        }
    }
}
