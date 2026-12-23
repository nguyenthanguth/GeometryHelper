using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Extended data of an application that the table of applications does not list: AutoCAD 2021 refuses such a file
    /// ("Invalid application name in 1001 group"), so the record is added when a drawing is saved, as AutoCAD's AUDIT does.
    /// </summary>
    public class DwgUnregisteredApplicationTests
    {
        private const string App = "MYAPP";

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1015")]
        public void SavedAsDwg_TheApplicationIsRegistered_AndItsDataKept(string version)
        {
            byte[] dwg = DwgWriter.ToDwg(Unregistered(), version);

            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg, false));

            AssertRegisteredWithItsData(read);
        }

        [Fact]
        public void SavedAsDxf_TheApplicationIsRegistered_AndTheDrawingStaysAsItWas()
        {
            DxfDatabase database = Unregistered();
            var saved = new MemoryStream();

            database.Save(saved);

            AssertRegisteredWithItsData(DxfDatabase.Open(new MemoryStream(saved.ToArray(), false)));
            Assert.False(Lists(database));
        }

        [Theory]
        [InlineData("AC1009")]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void SavedInAnotherVersion_TheApplicationIsRegistered(string version)
        {
            var saved = new MemoryStream();

            Unregistered().Save(saved, version);

            Assert.True(Lists(DxfDatabase.Open(new MemoryStream(saved.ToArray(), false))));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void AnInsertCopied_RegistersTheApplicationOfItsAttribute(string version)
        {
            DxfDatabase source = WithAttribute();
            DxfBlockReference insert = source.ModelSpace.OfType<DxfBlockReference>().Single();
            var target = new DxfDatabase(version);

            source.WblockCloneObjects(new List<DxfEntity> { insert }, target.ModelSpace);

            Assert.True(Lists(target));
        }

        [Fact]
        public void ADrawingOfR12ThatWasEdited_RegistersTheApplicationStill()
        {
            var saved = new MemoryStream();
            WithAttribute().Save(saved, "AC1009");
            DxfDatabase database = Without(DxfDatabase.Open(new MemoryStream(saved.ToArray(), false)));
            database.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            var again = new MemoryStream();

            database.Save(again);

            Assert.True(Lists(DxfDatabase.Open(new MemoryStream(again.ToArray(), false))));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnApplicationPurgedWithWhatNamedIt_DoesNotComeBack(bool savedBefore)
        {
            DxfDatabase database = DxfDatabase.Parse(WithAttribute().ToText());

            if (savedBefore)
            {
                database.Save(new MemoryStream());
            }

            database.ModelSpace.OfType<DxfBlockReference>().Single().Erase();
            database.File.RemoveTableRecord(
                database.File.TableItems("APPID").Single(item => NameOf(item) == App),
                "APPID"
            );
            var saved = new MemoryStream();

            database.Save(saved);

            Assert.False(Lists(DxfDatabase.Open(new MemoryStream(saved.ToArray(), false))));
        }

        [Fact]
        public void AnApplicationNotListed_WhoseDataWasErased_IsNotAdded()
        {
            DxfDatabase database = Unregistered();
            database.Save(new MemoryStream());
            database.ModelSpace.OfType<DxfBlockReference>().Single().Erase();
            var saved = new MemoryStream();

            database.Save(saved);

            Assert.False(Lists(DxfDatabase.Open(new MemoryStream(saved.ToArray(), false))));
        }

        // The name a record of a table gives.
        private static string NameOf(DxfItem record) =>
            record.Groups.First(group => group.TypeCode == 2).Value.ToString();

        // Whether the table of applications has a record of MYAPP; a file of R12 gives it no handle.
        private static bool Lists(DxfDatabase database)
        {
            DwgRecord table = DwgDrawing.Parse(database.ToText()).Table("APPID");
            return table.Records.Any(r => r.Body.Concat(r.Groups).Any(g => g.Key == 2 && g.Value == App));
        }

        private static void AssertRegisteredWithItsData(DxfDatabase database)
        {
            Assert.True(Lists(database));
            DxfAttributeReference attribute = database
                .ModelSpace.OfType<DxfBlockReference>()
                .Single()
                .AttributeCollection[0];
            Assert.Equal(new[] { App, "v" }, attribute.XData.Select(g => g.Value));
        }

        // An INSERT of a block with one attribute, whose ATTRIB alone has extended data of MYAPP.
        private static DxfDatabase WithAttribute()
        {
            var database = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "TAGGED" };
            database.BlockTable.Add(block);
            var definition = new DxfAttributeDefinition { Tag = "TG", TextString = "dv" };
            block.AppendEntity(definition);
            var insert = new DxfBlockReference(new GeoPoint3(30.0, 30.0, 0.0), block);
            database.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
            insert.AttributeCollection.AppendAttribute(attribute);
            attribute.XData = new[] { new DxfTypedValue(1001, App), new DxfTypedValue(1000, "v") };
            return database;
        }

        // The same drawing as a file whose table of applications does not list MYAPP.
        private static DxfDatabase Unregistered() => Without(WithAttribute());

        private static DxfDatabase Without(DxfDatabase from)
        {
            var lines = from.ToText().Replace("\r\n", "\n").Split('\n').ToList();
            int name = -1;

            for (int i = 0; i + 1 < lines.Count && name < 0; i += 2)
            {
                name = lines[i].Trim() == "2" && lines[i + 1] == App ? i : -1;
            }

            int start = name;

            while (!(lines[start].Trim() == "0" && lines[start + 1] == "APPID"))
            {
                start -= 2;
            }

            int end = name;

            while (lines[end].Trim() != "0")
            {
                end += 2;
            }

            lines.RemoveRange(start, end - start);
            DxfDatabase database = DxfDatabase.Parse(string.Join("\r\n", lines) + "\r\n");
            Assert.False(Lists(database));
            return database;
        }
    }
}
