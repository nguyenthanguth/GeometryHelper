using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Values drawn as AutoCAD 2021 drew them on blocks built here: the copies of an array only once its own parameter was set,
    /// the angles of a rotation parameter with steps and bounds, and dynamic blocks brought into older drawings (check dyn4).
    /// </summary>
    public class DxfDynamicBlockAsAutoCadTests
    {
        private static DxfBlockTableRecord NewBlock(out DxfDatabase db)
        {
            db = new DxfDatabase("AC1024");
            var block = new DxfBlockTableRecord { Name = "GH_DYN4", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            return block;
        }

        private static DxfLine Line(DxfBlockTableRecord block, double x1, double y1, double x2, double y2)
        {
            var line = new DxfLine(new GeoPoint3(x1, y1, 0), new GeoPoint3(x2, y2, 0));
            block.AppendEntity(line);
            return line;
        }

        private static DxfBlockReference TheInsert(DxfDatabase db) => db.ModelSpace.OfType<DxfBlockReference>().First();

        private static void Set(DxfDatabase db, string name, object value) =>
            TheInsert(db).DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;

        private static int Lines(DxfDatabase db) =>
            TheInsert(db).BlockTableRecord.OfType<DxfLine>().Count(l => l.Visible);

        /// <summary>
        /// A line arrayed 5 apart along Run, a distance of 10, and a second line: Over flips the second line, Look hides it,
        /// Size looks Run up (A is 10, B is 15), and Up, a second array of its own, copies a third line.
        /// </summary>
        private static DxfDatabase Arrayed()
        {
            DxfBlockTableRecord block = NewBlock(out DxfDatabase db);
            DxfLine copied = Line(block, 0, 0, 3, 0);
            DxfLine other = Line(block, 30, 0, 30, 5);
            DxfLine third = Line(block, 60, 0, 63, 0);
            DxfBlockLinearParameter run = block.AddLinearParameter(
                "Run",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(0, 10, 0),
                -5,
                null
            );
            DxfBlockLinearParameter up = block.AddLinearParameter(
                "Up",
                null,
                new GeoPoint3(60, 0, 0),
                new GeoPoint3(60, 10, 0),
                -5,
                null
            );
            DxfBlockFlipParameter over = block.AddFlipParameter(
                "Over",
                null,
                new GeoPoint3(20, 0, 0),
                new GeoPoint3(40, 0, 0)
            );
            block.AddArrayAction(run, new DxfEntity[] { copied }, 5);
            block.AddArrayAction(up, new DxfEntity[] { third }, 5);
            block.AddFlipAction(over, new DxfEntity[] { other });
            block.AddLookupParameter(
                "Size",
                null,
                new GeoPoint3(40, 20, 0),
                new[] { DxfBlockLookupInput.Distance(run) },
                new[] { new DxfBlockLookupRow("A", 10), new DxfBlockLookupRow("B", 15) }
            );
            block.AddVisibilityParameter(
                "Look",
                null,
                new GeoPoint3(0, 60, 0),
                new[]
                {
                    new DxfBlockVisibilityState("All", new DxfEntity[] { copied, other, third }),
                    new DxfBlockVisibilityState("One", new DxfEntity[] { copied, third }),
                }
            );
            return db;
        }

        [Fact]
        public void AFlipOrAVisibilityState_DrawsNoCopyOfAnArray()
        {
            DxfDatabase db = Arrayed();
            Set(db, "Over", (short)1);
            Assert.Equal(3, Lines(db));
            Set(db, "Look", "One");
            Assert.Equal(2, Lines(db));
            Set(db, "Look", "All");
            Set(db, "Over", (short)0);
            Assert.Equal(3, Lines(db));

            db = DxfDatabase.Parse(db.ToText());
            Set(db, "Over", (short)1);
            Assert.Equal(3, Lines(db));
        }

        [Theory]
        [InlineData(10.0, 4)]
        [InlineData(15.0, 5)]
        public void AnArraySet_EvenToItsOwnDistance_DrawsItsCopiesAndNotTheOthers(double distance, int lines)
        {
            DxfDatabase db = Arrayed();
            Set(db, "Run", distance);
            Assert.Equal(lines, Lines(db));

            // The history tells a later set of another property that the array was set.
            db = DxfDatabase.Parse(db.ToText());
            Set(db, "Over", (short)1);
            Assert.Equal(lines, Lines(db));
            Set(db, "Run", 10.0);
            Assert.Equal(4, Lines(db));
        }

        [Fact]
        public void ALookupSet_DrawsTheCopies_AndTheBlockReset_NoneAfter()
        {
            DxfDatabase db = Arrayed();
            Set(db, "Size", "A");
            Assert.Equal(4, Lines(db));
            TheInsert(db).ResetBlock();
            Set(db, "Over", (short)1);
            Assert.Equal(3, Lines(db));
        }

        /// <summary>
        /// A line arrayed every 4 along Run, a distance of 10, a line Over flips and Side moves, and a line Mid moves. The
        /// tables of the block tie parameters to one another: lookups of Side and Mid and of Mid and Run, one lookup of Side
        /// and Run, or a block properties table of Run alone, of Side alone, or of Run and the visibility state.
        /// </summary>
        private static DxfDatabase Tabled(string tables)
        {
            DxfBlockTableRecord block = NewBlock(out DxfDatabase db);
            DxfLine copied = Line(block, 0, 2, 0, 5);
            DxfLine other = Line(block, 60, 0, 60, 5);
            DxfLine middle = Line(block, 30, 40, 30, 45);
            DxfBlockLinearParameter Linear(string name, double x, double y) =>
                block.AddLinearParameter(name, null, new GeoPoint3(x, y, 0), new GeoPoint3(x + 10, y, 0), 8, null);
            DxfBlockLinearParameter run = Linear("Run", 0, 0);
            DxfBlockLinearParameter side = Linear("Side", 60, 0);
            DxfBlockLinearParameter mid = Linear("Mid", 30, 40);
            block.AddArrayAction(run, new DxfEntity[] { copied }, 4);
            block.AddMoveAction(side, new DxfEntity[] { other });
            block.AddMoveAction(mid, new DxfEntity[] { middle });
            DxfBlockFlipParameter over = block.AddFlipParameter(
                "Over",
                null,
                new GeoPoint3(50, 0, 0),
                new GeoPoint3(70, 0, 0)
            );
            block.AddFlipAction(over, new DxfEntity[] { other });

            void Lookup(string name, DxfBlockLinearParameter first, DxfBlockLinearParameter second, double y) =>
                block.AddLookupParameter(
                    name,
                    null,
                    new GeoPoint3(40, y, 0),
                    new[] { DxfBlockLookupInput.Distance(first), DxfBlockLookupInput.Distance(second) },
                    new[] { new DxfBlockLookupRow("A", 10, 10), new DxfBlockLookupRow("B", 15, 15) }
                );

            void Table(DxfBlockPropertiesTableColumn[] columns, params object[][] rows) =>
                block.AddBlockPropertiesTable(
                    new GeoPoint3(30, -20, 0),
                    columns,
                    rows.Select(r => new DxfBlockPropertiesTableRow(r)).ToArray()
                );

            if (tables == "chained")
            {
                Lookup("One", side, mid, 20);
                Lookup("Two", mid, run, 30);
            }
            else if (tables == "lookup")
            {
                Lookup("One", side, run, 20);
            }
            else if (tables == "state")
            {
                block.AddVisibilityParameter(
                    "Look",
                    null,
                    new GeoPoint3(0, 60, 0),
                    new[]
                    {
                        new DxfBlockVisibilityState("All", new DxfEntity[] { copied, other, middle }),
                        new DxfBlockVisibilityState("Two", new DxfEntity[] { copied, middle }),
                    }
                );
                Table(
                    new[]
                    {
                        DxfBlockPropertiesTableColumn.Distance(run),
                        DxfBlockPropertiesTableColumn.Visibility(block),
                    },
                    new object[] { 10.0, "All" },
                    new object[] { 15.0, "Two" }
                );
            }
            else
            {
                Table(
                    new[] { DxfBlockPropertiesTableColumn.Distance(tables == "run" ? run : side) },
                    new object[] { 10.0 },
                    new object[] { 15.0 }
                );
            }

            return db;
        }

        // Each row is AutoCAD 2021's answer (check dyn4): the tables, what is set in turn, the lines then shown.
        [Theory]
        [InlineData("run", "Over", 3)] // a flip of a block with a table draws no copy of a column's array
        [InlineData("run", "Over Back", 3)]
        [InlineData("run", "Run", 4)]
        [InlineData("run", "Row", 4)]
        [InlineData("side", "Side", 3)] // Run is no column
        [InlineData("side", "Row", 3)]
        [InlineData("lookup", "Over", 3)]
        [InlineData("lookup", "Side", 4)] // a lookup looks Side up with Run
        [InlineData("lookup", "Side Over", 4)]
        [InlineData("chained", "Over", 3)]
        [InlineData("chained", "Side", 4)] // Side with Mid, Mid with Run
        [InlineData("chained", "Mid", 4)]
        [InlineData("state", "Over", 3)]
        [InlineData("state", "Look", 3)] // two lines and the copy
        [InlineData("state", "Side", 3)] // Side is no column
        public void AnArrayIsSet_ByWhatATableTiesItsParameterTo(string tables, string sets, int lines)
        {
            DxfDatabase db = Tabled(tables);

            foreach (string what in sets.Split(' '))
            {
                if (what == "Over" || what == "Back")
                {
                    Set(db, "Over", (short)(what == "Over" ? 1 : 0));
                }
                else if (what == "Look")
                {
                    Set(db, "Look", "Two");
                }
                else if (what == "Row")
                {
                    Set(db, "Block Table1", (short)0);
                }
                else
                {
                    Set(db, what, what == "Run" ? 10.0 : 13.0);
                }

                // The history of the INSERT tells the next set.
                db = DxfDatabase.Parse(db.ToText());
            }

            Assert.Equal(lines, Lines(db));
        }

        /// <summary>
        /// A line turned by Turn, whose own angle and value set (flags: 1 a minimum, 2 a maximum, 4 steps) are given in
        /// degrees. The library writes no steps of an angle, so the parameter's groups are written here.
        /// </summary>
        private static DxfDatabase Turned(int flags, double own, double minimum, double maximum, double step)
        {
            DxfBlockTableRecord block = NewBlock(out DxfDatabase db);
            DxfLine line = Line(block, 0, 0, 10, 0);
            DxfBlockRotationParameter turn = block.AddRotationParameter(
                "Turn",
                null,
                new GeoPoint3(0, 0, 0),
                10,
                own * Math.PI / 180,
                null
            );
            block.AddRotateAction(turn, new DxfEntity[] { line });
            DxfDBObject graph = block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK");
            DxfItem node = graph
                .Item.Groups.Where(g => g.TypeCode == 360)
                .Select(g => graph.Item.File.ObjectItem(g.Value))
                .Single(n => n.Type == "BLOCKROTATIONPARAMETER");

            string Degrees(double degrees) => (degrees * Math.PI / 180).ToString("R", CultureInfo.InvariantCulture);
            var written = new Dictionary<int, string>
            {
                { 96, flags.ToString(CultureInfo.InvariantCulture) },
                { 141, Degrees(minimum) },
                { 142, Degrees(maximum) },
                { 143, Degrees(step) },
            };
            node.File.ReplaceTail(
                node,
                0,
                node.File.TailOf(node, 0)
                    .Select(g => new KeyValuePair<int, string>(
                        g.TypeCode,
                        written.TryGetValue(g.TypeCode, out string value) ? value : g.Value
                    ))
                    .ToList()
            );
            return db;
        }

        // Each row is AutoCAD 2021's answer (check dyn4): flags, own angle, minimum, maximum, step, asked, taken.
        [Theory]
        [InlineData(6, 10, 0, 100, 15, 354.3, 10)] // a maximum alone: the steps are the own angle's, from nought to it
        [InlineData(6, 10, 0, 100, 15, 69.7, 70)]
        [InlineData(5, 10, 40, 0, 15, 355, 355)] // a minimum above the own angle: from it round to the own angle
        [InlineData(5, 10, 40, 0, 15, 67.5, 70)]
        [InlineData(7, 10, 300, 60, 25, 354.3, 345)] // through nought
        [InlineData(7, 10, 300, 60, 25, 0, 10)]
        [InlineData(6, 250, 0, 100, 15, 150, 100)] // the own angle past the maximum: from it round to the maximum
        [InlineData(7, 10, 30, 200, 25, 20, 10)] // the own angle below both: it is the minimum
        [InlineData(7, 250, 30, 200, 25, 330, 250)] // above both: it is the maximum
        [InlineData(7, 195, 195, -215, 45, 90, 105)] // a maximum written two turns below the minimum: from it round to 145
        [InlineData(3, 10, 300, 60, 0, 200, 200)] // no steps and bounds through nought: every angle
        [InlineData(2, 250, 0, 100, 0, 110, 110)]
        [InlineData(1, 10, 200, 0, 0, 100, 100)]
        [InlineData(3, 10, 30, 200, 0, 290, 10)]
        [InlineData(3, 350, 30, 200, 0, 280, 280)]
        public void AnAngleWithStepsAndBounds_IsTakenAsAutoCadTookIt(
            int flags,
            double own,
            double minimum,
            double maximum,
            double step,
            double asked,
            double taken
        )
        {
            DxfDatabase db = Turned(flags, own, minimum, maximum, step);
            Set(db, "Turn", asked * Math.PI / 180);
            double value = (double)
                TheInsert(db).DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Turn").Value;
            double off = Math.Abs(value * 180 / Math.PI - taken) % 360;
            Assert.True(Math.Min(off, 360 - off) < 1E-6, "taken to " + value * 180 / Math.PI + ", not " + taken);
        }

        [Fact]
        public void AnAngleAutoCadTakesByItsRounding_IsRefusedByName()
        {
            // Steps of 25 from 180 between 300 and 60: 330 is six steps as a number, and AutoCAD took it to 340.
            DxfDatabase db = Turned(7, 180, 300, 60, 25);
            var refused = Assert.Throws<NotSupportedException>(() => Set(db, "Turn", 330 * Math.PI / 180));
            Assert.Contains("steps not dividing a turn", refused.Message);
        }

        /// <summary>A drawing of R2018 with a line 100 long, stretched by Width, and an INSERT of it set to 200.</summary>
        private static DxfDatabase Stretched()
        {
            var drawing = new DxfDatabase("AC1032");
            var panel = new DxfBlockTableRecord { Name = "GH_PANEL", Origin = new GeoPoint3(0, 0, 0) };
            drawing.BlockTable.Add(panel);
            DxfLine line = Line(panel, 0, 0, 100, 0);
            DxfBlockLinearParameter width = panel.AddLinearParameter(
                "Width",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            panel.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 10), new DxfEntity[] { line });
            drawing.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), panel));
            Set(drawing, "Width", 200.0);
            return drawing;
        }

        [Theory]
        [InlineData("AC1015", false)]
        [InlineData("AC1018", false)]
        [InlineData("AC1021", false)]
        [InlineData("AC1015", true)]
        public void ADynamicInsertBroughtIntoADrawingOlderThanR2010_StaysDynamic(string version, bool whole)
        {
            DxfDatabase source = Stretched();
            var db = new DxfDatabase(version);

            if (whole)
            {
                db.Insert(GeoTransform3.Identity, source, true);
            }
            else
            {
                source.WblockCloneObjects(new[] { TheInsert(source) }, db.ModelSpace);
            }

            db = DxfDatabase.Parse(db.ToText());
            Assert.Equal("GH_PANEL", TheInsert(db).DynamicBlockTableRecord.Name);
            Set(db, "Width", 270.0);
            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;

            foreach (DxfDatabase again in new[] { DxfDatabase.Parse(db.ToText()), DwgReader.Open(stream) })
            {
                Assert.Equal("GH_PANEL", TheInsert(again).DynamicBlockTableRecord.Name);
                Assert.Equal(270.0, TheInsert(again).BlockTableRecord.OfType<DxfLine>().Single().EndPoint.X, 9);
            }
        }

        // A DWG older than R2010 has no identifier of a polyline's vertex but in a record of the polyline, without which its
        // A drawing older than R2007 has no group for the lock of an attribute's position: it came unlocked from the file, and
        // AutoCAD placed the attribute otherwise at the next value set (check dyn4).
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void ALockedAttributeOfADynamicBlockBroughtIntoADrawingOlderThanR2007_StaysLockedInItsFile(
            string version
        )
        {
            var source = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "GH_TAGGED" };
            source.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));
            var definition = new DxfAttributeDefinition(new GeoPoint3(95, 5, 0), "x", "TAG", "Tag?", null);
            block.AppendEntity(definition);
            definition.LockPositionInBlock = true;
            var line = block.OfType<DxfLine>().Single();
            DxfBlockFlipParameter flip = block.AddFlipParameter(
                "Flip",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(0, 50, 0)
            );
            block.AddFlipAction(flip, new DxfEntity[] { line });
            source.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));

            var db = new DxfDatabase(version);
            source.WblockCloneObjects(new[] { TheInsert(source) }, db.ModelSpace);

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            foreach (DxfDatabase read in new[] { DwgReader.Open(stream), DxfDatabase.Parse(db.ToText()) })
            {
                Assert.True(TheInsert(read).IsDynamicBlock);
                DxfAttributeDefinition kept = Assert.Single(
                    read.BlockTable["GH_TAGGED"].OfType<DxfAttributeDefinition>()
                );
                Assert.True(kept.LockPositionInBlock);
                IEnumerable<DxfTypedValue> data = kept.XData.SkipWhile(g =>
                    g.TypeCode != 1001 || g.Value != "AcDbAttr"
                );
                Assert.Equal(new[] { "0", "1" }, data.Where(g => g.TypeCode == 1070).Select(g => g.Value.Trim()));
            }
        }

        // writer leaves the constraints out, and the block came static from the file (check dyn4).
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        public void AConstrainedPolylineBroughtIntoADrawingOlderThanR2010_IsStillDynamicInItsDwg(string version)
        {
            var source = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "GH_RECT" };
            source.BlockTable.Add(block);
            var rectangle = new DxfPolyline { Closed = true };
            rectangle.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            rectangle.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            rectangle.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
            rectangle.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
            block.AppendEntity(rectangle);

            for (int side = 0; side < 4; side++)
            {
                block.AddGeometricConstraint(
                    side % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(rectangle, side)
                );
            }

            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.Vertex(rectangle, 0),
                DxfConstraintReference.Vertex(rectangle, 1),
                -10
            );
            source.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            Set(source, "Width", 150.0);

            var db = new DxfDatabase(version);
            source.WblockCloneObjects(new[] { TheInsert(source) }, db.ModelSpace);

            foreach (double width in new[] { 180.0, 210.0 })
            {
                var stream = new MemoryStream();
                DwgWriter.Write(db, stream, version);
                stream.Position = 0;
                db = DwgReader.Open(stream);
                Assert.Equal("GH_RECT", TheInsert(db).DynamicBlockTableRecord.Name);
                Set(db, "Width", width);
                double right = TheInsert(db).BlockTableRecord.OfType<DxfPolyline>().Single().GetPoint2dAt(1).X;
                Assert.Equal(width, right, 9);
            }
        }
    }
}
