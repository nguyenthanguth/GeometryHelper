using System;
using System.Linq;
using GeometryHelper.Dxf;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A layout that takes the block of another, so that a program that takes out the layout holding <c>*Paper_Space</c> can
    /// give that block to the layout that follows and leave the follower its own handle, as AutoCAD 2021 does: with Layout1
    /// deleted from a drawing of Layout1 (handle 59) and Layout2 (handle 5E), Layout2 listed with the block
    /// <c>*Paper_Space</c> and its handle 5E (probed in accoreconsole with the layout dictionary).
    /// </summary>
    public class DxfLayoutTakesBlockTests
    {
        [Fact]
        public void ALayoutThatTakesTheBlockOfAnother_KeepsItsOwnHandle_AndIsTheOneTheBlockNames()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfObjectsEzdxfDrawings.R2018);
            DxfLayout layout1 = db.Layouts.Single(l => l.LayoutName == "Layout1");
            DxfLayout sheetA = db.Layouts.Single(l => l.LayoutName == "Sheet A");
            string handle = sheetA.Handle;
            string layout1Handle = layout1.Handle;
            string paperHandle = db.PaperSpace.Handle;
            string viewport = layout1.Initialize().Handle;

            Assert.Equal("*Paper_Space", layout1.BlockTableRecord.Name);
            Assert.NotEqual("*Paper_Space", sheetA.BlockTableRecord.Name);

            sheetA.TakeBlockOf(layout1);

            // Sheet A has the block *Paper_Space and the viewport Layout1 last had active; its handle and its name are its own.
            Assert.Equal(handle, sheetA.Handle);
            Assert.Equal("Sheet A", sheetA.LayoutName);
            Assert.Equal(paperHandle, sheetA.BlockTableRecord.Handle);
            Assert.Equal("*Paper_Space", sheetA.BlockTableRecord.Name);
            string saved = db.ToText();
            Assert.Contains("\n331\n" + viewport + "\n", Records(saved).Single(r => HandleOf(r) == handle));
            Assert.Contains(
                "  2\n*Paper_Space\n340\n" + handle + "\n",
                Records(saved).Single(r => HandleOf(r) == paperHandle),
                StringComparison.Ordinal
            );

            // Layout1 taken out and the block *Paper_Space0 Sheet A left, the drawing reads back with Sheet A only, on its handle.
            DxfBlockTableRecord left = db.BlockTable["*Paper_Space0"];
            db.LayoutDictionary.Remove("Layout1");
            left.Remove();

            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            DxfLayout read = again.Layouts.Single(l => l.LayoutName != "Model");
            Assert.Equal("Sheet A", read.LayoutName);
            Assert.Equal(handle, read.Handle);
            Assert.NotEqual(layout1Handle, read.Handle);
            Assert.Equal("*Paper_Space", read.BlockTableRecord.Name);
            Assert.Same(again.PaperSpace, read.BlockTableRecord);
        }

        [Fact]
        public void ALayoutThatTakesTheBlockOfAnotherThatHasNoActiveViewport_HasNoneEither()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfObjectsEzdxfDrawings.R2018);
            DxfLayout layout1 = db.Layouts.Single(l => l.LayoutName == "Layout1");
            DxfLayout sheetA = db.Layouts.Single(l => l.LayoutName == "Sheet A");

            Assert.Contains("\n331\n", Records(db.ToText()).Single(r => HandleOf(r) == sheetA.Handle));

            sheetA.TakeBlockOf(layout1);

            Assert.DoesNotContain("\n331\n", Records(db.ToText()).Single(r => HandleOf(r) == sheetA.Handle));
        }

        [Fact]
        public void ALayoutThatTakesABlock_RefusesModel_ItselfAndALayoutOfNoBlock()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfObjectsEzdxfDrawings.R2018);
            DxfLayout model = db.Layouts.Single(l => l.LayoutName == "Model");
            DxfLayout layout1 = db.Layouts.Single(l => l.LayoutName == "Layout1");

            Assert.Throws<ArgumentException>(() => layout1.TakeBlockOf(layout1));
            Assert.Throws<ArgumentException>(() => layout1.TakeBlockOf(model));
            Assert.Throws<ArgumentException>(() => model.TakeBlockOf(layout1));
            Assert.Throws<ArgumentNullException>(() => layout1.TakeBlockOf(null));
        }
    }
}
