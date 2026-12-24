using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Rotates and scales that take parameters along with the entities, and moves that take along what a rotate or a scale
    /// works about, the blocks built here as look-alikes of what AutoCAD's Block Editor writes: the carried parameter's node
    /// id listed by 91 of the action, its handle among what the action moves.
    /// </summary>
    public class DxfDynamicBlockTurnTests
    {
        private static readonly Tolerance Exact = new Tolerance(1E-9, 1E-9);
        private const double Close = 1E-9;
        private const double Quarter = Math.PI / 2;

        private static DxfDatabase Drawing(out DxfBlockTableRecord block)
        {
            var db = new DxfDatabase("AC1024");
            block = new DxfBlockTableRecord { Name = "GH_TURN", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            return db;
        }

        private static T Add<T>(DxfBlockTableRecord block, T entity)
            where T : DxfEntity
        {
            block.AppendEntity(entity);
            return entity;
        }

        private static DxfLine Line(DxfBlockTableRecord block, double x1, double y1, double x2, double y2) =>
            Add(block, new DxfLine(new GeoPoint3(x1, y1, 0), new GeoPoint3(x2, y2, 0)));

        private static DxfCircle Circle(DxfBlockTableRecord block, double x, double y) =>
            Add(block, new DxfCircle { Center = new GeoPoint3(x, y, 0), Radius = 2 });

        private static DxfItem Node(DxfBlockTableRecord block, string type)
        {
            DxfDBObject graph = block.ExtensionDictionary.GetAt("ACAD_ENHANCEDBLOCK");
            return graph
                .Item.Groups.Where(g => g.TypeCode == 360)
                .Select(g => graph.Item.File.ObjectItem(g.Value))
                .Last(n => n.Type == type);
        }

        private static void Rewrite(
            DxfItem node,
            Func<List<KeyValuePair<int, string>>, List<KeyValuePair<int, string>>> change
        )
        {
            DxfFile file = node.File;
            List<KeyValuePair<int, string>> groups = file.TailOf(node, 0)
                .Select(g => new KeyValuePair<int, string>(g.TypeCode, g.Value))
                .ToList();
            file.ReplaceTail(node, 0, change(groups));
        }

        /// <summary>
        /// Gives an action the entities it works on and the parameters it takes along, as AutoCAD writes them: the parameters'
        /// node ids after the count 70, then the handles of both. The library writes no rotate or scale of an entity another
        /// action works on, so each action is added on a point of its own and given its entities here.
        /// </summary>
        private static void Works(DxfItem action, DxfEntity[] entities, params DxfItem[] parameters) =>
            Rewrite(action, groups =>
            {
                int at = groups.FindIndex(g => g.Key == 100 && g.Value == "AcDbBlockAction");
                int end = groups.FindIndex(at, g => g.Key == 1010);
                List<string> handles = entities.Select(e => e.Handle).Concat(parameters.Select(p => p.Handle)).ToList();
                var held = new List<KeyValuePair<int, string>>
                {
                    new KeyValuePair<int, string>(70, parameters.Length.ToString(CultureInfo.InvariantCulture)),
                };
                held.AddRange(
                    parameters.Select(p => new KeyValuePair<int, string>(
                        91,
                        p.Groups.First(g => g.TypeCode == 90).Value.Trim()
                    ))
                );
                held.Add(new KeyValuePair<int, string>(71, handles.Count.ToString(CultureInfo.InvariantCulture)));
                held.AddRange(handles.Select(h => new KeyValuePair<int, string>(330, h)));
                return groups.Take(at + 1).Concat(held).Concat(groups.Skip(end)).ToList();
            });

        /// <summary>A point of its own for an action to be added on (see <see cref="Works"/>).</summary>
        private static DxfEntity[] Spare(DxfBlockTableRecord block) =>
            new DxfEntity[] { Add(block, new DxfDBPoint { Position = new GeoPoint3(-90, -90, 0) }) };

        private static DxfDatabase Reopened(DxfDatabase db) => DxfDatabase.Parse(db.ToText());

        private static DxfBlockReference TheInsert(DxfDatabase db) => db.ModelSpace.OfType<DxfBlockReference>().First();

        private static void Set(DxfDatabase db, string name, object value) =>
            TheInsert(db).DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;

        private static double Value(DxfDatabase db, string name) =>
            Assert.IsType<double>(
                TheInsert(db).DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value
            );

        private static GeoPoint3[] Centers(DxfDatabase db) =>
            TheInsert(db).BlockTableRecord.OfType<DxfCircle>().Select(c => c.Center).ToArray();

        private static DxfLine[] Lines(DxfDatabase db) => TheInsert(db).BlockTableRecord.OfType<DxfLine>().ToArray();

        private static void AssertAt(GeoPoint3 point, double x, double y) =>
            Assert.True(
                point.IsEqualTo(new GeoPoint3(x, y, 0), Exact),
                "the point is " + point + ", not (" + x + ", " + y + ")"
            );

        /// <summary>
        /// A rotate that takes along a linear parameter whose move moves a circle at (40, 0): Turn about (0, 0), Reach along x
        /// to (40, 0).
        /// </summary>
        private static DxfDatabase Arm()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfBlockRotationParameter turn = block.AddRotationParameter("Turn", null, new GeoPoint3(0, 0, 0), 10, 0);
            DxfBlockLinearParameter reach = block.AddLinearParameter(
                "Reach",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(40, 0, 0),
                -5,
                null
            );
            DxfLine line = Line(block, 0, 0, 40, 0);
            DxfCircle circle = Circle(block, 40, 0);
            block.AddMoveAction(reach, Spare(block));
            Works(Node(block, "BLOCKMOVEACTION"), new DxfEntity[] { circle });
            block.AddRotateAction(turn, Spare(block));
            Works(
                Node(block, "BLOCKROTATEACTION"),
                new DxfEntity[] { line, circle },
                Node(block, "BLOCKLINEARPARAMETER")
            );
            return Reopened(db);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ARotateTakingALinearParameterAlong_TurnsWhatItsMoveMoved(bool turnFirst)
        {
            DxfDatabase db = Arm();

            foreach (string name in turnFirst ? new[] { "Turn", "Reach" } : new[] { "Reach", "Turn" })
            {
                Set(db, name, name == "Turn" ? Quarter : 60.0);
                db = Reopened(db);
            }

            AssertAt(Centers(db)[0], 0, 60);
            Assert.Equal(60.0, Value(db, "Reach"), Close);
            Assert.Equal(Quarter, Value(db, "Turn"), Close);

            Set(db, "Turn", 0.0);
            db = Reopened(db);
            AssertAt(Centers(db)[0], 60, 0);
        }

        /// <summary>A scale by Size, from (0, 0) to (20, 0), that takes along the rotation parameter of the line it scales.</summary>
        private static DxfDatabase Dial()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfBlockLinearParameter size = block.AddLinearParameter(
                "Size",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(20, 0, 0),
                -5,
                null
            );
            DxfBlockRotationParameter turn = block.AddRotationParameter("Turn", null, new GeoPoint3(0, 0, 0), 10, 0);
            DxfLine line = Line(block, 0, 0, 10, 0);
            block.AddScaleAction(size, Spare(block));
            block.AddRotateAction(turn, Spare(block));
            Works(Node(block, "BLOCKSCALEACTION"), new DxfEntity[] { line }, Node(block, "BLOCKROTATIONPARAMETER"));
            Works(Node(block, "BLOCKROTATEACTION"), new DxfEntity[] { line });
            return Reopened(db);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AScaleTakingARotationParameterAlong_ScalesAndTurnsInEitherOrder(bool scaleFirst)
        {
            DxfDatabase db = Dial();

            foreach (string name in scaleFirst ? new[] { "Size", "Turn" } : new[] { "Turn", "Size" })
            {
                Set(db, name, name == "Turn" ? Quarter : 30.0);
                db = Reopened(db);
            }

            AssertAt(Assert.Single(Lines(db)).EndPoint, 0, 15);
            Assert.Equal(30.0, Value(db, "Size"), Close);
            Assert.Equal(Quarter, Value(db, "Turn"), Close);
        }

        /// <summary>A rotate about (0, 0) that takes along a point parameter at (20, 0) whose move moves a circle there.</summary>
        private static DxfDatabase Hand()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfBlockRotationParameter turn = block.AddRotationParameter("Turn", null, new GeoPoint3(0, 0, 0), 10, 0);
            DxfBlockPointParameter spot = block.AddPointParameter("Spot", null, new GeoPoint3(20, 0, 0));
            DxfCircle circle = Circle(block, 20, 0);
            block.AddMoveAction(spot, Spare(block));
            Works(Node(block, "BLOCKMOVEACTION"), new DxfEntity[] { circle });
            block.AddRotateAction(turn, Spare(block));
            Works(Node(block, "BLOCKROTATEACTION"), new DxfEntity[] { circle }, Node(block, "BLOCKPOINTPARAMETER"));
            return Reopened(db);
        }

        [Fact]
        public void ARotateTakingAPointParameterAlong_ShowsAndTakesItsPositionTurned()
        {
            DxfDatabase db = Hand();
            Set(db, "Turn", Quarter);
            db = Reopened(db);
            Assert.Equal(0.0, Value(db, "Spot X"), Close);
            Assert.Equal(20.0, Value(db, "Spot Y"), Close);

            Set(db, "Spot X", 5.0);
            db = Reopened(db);
            AssertAt(Centers(db)[0], 5, 20);
            Assert.Equal(5.0, Value(db, "Spot X"), Close);
            Assert.Equal(20.0, Value(db, "Spot Y"), Close);

            Set(db, "Turn", 0.0);
            db = Reopened(db);
            AssertAt(Centers(db)[0], 20, -5);
        }

        /// <summary>
        /// Width, from (0, 0) to (30, 0), moves a line from (30, 0) to (40, 0) and takes along the rotation parameter that
        /// turns it about (30, 0).
        /// </summary>
        private static DxfDatabase Gate()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(30, 0, 0),
                -5,
                null
            );
            DxfBlockRotationParameter turn = block.AddRotationParameter("Turn", null, new GeoPoint3(30, 0, 0), 10, 0);
            DxfLine line = Line(block, 30, 0, 40, 0);
            block.AddMoveAction(width, Spare(block));
            Works(Node(block, "BLOCKMOVEACTION"), new DxfEntity[] { line }, Node(block, "BLOCKROTATIONPARAMETER"));
            block.AddRotateAction(turn, Spare(block));
            Works(Node(block, "BLOCKROTATEACTION"), new DxfEntity[] { line });
            return Reopened(db);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AMoveTakingARotationParameterAlong_TurnsAboutWhereItTookIt(bool widthFirst)
        {
            DxfDatabase db = Gate();

            foreach (string name in widthFirst ? new[] { "Width", "Turn" } : new[] { "Turn", "Width" })
            {
                Set(db, name, name == "Turn" ? Quarter : 35.0);
                db = Reopened(db);
            }

            DxfLine line = Assert.Single(Lines(db));
            AssertAt(line.StartPoint, 35, 0);
            AssertAt(line.EndPoint, 35, 10);
            Assert.Equal(35.0, Value(db, "Width"), Close);
            Assert.Equal(Quarter, Value(db, "Turn"), Close);
        }

        /// <summary>
        /// Width moves a circle at (30, 0) and takes along the point parameter at (10, 10) whose own move moves a circle there.
        /// </summary>
        private static DxfDatabase Bubble()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(30, 0, 0),
                -5,
                null
            );
            DxfBlockPointParameter spot = block.AddPointParameter("Spot", null, new GeoPoint3(10, 10, 0));
            DxfCircle end = Circle(block, 30, 0);
            DxfCircle mark = Circle(block, 10, 10);
            block.AddMoveAction(spot, Spare(block));
            DxfItem own = Node(block, "BLOCKMOVEACTION");
            Works(own, new DxfEntity[] { mark });
            block.AddMoveAction(width, Spare(block));
            Works(Node(block, "BLOCKMOVEACTION"), new DxfEntity[] { end, mark }, Node(block, "BLOCKPOINTPARAMETER"));
            return Reopened(db);
        }

        [Fact]
        public void AMoveTakingAPointWithItsOwnMoveAlong_ShowsItWhereTakenAndMovesItFromThere()
        {
            DxfDatabase db = Bubble();
            Set(db, "Width", 35.0);
            db = Reopened(db);
            Assert.Equal(15.0, Value(db, "Spot X"), Close);
            AssertAt(Centers(db)[1], 15, 10);

            Set(db, "Spot X", 20.0);
            db = Reopened(db);
            AssertAt(Centers(db)[1], 20, 10);
            Assert.Equal(20.0, Value(db, "Spot X"), Close);

            Set(db, "Width", 30.0);
            db = Reopened(db);
            AssertAt(Centers(db)[1], 15, 10);
            Assert.Equal(15.0, Value(db, "Spot X"), Close);
        }

        /// <summary>
        /// A line from (0, 0) to (5, 0) copied 5 apart along Run, from (0, 0) to (0, 10), and turned about (0, 0) by a rotate
        /// that takes Run along; a flip over the x axis, where asked, mirrors it and Run too.
        /// </summary>
        private static DxfDatabase Fan(bool flips)
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfBlockRotationParameter turn = block.AddRotationParameter("Turn", null, new GeoPoint3(0, 0, 0), 10, 0);
            DxfBlockLinearParameter run = block.AddLinearParameter(
                "Run",
                null,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(0, 10, 0),
                -5,
                null
            );
            DxfLine line = Line(block, 0, 0, 5, 0);
            block.AddArrayAction(run, Spare(block), 5);
            Works(Node(block, "BLOCKARRAYACTION"), new DxfEntity[] { line });
            block.AddRotateAction(turn, Spare(block));
            DxfItem rotate = Node(block, "BLOCKROTATEACTION");
            Works(rotate, new DxfEntity[] { line }, Node(block, "BLOCKLINEARPARAMETER"));

            if (flips)
            {
                DxfBlockFlipParameter over = block.AddFlipParameter(
                    "Over",
                    null,
                    new GeoPoint3(-20, 0, 0),
                    new GeoPoint3(20, 0, 0)
                );
                block.AddFlipAction(over, Spare(block));
                Works(
                    Node(block, "BLOCKFLIPACTION"),
                    new DxfEntity[] { line },
                    Node(block, "BLOCKLINEARPARAMETER"),
                    Node(block, "BLOCKROTATIONPARAMETER"),
                    rotate
                );
            }

            return Reopened(db);
        }

        [Fact]
        public void ARotateTakingAnArrayAlong_TurnsTheWayTheCopiesGo()
        {
            DxfDatabase db = Fan(false);
            Set(db, "Turn", Quarter);
            db = Reopened(db);
            Set(db, "Run", 15.0);
            db = Reopened(db);

            DxfLine[] lines = Lines(db);
            Assert.Equal(3, lines.Length);

            for (int i = 0; i < 3; i++)
            {
                AssertAt(lines[i].StartPoint, -5 * i, 0);
                AssertAt(lines[i].EndPoint, -5 * i, 5);
            }
        }

        [Fact]
        public void ARotateAndAFlipTakingAnArrayAlong_SendTheCopiesAsTheyTakeTheEntity()
        {
            DxfDatabase db = Fan(true);
            Set(db, "Over", (short)1);
            db = Reopened(db);
            Set(db, "Turn", Quarter);
            db = Reopened(db);
            Set(db, "Run", 15.0);
            db = Reopened(db);

            // Turned a quarter and mirrored over the x axis: the copies go along x, the other way.
            DxfLine[] lines = Lines(db);
            Assert.Equal(3, lines.Length);

            for (int i = 0; i < 3; i++)
            {
                AssertAt(lines[i].StartPoint, -5 * i, 0);
                AssertAt(lines[i].EndPoint, -5 * i, -5);
            }
        }

        [Fact]
        public void AFlipSetWhileARotationThatTurnsItsLineIsOff_IsRefused()
        {
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfBlockRotationParameter turn = block.AddRotationParameter("Turn", null, new GeoPoint3(0, 0, 0), 10, 0);
            DxfBlockFlipParameter over = block.AddFlipParameter(
                "Over",
                null,
                new GeoPoint3(0, -20, 0),
                new GeoPoint3(0, 20, 0)
            );
            DxfLine line = Line(block, 5, 0, 15, 0);
            DxfLine turned = Line(block, 0, 5, 0, 15);
            block.AddFlipAction(over, Spare(block));
            Works(Node(block, "BLOCKFLIPACTION"), new DxfEntity[] { line }, Node(block, "BLOCKROTATIONPARAMETER"));
            block.AddRotateAction(turn, Spare(block));
            Works(Node(block, "BLOCKROTATEACTION"), new DxfEntity[] { turned }, Node(block, "BLOCKFLIPPARAMETER"));
            db = Reopened(db);

            Set(db, "Over", (short)1);
            db = Reopened(db);
            Set(db, "Turn", Quarter);
            db = Reopened(db);
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() => Set(db, "Over", (short)0));
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AScaleAboutAPointARotateTurned_IsRefused()
        {
            // The rotate takes Size along, about whose base point the scale works, and the scale takes Turn along.
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfBlockRotationParameter turn = block.AddRotationParameter("Turn", null, new GeoPoint3(0, 0, 0), 10, 0);
            DxfBlockLinearParameter size = block.AddLinearParameter(
                "Size",
                null,
                new GeoPoint3(5, 0, 0),
                new GeoPoint3(25, 0, 0),
                -5,
                null
            );
            DxfLine line = Line(block, 5, 0, 15, 0);
            block.AddScaleAction(size, Spare(block));
            block.AddRotateAction(turn, Spare(block));
            Works(Node(block, "BLOCKROTATEACTION"), new DxfEntity[] { line }, Node(block, "BLOCKLINEARPARAMETER"));
            Works(Node(block, "BLOCKSCALEACTION"), new DxfEntity[] { line }, Node(block, "BLOCKROTATIONPARAMETER"));
            db = Reopened(db);

            Set(db, "Turn", Quarter);
            db = Reopened(db);
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() => Set(db, "Size", 30.0));
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AnAngleInStepsWithNoMinimum_CountsTheStepsFromTheBlocksOwnAngle()
        {
            // Own angle 10 degrees, steps of 15 degrees and no minimum: 40 degrees is own and two steps.
            double degree = Math.PI / 180;
            DxfDatabase db = Drawing(out DxfBlockTableRecord block);
            DxfBlockRotationParameter turn = block.AddRotationParameter(
                "Turn",
                null,
                new GeoPoint3(0, 0, 0),
                10,
                10 * degree,
                DxfBlockParameterValueSet.Increments(10 * degree, 355 * degree, 15 * degree)
            );
            DxfLine line = Line(block, 0, 0, 10, 0);
            block.AddRotateAction(turn, new DxfEntity[] { line });
            Rewrite(Node(block, "BLOCKROTATIONPARAMETER"), groups => groups
                    .Select(g =>
                        g.Key == 96 ? new KeyValuePair<int, string>(96, "4")
                        : g.Key == 141 ? new KeyValuePair<int, string>(141, "0.0")
                        : g
                    )
                    .ToList());
            db = Reopened(db);

            Set(db, "Turn", 41 * degree);

            Assert.Equal(40 * degree, Value(db, "Turn"), Close);
        }
    }
}
