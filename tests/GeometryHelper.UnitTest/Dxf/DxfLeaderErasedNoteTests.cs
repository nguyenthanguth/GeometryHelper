using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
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

        // A leader of two vertices to a note, its hook as AutoCAD 2021 gives one (probe of G55).
        private static DxfLeader Hooked(out DxfDatabase database, out DxfMText note)
        {
            database = new DxfDatabase("AC1032");
            note = new DxfMText
            {
                Contents = "note",
                Location = new GeoPoint3(20, 10, 0),
                TextHeight = 2.5,
            };
            database.ModelSpace.AppendEntity(note);
            var leader = new DxfLeader();
            leader.AppendVertex(GeoPoint3.Origin);
            leader.AppendVertex(new GeoPoint3(19.73, 10, 0));
            leader.AppendVertex(new GeoPoint3(19.91, 10, 0));
            database.ModelSpace.AppendEntity(leader);
            leader.Annotation = note;
            leader.SetMade(true, false, 2.5, 9.1666666666666661, new GeoVector3(1, 0, 0));
            return leader;
        }

        [Fact]
        public void NoAnnotationSet_TakesTheHookAndTheNotesSize_AsAutoCad2021Does()
        {
            DxfLeader leader = Hooked(out DxfDatabase database, out _);
            Assert.True(leader.HasHookLine);

            leader.Annotation = null;

            Assert.False(leader.HasHookLine);
            Assert.Equal(0, leader.AnnoHeight);
            Assert.Equal(0, leader.AnnoWidth);
            Assert.Equal(2, leader.NumVertices);
            Assert.Equal(new GeoPoint3(19.91, 10, 0), leader.VertexAt(1));
            string text = database.ToText().Replace("\r\n", "\n");
            string record = DxfModel.Records(text).Single(r => DxfModel.HandleOf(r) == leader.Handle);
            Assert.DoesNotContain(" 40\n", record, StringComparison.Ordinal);
            Assert.DoesNotContain(" 75\n     1\n", record, StringComparison.Ordinal);
        }

        [Fact]
        public void TheNoteErased_TakesItsSize_TheHookStays()
        {
            DxfLeader leader = Hooked(out _, out DxfMText note);

            note.Erase();

            Assert.True(leader.HasHookLine);
            Assert.Equal(0, leader.AnnoHeight);
            Assert.Equal(0, leader.AnnoWidth);
            Assert.Equal(3, leader.NumVertices);
        }
    }
}
