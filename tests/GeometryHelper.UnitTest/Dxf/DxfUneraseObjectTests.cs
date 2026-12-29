using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An erased XRECORD or dictionary brought back, as AutoCAD 2021's <c>Erase(false)</c> brings one back within the
    /// transaction that erased it: under its name and with its handle, a dictionary empty.
    /// </summary>
    public class DxfUneraseObjectTests
    {
        private static DxfXrecord Record(string text) => new DxfXrecord { Data = new[] { new DxfTypedValue(1, text) } };

        private static DxfDatabase Saved(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return DxfDatabase.Open(new MemoryStream(stream.ToArray()));
        }

        private static string Text(DxfDBDictionary dictionary, string name) =>
            ((DxfXrecord)dictionary.GetAt(name)).Data.Single().Value;

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void AnErasedRecord_ComesBackUnderItsName(bool saved, bool opened)
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("K", Record("one"));

            if (opened)
            {
                db = Saved(db);
            }

            var record = (DxfXrecord)db.NamedObjectsDictionary.GetAt("K");
            string handle = record.Handle;
            record.Erase();
            Assert.True(record.IsErased);
            Assert.False(db.NamedObjectsDictionary.Contains("K"));

            if (saved)
            {
                Assert.False(Saved(db).NamedObjectsDictionary.Contains("K"));
            }

            Assert.Null(db.UneraseRefusal(record));
            db.UneraseObjects(new DxfDBObject[] { record });

            Assert.False(record.IsErased);
            Assert.Equal(handle, record.Handle);
            Assert.Same(record, db.NamedObjectsDictionary.GetAt("K"));
            Assert.Equal("one", Text(Saved(db).NamedObjectsDictionary, "K"));

            // Written, erased and brought back once more.
            record.Data = new[] { new DxfTypedValue(1, "two") };
            record.Erase();
            Assert.False(Saved(db).NamedObjectsDictionary.Contains("K"));
            db.UneraseObjects(new DxfDBObject[] { record });
            Assert.Equal("two", Text(Saved(db).NamedObjectsDictionary, "K"));
        }

        // Probed in AutoCAD 2021: a dictionary erased and brought back has no entry, those erased with it stay erased.
        [Fact]
        public void AnErasedDictionary_ComesBackEmpty_AsAutoCad()
        {
            var db = new DxfDatabase("AC1032");
            var dictionary = new DxfDBDictionary();
            db.NamedObjectsDictionary.SetAt("D", dictionary);
            dictionary.SetAt("A", Record("a"));
            dictionary.SetAt("B", Record("b"));
            var a = (DxfXrecord)dictionary.GetAt("A");
            var b = (DxfXrecord)dictionary.GetAt("B");
            string handle = dictionary.Handle;
            a.Erase();
            db.NamedObjectsDictionary.Remove("D");
            Assert.True(b.IsErased);
            Assert.Contains("erased", db.UneraseRefusal(a));
            Assert.Contains("by itself", db.UneraseRefusal(b));

            db.UneraseObjects(new DxfDBObject[] { dictionary });

            Assert.Equal(handle, db.NamedObjectsDictionary.GetAt("D").Handle);
            Assert.Empty(dictionary);
            Assert.True(a.IsErased);
            Assert.True(b.IsErased);

            // The one erased by itself before can still be brought back.
            db.UneraseObjects(new DxfDBObject[] { a });
            var read = (DxfDBDictionary)Saved(db).NamedObjectsDictionary.GetAt("D");
            Assert.Equal("a", Text(read, "A"));
            Assert.False(read.Contains("B"));
        }

        // Saved, the extension dictionary goes with the erased object; brought back, it is written again, what it held and what
        // that held with it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AnObjectWithAnExtensionDictionary_ComesBackWithIt_AfterASave(bool dictionary)
        {
            var db = new DxfDatabase("AC1032");

            if (dictionary)
            {
                db.NamedObjectsDictionary.SetAt("K", new DxfDBDictionary());
            }
            else
            {
                db.NamedObjectsDictionary.SetAt("K", Record("one"));
            }

            DxfDBObject value = db.NamedObjectsDictionary.GetAt("K");
            value.CreateExtensionDictionary();
            value.ExtensionDictionary.SetAt("X", Record("inner"));
            value.ExtensionDictionary.GetAt("X").CreateExtensionDictionary();
            value.ExtensionDictionary.GetAt("X").ExtensionDictionary.SetAt("Y", Record("deep"));
            string handle = value.ExtensionDictionary.Handle;

            if (value is DxfXrecord record)
            {
                record.Erase();
            }
            else
            {
                db.NamedObjectsDictionary.Remove("K");
            }

            Assert.False(Saved(db).NamedObjectsDictionary.Contains("K"));
            Assert.Null(db.UneraseRefusal(value));
            db.UneraseObjects(new[] { value });

            DxfDatabase read = Saved(db);
            Assert.Equal(0, read.Audit(false).Count);
            DxfDBObject back = read.NamedObjectsDictionary.GetAt("K");
            Assert.Equal(handle, back.ExtensionDictionary.Handle);
            Assert.Equal("inner", Text(back.ExtensionDictionary, "X"));
            Assert.Equal("deep", Text(back.ExtensionDictionary.GetAt("X").ExtensionDictionary, "Y"));
            Assert.Equal(handle, value.ExtensionDictionary.Handle);
        }

        // An extension dictionary that holds what is neither a dictionary nor an XRECORD is not written again, and the object is
        // refused after a save.
        [Fact]
        public void AnExtensionDictionaryOfOtherObjects_IsNotKept_AndSaysSo()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("K", Record("one"));
            var record = (DxfXrecord)db.NamedObjectsDictionary.GetAt("K");
            record.CreateExtensionDictionary();
            record.ExtensionDictionary.SetAt("G", new DxfGroup("g", true));
            record.Erase();
            Assert.Null(db.UneraseRefusal(record));
            Saved(db);

            Assert.Contains("extension dictionary", db.UneraseRefusal(record));
        }

        [Fact]
        public void WhatCannotComeBack_IsRefused_AndNothingDoes()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("K", Record("old"));
            db.NamedObjectsDictionary.SetAt("L", Record("other"));
            var old = (DxfXrecord)db.NamedObjectsDictionary.GetAt("K");
            var other = (DxfXrecord)db.NamedObjectsDictionary.GetAt("L");
            Assert.Contains("not erased", db.UneraseRefusal(old));
            old.Erase();
            other.Erase();
            db.NamedObjectsDictionary.SetAt("K", Record("new"));

            Assert.Contains("taken", db.UneraseRefusal(old));
            Assert.Throws<ArgumentException>(() => db.UneraseObjects(new DxfDBObject[] { other, old }));
            Assert.True(other.IsErased);
            Assert.Equal("new", Text(db.NamedObjectsDictionary, "K"));
            Assert.Throws<ArgumentException>(() => db.UneraseObjects(new DxfDBObject[] { other, other }));

            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.Erase();

            // Entities and objects by one call.
            db.UneraseObjects(new DxfDBObject[] { line, other });
            Assert.False(line.IsErased);
            Assert.Equal("other", Text(Saved(db).NamedObjectsDictionary, "L"));
        }
    }
}
