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
    }
}
