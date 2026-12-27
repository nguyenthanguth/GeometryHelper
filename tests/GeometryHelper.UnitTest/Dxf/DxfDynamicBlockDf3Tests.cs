using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// What AutoCAD's Block Editor edits of a dynamic block after it is made: a lookup parameter and its action added apart, the
    /// lookup table written anew (lists, a flip and a visibility state as inputs, two looked-up columns), grips, construction
    /// geometry under visibility states, elements moved and copied. The values set and read are AutoCAD 2021's, as it set the
    /// library's files (accoreconsole, AUDIT 0, DXF and DWG).
    /// </summary>
    public class DxfDynamicBlockDf3Tests
    {
        private static DxfBlockElement Element(DxfBlockTableRecord block, DxfBlockElementKind kind) =>
            DxfBlockAuthoring.Elements(block).First(e => e.Kind == kind);

        private static DxfBlockElement Labelled(DxfBlockTableRecord block, string label) =>
            DxfBlockAuthoring.Elements(block).First(e => e.Labels.Contains(label));

        private static DxfBlockReference Insert(DxfDatabase db) => db.ModelSpace.OfType<DxfBlockReference>().First();

        private static object Value(DxfDatabase db, string name) =>
            Insert(db).DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value;

        private static string Read(DxfDatabase db, params string[] names) =>
            string.Join(" ", names.Select(n => Convert.ToString(Value(db, n), CultureInfo.InvariantCulture)));

        private static string Set(DxfDatabase db, string name, object value, params string[] names)
        {
            Insert(db).DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;
            return Read(db, names);
        }

        private static DxfDatabase Panel(out DxfBlockTableRecord block)
        {
            var db = new DxfDatabase("AC1032");
            block = new DxfBlockTableRecord { Name = "LK", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var right = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0));
            var top = new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0));
            block.AppendEntity(right);
            block.AppendEntity(top);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddStretchAction(
                width,
                new GeoPoint2(90, -10),
                new GeoPoint2(110, 60),
                new DxfEntity[] { right, top }
            );
            DxfBlockLinearParameter height = block.AddLinearParameter(
                "Height",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(0, 50, 0),
                20,
                null
            );
            block.AddStretchAction(
                height,
                new GeoPoint2(-10, 40),
                new GeoPoint2(110, 60),
                new DxfEntity[] { right, top }
            );
            return db;
        }

        /// <summary>The panel with a lookup of two looked-up columns, Size (looking back) and Code (not), and lists of values.</summary>
        private static DxfDatabase Lookups(out DxfBlockTableRecord block)
        {
            DxfDatabase db = Panel(out block);
            block.AddLookupParameter("Size", "Size of the panel", new GeoPoint3(50, -40, 0));
            block.AddLookupParameter("Code", null, new GeoPoint3(80, -40, 0));
            DxfDynamicBlockWriter.AddLookupAction(Labelled(block, "Size"), new GeoPoint3(60, -50, 0));
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
            List<DxfBlockLookupInput> inputs = DxfDynamicBlockWriter.LookupInputs(block);
            grid.Columns.Insert(0, DxfBlockLookupGridColumn.Of(inputs.Single(i => i.Name == "Width")));
            grid.Columns.Insert(1, DxfBlockLookupGridColumn.Of(inputs.Single(i => i.Name == "Height")));
            DxfBlockLookupGridColumn code = DxfBlockLookupGridColumn.Lookup(Labelled(block, "Code"));
            code.ReverseLookup = false;
            code.Unmatched = "No code";
            grid.Columns.Add(code);
            grid.Columns[2].Unmatched = "Other size";
            grid.Rows.Add(new[] { "100", "50", "Small", "A-1" });
            grid.Rows.Add(new[] { "150,200", "80", "Mid", "B-2" });
            grid.Rows.Add(new[] { "400,300", "90", "Large", "C-3" });
            DxfDynamicBlockWriter.SetLookupGrid(action, grid);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            return db;
        }

        [Fact]
        public void ARowsLabelChanged_IsReadOfAReferenceSetToIt_OnceTheBlockIsWorkedOutAnew()
        {
            DxfDatabase db = Lookups(out DxfBlockTableRecord block);
            string[] names = { "Width", "Size", "Code" };
            Assert.Equal("400 Large C-3", Set(db, "Size", "Large", names));
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
            grid.Rows[2][2] = "Huge";
            grid.Rows[2][3] = "D-4";
            DxfDynamicBlockWriter.SetLookupGrid(action, grid);

            DxfDynamicBlockRepresentation.UpdateAnonymous(block);

            Assert.Equal("400 Huge D-4", Read(db, names));
            Assert.Equal("400 Huge D-4", Read(DxfDatabase.Parse(db.ToText()), names));
        }

        [Fact]
        public void ALabelOfATableWithNoInput_StaysAsItWasSet_WhenTheBlockIsWorkedOutAnew()
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            block.AddLookupParameter("Grade", null, new GeoPoint3(50, -40, 0));
            DxfDynamicBlockWriter.AddLookupAction(Labelled(block, "Grade"), new GeoPoint3(60, -50, 0));
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
            grid.Rows.Add(new[] { "First" });
            grid.Rows.Add(new[] { "Second" });
            DxfDynamicBlockWriter.SetLookupGrid(action, grid);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            string[] names = { "Width", "Grade" };
            Set(db, "Width", 250.0);
            Assert.Equal("250 Second", Set(db, "Grade", "Second", names));

            DxfDynamicBlockRepresentation.UpdateAnonymous(block);

            Assert.Equal("250 Second", Read(db, names));

            // Its row renamed, AutoCAD 2021 shows an empty text.
            grid = DxfDynamicBlockWriter.LookupGridOf(action);
            grid.Rows[1][0] = "Middle";
            DxfDynamicBlockWriter.SetLookupGrid(action, grid);
            DxfDynamicBlockRepresentation.UpdateAnonymous(block);

            Assert.Equal("250 ", Read(db, names));
            Assert.Equal("250 Middle", Set(db, "Grade", "Middle", names));
        }

        [Fact]
        public void ARowTakenOut_LeavesAReferenceSetToIt_WithTheLabelOfNoMatch()
        {
            DxfDatabase db = Lookups(out DxfBlockTableRecord block);
            string[] names = { "Width", "Size", "Code" };
            Assert.Equal("400 Large C-3", Set(db, "Size", "Large", names));
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
            grid.Rows.RemoveAt(2);
            DxfDynamicBlockWriter.SetLookupGrid(action, grid);

            DxfDynamicBlockRepresentation.UpdateAnonymous(block);

            Assert.Equal("400 Other size No code", Read(db, names));
        }

        // A rectangle 100 by 50 with one parameter and its action, of the kind named.
        private static DxfDatabase Acting(string kind, out DxfBlockTableRecord block, out List<DxfLine> sides)
        {
            var db = new DxfDatabase("AC1032") { Insunits = DxfUnits.Millimeters };
            block = new DxfBlockTableRecord
            {
                Name = "B",
                Origin = new GeoPoint3(0, 0, 0),
                Units = DxfUnits.Millimeters,
            };
            db.BlockTable.Add(block);
            var corners = new[]
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(100, 50, 0),
                new GeoPoint3(0, 50, 0),
            };
            sides = new List<DxfLine>();

            for (int i = 0; i < 4; i++)
            {
                sides.Add(new DxfLine(corners[i], corners[(i + 1) % 4]));
                block.AppendEntity(sides[i]);
            }

            GeoPoint3 o = corners[0],
                x = corners[1],
                far = corners[2];
            var from = new GeoPoint2(90, -10);
            var to = new GeoPoint2(110, 60);
            DxfEntity[] three = sides.Take(3).ToArray<DxfEntity>();
            DxfEntity[] one = { sides[1] };

            DxfBlockLinearParameter Linear(DxfBlockTableRecord b) => b.AddLinearParameter("P", "", o, x, -20, null);
            DxfBlockPolarParameter Polar(DxfBlockTableRecord b) =>
                b.AddPolarParameter("P", "", "PA", "", o, x, -20, null, null);

            switch (kind)
            {
                case "none":
                    break;
                case "linear stretch":
                    block.AddStretchAction(Linear(block), from, to, three);
                    break;
                case "linear move":
                    block.AddMoveAction(Linear(block), one);
                    break;
                case "linear array":
                    block.AddArrayAction(Linear(block), one, 20);
                    break;
                case "linear scale":
                    block.AddScaleAction(Linear(block), sides);
                    break;
                case "XY array":
                    block.AddArrayAction(block.AddXYParameter("P", "", "PY", "", o, far), one, 30, 40);
                    break;
                case "polar stretch":
                    block.AddPolarStretchAction(Polar(block), from, to, three, new DxfEntity[] { sides[3] });
                    break;
                case "rotate":
                    block.AddRotateAction(
                        block.AddRotationParameter("P", "", o, 60, 0),
                        sides.Take(2).ToArray<DxfEntity>()
                    );
                    break;
                default:
                    block.AddFlipAction(
                        block.AddFlipParameter("P", "", new GeoPoint3(0, -20, 0), new GeoPoint3(100, -20, 0)),
                        sides.Take(2).ToArray<DxfEntity>()
                    );
                    break;
            }

            return db;
        }

        // The lines the reference shows below, or from, a height of 300, each brought down by the height given.
        private static string[] Shown(DxfDatabase db, bool high, double down) =>
            (Insert(db).AnonymousBlockTableRecord ?? Insert(db).BlockTableRecord)
                .OfType<DxfLine>()
                .Where(l => l.Visible && l.StartPoint.Y > 300 == high)
                .Select(l =>
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0:0.###},{1:0.###} {2:0.###},{3:0.###}",
                        l.StartPoint.X + 0.0,
                        Math.Round(l.StartPoint.Y - down, 3) + 0.0,
                        l.EndPoint.X + 0.0,
                        Math.Round(l.EndPoint.Y - down, 3) + 0.0
                    )
                )
                .OrderBy(t => t, StringComparer.Ordinal)
                .ToArray();

        [Theory]
        [InlineData("linear stretch")]
        [InlineData("linear move")]
        [InlineData("linear array")]
        [InlineData("linear scale")]
        [InlineData("XY array")]
        [InlineData("polar stretch")]
        [InlineData("rotate")]
        [InlineData("flip")]
        public void AnActionCopiedWithItsParameter_DoesToTheCopiesWhatTheOriginalDoes(string kind)
        {
            DxfDatabase db = Acting(kind, out DxfBlockTableRecord block, out List<DxfLine> sides);
            var by = new GeoVector3(0, 500, 0);
            var copies = new Dictionary<string, string>();

            foreach (DxfLine side in sides)
            {
                var copy = new DxfLine(side.StartPoint + by, side.EndPoint + by);
                block.AppendEntity(copy);
                copies.Add(side.Handle, copy.Handle);
            }

            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            string[] mine = Insert(db)
                .DynamicBlockReferencePropertyCollection.Select(p => p.PropertyName)
                .Where(n => n != "Origin")
                .ToArray();
            DxfBlockElement parameter = DxfBlockAuthoring.Elements(block).Single(e => e.IsParameter);
            int made = DxfDynamicBlockWriter.CopyParameter(parameter, by);
            DxfDynamicBlockWriter.CopyAction(
                DxfBlockAuthoring.Elements(block).Single(e => !e.IsParameter),
                by,
                new Dictionary<int, int> { { parameter.Node, made } },
                copies
            );
            string text = db.ToText();

            db = DxfDatabase.Parse(text);
            string[] theirs = Insert(db)
                .DynamicBlockReferencePropertyCollection.Select(p => p.PropertyName)
                .Where(n => n != "Origin" && !mine.Contains(n))
                .ToArray();
            Assert.Equal(mine.Length, theirs.Length);
            object ValueFor(string name) =>
                kind == "flip" ? (object)(short)1
                : kind == "rotate" ? 0.5
                : name.StartsWith("PA", StringComparison.Ordinal) ? 0.7
                : 150.0;

            // The original first, then the copy: each value moves its own side, and both end alike.
            string[] still = Shown(db = DxfDatabase.Parse(text), false, 0);

            foreach (string name in mine)
            {
                Set(db, name, ValueFor(name), name);
            }

            string[] changed = Shown(db, false, 0);
            Assert.NotEqual(still, changed);

            // An array never set is drawn at its value once any other is set, as the library has drawn arrays since it
            // evaluates them: AutoCAD 2021 draws it once its own parameter was set, as it is below.
            bool arrays = kind.EndsWith("array", StringComparison.Ordinal);

            if (!arrays)
            {
                Assert.Equal(still, Shown(db, true, 500));
            }

            foreach (string name in theirs)
            {
                Set(db, name, ValueFor(name), name);
            }

            Assert.Equal(changed, Shown(db, true, 500));
            Assert.Equal(changed, Shown(db, false, 0));

            // And the copy alone, from the block as it was.
            db = DxfDatabase.Parse(text);

            foreach (string name in theirs)
            {
                Set(db, name, ValueFor(name), name);
            }

            Assert.Equal(changed, Shown(db, true, 500));

            if (!arrays)
            {
                Assert.Equal(still, Shown(db, false, 0));
            }
        }

        // COPY of everything in the Block Editor, but for the actions left: the objects, the parameters, then the actions, the
        // flips after those they hold.
        private static void CopyAll(
            DxfBlockTableRecord block,
            List<DxfLine> lines,
            List<DxfBlockElement> what,
            GeoVector3 by,
            out List<DxfLine> copiedLines,
            out List<DxfBlockElement> copied
        )
        {
            var entities = new Dictionary<string, string>();
            copiedLines = new List<DxfLine>();

            foreach (DxfLine line in lines)
            {
                var copy = new DxfLine(line.StartPoint + by, line.EndPoint + by);
                block.AppendEntity(copy);
                copiedLines.Add(copy);
                entities.Add(line.Handle, copy.Handle);
            }

            var nodes = new Dictionary<int, int>();

            foreach (
                DxfBlockElement element in what.OrderBy(e =>
                    e.IsParameter ? 0
                    : e.Kind == DxfBlockElementKind.FlipAction ? 2
                    : 1
                )
            )
            {
                nodes[element.Node] = element.IsParameter
                    ? DxfDynamicBlockWriter.CopyParameter(element, by)
                    : DxfDynamicBlockWriter.CopyAction(element, by, nodes, entities);
            }

            copied = DxfBlockAuthoring.Elements(block).Where(e => nodes.ContainsValue(e.Node)).ToList();
        }

        // The lines of one copy of the rectangle, brought back to where the original stands.
        private static string[] Side(DxfDatabase db, int k) =>
            (Insert(db).AnonymousBlockTableRecord ?? Insert(db).BlockTableRecord)
                .OfType<DxfLine>()
                .Where(l => l.Visible && (int)Math.Round(l.StartPoint.Y / 500.0) == k)
                .Select(l =>
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "{0:0.###},{1:0.###} {2:0.###},{3:0.###}",
                        Math.Round(l.StartPoint.X - 30 * k, 3) + 0.0,
                        Math.Round(l.StartPoint.Y - 500 * k, 3) + 0.0,
                        Math.Round(l.EndPoint.X - 30 * k, 3) + 0.0,
                        Math.Round(l.EndPoint.Y - 500 * k, 3) + 0.0
                    )
                )
                .OrderBy(t => t, StringComparer.Ordinal)
                .ToArray();

        private static string[] Names(DxfDatabase db) =>
            Insert(db)
                .DynamicBlockReferencePropertyCollection.Select(p => p.PropertyName)
                .Where(n => n != "Origin" && !n.StartsWith("Visibility", StringComparison.Ordinal))
                .ToArray();

        // The rectangle with a linear parameter, the stretch of all of it and a flip of all of it about x = 20; with a second
        // flip at a right angle, about y = 25, or a move of the parameter that carries another, as the case says.
        private static DxfDatabase Flipped(string of, out DxfBlockTableRecord block, out List<DxfLine> lines)
        {
            DxfDatabase db = Acting("none", out block, out lines);
            var all = lines.ToArray<DxfEntity>();
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "P",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 60), all.Take(3).ToArray());
            DxfBlockFlipParameter hand = block.AddFlipParameter(
                "F",
                null,
                new GeoPoint3(20, -100, 0),
                new GeoPoint3(20, 150, 0)
            );
            block.AddFlipAction(hand, all);

            if (of == "two flips")
            {
                block.AddFlipAction(
                    block.AddFlipParameter("G", null, new GeoPoint3(-50, 25, 0), new GeoPoint3(150, 25, 0)),
                    all
                );
            }

            if (of == "visibility beside")
            {
                block.AddVisibilityParameter(
                    "Visibility1",
                    null,
                    new GeoPoint3(0, 300, 0),
                    new[] { new DxfBlockVisibilityState("One", all) }
                );
            }

            return db;
        }

        /// <summary>
        /// A copied flip holds the copies of what the original holds, and drops what was not copied; AutoCAD 2021 sets every
        /// property of both as here.
        /// </summary>
        [Theory]
        [InlineData("stretch")]
        [InlineData("stretch left")]
        [InlineData("visibility beside")]
        [InlineData("two flips")]
        [InlineData("copy of a copy")]
        public void AFlipCopiedWithWhatItHolds_LocksNoProperty(string of)
        {
            DxfDatabase db = Flipped(of, out DxfBlockTableRecord block, out List<DxfLine> lines);
            List<DxfBlockElement> what = DxfBlockAuthoring
                .Elements(block)
                .Where(e => e.Kind != DxfBlockElementKind.Visibility)
                .Where(e => of != "stretch left" || e.Kind != DxfBlockElementKind.Stretch)
                .ToList();
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            string[] mine = Names(db);
            var by = new GeoVector3(30, 500, 0);
            CopyAll(block, lines, what, by, out List<DxfLine> copiedLines, out List<DxfBlockElement> copied);
            int sides = 2;

            if (of == "copy of a copy")
            {
                CopyAll(block, copiedLines, copied, by, out _, out _);
                sides = 3;
            }

            db = DxfDatabase.Parse(db.ToText());
            string[] others = Names(db).Where(n => !mine.Contains(n)).ToArray();
            Assert.Equal(mine.Length * (sides - 1), others.Length);
            string[] still = Side(db, 0);
            object ValueFor(string name) => name.StartsWith("P", StringComparison.Ordinal) ? 150.0 : (object)(short)1;

            foreach (string name in mine)
            {
                Set(db, name, ValueFor(name), name);
            }

            string[] changed = Side(db, 0);
            Assert.NotEqual(still, changed);
            Assert.All(Enumerable.Range(1, sides - 1), k => Assert.Equal(still, Side(db, k)));

            foreach (string name in others)
            {
                Set(db, name, ValueFor(name), name);
            }

            // A copy without the stretch flips the rectangle as it was, its parameter moving nothing.
            string[] theirs = Side(db, 1);
            Assert.Equal(changed, Side(db, 0));
            Assert.All(Enumerable.Range(1, sides - 1), k => Assert.Equal(theirs, Side(db, k)));
            Assert.Equal(of == "stretch left", !theirs.SequenceEqual(changed));
        }

        /// <summary>A move that carries another parameter, as AutoCAD's Block Editor writes it, carries the copy's copy.</summary>
        [Fact]
        public void AMoveCopiedWithTheParameterItCarries_CarriesTheCopy()
        {
            DxfDatabase db = Acting("none", out DxfBlockTableRecord block, out List<DxfLine> lines);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "P",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddMoveAction(width, new DxfEntity[] { lines[1] });
            block.AddLinearParameter("Q", null, new GeoPoint3(100, 50, 0), new GeoPoint3(0, 50, 0), 20, null);
            DxfBlockElement carried = Labelled(block, "Q");
            DxfItem move = Element(block, DxfBlockElementKind.Move).Item;
            string node = DxfDynamicProperties
                .Text(DxfDynamicProperties.Section(carried.Item.Groups, "AcDbEvalExpr"), 90)
                .Trim();
            List<DxfTypedValue> groups = move.File.TailOf(move, 0);
            int at = groups.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == "AcDbBlockAction");
            int end = groups.FindIndex(at, g => g.TypeCode == 1010);
            var held = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(100, "AcDbBlockAction"),
                new KeyValuePair<int, string>(70, "1"),
                new KeyValuePair<int, string>(91, node),
                new KeyValuePair<int, string>(71, "2"),
                new KeyValuePair<int, string>(330, lines[1].Handle),
                new KeyValuePair<int, string>(330, carried.Item.Handle),
            };
            held.AddRange(groups.Skip(end).Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value)));
            move.File.ReplaceTail(move, at, held);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));

            CopyAll(block, lines, DxfBlockAuthoring.Elements(block), new GeoVector3(30, 500, 0), out _, out _);

            DxfBlockElement copy = DxfBlockAuthoring.Elements(block).Last(e => e.Kind == DxfBlockElementKind.Move);
            List<DxfTypedValue> own = DxfDynamicProperties.Section(copy.Item.Groups, "AcDbBlockAction");
            DxfBlockElement second = Labelled(block, "Q1");
            Assert.Equal(
                DxfDynamicProperties.Text(DxfDynamicProperties.Section(second.Item.Groups, "AcDbEvalExpr"), 90),
                Assert.Single(own, g => g.TypeCode == 91).Value
            );
            Assert.Contains(own, g => g.TypeCode == 330 && g.Value.Trim() == second.Item.Handle);
            Assert.DoesNotContain(own, g => g.TypeCode == 330 && g.Value.Trim() == carried.Item.Handle);
            db = DxfDatabase.Parse(db.ToText());
            Set(db, "P", 150.0, "P");
            Set(db, "P1", 150.0, "P1");
            Set(db, "Q", 150.0, "Q");
            Set(db, "Q1", 150.0, "Q1");
            Assert.Equal(Side(db, 0), Side(db, 1));
        }

        /// <summary>
        /// A rotate and a scale that carry a parameter are tied to it by two edges, each naming the other: so are their copies,
        /// without which AutoCAD 2021 listed no property of a sample block copied whole.
        /// </summary>
        [Theory]
        [InlineData("rotate")]
        [InlineData("linear scale")]
        public void ACopiedActionThatCarriesAParameter_KeepsItsTwoEdgesNamingEachOther(string kind)
        {
            Acting(kind, out DxfBlockTableRecord block, out List<DxfLine> lines);
            block.AddLinearParameter("Q", null, new GeoPoint3(100, 50, 0), new GeoPoint3(0, 50, 0), 20, null);
            DxfBlockElement carried = Labelled(block, "Q");
            DxfBlockElement action = DxfBlockAuthoring.Elements(block).Single(e => !e.IsParameter);
            DxfItem item = action.Item;
            List<DxfTypedValue> groups = item.File.TailOf(item, 0);
            int at = groups.FindIndex(g => g.TypeCode == 100 && g.Value.Trim() == "AcDbBlockAction");
            int end = groups.FindIndex(at, g => g.TypeCode == 1010);
            var held = new List<KeyValuePair<int, string>>
            {
                new KeyValuePair<int, string>(100, "AcDbBlockAction"),
                new KeyValuePair<int, string>(70, "1"),
                new KeyValuePair<int, string>(91, carried.Node.ToString(CultureInfo.InvariantCulture)),
                new KeyValuePair<int, string>(71, "1"),
                new KeyValuePair<int, string>(330, carried.Item.Handle),
            };
            held.AddRange(groups.Skip(end).Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value)));
            item.File.ReplaceTail(item, at, held);

            // The two edges of a carried parameter, made through the writer's own graph.
            const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            Type graphType = typeof(DxfDynamicBlockWriter).GetNestedType("Graph", BindingFlags.NonPublic);
            object Graph() => graphType.GetMethod("Of", Hidden).Invoke(null, new object[] { block });
            object graph = Graph();
            graphType.GetMethod("LinkPair", Hidden).Invoke(graph, new object[] { action.Node, carried.Node, 1 });
            graphType.GetMethod("Write", Hidden).Invoke(graph, null);

            int Paired()
            {
                var edges = (List<int[]>)graphType.GetField("_edges", Hidden).GetValue(Graph());

                for (int k = 0; k < edges.Count; k++)
                {
                    if (edges[k][0] != 4)
                    {
                        continue;
                    }

                    int pair = edges[k][4];
                    Assert.True(pair >= 0, "edge " + k + " names no pair");
                    Assert.Equal(k, edges[pair][4]);
                    Assert.Equal(edges[k][2], edges[pair][3]);
                    Assert.Equal(edges[k][3], edges[pair][2]);
                }

                return edges.Count(e => e[0] == 4);
            }

            Assert.Equal(2, Paired());

            CopyAll(
                block,
                lines,
                DxfBlockAuthoring.Elements(block),
                new GeoVector3(30, 500, 0),
                out List<DxfLine> copiedLines,
                out List<DxfBlockElement> copied
            );

            Assert.Equal(4, Paired());

            CopyAll(block, copiedLines, copied, new GeoVector3(30, 500, 0), out _, out _);

            Assert.Equal(6, Paired());
        }

        /// <summary>A state renamed only in the case of its letters is renamed in the lookup table too.</summary>
        [Fact]
        public void AStateRenamedInItsCaseAlone_IsRenamedInTheLookupTable()
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            DxfEntity[] all = block.Cast<DxfEntity>().ToArray();
            block.AddVisibilityParameter(
                "Kind",
                null,
                new GeoPoint3(130, 0, 0),
                new[] { new DxfBlockVisibilityState("One", all), new DxfBlockVisibilityState("S1", all) }
            );
            block.AddLookupParameter("Size", null, new GeoPoint3(50, -40, 0));
            DxfDynamicBlockWriter.AddLookupAction(Labelled(block, "Size"), new GeoPoint3(60, -50, 0));
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
            List<DxfBlockLookupInput> inputs = DxfDynamicBlockWriter.LookupInputs(block);
            grid.Columns.Insert(0, DxfBlockLookupGridColumn.Of(inputs.Single(i => i.Connection == "VisibilityState")));
            grid.Rows.Add(new[] { "One", "A" });
            grid.Rows.Add(new[] { "S1", "B" });
            DxfDynamicBlockWriter.SetLookupGrid(action, grid);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            string[] names = { "Kind", "Size" };
            Assert.Equal("S1 B", Set(db, "Kind", "S1", names));

            DxfBlockVisibility.Rename(block, "S1", "s1");

            Assert.Equal(
                new[] { "One", "s1" },
                DxfDynamicBlockWriter
                    .LookupGridOf(Element(block, DxfBlockElementKind.LookupAction))
                    .Rows.Select(r => r[0])
            );

            // The INSERT still holds S1, and its lookup is B's whatever the case.
            Assert.Equal("S1 B", Read(db, names));
        }

        [Fact]
        public void ALookupParameterCopied_HasNoLookupAction_AndTakesOne()
        {
            DxfDatabase db = Lookups(out DxfBlockTableRecord block);

            DxfDynamicBlockWriter.CopyParameter(Labelled(block, "Size"), new GeoVector3(0, -30, 0));

            DxfBlockElement copy = Labelled(block, "Size1");
            Assert.False(DxfDynamicBlockWriter.LookupActionHeld(copy));
            DxfDatabase read = DxfDatabase.Parse(db.ToText());
            DxfDynamicBlockReferenceProperty shown = Insert(read)
                .DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Size1");
            Assert.Equal(string.Empty, shown.Value);
            Assert.True(shown.ReadOnly);

            DxfDynamicBlockWriter.AddLookupAction(copy, new GeoPoint3(60, -80, 0));

            Assert.True(DxfDynamicBlockWriter.LookupActionHeld(Labelled(block, "Size1")));
            Assert.Equal("Custom", Value(DxfDatabase.Parse(db.ToText()), "Size1"));
        }

        [Fact]
        public void ALookupParameterAlone_ShowsAnEmptyTextReadOnly_AndTakesItsActionLater()
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            block.AddLookupParameter("Spare", null, new GeoPoint3(50, -40, 0));
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));

            DxfDynamicBlockReferenceProperty spare = Insert(db)
                .DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Spare");
            Assert.Equal(string.Empty, spare.Value);
            Assert.True(spare.ReadOnly);
            Assert.Equal("150", Set(db, "Width", 150.0, "Width"));

            DxfDynamicBlockWriter.AddLookupAction(Labelled(block, "Spare"), new GeoPoint3(60, -50, 0));

            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(
                Element(block, DxfBlockElementKind.LookupAction)
            );
            Assert.Equal("lookupString", Assert.Single(grid.Columns).Connection);
            Assert.Empty(grid.Rows);
            Assert.Throws<ArgumentException>(() =>
                DxfDynamicBlockWriter.AddLookupAction(Labelled(block, "Spare"), new GeoPoint3(0, 0, 0))
            );
        }

        /// <summary>AutoCAD 2021 showed Custom and set every other property of each of the three.</summary>
        [Theory]
        [InlineData("the lookup column alone")]
        [InlineData("an input column with no rows")]
        [InlineData("every row deleted")]
        public void ALookupTableWithNoRows_ShowsCustom_AndLocksNoProperty(string of)
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            block.AddLookupParameter("Size", null, new GeoPoint3(50, -40, 0));
            DxfDynamicBlockWriter.AddLookupAction(Labelled(block, "Size"), new GeoPoint3(60, -50, 0));
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);

            if (of != "the lookup column alone")
            {
                DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
                List<DxfBlockLookupInput> inputs = DxfDynamicBlockWriter.LookupInputs(block);
                grid.Columns.Insert(0, DxfBlockLookupGridColumn.Of(inputs.Single(i => i.Name == "Width")));

                if (of == "every row deleted")
                {
                    grid.Rows.Add(new[] { "150", "Mid" });
                    DxfDynamicBlockWriter.SetLookupGrid(action, grid);
                    grid = DxfDynamicBlockWriter.LookupGridOf(action);
                    grid.Rows.Clear();
                }

                DxfDynamicBlockWriter.SetLookupGrid(action, grid);
            }

            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            db = DxfDatabase.Parse(db.ToText());

            Assert.Equal("Custom", Value(db, "Size"));
            Assert.Equal("150 Custom", Set(db, "Width", 150.0, "Width", "Size"));
            Assert.Equal("70 Custom", Set(db, "Height", 70.0, "Height", "Size"));
        }

        [Theory]
        [InlineData(".dxf")]
        [InlineData(".dwg")]
        public void ATableOfListsAndTwoLookups_IsSetAsAutoCadSetsIt(string extension)
        {
            DxfDatabase db = Lookups(out _);
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);

            try
            {
                // A name of .dwg is given a DWG, which AutoCAD 2021 asks of that name (434 of a DXF's text).
                db.Save(path);
                db = extension == ".dwg" ? GeometryHelper.Dwg.DwgReader.Open(path) : DxfDatabase.Open(path);
            }
            finally
            {
                File.Delete(path);
            }

            string[] all = { "Width", "Height", "Size", "Code" };
            Assert.Equal("100 80 Other size No code", Set(db, "Height", 80.0, all));
            Assert.Equal("150 80 Mid B-2", Set(db, "Width", 150.0, all));
            Assert.Equal("200 80 Mid B-2", Set(db, "Width", 200.0, all));
            Assert.Equal("300 80 Other size No code", Set(db, "Width", 300.0, all));
            Assert.Equal("300 90 Large C-3", Set(db, "Height", 90.0, all));
            Assert.Equal("100 50 Small A-1", Set(db, "Size", "Small", all));
            Assert.Equal("150 80 Mid B-2", Set(db, "Size", "Mid", all));
            Assert.Equal("400 90 Large C-3", Set(db, "Size", "Large", all));
            Assert.Equal("123 90 Other size No code", Set(db, "Width", 123.0, all));
            Assert.True(
                Insert(db).DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Code").ReadOnly
            );
        }

        [Fact]
        public void TheTableRewritten_KeepsItsColumnsAndRows_AndAColumnTakenOutLeavesItsParameter()
        {
            DxfDatabase db = Lookups(out DxfBlockTableRecord block);
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
            Assert.Equal(new[] { "Width", "Height", "Size", "Code" }, grid.Columns.Select(c => c.Name));
            Assert.Equal(new[] { "150,200", "80", "Mid", "B-2" }, grid.Rows[1]);

            grid.Columns.RemoveAt(3);
            grid.Columns.RemoveAt(1);
            grid.Rows.Clear();
            grid.Rows.Add(new[] { "100", "Small" });
            grid.Rows.Add(new[] { "250", "Wide" });
            DxfDynamicBlockWriter.SetLookupGrid(action, grid);
            db = DxfDatabase.Parse(db.ToText());

            Assert.Equal("250 Wide", Set(db, "Width", 250.0, "Width", "Size"));
            Assert.Equal("250 Wide", Set(db, "Height", 70.0, "Width", "Size"));
            Assert.Equal(string.Empty, Value(db, "Code"));
        }

        [Theory]
        [InlineData(0, "[600,900]")]
        [InlineData(0, "about 100")]
        [InlineData(0, "-5")]
        [InlineData(2, " ")]
        [InlineData(2, "Mid")]
        public void ACellItsColumnDoesNotTake_IsRefused_AndNothingIsWritten(int column, string cell)
        {
            DxfDatabase db = Lookups(out DxfBlockTableRecord block);
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
            grid.Rows[0][column] = cell;
            string before = db.ToText();

            Assert.Throws<ArgumentException>(() => DxfDynamicBlockWriter.SetLookupGrid(action, grid));

            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void TheTableWrittenAsItWasRead_ChangesNothing()
        {
            DxfDatabase db = Lookups(out DxfBlockTableRecord block);
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            string before = db.ToText();

            DxfDynamicBlockWriter.SetLookupGrid(action, DxfDynamicBlockWriter.LookupGridOf(action));

            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AFlipAndAVisibilityState_AreInputsOfALookup_AsAutoCadSetsThem()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "FV", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var x = new DxfLine(new GeoPoint3(10, 0, 0), new GeoPoint3(40, 0, 0));
            var y = new DxfLine(new GeoPoint3(10, 10, 0), new GeoPoint3(40, 10, 0));
            block.AppendEntity(x);
            block.AppendEntity(y);
            DxfBlockFlipParameter flip = block.AddFlipParameter(
                "Hand",
                null,
                new GeoPoint3(0, -10, 0),
                new GeoPoint3(0, 50, 0)
            );
            block.AddFlipAction(flip, new DxfEntity[] { x });
            block.AddVisibilityParameter(
                "Kind",
                null,
                new GeoPoint3(60, 0, 0),
                new[]
                {
                    new DxfBlockVisibilityState("One", new DxfEntity[] { x }),
                    new DxfBlockVisibilityState("Two", new DxfEntity[] { x, y }),
                }
            );
            block.AddLookupParameter("Size", null, new GeoPoint3(50, -40, 0));
            DxfDynamicBlockWriter.AddLookupAction(Labelled(block, "Size"), new GeoPoint3(60, -50, 0));
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
            List<DxfBlockLookupInput> inputs = DxfDynamicBlockWriter.LookupInputs(block);
            grid.Columns.Insert(0, DxfBlockLookupGridColumn.Of(inputs.Single(i => i.Connection == "UpdatedFlip")));
            grid.Columns.Insert(1, DxfBlockLookupGridColumn.Of(inputs.Single(i => i.Connection == "VisibilityState")));
            grid.Rows.Add(new[] { "0", "One", "A" });
            grid.Rows.Add(new[] { "1", "One", "B" });
            grid.Rows.Add(new[] { "0", "Two", "C" });
            grid.Rows.Add(new[] { "1", "Two", "D" });
            DxfDynamicBlockWriter.SetLookupGrid(action, grid);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            db = DxfDatabase.Parse(db.ToText());

            string[] all = { "Hand", "Kind", "Size" };
            Assert.Equal("1 One B", Set(db, "Hand", (short)1, all));
            Assert.Equal("1 Two D", Set(db, "Kind", "Two", all));
            Assert.Equal("0 Two C", Set(db, "Hand", (short)0, all));
            Assert.Equal("0 One A", Set(db, "Kind", "One", all));
            Assert.Equal("1 One B", Set(db, "Size", "B", all));
            Assert.Equal("0 Two C", Set(db, "Size", "C", all));
            Assert.Equal("1 Two D", Set(db, "Size", "D", all));
            Assert.Equal("0 One A", Set(db, "Size", "A", all));
        }

        [Fact]
        public void AVisibilityStateRenamed_IsRenamedInTheLookupTables_AndARowOfADeletedStateSetsNothing()
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            DxfEntity[] all = block.Cast<DxfEntity>().ToArray();
            block.AddVisibilityParameter(
                "Kind",
                null,
                new GeoPoint3(130, 0, 0),
                new[] { new DxfBlockVisibilityState("One", all), new DxfBlockVisibilityState("Two", all) }
            );
            block.AddLookupParameter("Size", null, new GeoPoint3(50, -40, 0));
            DxfDynamicBlockWriter.AddLookupAction(Labelled(block, "Size"), new GeoPoint3(60, -50, 0));
            DxfBlockElement action = Element(block, DxfBlockElementKind.LookupAction);
            DxfBlockLookupGrid grid = DxfDynamicBlockWriter.LookupGridOf(action);
            List<DxfBlockLookupInput> inputs = DxfDynamicBlockWriter.LookupInputs(block);
            grid.Columns.Insert(0, DxfBlockLookupGridColumn.Of(inputs.Single(i => i.Name == "Width")));
            grid.Columns.Insert(1, DxfBlockLookupGridColumn.Of(inputs.Single(i => i.Connection == "VisibilityState")));
            grid.Rows.Add(new[] { "100", "One", "A" });
            grid.Rows.Add(new[] { "150", "Two", "B" });
            grid.Rows.Add(new[] { "100", "Two", "C" });
            DxfDynamicBlockWriter.SetLookupGrid(action, grid);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));

            DxfBlockVisibility.Rename(block, "Two", "Open");

            Assert.Equal(
                new[] { "One", "Open", "Open" },
                DxfDynamicBlockWriter
                    .LookupGridOf(Element(block, DxfBlockElementKind.LookupAction))
                    .Rows.Select(r => r[1])
            );
            string[] names = { "Width", "Kind", "Size" };
            Assert.Equal("150 Open B", Set(db, "Size", "B", names));
            Assert.Equal("100 One A", Set(db, "Size", "A", names));

            DxfBlockVisibility.Delete(block, "Open");

            // The row of the state alone changes nothing; the other one sets its width and no row's label matches.
            Assert.Equal("100 One A", Set(db, "Size", "C", names));
            Assert.Equal("150 One Custom", Set(db, "Size", "B", names));
        }

        [Fact]
        public void ConstructionGeometry_StaysInvisibleWhateverTheStatesShow()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "CG", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var x = new DxfLine(new GeoPoint3(10, 0, 0), new GeoPoint3(40, 0, 0));
            var guide = new DxfLine(new GeoPoint3(0, 5, 0), new GeoPoint3(50, 5, 0)) { Visible = false };
            block.AppendEntity(x);
            block.AppendEntity(guide);
            guide.XData = new[] { new DxfTypedValue(1001, "ACAD_BCONSTRUCTION"), new DxfTypedValue(1070, "1") };
            block.AddVisibilityParameter(
                "Kind",
                null,
                new GeoPoint3(60, 0, 0),
                new[]
                {
                    new DxfBlockVisibilityState("One", new DxfEntity[] { x, guide }),
                    new DxfBlockVisibilityState("Two", new DxfEntity[] { x, guide }),
                }
            );
            Assert.False(guide.Visible);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));

            Set(db, "Kind", "Two", "Kind");

            DxfEntity[] copies = Insert(db).BlockTableRecord.ToArray();
            Assert.Equal(new[] { true, false }, copies.Select(c => c.Visible));
        }

        [Theory]
        [InlineData(1)]
        [InlineData(0)]
        public void TheGripsOfALinearParameter_AreTakenOutAndMadeAgain(int count)
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            DxfBlockElement width = Labelled(block, "Width");

            DxfDynamicBlockWriter.SetGripCount(width, count);

            Assert.Equal(count, DxfDynamicBlockWriter.GripsOf(Labelled(block, "Width")).Count);
            Assert.Equal("150", Set(db, "Width", 150.0, "Width"));
            db = DxfDatabase.Parse(db.ToText());
            block = db.BlockTable["LK"];

            DxfDynamicBlockWriter.SetGripCount(Labelled(block, "Width"), 2);

            List<DxfBlockGripNode> grips = DxfDynamicBlockWriter.GripsOf(Labelled(block, "Width"));
            Assert.Equal(new[] { 0, 1 }, grips.Select(g => g.Slot));
            Assert.Equal(100.0, grips[1].Location.X, 9);
            Assert.Equal("200", Set(db, "Width", 200.0, "Width"));
        }

        [Fact]
        public void TheGripsOfAnXyParameter_AreOfoneTwoOrFour_AndAnotherNumberIsRefused()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "XY", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            block.AddXYParameter("W", null, "D", null, new GeoPoint3(0, 0, 0), new GeoPoint3(100, 50, 0));

            foreach (int count in new[] { 1, 4, 2, 0, 4 })
            {
                DxfDynamicBlockWriter.SetGripCount(Element(block, DxfBlockElementKind.XY), count);
                Assert.Equal(count, DxfDynamicBlockWriter.GripsOf(Element(block, DxfBlockElementKind.XY)).Count);
            }

            Assert.Throws<ArgumentException>(() =>
                DxfDynamicBlockWriter.SetGripCount(Element(block, DxfBlockElementKind.XY), 3)
            );
        }

        /// <summary>A state that still listed the grip taken out made AutoCAD 2021 read no property of the DXF.</summary>
        [Fact]
        public void AGripTakenOut_IsListedByNoVisibilityState()
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            DxfEntity[] entities = block.ToArray();
            // A parameter made before the visibility one: its grip is among what each state lists.
            block.AddLinearParameter("Span", null, new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0), -20, null);
            block.AddVisibilityParameter(
                "Kind",
                null,
                new GeoPoint3(60, 80, 0),
                new[] { new DxfBlockVisibilityState("One", entities), new DxfBlockVisibilityState("Two", entities) }
            );
            DxfBlockElement span = Element(block, DxfBlockElementKind.Linear);
            string grip = DxfDynamicBlockWriter.GripsOf(span).First().Item.Handle;
            Assert.Contains(Element(block, DxfBlockElementKind.Visibility).Item.Groups, g => g.Value.Trim() == grip);

            DxfDynamicBlockWriter.SetGripCount(span, 0);

            Assert.DoesNotContain(Element(block, DxfBlockElementKind.Visibility).Item.Groups, g =>
                (g.TypeCode == 333 || g.TypeCode == 332) && g.Value.Trim() == grip
            );
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            Assert.Equal("Two", Set(db, "Kind", "Two", "Kind"));
        }

        /// <summary>AutoCAD's bolts have a length parameter for each size, listed by the states of that size alone.</summary>
        [Fact]
        public void AGripMadeAgain_IsListedOnlyByTheStatesThatListItsParameter()
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            DxfEntity[] entities = block.ToArray();
            block.AddLinearParameter("Span", null, new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0), -20, null);
            block.AddVisibilityParameter(
                "Kind",
                null,
                new GeoPoint3(60, 80, 0),
                new[] { new DxfBlockVisibilityState("One", entities), new DxfBlockVisibilityState("Two", entities) }
            );
            string span = Element(block, DxfBlockElementKind.Linear).Item.Handle;
            string[] lines = db.ToText().Replace("\r\n", "\n").Split('\n');

            // The last state no longer lists the parameter: its 333 and one of the count before.
            int at = Enumerable
                .Range(0, lines.Length / 2)
                .Last(i => lines[2 * i].Trim() == "333" && lines[2 * i + 1].Trim() == span);
            int count = at;

            while (lines[2 * count].Trim() != "95")
            {
                count--;
            }

            lines[2 * count + 1] = (int.Parse(lines[2 * count + 1]) - 1).ToString();
            db = DxfDatabase.Parse(string.Join("\n", lines.Where((_, i) => i / 2 != at)));
            block = db.BlockTable["LK"];
            DxfDynamicBlockWriter.SetGripCount(Element(block, DxfBlockElementKind.Linear), 0);

            DxfDynamicBlockWriter.SetGripCount(Element(block, DxfBlockElementKind.Linear), 2);

            var listed = new List<DxfTypedValue>(Element(block, DxfBlockElementKind.Visibility).Item.Groups);
            Assert.Equal(1, listed.Count(g => g.TypeCode == 333 && g.Value.Trim() == span));
            List<DxfBlockGripNode> grips = DxfDynamicBlockWriter.GripsOf(Element(block, DxfBlockElementKind.Linear));
            Assert.Equal(2, grips.Count);
            Assert.All(grips, grip =>
                Assert.Equal(1, listed.Count(g => g.TypeCode == 333 && g.Value.Trim() == grip.Item.Handle))
            );
        }

        [Fact]
        public void TheLabelsOfAFlipsStates_AreKept()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "FL", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            block.AddFlipParameter("Hand", null, new GeoPoint3(0, -10, 0), new GeoPoint3(0, 50, 0));

            DxfBlockAuthoring.SetFlipLabels(Element(block, DxfBlockElementKind.Flip), "Left", "Right");

            DxfItem flip = Element(block, DxfBlockElementKind.Flip).Item;
            List<DxfTypedValue> own = DxfDynamicProperties.Section(flip.Groups, "AcDbBlockFlipParameter");
            Assert.Equal("Left", DxfDynamicProperties.Text(own, 307));
            Assert.Equal("Right", DxfDynamicProperties.Text(own, 308));
        }

        [Fact]
        public void AGripCyclingAndMoved_IsReadBack_AndResetPutsItBack()
        {
            Panel(out DxfBlockTableRecord block);
            DxfBlockElement width = Labelled(block, "Width");
            DxfBlockGripNode end = DxfDynamicBlockWriter.GripsOf(width)[1];

            DxfDynamicBlockWriter.SetCycling(end, false, 3);
            DxfDynamicBlockWriter.MoveGrip(end, new GeoVector3(5, 7, 0));

            end = DxfDynamicBlockWriter.GripsOf(Labelled(block, "Width"))[1];
            Assert.False(end.Cycling);
            Assert.Equal(3, end.CyclingOrder);
            Assert.Equal(105.0, end.Location.X, 9);
            DxfDynamicBlockWriter.ResetGrips(Labelled(block, "Width"));
            Assert.Equal(100.0, DxfDynamicBlockWriter.GripsOf(Labelled(block, "Width"))[1].Location.X, 9);
        }

        [Fact]
        public void AParameterMoved_TakesItsPointsAndItsGrips_AndLeavesTheActionAndItsGeometry()
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            DxfBlockElement action = Element(block, DxfBlockElementKind.Stretch);

            DxfDynamicBlockWriter.Move(Labelled(block, "Width"), new GeoVector3(0, -15, 0));

            DxfBlockElement width = Labelled(block, "Width");
            Assert.Equal(-15.0, width.Base.Value.Y, 9);
            Assert.Equal(-15.0, width.End.Value.Y, 9);
            Assert.All(DxfDynamicBlockWriter.GripsOf(width), g => Assert.Equal(-15.0, g.Location.Y, 9));
            Assert.Equal(action.At, Element(block, DxfBlockElementKind.Stretch).At);
            Assert.Equal("160", Set(db, "Width", 160.0, "Width"));
        }

        [Fact]
        public void AParameterCopied_HasItsOwnGripsNameAndLabel_AndNoAction()
        {
            DxfDatabase db = Panel(out DxfBlockTableRecord block);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));

            DxfDynamicBlockWriter.CopyParameter(Labelled(block, "Width"), new GeoVector3(0, -30, 0));

            DxfBlockElement copy = Labelled(block, "Width1");
            Assert.Equal(-30.0, copy.Base.Value.Y, 9);
            Assert.Equal(2, DxfDynamicBlockWriter.GripsOf(copy).Count);
            Assert.NotEqual(Labelled(block, "Width").Name, copy.Name);
            db = DxfDatabase.Parse(db.ToText());
            Assert.Equal("150 100", Set(db, "Width", 150.0, "Width", "Width1"));
        }
    }
}
