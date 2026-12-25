using System.IO;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The RGB of <c>$CECOLOR</c>, which a DXF does not hold, stays through a state of an undo list: the bytes of
    /// <c>SaveState</c>, with <c>UnreadState</c> beside them.
    /// </summary>
    public class DxfCurrentColorStateTests
    {
        // A state as an undo list keeps one, and the drawing read back from it in the place of the one shown.
        private static (byte[] Bytes, object Unread) State(DxfDatabase db)
        {
            using (var saved = new MemoryStream())
            {
                db.SaveState(saved);
                return (saved.ToArray(), db.UnreadState);
            }
        }

        private static DxfDatabase Back((byte[] Bytes, object Unread) state, DxfDatabase shown)
        {
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(state.Bytes));
            read.CarryUnread(shown);
            read.UnreadState = state.Unread;
            return read;
        }

        [Fact]
        public void ATrueColourChangedAndUndone_IsItsOwnRgbAgain()
        {
            var db = new DxfDatabase("AC1032") { CurrentColor = DxfColor.FromRgb(10, 20, 30) };
            var state = State(db);
            db.CurrentColor = DxfColor.FromRgb(1, 2, 3);

            Assert.Equal(DxfColor.FromRgb(10, 20, 30), Back(state, db).CurrentColor);
        }

        [Fact]
        public void AnIndexChangedToATrueColourAndUndone_IsTheIndexAgain()
        {
            var db = new DxfDatabase("AC1032") { CurrentColor = DxfColor.OfIndex(3) };
            var state = State(db);
            db.CurrentColor = DxfColor.FromRgb(1, 2, 3);

            Assert.Equal(DxfColor.OfIndex(3), Back(state, db).CurrentColor);
        }

        // As where the drawing is read again in the middle of an edit, with no state of its own to go back to.
        [Fact]
        public void TheDrawingReadAgain_KeepsTheTrueColour()
        {
            var db = new DxfDatabase("AC1032") { CurrentColor = DxfColor.FromRgb(10, 20, 30) };
            DxfDatabase read = DxfDatabase.Open(new MemoryStream(State(db).Bytes));
            read.CarryUnread(db);

            Assert.Equal(DxfColor.FromRgb(10, 20, 30), read.CurrentColor);
        }

        [Fact]
        public void TheVariableSetByItsName_HasNoRgbOfTheOneBefore()
        {
            var db = new DxfDatabase("AC1032") { CurrentColor = DxfColor.FromRgb(10, 20, 30) };
            db.SetHeader("$CECOLOR", new DxfTypedValue(62, "3"));

            Assert.Equal(DxfColor.OfIndex(3), db.CurrentColor);
        }
    }
}
