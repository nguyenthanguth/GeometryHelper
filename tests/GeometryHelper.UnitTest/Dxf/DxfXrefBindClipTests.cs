using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The clip of an INSERT (XCLIP: a SPATIAL filter in ACAD_FILTER of its extension dictionary) goes with the INSERT when a
    /// drawing is bound, inserted or its entities copied into another drawing, as AutoCAD 2021's deep clone copies the
    /// extension dictionary with the objects it owns.
    /// </summary>
    public class DxfXrefBindClipTests
    {
        private static readonly GeoPoint2[] Square =
        {
            new GeoPoint2(0, 0),
            new GeoPoint2(50, 0),
            new GeoPoint2(50, 50),
            new GeoPoint2(0, 50),
        };

        /// <summary>A drawing with the block TB (a line) and one INSERT of it in model space clipped to a square of 50.</summary>
        private static DxfDatabase Clipped(out DxfBlockReference insert)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "TB" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 100, 0)));
            insert = new DxfBlockReference(new GeoPoint3(10, 20, 0), block);
            db.ModelSpace.AppendEntity(insert);
            insert.ClipTo(Square, GeoTransform3.Identity);
            return db;
        }

        private static void AssertClipped(DxfBlockReference insert, DxfBlockReference original)
        {
            Assert.NotNull(insert.SpatialFilter);
            Assert.Equal(original.ClipOutline.Count, insert.ClipOutline.Count);

            for (int i = 0; i < insert.ClipOutline.Count; i++)
            {
                Assert.Equal(original.ClipOutline[i].X, insert.ClipOutline[i].X, 6);
                Assert.Equal(original.ClipOutline[i].Y, insert.ClipOutline[i].Y, 6);
            }
        }

        [Fact]
        public void ABoundExternalReference_KeepsTheClipOfAnInsertInsideIt()
        {
            DxfDatabase referenced = Clipped(out DxfBlockReference original);
            var host = new DxfDatabase("AC1032");
            DxfBlockTableRecord x = host.AttachXref("x.dxf", "x");
            host.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, x));

            host.BindXref(x, referenced, false);

            DxfBlockReference bound = x.OfType<DxfBlockReference>().Single();
            AssertClipped(bound, original);
        }

        [Fact]
        public void AnInsertedExternalReference_KeepsTheClipOfAnInsertInsideIt()
        {
            DxfDatabase referenced = Clipped(out DxfBlockReference original);
            var host = new DxfDatabase("AC1032");
            DxfBlockTableRecord x = host.AttachXref("x.dxf", "x");
            host.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, x));

            host.BindXref(x, referenced, true);

            AssertClipped(x.OfType<DxfBlockReference>().Single(), original);
        }

        [Fact]
        public void ABoundExternalReference_KeepsTheClipOfAnInsertInABlockOfIt()
        {
            var referenced = new DxfDatabase("AC1032");
            var line = new DxfBlockTableRecord { Name = "TB" };
            var inner = new DxfBlockTableRecord { Name = "IN" };
            referenced.BlockTable.Add(line);
            referenced.BlockTable.Add(inner);
            line.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 100, 0)));
            var inside = new DxfBlockReference(new GeoPoint3(10, 20, 0), line);
            inner.AppendEntity(inside);
            inside.ClipTo(Square, GeoTransform3.Identity);
            referenced.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, inner));
            var host = new DxfDatabase("AC1032");
            DxfBlockTableRecord x = host.AttachXref("x.dxf", "x");
            host.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, x));

            host.BindXref(x, referenced, false);

            DxfBlockTableRecord merged = host.BlockTable["x$0$IN"];
            AssertClipped(merged.OfType<DxfBlockReference>().Single(), inside);
        }

        [Fact]
        public void ADrawingInserted_KeepsTheClipOfAnInsertInItsModelSpace()
        {
            DxfDatabase source = Clipped(out DxfBlockReference original);
            var host = new DxfDatabase("AC1032");

            DxfBlockTableRecord block = host.Insert("IN", source, true);

            AssertClipped(block.OfType<DxfBlockReference>().Single(), original);
        }

        [Fact]
        public void AnInsertCopiedIntoAnotherDrawing_KeepsItsClip()
        {
            DxfDatabase source = Clipped(out DxfBlockReference original);
            var other = new DxfDatabase("AC1032");

            DxfBlockReference copy = (DxfBlockReference)
                source.WblockCloneObjects(new DxfEntity[] { original }, other.ModelSpace).Single();

            AssertClipped(copy, original);
        }

        [Fact]
        public void AUserRecordInTheExtensionDictionary_GoesWithTheCopyOfItsInsert()
        {
            DxfDatabase source = Clipped(out DxfBlockReference original);
            var note = new DxfXrecord();
            note.Append(new[] { new DxfTypedValue(1, "checked"), new DxfTypedValue(70, "7") });
            original.ExtensionDictionary.SetAt("GH_NOTE", note);
            var other = new DxfDatabase("AC1032");

            DxfBlockReference copy = (DxfBlockReference)
                source.WblockCloneObjects(new DxfEntity[] { original }, other.ModelSpace).Single();

            AssertClipped(copy, original);
            var kept = Assert.IsType<DxfXrecord>(copy.ExtensionDictionary.GetAt("GH_NOTE"));
            Assert.Equal(new[] { "checked", "7" }, kept.Data.Select(d => d.Value).ToArray());
            Assert.IsType<DxfXrecord>(original.ExtensionDictionary.GetAt("GH_NOTE"));
        }

        [Fact]
        public void ATextWithAFieldAndAUserRecord_KeepsBothInTheCopy()
        {
            var source = new DxfDatabase("AC1032");
            var text = new DxfDBText
            {
                TextString = "x",
                Position = new GeoPoint3(0, 0, 0),
                Height = 2.5,
            };
            source.ModelSpace.AppendEntity(text);
            text.SetField(new DxfField("By %<" + (char)92 + "AcVar Login>%", true));
            var note = new DxfXrecord();
            note.Append(new[] { new DxfTypedValue(1, "checked") });
            text.ExtensionDictionary.SetAt("GH_NOTE", note);
            var other = new DxfDatabase("AC1032");

            var copy = (DxfDBText)source.WblockCloneObjects(new DxfEntity[] { text }, other.ModelSpace).Single();

            Assert.NotNull(copy.GetField());
            Assert.Equal(
                new[] { "checked" },
                Assert.IsType<DxfXrecord>(copy.ExtensionDictionary.GetAt("GH_NOTE")).Data.Select(d => d.Value).ToArray()
            );
        }

        [Fact]
        public void ABoundExternalReference_SavedAndRead_StillClipsTheInsertInsideIt()
        {
            DxfDatabase referenced = Clipped(out DxfBlockReference original);
            var host = new DxfDatabase("AC1032");
            DxfBlockTableRecord x = host.AttachXref("x.dxf", "x");
            host.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, x));
            host.BindXref(x, referenced, false);

            DxfDatabase read = DxfDatabase.Parse(host.ToText());

            AssertClipped(read.BlockTable["x"].OfType<DxfBlockReference>().Single(), original);
        }

        [Fact]
        public void ADrawingInsertedMoved_KeepsTheClipOfItsInsertWhereItIsMoved()
        {
            DxfDatabase source = Clipped(out DxfBlockReference original);
            var host = new DxfDatabase("AC1032");

            host.Insert(GeoTransform3.Translation(new GeoVector3(1000, 0, 0)), source, true);

            DxfBlockReference moved = host.ModelSpace.OfType<DxfBlockReference>().Single();
            Assert.NotNull(moved.SpatialFilter);
            GeoPoint3 was = original.ClipPointInWorld(original.SpatialFilter, original.ClipOutline[0]);
            GeoPoint3 now = moved.ClipPointInWorld(moved.SpatialFilter, moved.ClipOutline[0]);
            Assert.Equal(was.X + 1000, now.X, 6);
            Assert.Equal(was.Y, now.Y, 6);
        }

        [Fact]
        public void AnInsertWithNoExtensionDictionary_IsCopiedWithNone()
        {
            var source = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0));
            source.ModelSpace.AppendEntity(line);
            var other = new DxfDatabase("AC1032");

            DxfEntity copy = source.WblockCloneObjects(new DxfEntity[] { line }, other.ModelSpace).Single();

            Assert.Null(copy.ExtensionDictionary);
        }

        [Fact]
        public void AnInsertCopiedWithinTheDrawing_KeepsItsClip()
        {
            DxfDatabase source = Clipped(out DxfBlockReference original);

            DxfBlockReference copy = (DxfBlockReference)
                source.WblockCloneObjects(new DxfEntity[] { original }, source.ModelSpace).Single();

            AssertClipped(copy, original);
            Assert.NotEqual(original.SpatialFilter.Handle, copy.SpatialFilter.Handle);
            Assert.NotEqual(original.ExtensionDictionary.Handle, copy.ExtensionDictionary.Handle);
        }
    }
}
