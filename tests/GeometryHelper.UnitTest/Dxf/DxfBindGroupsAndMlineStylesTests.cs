using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The groups a reference bound or a drawing inserted as a block brings, and the styles of multilines that differ from the
    /// drawing's of their names, as AutoCAD 2021 brings them (-XREF Bind, -INSERT, Database.Insert, WblockCloneObjects).
    /// </summary>
    public class DxfBindGroupsAndMlineStylesTests
    {
        private static DxfDatabase Blank() => new DxfDatabase("AC1032");

        private static DxfMlineStyleSettings Style(double half, short colour = 256, string description = "")
        {
            var settings = new DxfMlineStyleSettings { Description = description };
            settings.Elements.Clear();
            DxfColor color = DxfColor.FromColorIndex(DxfColorMethod.ByAci, colour);
            settings.Elements.Add(new DxfMlineStyleElement(half, color, "BYLAYER"));
            settings.Elements.Add(new DxfMlineStyleElement(-half, DxfColor.ByLayer, "BYLAYER"));
            return settings;
        }

        private static void Mline(DxfDatabase db, DxfMlineStyle style, double y)
        {
            var builder = new DxfMlineBuilder(style);
            builder.Points.Add(new GeoPoint3(0.0, y, 0.0));
            builder.Points.Add(new GeoPoint3(10.0, y, 0.0));
            db.ModelSpace.AppendEntity(builder.Build());
        }

        private static string[] Styles(DxfDatabase db) =>
            db
                .MLStyleDictionary.Select(e => e.Key.ToUpperInvariant())
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();

        // The style name (2) and the name of the style pointed at (340) of each MLINE.
        private static string[] MlineStyleNames(DxfDatabase db, IEnumerable<DxfEntity> entities) =>
            entities
                .OfType<DxfUnknownEntity>()
                .Where(e => e.DxfName == "MLINE")
                .Select(e => new DxfMlineBuilder(e).Style.Name)
                .ToArray();

        // The referenced drawing: an MLINE of ST1 (0.5 each side) and one of ONLYREF (2 each side), three lines of a group
        // named G1 and a line of an anonymous group.
        private static DxfDatabase Referenced()
        {
            DxfDatabase db = Blank();
            Mline(db, db.AddMlineStyle("ST1", Style(0.5, description: "from ref")), 0.0);
            Mline(db, db.AddMlineStyle("ONLYREF", Style(2.0, description: "only in ref")), 5.0);
            var named = new List<DxfEntity>();

            for (int i = 0; i < 3; i++)
            {
                var line = new DxfLine(new GeoPoint3(0.0, 10.0 + i, 0.0), new GeoPoint3(10.0, 10.0 + i, 0.0));
                db.ModelSpace.AppendEntity(line);
                named.Add(line);
            }

            var alone = new DxfLine(new GeoPoint3(0.0, 20.0, 0.0), new GeoPoint3(10.0, 20.0, 0.0));
            db.ModelSpace.AppendEntity(alone);
            var loose = new DxfGroup("anon", true);
            loose.SetAnonymous();
            db.GroupDictionary.SetAt("*", loose);
            loose.Append(alone);
            var group = new DxfGroup("first group", false);
            db.GroupDictionary.SetAt("G1", group);
            group.Append(named);
            return db;
        }

        private static DxfDatabase Host()
        {
            DxfDatabase db = Blank();
            db.AddMlineStyle("ST1", Style(0.25, description: "of host"));
            return db;
        }

        private static DxfGroup[] Groups(DxfDatabase db) => db.GroupDictionary.Select(e => (DxfGroup)e.Value).ToArray();

        private static void GroupsOfTheReferenceCame(DxfDatabase db, DxfBlockTableRecord block)
        {
            DxfGroup[] groups = Groups(db);
            Assert.Equal(2, groups.Length);
            Assert.All(groups, g => Assert.True(g.IsAnonymous));
            DxfGroup named = Assert.Single(groups, g => g.Description == "first group");
            Assert.False(named.Selectable);
            Assert.Equal(3, named.NumEntities);
            Assert.Equal(1, Assert.Single(groups, g => g.Description == "anon").NumEntities);
            Assert.All(groups.SelectMany(g => g.GetAllEntityIds()), e => Assert.Equal(block.Name, e.BlockName));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void BindingAReference_BringsItsGroups_AsAnonymousGroupsOfTheBlock(bool insertBind)
        {
            DxfDatabase host = Host();
            DxfBlockTableRecord block = host.AttachXref("ref.dxf", "ref");
            host.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, block));

            host.BindXref(block, Referenced(), insertBind);

            GroupsOfTheReferenceCame(host, block);
            DxfDatabase read = DxfDatabase.Parse(host.ToText());
            GroupsOfTheReferenceCame(read, read.BlockTable["ref"]);
        }

        [Fact]
        public void InsertingADrawingAsABlock_BringsItsGroups_AsAnonymousGroupsOfTheBlock()
        {
            DxfDatabase host = Host();

            DxfBlockTableRecord block = host.Insert("ref", Referenced(), true);

            GroupsOfTheReferenceCame(host, block);
        }

        [Fact]
        public void CloningAnEntity_WritesNoEntryForAnObjectItsDrawingDoesNotHold()
        {
            // The entry names a handle no object stands at, as a DWG read holds vlax-ldata, of a class the library does not read.
            var drawing = new DxfDatabase("AC1032");
            var line = new DxfLine(GeoPoint3.Origin, new GeoPoint3(1, 0, 0));
            drawing.ModelSpace.AppendEntity(line);
            line.CreateExtensionDictionary();
            var held = new DxfDBDictionary { TreatElementsAsHard = true };
            line.ExtensionDictionary.SetAt("key", held);
            string text = drawing.ToText();
            int entry = text.IndexOf("\n  3\nkey\n", StringComparison.Ordinal);
            int handle = text.IndexOf(held.Handle, entry, StringComparison.Ordinal);
            text = text.Substring(0, handle) + "FFFF0" + text.Substring(handle + held.Handle.Length);
            var source = DxfDatabase.Parse(text);
            var host = new DxfDatabase("AC1032");

            source.WblockCloneObjects(source.ModelSpace.ToList(), host.ModelSpace);

            Assert.DoesNotContain("\n  3\nkey\n", host.ToText());
        }

        [Fact]
        public void BindingAReference_UnderItsName_KeepsTheStylesOfBoth()
        {
            DxfDatabase host = Host();
            DxfBlockTableRecord block = host.AttachXref("ref.dxf", "ref");

            host.BindXref(block, Referenced(), false);

            Assert.Contains("REF$0$ST1", Styles(host));
            Assert.Equal(new[] { "REF$0$ST1", "REF$0$ONLYREF" }, MlineStyleNames(host, block));
        }

        [Theory]
        [InlineData("insertBind")]
        [InlineData("insert")]
        [InlineData("block")]
        [InlineData("wblock")]
        public void AStyleThatDiffers_ComesUnderItsNameAndANumber(string way)
        {
            DxfDatabase host = Host();
            // ST11 is taken, whatever it draws; ONLYREF differs by its description alone, which is not compared.
            host.AddMlineStyle("ST11", Style(0.25, description: "of host 11"));
            host.AddMlineStyle("ONLYREF", Style(2.0, description: "other words"));
            DxfDatabase source = Referenced();

            IEnumerable<DxfEntity> placed = Bring(host, source, way);

            Assert.Equal(new[] { "ONLYREF", "ST1", "ST11", "ST12" }, Styles(host));
            Assert.Equal(new[] { "ST12", "ONLYREF" }, MlineStyleNames(host, placed));
            var brought = (DxfMlineStyle)host.MLStyleDictionary.GetAt("ST12");
            Assert.Equal("ST12", brought.Name);
            Assert.Equal("from ref", brought.Description);
            Assert.Equal(0.5, brought.Elements[0].Offset, 12);
            DxfDatabase read = DxfDatabase.Parse(host.ToText());
            Assert.Equal(Styles(host), Styles(read));
        }

        private static IEnumerable<DxfEntity> Bring(DxfDatabase host, DxfDatabase source, string way)
        {
            switch (way)
            {
                case "insertBind":
                    DxfBlockTableRecord bound = host.AttachXref("ref.dxf", "ref");
                    host.BindXref(bound, source, true);
                    return bound;
                case "insert":
                    host.Insert(GeoTransform3.Identity, source, true);
                    return host.ModelSpace;
                case "block":
                    return host.Insert("ref", source, true);
                default:
                    return source.WblockCloneObjects(source.ModelSpace.ToList(), host.ModelSpace);
            }
        }

        [Fact]
        public void AStyleBroughtAgain_ComesUnderTheNextNumber()
        {
            DxfDatabase host = Host();

            host.Insert(GeoTransform3.Identity, Referenced(), true);
            host.Insert(GeoTransform3.Identity, Referenced(), true);

            Assert.Equal(new[] { "ONLYREF", "ST1", "ST11", "ST12" }, Styles(host));
            Assert.Equal(new[] { "ST11", "ONLYREF", "ST12", "ONLYREF" }, MlineStyleNames(host, host.ModelSpace));
        }

        [Fact]
        public void TwoMlinesOfOneStyle_DrawByOneCopyOfIt()
        {
            DxfDatabase host = Host();
            DxfDatabase source = Blank();
            DxfMlineStyle style = source.AddMlineStyle("ST1", Style(0.5));
            Mline(source, style, 0.0);
            Mline(source, style, 5.0);

            source.WblockCloneObjects(source.ModelSpace.ToList(), host.ModelSpace);

            Assert.Equal(new[] { "ST1", "ST11" }, Styles(host));
            Assert.Equal(new[] { "ST11", "ST11" }, MlineStyleNames(host, host.ModelSpace));
        }

        // AutoCAD 2021: the source draws A1 first and then A, the host has an A that differs, and each has an UNUSED.
        private static (DxfDatabase host, DxfDatabase source) Clashing()
        {
            DxfDatabase source = Blank();
            Mline(source, source.AddMlineStyle("A1", Style(1.0, 2)), 5.0);
            Mline(source, source.AddMlineStyle("A", Style(1.0, 1)), 0.0);
            source.AddMlineStyle("UNUSED", Style(1.0, 3));
            DxfDatabase host = Blank();
            host.AddMlineStyle("A", Style(1.0));
            host.AddMlineStyle("UNUSED", Style(1.0));
            return (host, source);
        }

        [Fact]
        public void Insert_BringsEveryStyleInTheOrderOfTheirNames_UsedOrNot()
        {
            (DxfDatabase host, DxfDatabase source) = Clashing();

            host.Insert(GeoTransform3.Identity, source, true);

            // A comes first, as A1; the source's own A1 then differs from that and comes as A11.
            Assert.Equal(new[] { "A", "A1", "A11", "UNUSED", "UNUSED1" }, Styles(host));
            Assert.Equal(new[] { "A11", "A1" }, MlineStyleNames(host, host.ModelSpace));
        }

        [Fact]
        public void WblockCloneObjects_BringsTheStylesAsTheEntitiesNameThem()
        {
            (DxfDatabase host, DxfDatabase source) = Clashing();

            source.WblockCloneObjects(source.ModelSpace.ToList(), host.ModelSpace);

            Assert.Equal(new[] { "A", "A1", "A2", "UNUSED" }, Styles(host));
            Assert.Equal(new[] { "A1", "A2" }, MlineStyleNames(host, host.ModelSpace));
        }

        [Theory]
        [InlineData("insert", "STANDARD")]
        [InlineData("block", "STANDARD")]
        [InlineData("insertBind", "STANDARD1")]
        [InlineData("wblock", "STANDARD1")]
        public void AStandardThatDiffers_IsKeptByInsert_AndRenamedByACopyOrABind(string way, string expected)
        {
            DxfDatabase host = Host();
            DxfDatabase source = Blank();
            host.AddMlineStyle("STANDARD", Style(0.5));
            DxfMlineStyleSettings settings = Style(0.5);
            settings.ShowMiters = true;
            DxfMlineStyle standard = source.AddMlineStyle("STANDARD", settings);
            Mline(source, standard, 0.0);

            IEnumerable<DxfEntity> placed = Bring(host, source, way);

            Assert.Equal(new[] { expected }, MlineStyleNames(host, placed));
        }

        [Theory]
        [InlineData("colour")]
        [InlineData("linetype")]
        [InlineData("miters")]
        [InlineData("fill")]
        [InlineData("angle")]
        [InlineData("offset")]
        public void EachThingAStyleDraws_MakesItDiffer(string what)
        {
            DxfDatabase host = Blank();
            host.AddMlineStyle("S", Style(1.0));
            DxfDatabase source = Blank();
            DxfMlineStyleSettings settings = Style(
                what == "offset" ? 1.5 : 1.0,
                what == "colour" ? (short)1 : (short)256
            );

            if (what == "linetype")
            {
                settings.Elements[1] = new DxfMlineStyleElement(-1.0, DxfColor.ByLayer, "Continuous");
            }

            settings.ShowMiters = what == "miters";
            settings.FillColor = what == "fill" ? DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3) : DxfColor.ByLayer;
            settings.StartAngle = what == "angle" ? Math.PI / 4.0 : Math.PI / 2.0;
            Mline(source, source.AddMlineStyle("S", settings), 0.0);

            source.WblockCloneObjects(source.ModelSpace.ToList(), host.ModelSpace);

            Assert.Equal(new[] { "S1" }, MlineStyleNames(host, host.ModelSpace));
        }
    }
}
