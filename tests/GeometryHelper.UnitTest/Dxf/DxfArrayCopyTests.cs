using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using GeometryHelper.UnitTest.Dwg;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An associative array goes with its association when its INSERT is copied into another drawing, as AutoCAD 2021's
    /// Insert, WblockCloneObjects and BindXrefs bring it (measured in accoreconsole on a rectangular, a polar and a path
    /// array): the action, its body, its parameters and dependencies, listed in the network of the block it is copied into.
    /// The drawing built here holds the records the copy goes by, not the whole of an array of AutoCAD's.
    /// </summary>
    public class DxfArrayCopyTests
    {
        private sealed class Record
        {
            internal string Type;
            internal readonly List<KeyValuePair<int, string>> Groups = new List<KeyValuePair<int, string>>();

            internal string Handle => Value(5) ?? Value(105);

            // The 330 outside the braces of the reactors.
            internal string Owner
            {
                get
                {
                    bool braced = false;

                    foreach (KeyValuePair<int, string> group in Groups)
                    {
                        if (group.Key == 102)
                        {
                            braced = group.Value != "}";
                        }
                        else if (group.Key == 330 && !braced)
                        {
                            return group.Value;
                        }
                    }

                    return null;
                }
            }

            internal string Value(int code) => Groups.FirstOrDefault(g => g.Key == code).Value;

            internal List<string> Values(int code) => Groups.Where(g => g.Key == code).Select(g => g.Value).ToList();

            // The groups after a subclass marker.
            internal List<KeyValuePair<int, string>> After(string subclass) =>
                Groups.SkipWhile(g => g.Key != 100 || g.Value != subclass).Skip(1).ToList();
        }

        private static List<Record> Records(DxfDatabase db)
        {
            return Records(db.ToText());
        }

        private static List<Record> Records(string text)
        {
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            var records = new List<Record>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                int code = int.Parse(lines[i].Trim(), CultureInfo.InvariantCulture);
                string value = lines[i + 1].Trim();

                if (code == 0)
                {
                    records.Add(new Record { Type = value });
                }
                else
                {
                    records[records.Count - 1].Groups.Add(new KeyValuePair<int, string>(code, value));
                }
            }

            return records;
        }

        private static Record ByHandle(List<Record> records, string handle) => records.Single(r => r.Handle == handle);

        private static string Pairs(params object[] codesAndValues)
        {
            var text = new System.Text.StringBuilder();

            for (int i = 0; i < codesAndValues.Length; i += 2)
            {
                text.Append("  ").Append(codesAndValues[i]).Append('\n').Append(codesAndValues[i + 1]).Append('\n');
            }

            return text.ToString();
        }

        // Puts groups into a record of the text, after its handle.
        private static string Into(string text, string handle, string groups)
        {
            string at = "\n  5\n" + handle + "\n";
            int i = text.IndexOf(at, StringComparison.Ordinal);
            Assert.True(i >= 0, "No record " + handle);
            return text.Insert(i + at.Length, groups);
        }

        private static string Reactor(string handle) => Pairs(102, "{ACAD_REACTORS", 330, handle, 102, "}");

        private static string Dependency(string handle, string action, string on, int index, string order) =>
            Pairs(
                0,
                "ACDBASSOCDEPENDENCY",
                5,
                handle,
                330,
                action,
                100,
                "AcDbAssocDependency",
                90,
                2,
                90,
                0,
                290,
                1,
                290,
                1,
                290,
                1,
                290,
                1,
                90,
                order,
                330,
                on,
                290,
                0,
                330,
                0,
                330,
                0,
                360,
                0,
                90,
                index
            );

        /// <summary>
        /// A drawing with a line in the block *U, two INSERTs of it in a second *U block, the INSERT of that block at (0, 0)
        /// as an associative array, and a line (0, 0) to (60, 0) that is the path of a path array.
        /// </summary>
        private static DxfDatabase Array(
            bool path,
            string version = "AC1032",
            bool changedItem = false,
            bool inBlock = false
        )
        {
            var db = new DxfDatabase(version);
            var source = new DxfBlockTableRecord { Name = "*U" };
            db.BlockTable.Add(source);
            source.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)));
            var items = new DxfBlockTableRecord { Name = "*U" };
            db.BlockTable.Add(items);
            var first = new DxfBlockReference(new GeoPoint3(0, 0, 0), source);
            var second = new DxfBlockReference(new GeoPoint3(30, 0, 0), source);
            items.AppendEntity(first);
            items.AppendEntity(second);
            var array = new DxfBlockReference(new GeoPoint3(0, 0, 0), items);
            DxfBlockTableRecord holding = db.ModelSpace;

            if (inBlock)
            {
                holding = new DxfBlockTableRecord { Name = "STAIR" };
                db.BlockTable.Add(holding);
                db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(100, 0, 0), holding));
            }

            holding.AppendEntity(array);
            var curve = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(60, 0, 0));
            db.ModelSpace.AppendEntity(curve);

            string text = db.ToText().Replace("\r", string.Empty);
            string space = holding.Handle;
            string named = db.NamedObjectsDictionary.Handle;
            bool later = version != "AC1024" && version != "AC1015";
            const string Xdictionary = "A001";
            const string Holder = "A002";
            const string Network = "A003";
            const string TopHolder = "A004";
            const string Top = "A005";
            const string Action = "A010";
            const string Body = "A011";
            const string OnItems = "A012";
            const string OnSource = "A013";
            const string OnInsert = "A014";
            const string OnPath = "A015";
            const string Edge = "A016";

            text = Into(text, space, Pairs(102, "{ACAD_XDICTIONARY", 360, Xdictionary, 102, "}"));
            text = Into(text, items.Handle, Reactor(OnItems));
            text = Into(text, source.Handle, Reactor(OnSource));
            text = Into(text, array.Handle, Reactor(OnInsert));

            if (path)
            {
                text = Into(text, curve.Handle, Reactor(OnPath));
            }

            string Held(string handle, string owner, string entry, int code, string held) =>
                Pairs(0, "DICTIONARY", 5, handle, 330, owner, 100, "AcDbDictionary", 281, 1, 3, entry, code, held);

            string Listing(string handle, string owner, string parent, int index, int code, string listed) =>
                Pairs(0, "ACDBASSOCNETWORK", 5, handle, 330, owner, 100, "AcDbAssocAction", 90, later ? 2 : 1, 90, 0)
                + Pairs(330, parent, 360, 0, 90, index)
                + string.Concat(Enumerable.Repeat(Pairs(90, 0), later ? 6 : 2))
                + Pairs(100, "AcDbAssocNetwork", 90, 0, 90, 1, 90, 1, code, listed, 90, 0);

            var dependencies = new List<string> { OnItems, OnSource, OnInsert };

            if (path)
            {
                dependencies.Add(OnPath);
            }

            string objects =
                Held(Xdictionary, space, "ACAD_ASSOCNETWORK", 360, Holder)
                + Held(Holder, Xdictionary, "ACAD_ASSOCNETWORK", 350, Network)
                + Listing(Network, Holder, Top, 1, 360, Action)
                + Held(TopHolder, named, "ACAD_ASSOCNETWORK", 350, Top)
                + Listing(Top, TopHolder, "0", 0, 330, Network)
                + Pairs(0, "ACDBASSOCACTION", 5, Action, 330, Network, 100, "AcDbAssocAction", 90, later ? 2 : 1)
                + Pairs(90, 0, 330, Network, 360, Body, 90, 1, 90, dependencies.Count, 90, dependencies.Count)
                + string.Concat(dependencies.Select(d => Pairs(360, d)))
                + (path ? Pairs(90, 0, 90, 1, 360, Edge, 90, 0, 90, 0) : Pairs(90, 0, 90, 0, 90, 0, 90, 0))
                + Pairs(0, "ACDBASSOCARRAYACTIONBODY", 5, Body, 330, Action, 100, "AcDbAssocActionBody", 90, 2)
                + Pairs(100, "AcDbAssocArrayActionBody", 90, 1)
                + Pairs(1, path ? "AcDbAssocArrayPathParameters" : "AcDbAssocArrayRectangularParameters")
                + Pairs(90, 0, 330, first.Handle, 330, second.Handle)
                + Dependency(OnItems, Action, items.Handle, 1, "0")
                + Dependency(OnSource, Action, source.Handle, 2, "0")
                + Dependency(OnInsert, Action, array.Handle, 3, "-2147483648");

            if (path)
            {
                objects +=
                    Dependency(OnPath, Action, curve.Handle, 4, "0")
                    + Pairs(0, "ACDBASSOCEDGEACTIONPARAM", 5, Edge, 330, Action, 100, "AcDbAssocActionParam", 90, 1)
                    + Pairs(90, 0, 1, "RowProfile", 100, "AcDbAssocSingleDependencyActionParam", 90, 0, 330, OnPath)
                    + Pairs(100, "AcDbAssocEdgeActionParam", 90, 0, 330, 0, 290, 1, 90, 23)
                    + Pairs(10, "0.0", 20, "0.0", 30, "0.0", 10, "60.0", 20, "0.0", 30, "0.0");
            }

            if (changedItem)
            {
                // The second item changed by itself, as ARRAYEDIT's Replace leaves it: an action of its own, listed by the
                // network, whose body the item of the array's body points to.
                const string Change = "A020";
                const string Changes = "A021";
                const string Changed = "A022";
                objects = objects.Replace(
                    Pairs(330, first.Handle, 330, second.Handle),
                    Pairs(330, first.Handle, 330, second.Handle, 330, Changes)
                );
                objects = objects.Replace(
                    Listing(Network, Holder, Top, 1, 360, Action),
                    Listing(Network, Holder, Top, 1, 360, Action)
                        .Replace(
                            Pairs(90, 0, 90, 1, 90, 1, 360, Action),
                            Pairs(90, 0, 90, 2, 90, 2, 360, Action, 360, Change)
                        )
                );
                objects +=
                    Pairs(0, "ACDBASSOCACTION", 5, Change, 330, Network, 100, "AcDbAssocAction", 90, later ? 2 : 1)
                    + Pairs(90, 0, 330, Network, 360, Changes, 90, 2, 90, 1, 90, 1, 360, Changed, 90, 0, 90, 0)
                    + Pairs(0, "ACDBASSOCARRAYMODIFYACTIONBODY", 5, Changes, 330, Change)
                    + Pairs(100, "AcDbAssocActionBody", 90, 2, 100, "AcDbAssocArrayActionBody", 90, 1)
                    + Pairs(1, "AcDbAssocArrayModifyParameters", 90, 0, 330, second.Handle, 330, Changes)
                    + Dependency(Changed, Change, items.Handle, 1, "0");
                text = Into(text, items.Handle, Reactor(Changed));
            }

            // The named object dictionary is the first object; the entry of the top network goes into it.
            int root = text.IndexOf("\n  5\n" + named + "\n", StringComparison.Ordinal);
            int next = text.IndexOf("\n  0\n", root, StringComparison.Ordinal);
            text = text.Insert(next + 1, objects);
            text = text.Insert(next + 1, Pairs(3, "ACAD_ASSOCNETWORK", 350, TopHolder));
            return DxfDatabase.Parse(text);
        }

        // A stair whose posts an array counts by a user parameter: the block's network holds the array and the variable, and
        // is brought whole with the block, or the inserted copy has lost the property.
        [Theory]
        [InlineData("AC1024", "insert")]
        [InlineData("AC1032", "insert")]
        [InlineData("AC1032", "block")]
        [InlineData("AC1032", "clone")]
        [InlineData("AC1032", "same")]
        public void ADynamicBlockOfAnArrayAndAParameter_IsCopiedWithBoth(string version, string how)
        {
            DxfDatabase source = Array(false, inBlock: true);
            source.BlockTable["STAIR"].AddUserParameter("POSTS", DxfUserParameterType.Real, "4");

            var target = how == "same" ? source : new DxfDatabase(version);
            var reference = source.ModelSpace.OfType<DxfBlockReference>().Single();

            if (how == "insert")
            {
                target.Insert(GeoTransform3.Identity, source, true);
            }
            else if (how == "block")
            {
                target.Insert("PART", source, true);
                target = DxfDatabase.Parse(target.ToText());
            }
            else
            {
                source.WblockCloneObjects(new DxfEntity[] { reference }, target.ModelSpace);
            }

            DxfDatabase read = DxfDatabase.Parse(target.ToText());
            DxfBlockTableRecord stair = read.BlockTable["STAIR"];
            DxfBlockReference copy = read
                .BlockTable.SelectMany(b => b.OfType<DxfBlockReference>())
                .Last(r => r.BlockTableRecord.Name == "STAIR");

            Assert.Equal("POSTS", stair.UserParameters.Single().Name);
            Assert.Contains(copy.DynamicBlockReferencePropertyCollection, p => p.PropertyName == "POSTS");
            AssertTied(read, ArrayOf(stair));
        }

        [Fact]
        public void AnArrayCopiedOutOfItsDynamicBlock_ComesWithItsAssociation()
        {
            DxfDatabase source = Array(false, inBlock: true);
            source.BlockTable["STAIR"].AddUserParameter("POSTS", DxfUserParameterType.Real, "4");
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new[] { ArrayOf(source.BlockTable["STAIR"]) }, target.ModelSpace);

            AssertTied(target, ArrayOf(target.ModelSpace));
        }

        // A drawing read from a DWG may hold a block's network as one AutoCAD has still to evaluate: its status 1, the
        // status of the network that owns it 1, and that network naming it a second time. AutoCAD 2021's audit counts an
        // error for each copy left with status 1 that the owner does not name so.
        [Theory]
        [InlineData("insert")]
        [InlineData("block")]
        [InlineData("clone")]
        public void ANetworkStillToBeEvaluated_IsNamedSoByTheNetworkThatOwnsItsCopy(string how)
        {
            DxfDatabase made = Array(false, inBlock: true);
            made.BlockTable["STAIR"].AddUserParameter("POSTS", DxfUserParameterType.Real, "4");
            string text = made.ToText().Replace("\r", string.Empty);

            foreach (Record network in Records(text).Where(r => r.Type == "ACDBASSOCNETWORK"))
            {
                string status = Pairs(100, "AcDbAssocAction", 90, 2, 90, 0);
                int at = text.IndexOf("\n  5\n" + network.Handle + "\n", StringComparison.Ordinal);
                int head = text.IndexOf(status, at, StringComparison.Ordinal);
                text = text.Remove(head, status.Length).Insert(head, Pairs(100, "AcDbAssocAction", 90, 2, 90, 1));
                List<KeyValuePair<int, string>> own = network.After("AcDbAssocNetwork");
                List<string> networks = own.Where(g => g.Key == 330).Select(g => g.Value).ToList();

                // The top network names the block's a second time, as one to evaluate.
                if (networks.Count == 1)
                {
                    string list = Pairs(330, networks[0], 90, 0);
                    int tail = text.IndexOf(list, at, StringComparison.Ordinal);
                    Assert.True(tail >= 0, "No list in the top network");
                    text = text.Remove(tail, list.Length)
                        .Insert(tail, Pairs(330, networks[0], 90, 1, 330, networks[0]));
                }
            }

            DxfDatabase source = DxfDatabase.Parse(text);
            var target = new DxfDatabase("AC1032");

            if (how == "insert")
            {
                target.Insert(GeoTransform3.Identity, source, true);
            }
            else if (how == "block")
            {
                target.Insert("PART", source, true);
            }
            else
            {
                var reference = source.ModelSpace.OfType<DxfBlockReference>().Single();
                source.WblockCloneObjects(new DxfEntity[] { reference }, target.ModelSpace);
            }

            AssertPending(target, 1);
        }

        // Each network still to be evaluated is named so by the network that owns it, which is to be evaluated too, and no
        // network names one that is gone.
        private static void AssertPending(DxfDatabase db, int expected)
        {
            List<Record> records = Records(db);
            int pending = 0;

            foreach (Record network in records.Where(r => r.Type == "ACDBASSOCNETWORK"))
            {
                List<KeyValuePair<int, string>> groups = network.After("AcDbAssocNetwork");
                int count = int.Parse(groups[2].Value, CultureInfo.InvariantCulture);

                foreach (KeyValuePair<int, string> named in groups.Skip(4 + count))
                {
                    Assert.Contains(named.Value, groups.Skip(3).Take(count).Select(g => g.Value));
                    Assert.Contains(records, r => r.Handle == named.Value);
                }

                List<KeyValuePair<int, string>> action = network.After("AcDbAssocAction");
                Record owner = records.SingleOrDefault(r => r.Handle == action[2].Value);

                if (action[1].Value != "1" || owner == null)
                {
                    continue;
                }

                List<KeyValuePair<int, string>> list = owner.After("AcDbAssocNetwork");
                int held = int.Parse(list[2].Value, CultureInfo.InvariantCulture);
                Assert.Equal("1", owner.After("AcDbAssocAction")[1].Value);
                Assert.Contains(network.Handle, list.Skip(4 + held).Select(g => g.Value));
                pending++;
            }

            Assert.Equal(expected, pending);
        }

        private static DxfBlockReference ArrayOf(DxfBlockTableRecord block) =>
            block.OfType<DxfBlockReference>().Single();

        // Checks that the INSERT is an array tied in the network of the block that holds it, and gives the action.
        private static Record AssertTied(DxfDatabase db, DxfBlockReference insert, bool path = false)
        {
            List<Record> records = Records(db);
            Record written = ByHandle(records, insert.Handle);
            string reactor = Assert.Single(insert.GetPersistentReactorIds());
            Record dependency = ByHandle(records, reactor);
            Assert.Equal("ACDBASSOCDEPENDENCY", dependency.Type);
            Assert.Equal(insert.Handle, dependency.After("AcDbAssocDependency").First(g => g.Key == 330).Value);

            Record action = ByHandle(records, dependency.Owner);
            Assert.Equal("ACDBASSOCACTION", action.Type);
            List<KeyValuePair<int, string>> groups = action.After("AcDbAssocAction");
            Record network = ByHandle(records, groups[2].Value);
            Assert.Contains(
                action.Handle,
                network.After("AcDbAssocNetwork").Where(g => g.Key == 360).Select(g => g.Value)
            );

            // The network is the one of the block that holds the INSERT, listed by the network of the named objects.
            Record holder = ByHandle(records, network.Owner);
            Record extension = ByHandle(records, holder.Owner);
            Assert.Equal(written.Owner, extension.Owner);
            Record top = ByHandle(records, network.After("AcDbAssocAction")[2].Value);
            Assert.Contains(
                network.Handle,
                top.After("AcDbAssocNetwork").Where(g => g.Key == 330).Select(g => g.Value)
            );

            // Each dependency listed is on something that lists it, the count beside them the count of them.
            int count = int.Parse(groups[6].Value, CultureInfo.InvariantCulture);
            Assert.Equal(path ? 4 : 3, count);

            for (int i = 0; i < count; i++)
            {
                Record listed = ByHandle(records, groups[7 + i].Value);
                string on = listed.After("AcDbAssocDependency").First(g => g.Key == 330).Value;
                Assert.Contains(listed.Handle, ByHandle(records, on).Values(330));
                Assert.Equal(action.Handle, listed.Owner);
            }

            // The items of the body name the INSERTs of the array's own block.
            Record body = ByHandle(records, groups[3].Value);
            Assert.Equal(
                db.BlockTable[insert.Name].Select(e => e.Handle),
                body.After("AcDbAssocArrayActionBody").Where(g => g.Key == 330).Select(g => g.Value)
            );
            return action;
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1024")]
        public void AnArrayCopiedIntoAnotherDrawing_ComesWithItsAssociation(string version)
        {
            DxfDatabase source = Array(false, version);
            var target = new DxfDatabase(version);

            source.WblockCloneObjects(new[] { ArrayOf(source.ModelSpace) }, target.ModelSpace);

            AssertTied(target, ArrayOf(target.ModelSpace));
        }

        [Fact]
        public void APathArrayCopiedWithItsPath_FollowsTheCopyOfThePath()
        {
            DxfDatabase source = Array(true);
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(source.ModelSpace.ToList(), target.ModelSpace);

            AssertTied(target, ArrayOf(target.ModelSpace), true);
            Assert.Single(target.ModelSpace.OfType<DxfLine>().Single().GetPersistentReactorIds());
        }

        [Fact]
        public void APathArrayCopiedWithoutItsPath_KeepsItsArrayAndNamesNoPath()
        {
            DxfDatabase source = Array(true);
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new[] { ArrayOf(source.ModelSpace) }, target.ModelSpace);

            Record action = AssertTied(target, ArrayOf(target.ModelSpace));
            Record edge = Records(target).Single(r => r.Type == "ACDBASSOCEDGEACTIONPARAM");
            Assert.Equal(action.Handle, edge.Owner);
            Assert.Equal("0", edge.After("AcDbAssocSingleDependencyActionParam").First(g => g.Key == 330).Value);
        }

        [Fact]
        public void ADrawingInserted_BringsItsArraysAssociation()
        {
            var target = new DxfDatabase("AC1032");

            target.Insert(GeoTransform3.Translation(new GeoVector3(100, 0, 0)), Array(false), true);

            AssertTied(target, ArrayOf(target.ModelSpace));
            Assert.Empty(target.CopyWarnings);
        }

        [Fact]
        public void ADrawingMadeABlock_HasTheArrayInTheNetworkOfThatBlock()
        {
            var target = new DxfDatabase("AC1032");

            DxfBlockTableRecord block = target.Insert("BLK", Array(false), true);

            AssertTied(target, ArrayOf(block));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABoundExternalReference_HasItsArrayTied(bool insertBind)
        {
            var target = new DxfDatabase("AC1032");
            DxfBlockTableRecord x = target.AttachXref("x.dxf", "x");
            target.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, x));

            target.BindXref(x, Array(false), insertBind);

            AssertTied(target, ArrayOf(x));
        }

        [Fact]
        public void TwoArraysCopiedOneAfterTheOther_AreListedByOneNetwork()
        {
            DxfDatabase source = Array(false);
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new[] { ArrayOf(source.ModelSpace) }, target.ModelSpace);
            source.WblockCloneObjects(new[] { ArrayOf(source.ModelSpace) }, target.ModelSpace);

            List<Record> records = Records(target);
            Assert.Equal(2, records.Count(r => r.Type == "ACDBASSOCNETWORK"));
            Record space = records.Single(r =>
                r.Type == "ACDBASSOCNETWORK" && r.After("AcDbAssocNetwork").Any(g => g.Key == 360)
            );
            List<KeyValuePair<int, string>> list = space.After("AcDbAssocNetwork");
            Assert.Equal(new[] { "0", "2", "2" }, list.Take(3).Select(g => g.Value));
            Assert.Equal(
                new[] { "1", "2" },
                list.Where(g => g.Key == 360).Select(g => ByHandle(records, g.Value).After("AcDbAssocAction")[4].Value)
            );
        }

        [Fact]
        public void APathArrayInsertedMoved_StaysAnArrayThatNoLongerFollowsItsPath()
        {
            var target = new DxfDatabase("AC1032");

            target.Insert(GeoTransform3.Translation(new GeoVector3(100, 0, 0)), Array(true), true);

            AssertTied(target, ArrayOf(target.ModelSpace));
            Assert.Empty(target.ModelSpace.OfType<DxfLine>().Single().GetPersistentReactorIds());
            Assert.Equal(
                new[] { "Associative path arrays inserted moved no longer follow their paths: 1." },
                target.CopyWarnings
            );
        }

        [Fact]
        public void APathArrayInsertedWhereItStands_KeepsItsTie()
        {
            var target = new DxfDatabase("AC1032");

            target.Insert(GeoTransform3.Identity, Array(true), true);

            AssertTied(target, ArrayOf(target.ModelSpace), true);
        }

        [Fact]
        public void AnArrayOfR2018CopiedIntoR2010_IsWrittenInTheLayoutOfR2010()
        {
            var target = new DxfDatabase("AC1024");

            DxfDatabase source = Array(false);
            source.WblockCloneObjects(new[] { ArrayOf(source.ModelSpace) }, target.ModelSpace);

            Record action = AssertTied(target, ArrayOf(target.ModelSpace));
            Assert.Equal("1", action.After("AcDbAssocAction")[0].Value);
        }

        [Fact]
        public void AnItemChangedByItself_ComesWithTheActionOfItsChange()
        {
            DxfDatabase source = Array(false, changedItem: true);
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new[] { ArrayOf(source.ModelSpace) }, target.ModelSpace);

            List<Record> records = Records(target);
            Record changes = records.Single(r => r.Type == "ACDBASSOCARRAYMODIFYACTIONBODY");
            Record change = ByHandle(records, changes.Owner);
            Assert.Equal("ACDBASSOCACTION", change.Type);
            Record body = records.Single(r => r.Type == "ACDBASSOCARRAYACTIONBODY");
            Assert.Contains(changes.Handle, body.Values(330));
            Record network = ByHandle(records, change.After("AcDbAssocAction")[2].Value);
            List<KeyValuePair<int, string>> list = network.After("AcDbAssocNetwork");
            Assert.Equal(new[] { "0", "2", "2" }, list.Take(3).Select(g => g.Value));
            Assert.Contains(change.Handle, list.Where(g => g.Key == 360).Select(g => g.Value));
            string dependency = change.After("AcDbAssocAction")[7].Value;
            Assert.Contains(
                dependency,
                ByHandle(records, target.BlockTable[ArrayOf(target.ModelSpace).Name].Handle).Values(330)
            );
        }

        [Fact]
        public void AnArrayWaitingToBeEvaluated_ComesUpToDate()
        {
            // AutoCAD 2021 saves the actions and dependencies of an array into R2000 and R2004 as changed (1), listed by
            // their network to be evaluated; the network of the copy lists none, and then an ARRAYEDIT of the copy made no
            // items. Its own copies hold 0.
            string[] lines = Array(false, "AC1024").ToText().Replace("\r", string.Empty).Split('\n');
            int wholes = 2;
            int changed = 0;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string value = lines[i + 1].Trim();

                if (lines[i].Trim() == "100")
                {
                    wholes = value == "AcDbAssocAction" || value == "AcDbAssocDependency" ? 0 : 2;
                }
                else if (lines[i].Trim() == "90" && wholes++ == 1)
                {
                    lines[i + 1] = "1";
                    changed++;
                }
            }

            Assert.Equal(6, changed);
            DxfDatabase source = DxfDatabase.Parse(string.Join("\n", lines));
            var target = new DxfDatabase("AC1024");

            source.WblockCloneObjects(new[] { ArrayOf(source.ModelSpace) }, target.ModelSpace);

            List<Record> records = Records(target);
            AssertTied(target, ArrayOf(target.ModelSpace));
            Assert.All(records.Where(r => r.Type == "ACDBASSOCACTION"), r =>
                Assert.Equal("0", r.After("AcDbAssocAction")[1].Value)
            );
            Assert.All(records.Where(r => r.Type == "ACDBASSOCDEPENDENCY"), r =>
                Assert.Equal("0", r.After("AcDbAssocDependency")[1].Value)
            );
        }

        // The network kept unread and the one the copy makes are one network in the DWG, so the array comes tied.
        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        public void AnArrayCopiedIntoADrawingWithSurfaces_ComesTiedInTheirNetwork(string version)
        {
            DxfDatabase source = Array(false);
            DxfDatabase target = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("assocsurface_AC1032")));
            List<ulong> surfaces = target
                .File.RawObjects.Single(o => o.Name == "ACDBASSOCNETWORK" && o.Entry == "ACAD_ASSOCNETWORK")
                .Actions.Select(a => a.Value)
                .ToList();

            source.WblockCloneObjects(new[] { ArrayOf(source.ModelSpace) }, target.ModelSpace);
            byte[] dwg = DwgWriter.ToDwg(target, version, out IDictionary<string, int> leftOut);
            DxfDatabase back = DwgReader.Open(new MemoryStream(dwg));

            Assert.Empty(target.CopyWarnings);
            Assert.Empty(leftOut);
            DwgRawObject network = Assert.Single(back.File.RawObjects, o =>
                o.Name == "ACDBASSOCNETWORK" && o.Entry == "ACAD_ASSOCNETWORK"
            );
            Assert.Equal(surfaces.Count + 1, network.Actions.Count);
            Assert.Equal(surfaces, network.Actions.Take(surfaces.Count).Select(a => a.Value));
            Assert.Single(ArrayOf(back.ModelSpace).GetPersistentReactorIds());
        }

        // Keeps a record of a DWG that is not read, as the records of a drawing with associative surfaces are kept.
        private static void KeepUnread(DxfDatabase db, string name, string handle, string owner) =>
            db.File.RawObjects = new List<DwgRawObject>
            {
                new DwgRawObject
                {
                    Name = name,
                    Handle = Convert.ToUInt64(handle, 16),
                    Owner = Convert.ToUInt64(owner, 16),
                },
            };

        private const string Unread =
            "Associative arrays copied as plain blocks, beside associative records of a DWG that are not read: 1.";

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnInsertWithTwoTiesNotRead_IsOneArray_OrNoneWhereItsBlockDrawsMoreThanItems(bool items)
        {
            // An array dimensioned to has two; an anonymous block that is a dynamic block's draws lines of its own.
            DxfDatabase source = Array(false);
            DxfBlockReference array = ArrayOf(source.ModelSpace);

            if (!items)
            {
                array.BlockTableRecord.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(1, 0, 0)));
            }

            string tie = Assert.Single(array.GetPersistentReactorIds());
            source.File.SetReactor(array.Item, "F01", true);
            source.File.RawObjects = new[] { tie, "F01" }
                .Select(handle => new DwgRawObject
                {
                    Name = "ACDBASSOCDEPENDENCY",
                    Handle = Convert.ToUInt64(handle, 16),
                    Owner = 0xF00,
                })
                .ToList();
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new[] { array }, target.ModelSpace);

            Assert.Equal(items ? new[] { Unread } : new string[0], target.CopyWarnings);
        }

        [Fact]
        public void AnArrayWhoseRecordsWereNotRead_IsAPlainInsertAndIsSaidSo()
        {
            // The drawing as a DWG with associative surfaces is read: the array's INSERT names a record that is not in it.
            string[] lines = Array(false).ToText().Replace("\r", string.Empty).Split('\n');
            var left = new List<string>();
            bool skipped = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0")
                {
                    skipped = lines[i + 1].Trim().StartsWith("ACDBASSOC", StringComparison.Ordinal);
                }

                if (!skipped)
                {
                    left.Add(lines[i]);
                    left.Add(lines[i + 1]);
                }
            }

            DxfDatabase source = DxfDatabase.Parse(string.Join("\n", left) + "\n");
            DxfBlockReference array = ArrayOf(source.ModelSpace);
            KeepUnread(source, "ACDBASSOCDEPENDENCY", Assert.Single(array.GetPersistentReactorIds()), "F00");
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new[] { array }, target.ModelSpace);

            Assert.Equal(new[] { Unread }, target.CopyWarnings);
        }

        [Fact]
        public void AnArrayCopiedAndSavedAsDwg_HasItsBlocksListWhatDrawsByThem()
        {
            // Without the lists AutoCAD 2021 takes the block of a replaced item for one drawn nowhere and draws it at 0,0
            // among the items once more (measured on a polar array, whose extents then reach 0,0).
            DxfDatabase source = Array(false, changedItem: true);
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(new[] { ArrayOf(source.ModelSpace) }, target.ModelSpace);

            DxfBlockReference array = ArrayOf(target.ModelSpace);
            List<Record> records = Records(
                System.Text.Encoding.UTF8.GetString(DwgReader.ToDxf(DwgWriter.ToDwg(target, "AC1032", out _)))
            );
            Record items = records.Single(r => r.Type == "BLOCK_RECORD" && r.Value(2) == array.Name);
            Assert.Equal(new[] { array.Handle }, items.Values(331));
            string drawn = target.BlockTable[array.Name].OfType<DxfBlockReference>().First().Name;
            Assert.Equal(
                target
                    .BlockTable[array.Name]
                    .OfType<DxfBlockReference>()
                    .Where(i => i.Name == drawn)
                    .Select(i => i.Handle),
                records.Single(r => r.Type == "BLOCK_RECORD" && r.Value(2) == drawn).Values(331)
            );
        }
    }
}
