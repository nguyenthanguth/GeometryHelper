using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The layouts of a damaged DWG that are lost, made anew, so that model space and each block of paper space has one: the
    /// classes lost, a LAYOUT broken, the dictionary of the layouts broken.
    /// </summary>
    public class DwgReaderRecoverLayoutTests
    {
        // A line in model space, one in the paper space of Layout1 and one in that of the layout Sheet.
        private static DxfDatabase Sheets()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            db.PaperSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(20, 0, 0)));
            var sheet = new DxfLayout { LayoutName = "Sheet" };
            sheet.AddToLayoutDictionary(db, null);
            sheet.BlockTableRecord.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(30, 0, 0)));
            return db;
        }

        private static DxfDatabase Recover(byte[] file, out DxfRepairReport report) =>
            DwgReader.Recover(new MemoryStream(file, false), out report);

        private static void Break(byte[] file, string handle)
        {
            ulong number = Convert.ToUInt64(handle, 16);
            long at = DwgContainer.Read(file).ObjectMap.First(entry => entry.Key == number).Value;
            file[at + 6] ^= 0x5A;
        }

        // Each block of a space has one layout, the layouts in the order Model and then the sheets, their lines in them.
        private static void HasItsLayouts(DxfDatabase db, params string[] names)
        {
            Assert.Equal(names, db.Layouts.Select(layout => layout.LayoutName).ToArray());
            var lengths = db
                .Layouts.Select(layout => layout.BlockTableRecord.OfType<DxfLine>().Single().EndPoint.X)
                .ToArray();
            Assert.Equal(new[] { 10.0, 20.0, 30.0 }, lengths);
            Assert.Equal(new[] { 0, 1, 2 }, db.Layouts.Select(layout => layout.TabOrder).ToArray());
            Assert.Equal(
                db.Layouts.Count,
                db.Layouts.Select(layout => layout.BlockTableRecord.Handle).Distinct().Count()
            );
        }

        private static void ComesThroughSaving(DxfDatabase db, params string[] names)
        {
            var dxf = new MemoryStream();
            db.Save(dxf);
            HasItsLayouts(DxfDatabase.Open(new MemoryStream(dxf.ToArray())), names);
            HasItsLayouts(DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, "AC1032"))), names);
        }

        [Fact]
        public void TheClassesLost_TheLayoutsAreMadeAnew()
        {
            byte[] file = DwgWriter.ToDwg(Sheets(), "AC1015");

            // The second locator of the file header places the classes.
            int place = (int)BitConverter.ToUInt32(file, 0x19 + 9 + 1);
            int size = (int)BitConverter.ToUInt32(file, 0x19 + 9 + 5);
            Array.Clear(file, place, size);

            DxfDatabase db = Recover(file, out DxfRepairReport report);

            HasItsLayouts(db, "Model", "Layout1", "Layout2");
            Assert.Contains(report.Repairs, repair =>
                repair.Kind == DxfRepairKind.Rebuilt && repair.Message.Contains("The layout Model")
            );
            ComesThroughSaving(db, "Model", "Layout1", "Layout2");
        }

        [Fact]
        public void TheClassesLost_TheViewportsOfTheSheetsAreNumberedStill()
        {
            DxfDatabase made = Sheets();
            made.PaperSpace.AppendEntity(
                new DxfViewport
                {
                    CenterPoint = new GeoPoint3(100, 70, 0),
                    Width = 160,
                    Height = 100,
                }
            );
            byte[] file = DwgWriter.ToDwg(made, "AC1015");
            int place = (int)BitConverter.ToUInt32(file, 0x19 + 9 + 1);
            Array.Clear(file, place, (int)BitConverter.ToUInt32(file, 0x19 + 9 + 5));

            DxfDatabase db = Recover(file, out _);

            // A viewport of no number has AutoCAD make one of its own on the sheet, and its AUDIT find an error in it.
            DxfViewport sound = DwgReader
                .Open(new MemoryStream(DwgWriter.ToDwg(made, "AC1015")))
                .PaperSpace.OfType<DxfViewport>()
                .Single();
            DxfViewport recovered = db.PaperSpace.OfType<DxfViewport>().Single();
            Assert.Equal(sound.Number, recovered.Number);
            Assert.Equal(1, recovered.Id);
        }

        [Theory]
        [InlineData("Layout1")]
        [InlineData("Sheet")]
        [InlineData("Model")]
        public void TheBlockRecordOfASpaceBroken_EachSheetKeepsItsOwnEntities_TheSpaceItsHandle(string layout)
        {
            byte[] file = DwgWriter.ToDwg(Sheets(), "AC1015");
            DxfDatabase sound = DwgReader.Open(new MemoryStream(file));
            string handle = sound.Layouts.Single(l => l.LayoutName == layout).BlockTableRecord.Handle;
            Break(file, handle);

            DxfDatabase db = Recover(file, out DxfRepairReport report);

            HasItsLayouts(db, "Model", "Layout1", "Sheet");
            Assert.Equal(handle, db.Layouts.Single(l => l.LayoutName == layout).BlockTableRecord.Handle);
            Assert.True(report.CountOf(DxfRepairKind.Rebuilt) > 0);
        }

        [Fact]
        public void OneLayoutBroken_ItIsMadeAnewUnderAFreeName_TheOthersKept()
        {
            byte[] file = DwgWriter.ToDwg(Sheets(), "AC1015");
            DxfDatabase sound = DwgReader.Open(new MemoryStream(file));
            Break(file, sound.Layouts.Single(layout => layout.LayoutName == "Sheet").Handle);

            DxfDatabase db = Recover(file, out DxfRepairReport report);

            HasItsLayouts(db, "Model", "Layout1", "Layout2");
            Assert.Single(report.Repairs, repair => repair.Message.StartsWith("The layout ", StringComparison.Ordinal));
            ComesThroughSaving(db, "Model", "Layout1", "Layout2");
        }

        [Fact]
        public void TheDictionaryOfTheLayoutsBroken_TheLayoutsThatStandAreListedAgain()
        {
            byte[] file = DwgWriter.ToDwg(Sheets(), "AC1015");
            DxfDatabase sound = DwgReader.Open(new MemoryStream(file));
            Break(file, sound.LayoutDictionary.Handle);

            DxfDatabase db = Recover(file, out DxfRepairReport report);

            HasItsLayouts(db, "Model", "Layout1", "Sheet");
            Assert.True(report.CountOf(DxfRepairKind.Rebuilt) > 0);
            ComesThroughSaving(db, "Model", "Layout1", "Sheet");
        }
    }
}
