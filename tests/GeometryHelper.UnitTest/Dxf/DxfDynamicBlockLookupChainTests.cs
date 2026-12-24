using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A lookup property two tables write: its own, whose input is the visibility state, and one no lookup parameter names,
    /// whose input is a distance, as blocks made in AutoCAD chain a size and a view to the state drawn. AutoCAD 2021 ran both
    /// on a block of this shape: a distance set chooses the state, a state set gives the distance back.
    /// </summary>
    public class DxfDynamicBlockLookupChainTests
    {
        private const string Chain = "GH_CHAIN";

        private static DxfDatabase Authored()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var block = new DxfBlockTableRecord { Name = Chain, Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var lines = new[]
            {
                new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0)),
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(0, 0, 0)),
                new DxfLine(new GeoPoint3(10, 10, 0), new GeoPoint3(20, 20, 0)),
                new DxfLine(new GeoPoint3(10, 20, 0), new GeoPoint3(20, 10, 0)),
            };

            foreach (DxfLine line in lines)
            {
                block.AppendEntity(line);
            }

            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 60), lines.Take(3));
            DxfBlockLinearParameter depth = block.AddLinearParameter(
                "Depth",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(0, 50, 0),
                20,
                null
            );
            block.AddVisibilityParameter(
                "State",
                null,
                new GeoPoint3(20, -40, 0),
                new[]
                {
                    new DxfBlockVisibilityState("Plan", lines.Take(5).ToArray()),
                    new DxfBlockVisibilityState("Front", lines.Take(4).Concat(lines.Skip(5)).ToArray()),
                }
            );
            block.AddLookupParameter(
                "Kind",
                null,
                new GeoPoint3(40, -40, 0),
                new[] { DxfBlockLookupInput.Distance(width) },
                new[] { new DxfBlockLookupRow("small", 100), new DxfBlockLookupRow("large", 200) }
            );
            block.AddLookupParameter(
                "Spare",
                null,
                new GeoPoint3(60, -40, 0),
                new[] { DxfBlockLookupInput.Distance(depth) },
                new[] { new DxfBlockLookupRow("Plan", 50), new DxfBlockLookupRow("Front", 80) }
            );
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            return db;
        }

        /// <summary>
        /// The block of <see cref="Authored"/> with the two tables chained: the table of Spare takes the visibility state
        /// (Plan is large, Front is small or as given) and writes Kind, as the table of Width does. Kind names the one or the other, the
        /// state's where <paramref name="namesState"/>; no parameter names the second.
        /// </summary>
        private static DxfDatabase Chained(bool namesState, out string handle, string front = "small")
        {
            DxfDatabase db = Authored();
            handle = db.ModelSpace.OfType<DxfBlockReference>().Single(r => r.Name == Chain).Handle;

            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                return DxfDatabase.Parse(Rewired(Encoding.UTF8.GetString(stream.ToArray()), namesState, front));
            }
        }

        /// <summary>An object of a DXF text: its lines from its 0 to the next.</summary>
        private static List<(string Code, string Value)> Pairs(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            var pairs = new List<(string Code, string Value)>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                pairs.Add((lines[i].Trim(), lines[i + 1]));
            }

            return pairs;
        }

        /// <summary>The index of the group of a code after a given index, its value the one given where one is.</summary>
        private static int After(List<(string Code, string Value)> pairs, int from, string code, string value = null)
        {
            int at = from;

            while (pairs[at].Code != code || (value != null && pairs[at].Value != value))
            {
                at++;
            }

            return at;
        }

        private static int Object(List<(string Code, string Value)> pairs, string type, string holding)
        {
            for (int at = 0; at < pairs.Count; at++)
            {
                if (pairs[at].Code != "0" || pairs[at].Value != type)
                {
                    continue;
                }

                int end = After(pairs, at + 1, "0");

                if (holding == null || pairs.FindIndex(at, end - at, p => p.Value == holding) >= 0)
                {
                    return at;
                }
            }

            throw new InvalidOperationException("No " + type + " holds " + holding + ".");
        }

        private static string Id(List<(string Code, string Value)> pairs, int at) =>
            pairs[After(pairs, After(pairs, at, "100", "AcDbEvalExpr"), "90")].Value.Trim();

        private static void Set(List<(string Code, string Value)> pairs, int at, string value) =>
            pairs[at] = (pairs[at].Code, value);

        private static string Rewired(string text, bool namesState, string front)
        {
            List<(string Code, string Value)> pairs = Pairs(text);
            int width = Object(pairs, "BLOCKLOOKUPACTION", "small");
            int state = Object(pairs, "BLOCKLOOKUPACTION", "Plan");
            string kind = Id(pairs, Object(pairs, "BLOCKLOOKUPPARAMETER", "Kind"));
            string depth = Id(pairs, Object(pairs, "BLOCKLINEARPARAMETER", "Depth"));
            string spare = Id(pairs, Object(pairs, "BLOCKLOOKUPPARAMETER", "Spare"));
            string visibility = Id(pairs, Object(pairs, "BLOCKVISIBILITYPARAMETER", null));

            // The cells of the second table: the states, and the labels of Kind.
            Set(pairs, After(pairs, state, "302", "50"), "Plan");
            Set(pairs, After(pairs, After(pairs, state, "302", "Plan") + 1, "302"), "large");
            Set(pairs, After(pairs, state, "302", "80"), "Front");
            Set(pairs, After(pairs, After(pairs, state, "302", "Front") + 1, "302"), front);

            // Its input column: the visibility state (a text, not a real); its looked-up column: Kind.
            int column = After(pairs, state, "303");
            Set(pairs, After(pairs, column, "94"), visibility);
            Set(pairs, After(pairs, column, "95"), "1");
            Set(pairs, After(pairs, column, "96"), "0");
            Set(pairs, After(pairs, column, "304"), "VisibilityState");
            Set(pairs, After(pairs, After(pairs, column + 1, "303"), "94"), kind);

            // Kind names the state's table where asked, else its own of Width; Spare names none.
            string second = Id(pairs, state);
            int named = After(pairs, Object(pairs, "BLOCKLOOKUPPARAMETER", "Kind"), "100", "AcDbBlockLookUpParameter");

            if (namesState)
            {
                Set(pairs, After(pairs, named, "94"), second);
            }

            named = After(pairs, Object(pairs, "BLOCKLOOKUPPARAMETER", "Spare"), "100", "AcDbBlockLookUpParameter");
            Set(pairs, After(pairs, named, "94"), "999");

            Edges(pairs, second, new Dictionary<string, string> { { depth, visibility }, { spare, kind } });
            return string.Concat(pairs.Select(p => p.Code.PadLeft(3) + "\r\n" + p.Value + "\r\n"));
        }

        /// <summary>
        /// Moves the edges of the evaluation graph of one action from nodes to others, and links the edges into and out of
        /// each node again.
        /// </summary>
        private static void Edges(
            List<(string Code, string Value)> pairs,
            string action,
            Dictionary<string, string> moved
        )
        {
            int at = After(pairs, Object(pairs, "ACAD_EVALUATION_GRAPH", null), "100", "AcDbEvalGraph");
            int end = After(pairs, at + 1, "0");
            var index = new Dictionary<string, int>();
            var nodes = new List<int>();
            var edges = new List<int>();

            for (int i = at + 1; i < end; i++)
            {
                if (pairs[i].Code == "91" && i + 1 < end && pairs[i + 1].Code == "93")
                {
                    index[pairs[i + 2].Value.Trim()] = nodes.Count;
                    nodes.Add(i);
                    i += 7;
                }
                else if (pairs[i].Code == "92")
                {
                    edges.Add(i);
                    i += 9;
                }
            }

            string Number(int n) => n.ToString(CultureInfo.InvariantCulture).PadLeft(9);
            int Node(int i) => int.Parse(pairs[i].Value, CultureInfo.InvariantCulture);

            foreach (int edge in edges)
            {
                int from = Node(edge + 3),
                    to = Node(edge + 4);

                if (from != index[action] && to != index[action])
                {
                    continue;
                }

                foreach (KeyValuePair<string, string> pair in moved)
                {
                    if (from == index[pair.Key])
                    {
                        Set(pairs, edge + 3, Number(index[pair.Value]));
                    }

                    if (to == index[pair.Key])
                    {
                        Set(pairs, edge + 4, Number(index[pair.Value]));
                    }
                }
            }

            // Of a node: the first and last edge into it, the first and last out of it. Of an edge: the one before and after it
            // among those into its end, then among those out of its start.
            for (int side = 0; side < 2; side++)
            {
                for (int n = 0; n < nodes.Count; n++)
                {
                    List<int> own = edges.Where(e => Node(e + (side == 0 ? 4 : 3)) == n).ToList();
                    string Edge(int k) => k < 0 || k >= own.Count ? Number(-1) : pairs[own[k]].Value;
                    Set(pairs, nodes[n] + 4 + (2 * side), Edge(0));
                    Set(pairs, nodes[n] + 5 + (2 * side), Edge(own.Count - 1));

                    for (int k = 0; k < own.Count; k++)
                    {
                        Set(pairs, own[k] + 5 + (2 * side), Edge(k - 1));
                        Set(pairs, own[k] + 6 + (2 * side), Edge(k + 1));
                    }
                }
            }
        }

        private static DxfBlockReference Placed(DxfDatabase db, string handle) =>
            db.ModelSpace.OfType<DxfBlockReference>().Single(r => r.Handle == handle);

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference, string name) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        /// <summary>The properties and the drawing of the INSERT: the state shown, its size, its label and the lines drawn.</summary>
        private static void Shows(DxfBlockReference reference, string state, string kind, double width)
        {
            Assert.Equal(state, (string)Property(reference, "State").Value);
            Assert.Equal(kind, (string)Property(reference, "Kind").Value);
            Assert.Equal(width, (double)Property(reference, "Width").Value, 6);

            if (reference.Name == Chain)
            {
                return;
            }

            List<DxfLine> drawn = reference.BlockTableRecord.OfType<DxfLine>().Where(l => l.Visible).ToList();
            double mark = state == "Plan" ? 10 : 20;
            Assert.Equal(mark, drawn.Single(l => l.StartPoint.X == 10).StartPoint.Y, 6);
            Assert.Equal(width, drawn.Max(l => Math.Max(l.StartPoint.X, l.EndPoint.X)), 6);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ANewInsert_ShowsTheStateItsValuesLeadTo(bool namesState)
        {
            DxfDatabase db = Chained(namesState, out string handle);

            // AutoCAD 2021 read Front, small: the block's Width 100 is the row small, which the state Front is named by.
            Shows(Placed(db, handle), "Front", "small", 100);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ADistanceSet_ChoosesTheStateOfTheOtherTable(bool namesState)
        {
            DxfDatabase db = Chained(namesState, out string handle);

            Property(Placed(db, handle), "Width").Value = 200.0;

            Shows(Placed(db, handle), "Plan", "large", 200);

            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                DxfDatabase again = DxfDatabase.Parse(Encoding.UTF8.GetString(stream.ToArray()));
                Shows(Placed(again, handle), "Plan", "large", 200);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStateSet_GivesTheDistanceOfTheOtherTable(bool namesState)
        {
            DxfDatabase db = Chained(namesState, out string handle);

            Property(Placed(db, handle), "State").Value = "Plan";

            Shows(Placed(db, handle), "Plan", "large", 200);

            Property(Placed(db, handle), "State").Value = "Front";

            Shows(Placed(db, handle), "Front", "small", 100);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheLookupSet_GivesBothTheStateAndTheDistance(bool namesState)
        {
            DxfDatabase db = Chained(namesState, out string handle);

            Property(Placed(db, handle), "Kind").Value = "large";

            Shows(Placed(db, handle), "Plan", "large", 200);
        }

        // AutoCAD 2021 kept Front, and drew it: Spare, a lookup that names no action and shows nothing, is not the state.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ADistanceOfNoRow_KeepsTheStateShown(bool namesState)
        {
            DxfDatabase db = Chained(namesState, out string handle);

            Property(Placed(db, handle), "Width").Value = 150.0;

            Assert.Equal("Front", (string)Property(Placed(db, handle), "State").Value);
            Assert.Equal(20.0, Marked(Placed(db, handle)), 6);

            Property(Placed(db, handle), "Width").Value = 200.0;
            Property(Placed(db, handle), "Width").Value = 150.0;

            Assert.Equal("Plan", (string)Property(Placed(db, handle), "State").Value);
            Assert.Equal(10.0, Marked(Placed(db, handle)), 6);
        }

        /// <summary>Where the mark drawn starts: 10 up in the state Plan, 20 up in Front.</summary>
        private static double Marked(DxfBlockReference reference) =>
            reference.BlockTableRecord.OfType<DxfLine>().Single(l => l.Visible && l.StartPoint.X == 10).StartPoint.Y;

        // The state Front labelled medium, which the table of the widths has no row of: AutoCAD 2021 went back to Plan and
        // large at once, and drew neither Front at 200 nor at 100.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALabelTheOtherTableHasNoRowOf_IsRefusedAndNothingChanged(bool namesState)
        {
            DxfDatabase db = Chained(namesState, out string handle, "medium");
            Property(Placed(db, handle), "Width").Value = 200.0;
            Shows(Placed(db, handle), "Plan", "large", 200);

            foreach ((string name, object value) in new[] { ("State", (object)"Front"), ("Width", 100.0) })
            {
                NotSupportedException refused = Assert.Throws<NotSupportedException>(() =>
                    Property(Placed(db, handle), name).Value = value
                );

                Assert.Contains(Chain, refused.Message);
                Assert.Contains(name == "State" ? "medium" : "small", refused.Message);
                Shows(Placed(db, handle), "Plan", "large", 200);
            }

            Assert.Throws<NotSupportedException>(() =>
                Property(Placed(db, handle), "Kind").Value = namesState ? "medium" : "small"
            );
            Shows(Placed(db, handle), "Plan", "large", 200);
        }
    }
}
