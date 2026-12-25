using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Actions that carry parameters with their entities (chained parameters), made by the API. The numbers are those
    /// AutoCAD 2021 gave the same blocks in its console (G8).
    /// </summary>
    public class DxfDynamicBlockChainedTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private sealed class Made
        {
            public DxfDatabase Db { get; } = new DxfDatabase("AC1032");

            public DxfBlockTableRecord Block { get; } = new DxfBlockTableRecord { Name = "CHAIN" };

            public Made() => Db.BlockTable.Add(Block);

            public DxfLine Line(double x, double y, double u, double v)
            {
                var line = new DxfLine(P(x, y), P(u, v));
                Block.AppendEntity(line);
                return line;
            }

            public DxfBlockReference Insert()
            {
                var insert = new DxfBlockReference(P(0, 0), Block);
                Db.ModelSpace.AppendEntity(insert);
                return insert;
            }
        }

        private sealed class OfMyOwn : IDxfBlockParameter
        {
            public string Handle => "1A";
        }

        [Fact]
        public void AParameterOfAClassOfTheCallers_IsNotCalledNull()
        {
            var made = new Made();
            var moved = new DxfEntity[] { made.Line(0, 0, 10, 0) };
            DxfBlockPointParameter at = made.Block.AddPointParameter("At", null, P(20, 10));

            var own = Assert.Throws<System.ArgumentException>(() =>
                made.Block.AddMoveAction(at, moved, new IDxfBlockParameter[] { new OfMyOwn() })
            );
            var none = Assert.Throws<System.ArgumentNullException>(() =>
                made.Block.AddMoveAction(at, moved, new IDxfBlockParameter[] { null })
            );

            Assert.Contains("OfMyOwn", own.Message);
            Assert.Contains("is null", none.Message);
        }

        private static DxfBlockReference Set(DxfBlockReference insert, string name, object value)
        {
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;
            return insert;
        }

        private static void HasLine(DxfBlockReference insert, double x1, double y1, double x2, double y2) =>
            Assert.Contains(insert.BlockTableRecord.OfType<DxfLine>(), l =>
                l.StartPoint.DistanceTo(P(x1, y1)) < 1E-6 && l.EndPoint.DistanceTo(P(x2, y2)) < 1E-6
            );

        /// <summary>What the action of a node type holds: the node ids it carries (91) and what it works on (330).</summary>
        private static (List<string> Carried, List<string> Held, List<DxfTypedValue> Own) Action(
            DxfBlockTableRecord block,
            string type
        )
        {
            DxfItem graph = block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK").Item;
            DxfItem action = graph
                .Groups.Where(g => g.TypeCode == 360)
                .Select(g => block.File.ObjectItem(g.Value))
                .Last(n => n.Type == type);
            List<DxfTypedValue> groups = action.Groups.ToList();
            int from = groups.FindIndex(g => g.TypeCode == 100 && g.Value?.Trim() == "AcDbBlockAction");
            int to = groups.FindIndex(from + 1, g => g.TypeCode == 100);
            List<DxfTypedValue> head = groups.GetRange(from, to - from);
            return (
                head.Where(g => g.TypeCode == 91).Select(g => g.Value.Trim()).ToList(),
                head.Where(g => g.TypeCode == 330).Select(g => g.Value.Trim()).ToList(),
                groups.GetRange(to, groups.Count - to)
            );
        }

        private static (Made, DxfBlockLinearParameter) Stretched()
        {
            var made = new Made();
            DxfLine bottom = made.Line(0, 0, 100, 0),
                right = made.Line(100, 0, 100, 30),
                up = made.Line(100, 30, 0, 30);
            DxfBlockTableRecord b = made.Block;
            DxfBlockLinearParameter height = b.AddLinearParameter("Height", null, P(100, 0), P(100, 30), -8, null);
            b.AddStretchAction(height, new GeoPoint2(-10, 20), new GeoPoint2(130, 40), new DxfEntity[] { up, right });
            DxfBlockLinearParameter gauge = b.AddLinearParameter("Gauge", null, P(0, -10), P(100, -10), -5, null);
            DxfBlockPointParameter mark = b.AddPointParameter("Mark", null, P(100, 15));
            DxfBlockLinearParameter width = b.AddLinearParameter("Width", null, P(0, 0), P(100, 0), -20, null);
            b.AddStretchAction(
                width,
                new GeoPoint2(70, -15),
                new GeoPoint2(130, 40),
                new DxfEntity[] { bottom, right, up },
                new IDxfBlockParameter[] { height, gauge, mark }
            );
            return (made, height);
        }

        [Fact]
        public void AStretch_HoldsThePointsOfItsParametersInTheFrame()
        {
            (Made made, DxfBlockLinearParameter height) = Stretched();

            var (carried, held, own) = Action(made.Block, "BLOCKSTRETCHACTION");

            Assert.Equal(3, carried.Count);
            Assert.Contains(height.Handle, held);
            Assert.Equal("3", own.First(g => g.TypeCode == 75).Value.Trim());

            // Height by both its points, Gauge by its end, Mark by its position.
            Assert.Equal(new[] { "2", "1", "1" }, own.Where(g => g.TypeCode == 76).Select(g => g.Value.Trim()));
        }

        [Fact]
        public void AStretchThatCarries_IsSetAsAutoCadSetsIt()
        {
            (Made made, _) = Stretched();

            DxfBlockReference insert = Set(Set(made.Insert(), "Width", 150.0), "Height", 50.0);

            HasLine(insert, 0, 0, 150, 0);
            HasLine(insert, 150, 0, 150, 50);
            HasLine(insert, 150, 50, 0, 50);
            Assert.Equal(150.0, Assert.IsType<double>(Value(insert, "Gauge")), 9);
        }

        private static object Value(DxfBlockReference insert, string name) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value;

        [Fact]
        public void ARotateThatCarriesAStretchedParameter_TurnsWhatTheStretchMade()
        {
            var made = new Made();
            DxfLine shaft = made.Line(0, 0, 40, 0),
                head = made.Line(40, 0, 35, 4);
            DxfBlockTableRecord b = made.Block;
            DxfBlockLinearParameter reach = b.AddLinearParameter("Reach", null, P(0, 0), P(40, 0), -8, null);
            b.AddStretchAction(reach, new GeoPoint2(30, -10), new GeoPoint2(50, 10), new DxfEntity[] { shaft, head });
            DxfBlockRotationParameter angle = b.AddRotationParameter("Angle", null, P(0, 0), 20, 0);
            b.AddRotateAction(angle, new DxfEntity[] { shaft, head }, new IDxfBlockParameter[] { reach });

            DxfBlockReference insert = Set(Set(made.Insert(), "Angle", Math.PI / 2), "Reach", 70.0);

            HasLine(insert, 0, 0, 0, 70);
            HasLine(insert, 0, 70, -4, 65);
        }

        [Fact]
        public void AMoveThatCarriesAFlipAndAPoint_TakesThemAlong()
        {
            var made = new Made();
            DxfLine door = made.Line(60, 0, 90, 0),
                mark = made.Line(60, 0, 60, 10);
            DxfBlockTableRecord b = made.Block;
            DxfBlockFlipParameter hand = b.AddFlipParameter("Hand", null, P(60, -5), P(60, 5));
            b.AddFlipAction(hand, new DxfEntity[] { door });
            DxfBlockPointParameter dot = b.AddPointParameter("Dot", null, P(70, 5));
            DxfBlockLinearParameter at = b.AddLinearParameter("At", null, P(0, 0), P(0, 60), -15, null);
            b.AddMoveAction(at, new DxfEntity[] { door, mark }, new IDxfBlockParameter[] { hand, dot });

            DxfBlockReference insert = Set(Set(made.Insert(), "At", 80.0), "Hand", 1);

            HasLine(insert, 60, 20, 30, 20);
            HasLine(insert, 60, 20, 60, 30);
            Assert.Equal(25.0, Assert.IsType<double>(Value(insert, "Dot Y")), 9);
        }

        [Fact]
        public void AScaleAndAFlip_CarryWhatTheirActionsDoNotFollow()
        {
            var made = new Made();
            DxfLine a = made.Line(10, 0, 40, 0),
                c = made.Line(40, 0, 40, 20);
            DxfBlockTableRecord b = made.Block;
            DxfBlockLinearParameter gauge = b.AddLinearParameter("Gauge", null, P(10, -8), P(40, -8), -5, null);
            DxfBlockFlipParameter hand = b.AddFlipParameter("Hand", null, P(0, -5), P(0, 5));
            b.AddFlipAction(hand, new DxfEntity[] { a, c }, new IDxfBlockParameter[] { gauge });
            DxfBlockLinearParameter size = b.AddLinearParameter("Size", null, P(0, 0), P(0, 20), -8, null);
            DxfBlockPointParameter spot = b.AddPointParameter("Spot", null, P(20, 10));
            b.AddScaleAction(size, new[] { made.Line(0, 0, 0, 5) }, new IDxfBlockParameter[] { spot });

            Assert.Contains(gauge.Handle, Action(b, "BLOCKFLIPACTION").Held);
            Assert.Contains(spot.Handle, Action(b, "BLOCKSCALEACTION").Held);
            DxfBlockReference insert = Set(Set(made.Insert(), "Hand", 1), "Size", 40.0);

            HasLine(insert, -10, 0, -40, 0);
            Assert.Equal(40.0, Assert.IsType<double>(Value(insert, "Spot X")), 9);
        }

        [Fact]
        public void ACarriedBlockRoundTripsThroughDxfAndDwg()
        {
            (Made made, _) = Stretched();
            DxfBlockReference insert = Set(made.Insert(), "Width", 150.0);
            string dxf = System.IO.Path.GetTempFileName(),
                dwg = System.IO.Path.GetTempFileName();

            try
            {
                made.Db.Save(dxf);
                DwgWriter.Write(made.Db, dwg, made.Db.Version);

                foreach (DxfDatabase read in new[] { DxfDatabase.Open(dxf), DwgReader.Open(dwg) })
                {
                    DxfBlockReference again = read.ModelSpace.OfType<DxfBlockReference>().Single();
                    Set(again, "Height", 50.0);
                    HasLine(again, 150, 0, 150, 50);
                }
            }
            finally
            {
                System.IO.File.Delete(dxf);
                System.IO.File.Delete(dwg);
            }
        }

        /// <summary>
        /// A move At along y that carries Size, a distance along x from (60, 20) a scale follows. The scale holds the line at
        /// y = 20 the move takes, and, where <paramref name="partly"/>, one at y = 25 the move leaves.
        /// </summary>
        private static (Made, DxfBlockLinearParameter, DxfBlockLinearParameter, DxfEntity[]) Scaled(bool partly)
        {
            var made = new Made();
            DxfLine near = made.Line(60, 20, 75, 20),
                far = made.Line(60, 25, 70, 25);
            DxfBlockLinearParameter at = made.Block.AddLinearParameter("At", null, P(0, 0), P(0, 60), -15, null);
            DxfBlockLinearParameter size = made.Block.AddLinearParameter("Size", null, P(60, 20), P(75, 20), 5, null);
            var moved = partly ? new DxfEntity[] { near } : new DxfEntity[] { near, far };
            made.Block.AddMoveAction(at, moved, new IDxfBlockParameter[] { size });
            return (made, at, size, new DxfEntity[] { near, far });
        }

        [Fact]
        public void AScaleThatLeavesWhatTheMoveCarryingItsParameterTakes_IsRefused()
        {
            // AutoCAD 2021 scaled the line left behind about (60, 20) where Size was set before At, and about (60, 40) after
            // it: no value of such a block tells its shape.
            (Made made, _, DxfBlockLinearParameter size, DxfEntity[] both) = Scaled(true);
            var refused = Assert.Throws<NotSupportedException>(() => made.Block.AddScaleAction(size, both));
            Assert.Contains("Size", refused.Message);
        }

        [Fact]
        public void AScaleOfWhatTheMoveCarryingItsParameterTakes_IsSetAsAutoCadSetsIt()
        {
            (Made made, _, DxfBlockLinearParameter size, DxfEntity[] both) = Scaled(false);
            made.Block.AddScaleAction(size, both);
            DxfBlockReference insert = Set(Set(made.Insert(), "Size", 30.0), "At", 80.0);

            HasLine(insert, 60, 40, 90, 40);
            HasLine(insert, 60, 50, 80, 50);
        }

        [Fact]
        public void SuchAScaleAsTheBlockEditorWritesIt_IsRefusedWhenSet()
        {
            (Made made, _, DxfBlockLinearParameter size, DxfEntity[] both) = Scaled(true);

            // The writer refuses it; a block of the Block Editor may hold it: forget what was carried to make one.
            typeof(DxfBlockTableRecord)
                .GetField(
                    "_carriedHere",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance
                )
                .SetValue(made.Block, null);
            made.Block.AddScaleAction(size, both);
            DxfBlockReference insert = Set(made.Insert(), "Size", 30.0);

            var refused = Assert.Throws<NotSupportedException>(() => Set(insert, "At", 80.0));
            Assert.Contains("Size", refused.Message);
        }

        [Fact]
        public void WhatTheLibraryCouldNotSet_IsRefusedByNameAndNothingIsWritten()
        {
            var made = new Made();
            DxfLine line = made.Line(0, 0, 10, 0),
                other = made.Line(0, 5, 10, 5);
            DxfBlockTableRecord b = made.Block;
            DxfBlockLinearParameter at = b.AddLinearParameter("At", null, P(0, 0), P(10, 0), -8, null);
            DxfBlockXYParameter box = b.AddXYParameter("Width", null, "Depth", null, P(0, 0), P(10, 10));
            DxfBlockRotationParameter turn = b.AddRotationParameter("Turn", null, P(20, 0), 5, 0);
            b.AddRotateAction(turn, new DxfEntity[] { other });
            DxfBlockLinearParameter gauge = b.AddLinearParameter("Gauge", null, P(0, -10), P(10, -10), -5, null);
            b.AddStretchAction(gauge, new GeoPoint2(5, -1), new GeoPoint2(15, 1), new DxfEntity[] { line });
            int nodes = b.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK").Item.Groups.Count(g => g.TypeCode == 360);

            void Refused<T>(string name, Action add)
                where T : Exception
            {
                Assert.Contains(name, Assert.Throws<T>(add).Message);
                Assert.Equal(
                    nodes,
                    b.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK").Item.Groups.Count(g => g.TypeCode == 360)
                );
            }

            var moved = new DxfEntity[] { line };
            Refused<NotSupportedException>("Width", () => b.AddMoveAction(at, moved, new IDxfBlockParameter[] { box }));
            Refused<NotSupportedException>("Turn", () => b.AddMoveAction(at, moved, new IDxfBlockParameter[] { turn }));
            Refused<ArgumentException>("At", () => b.AddMoveAction(at, moved, new IDxfBlockParameter[] { at }));
            Refused<NotSupportedException>("Gauge", () =>
                b.AddStretchAction(
                    at,
                    new GeoPoint2(5, -15),
                    new GeoPoint2(15, -5),
                    new DxfEntity[0],
                    new IDxfBlockParameter[] { gauge }
                )
            );
            Refused<ArgumentException>("Gauge", () =>
                b.AddStretchAction(
                    at,
                    new GeoPoint2(50, 50),
                    new GeoPoint2(60, 60),
                    new DxfEntity[0],
                    new IDxfBlockParameter[] { gauge }
                )
            );
        }
    }
}
