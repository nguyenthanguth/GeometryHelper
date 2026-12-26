using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An INSERT whose anonymous block is drawn otherwise than its values give: AutoCAD 2021 lays what a change does on the
    /// block as it is drawn. Each number is AutoCAD's, read back from the same block with every entity of the anonymous
    /// block moved by (1, 2) before the set.
    /// </summary>
    public class DxfDynamicBlockOwnStateTests
    {
        private static GeoPoint3 At(double x, double y) => new GeoPoint3(x, y, 0);

        private static DxfPolyline Rectangle(DxfBlockTableRecord block)
        {
            var rectangle = new DxfPolyline { Closed = true };
            rectangle.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            rectangle.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            rectangle.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
            rectangle.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
            block.AppendEntity(rectangle);
            return rectangle;
        }

        /// <summary>
        /// A rectangle 100 by 50 that Width stretches, a circle and a line above it that a turn, a flip or a scale takes,
        /// and an array where asked; one INSERT set to Width 130, its anonymous block moved by (1, 2), the drawing read back.
        /// </summary>
        private static DxfBlockReference Drawn(
            string kind,
            Action<DxfBlockTableRecord> add = null,
            Action<DxfBlockTableRecord> change = null
        )
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "R" };
            db.BlockTable.Add(block);
            DxfPolyline rectangle = Rectangle(block);
            var circle = new DxfCircle(At(20, 80), new GeoVector3(0, 0, 1), 5);
            block.AppendEntity(circle);
            var line = new DxfLine(At(0, 80), At(40, 80));
            block.AppendEntity(line);
            DxfBlockLinearParameter width = block.AddLinearParameter("W", "", At(0, 0), At(100, 0), -20, null);
            block.AddStretchAction(
                width,
                new GeoPoint2(80, -10),
                new GeoPoint2(110, 60),
                new DxfEntity[] { rectangle }
            );

            if (kind == "turn")
            {
                DxfBlockRotationParameter angle = block.AddRotationParameter("A", "", At(0, 80), 30, 0);
                block.AddRotateAction(angle, new DxfEntity[] { circle, line });
            }
            else if (kind == "flip")
            {
                DxfBlockFlipParameter flip = block.AddFlipParameter("F", "", At(0, 70), At(100, 70));
                block.AddFlipAction(flip, new DxfEntity[] { circle, line });
            }
            else if (kind == "array")
            {
                block.AddArrayAction(width, new DxfEntity[] { circle }, 30);
            }

            add?.Invoke(block);
            db = DxfDatabase.Parse(db.ToText());
            db.ModelSpace.AppendEntity(new DxfBlockReference(At(0, 0), db.BlockTable["R"]));
            Set(Insert(db), "W", 130.0);

            foreach (DxfEntity entity in Insert(db).BlockTableRecord)
            {
                entity.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 2, 0)));
            }

            change?.Invoke(Insert(db).BlockTableRecord);

            // Read back, as a drawing AutoCAD saved is.
            return Insert(DxfDatabase.Parse(db.ToText()));
        }

        private static DxfBlockReference Insert(DxfDatabase db) => db.ModelSpace.OfType<DxfBlockReference>().Single();

        private static void Set(DxfBlockReference insert, string name, object value) =>
            insert.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == name).Value = value;

        private static void Near(double x, double y, GeoPoint3 point) =>
            Assert.True(
                Math.Abs(point.X - x) < 1e-5 && Math.Abs(point.Y - y) < 1e-5,
                "(" + point.X + ", " + point.Y + ") for (" + x + ", " + y + ")"
            );

        private static GeoPoint2 Vertex(DxfBlockReference insert, int index) =>
            insert.BlockTableRecord.OfType<DxfPolyline>().Single().GetPoint2dAt(index);

        private static DxfCircle Circle(DxfBlockReference insert) =>
            insert.BlockTableRecord.OfType<DxfCircle>().First();

        /// <summary>
        /// The INSERT of <see cref="Drawn"/> and a second placing its anonymous block, as AutoCAD's COPY leaves the two:
        /// the second with the same values saved where asked, else with none.
        /// </summary>
        private static DxfDatabase Shared(bool sameValues)
        {
            DxfBlockReference insert = Drawn("stretch");
            DxfDatabase db = insert.Item.File.Database;
            var other = new DxfBlockReference(At(0, 500), db.BlockTable["R"]);
            db.ModelSpace.AppendEntity(other);

            if (sameValues)
            {
                Set(other, "W", 130.0);
            }

            other.BlockTableRecord = insert.BlockTableRecord;
            return DxfDatabase.Parse(db.ToText());
        }

        [Fact]
        public void ABlockACopySharesWithItsValues_IsChangedAsItIsDrawn()
        {
            DxfDatabase db = Shared(true);
            DxfBlockReference[] inserts = db.ModelSpace.OfType<DxfBlockReference>().ToArray();

            Set(inserts[0], "W", 150.0);

            // AutoCAD 2021: the copy set keeps the offset, the other stays as it was.
            Assert.Equal(151.0, Vertex(inserts[0], 1).X, 9);
            Assert.Equal(1.0, Vertex(inserts[0], 0).X, 9);
            Assert.Equal(131.0, Vertex(inserts[1], 1).X, 9);

            Set(inserts[1], "W", 170.0);

            Assert.Equal(171.0, Vertex(inserts[1], 1).X, 9);
        }

        [Fact]
        public void ABlockSharedWithAnInsertOfOtherValues_IsDrawnFromTheValues()
        {
            DxfBlockReference insert = Shared(false).ModelSpace.OfType<DxfBlockReference>().First();

            Set(insert, "W", 150.0);

            Assert.Equal(150.0, Vertex(insert, 1).X, 9);
            Assert.Equal(0.0, Vertex(insert, 0).X, 9);
        }

        /// <summary>A rectangle Width stretches and words Flip mirrors, one INSERT flipped, its block read back.</summary>
        private static DxfBlockReference Flipped(bool multiline)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "T" };
            db.BlockTable.Add(block);
            DxfPolyline rectangle = Rectangle(block);
            DxfEntity words = multiline
                ? new DxfMText
                {
                    Location = At(30, 80),
                    TextHeight = 4,
                    Contents = "AB",
                }
                : (DxfEntity)
                    new DxfDBText
                    {
                        Position = At(30, 80),
                        Height = 4,
                        TextString = "AB",
                    };
            block.AppendEntity(words);
            DxfBlockLinearParameter width = block.AddLinearParameter("W", "", At(0, 0), At(100, 0), -20, null);
            block.AddStretchAction(
                width,
                new GeoPoint2(80, -10),
                new GeoPoint2(110, 60),
                new DxfEntity[] { rectangle }
            );
            DxfBlockFlipParameter flip = block.AddFlipParameter("F", "", At(0, 70), At(100, 70));
            block.AddFlipAction(flip, new[] { words });
            db = DxfDatabase.Parse(db.ToText());
            db.ModelSpace.AppendEntity(new DxfBlockReference(At(0, 0), db.BlockTable["T"]));
            Set(Insert(db), "F", (short)1);
            return Insert(db);
        }

        [Fact]
        public void FlippedWordsNoFontMeasures_AreNotTakenForOnesDrawnElsewhere()
        {
            DxfBlockReference insert = Flipped(false);

            // Kept readable where the box of their words mirrored is, as AutoCAD 2021 draws them: unturned, 4 lower than
            // the library, which measures no words here, has its mirrored baseline.
            DxfDBText drawn = insert.BlockTableRecord.OfType<DxfDBText>().Single();
            drawn.Rotation = 0.0;
            drawn.Position = At(30, 56);
            insert = Insert(DxfDatabase.Parse(insert.Item.File.Database.ToText()));

            Set(insert, "W", 150.0);

            // 56, where AutoCAD 2021 keeps them after the same flip and set.
            Assert.Equal(56.0, insert.BlockTableRecord.OfType<DxfDBText>().Single().Position.Y, 9);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WordsTurnedInTheDrawnBlock_AreNotDrawnUnturnedWithNothingSaid(bool multiline)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "T" };
            db.BlockTable.Add(block);
            DxfPolyline rectangle = Rectangle(block);
            block.AppendEntity(
                multiline
                    ? new DxfMText
                    {
                        Location = At(30, 80),
                        TextHeight = 4,
                        Contents = "AB",
                    }
                    : (DxfEntity)
                        new DxfDBText
                        {
                            Position = At(30, 80),
                            Height = 4,
                            TextString = "AB",
                        }
            );
            DxfBlockLinearParameter width = block.AddLinearParameter("W", "", At(0, 0), At(100, 0), -20, null);
            block.AddStretchAction(
                width,
                new GeoPoint2(80, -10),
                new GeoPoint2(110, 60),
                new DxfEntity[] { rectangle }
            );
            db = DxfDatabase.Parse(db.ToText());
            db.ModelSpace.AppendEntity(new DxfBlockReference(At(0, 0), db.BlockTable["T"]));
            Set(Insert(db), "W", 130.0);

            foreach (DxfEntity entity in Insert(db).BlockTableRecord)
            {
                if (entity is DxfDBText text)
                {
                    text.Rotation = 0.2;
                }
                else if (entity is DxfMText lines)
                {
                    lines.Rotation = 0.2;
                }
            }

            DxfBlockReference insert = Insert(DxfDatabase.Parse(db.ToText()));

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(insert, "W", 150.0));

            Assert.Contains("is not the shape the values give", refused.Message);
        }

        [Fact]
        public void AStretch_MovesWhatIsDrawn()
        {
            DxfBlockReference insert = Drawn("stretch");

            Set(insert, "W", 150.0);

            Assert.Equal(151.0, Vertex(insert, 1).X, 9);
            Assert.Equal(2.0, Vertex(insert, 1).Y, 9);
            Assert.Equal(1.0, Vertex(insert, 0).X, 9);
            Near(21, 82, Circle(insert).Center);

            // The block the set wrote is told too: a second set in the same drawing keeps what is off.
            Set(insert, "W", 170.0);

            Assert.Equal(171.0, Vertex(insert, 1).X, 9);
        }

        [Fact]
        public void ATurn_TurnsWhatWasOff()
        {
            DxfBlockReference insert = Drawn("turn");

            Set(insert, "A", Math.PI / 4);

            Near(13.435029, 96.263456, Circle(insert).Center);
            Near(-0.707107, 82.12132, insert.BlockTableRecord.OfType<DxfLine>().Single().StartPoint);
            Assert.Equal(131.0, Vertex(insert, 1).X, 9);
        }

        [Fact]
        public void AFlip_MirrorsWhatWasOff()
        {
            DxfBlockReference insert = Drawn("flip");

            Set(insert, "F", (short)1);

            Near(21, 58, Circle(insert).Center);
        }

        [Fact]
        public void AnInsertThatKeepsNoValues_IsNoDynamicBlock()
        {
            DxfBlockReference insert = Drawn("stretch");
            DxfDatabase db = insert.Item.File.Database;
            var clone = new DxfBlockReference(At(0, 500), db.BlockTable["R"]);
            db.ModelSpace.AppendEntity(clone);
            clone.BlockTableRecord = insert.BlockTableRecord;
            insert.Erase();
            insert = Insert(DxfDatabase.Parse(db.ToText()));

            // AutoCAD 2021: IsDynamicBlock false and no properties, so the block stays as it is drawn.
            Assert.False(insert.IsDynamicBlock);
            Assert.Empty(insert.DynamicBlockReferencePropertyCollection);
        }

        [Fact]
        public void ABlockMovedByTheCallerAfterReading_IsDrawnFromTheValues()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "R" };
            db.BlockTable.Add(block);
            DxfPolyline rectangle = Rectangle(block);
            DxfBlockLinearParameter width = block.AddLinearParameter("W", "", At(0, 0), At(100, 0), -20, null);
            block.AddStretchAction(
                width,
                new GeoPoint2(80, -10),
                new GeoPoint2(110, 60),
                new DxfEntity[] { rectangle }
            );
            db = DxfDatabase.Parse(db.ToText());
            db.ModelSpace.AppendEntity(new DxfBlockReference(At(0, 0), db.BlockTable["R"]));
            Set(Insert(db), "W", 130.0);
            DxfBlockReference insert = Insert(DxfDatabase.Parse(db.ToText()));

            foreach (DxfEntity entity in insert.BlockTableRecord)
            {
                entity.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 2, 0)));
            }

            Set(insert, "W", 150.0);

            Assert.Equal(0.0, Vertex(insert, 0).X, 9);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABlockOfOtherEntitiesThanItsDefinition_IsChangedAsItIsDrawn(bool erased)
        {
            DxfBlockReference insert = Drawn("stretch", change: anonymous =>
            {
                if (erased)
                {
                    anonymous.OfType<DxfCircle>().First().Erase();
                }

                anonymous.AppendEntity(new DxfLine(At(0, 0), At(1, 1)));
            });

            Set(insert, "W", 150.0);

            // AutoCAD 2021: what was off stays off, the line added stays where it is, the circle erased stays erased.
            Assert.Equal(151.0, Vertex(insert, 1).X, 9);
            Assert.Equal(1.0, Vertex(insert, 0).X, 9);
            Assert.Equal(erased ? 0 : 1, insert.BlockTableRecord.OfType<DxfCircle>().Count());
            Assert.Contains(insert.BlockTableRecord.OfType<DxfLine>(), line =>
                line.StartPoint.DistanceTo(At(0, 0)) < 1e-9 && line.EndPoint.DistanceTo(At(1, 1)) < 1e-9
            );
        }

        [Fact]
        public void ASecondOfAnEntityInTheDrawnBlock_IsChangedAsTheFirst()
        {
            DxfBlockReference insert = Drawn("turn", change: anonymous =>
            {
                var second = (DxfCircle)anonymous.OfType<DxfCircle>().First().Clone();
                second.TransformBy(GeoTransform3.Translation(new GeoVector3(7, 7, 0)));
                anonymous.AppendEntity(second);
            });

            Set(insert, "A", Math.PI / 4);

            // Both carry the tag of the block's circle: AutoCAD 2021 turns each from where it stands.
            DxfCircle[] circles = insert.BlockTableRecord.OfType<DxfCircle>().ToArray();
            Assert.Equal(2, circles.Length);
            Near(13.435029, 96.263456, circles[0].Center);
            Near(13.435029, 106.162951, circles[1].Center);
        }

        [Fact]
        public void AnAttributeDefinitionDrawnOff_IsPlacedAnew_AndTheRestKeepsWhatIsOff()
        {
            DxfBlockReference insert = Drawn("stretch", add: block => block.AppendEntity(
                    new DxfAttributeDefinition
                    {
                        Position = At(10, 10),
                        Height = 4,
                        Tag = "MARK",
                        TextString = "1",
                    }
                ));

            Set(insert, "W", 150.0);

            DxfAttributeDefinition mark = insert.BlockTableRecord.OfType<DxfAttributeDefinition>().Single();
            Near(10, 10, mark.Position);
            Assert.Equal(1.0, Vertex(insert, 0).X, 9);
        }

        [Fact]
        public void ABlockDrawnOffThatHasAHatch_IsRefusedByName()
        {
            DxfBlockReference insert = Drawn("stretch", add: block =>
            {
                var hatch = new DxfHatch();
                block.AppendEntity(hatch);
                hatch.SetHatchPattern(DxfHatchPatternType.PreDefined, "SOLID");
                hatch.AppendLoop(
                    DxfHatchLoopTypes.External,
                    new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(10, 10) },
                    null
                );
            });

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(insert, "W", 150.0));

            Assert.Contains("has a HATCH", refused.Message);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APolylineOfAnotherShape_IsRefusedByName(bool bulged)
        {
            DxfBlockReference insert = Drawn("stretch", change: anonymous =>
            {
                DxfPolyline drawn = anonymous.OfType<DxfPolyline>().Single();

                if (bulged)
                {
                    drawn.SetBulgeAt(0, 0.5);
                }
                else
                {
                    drawn.AddVertexAt(4, new GeoPoint2(0, 25), 0, 0, 0);
                }
            });

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(insert, "W", 150.0));

            Assert.Contains("is not the shape the values give", refused.Message);
        }

        [Fact]
        public void FlippedWordsNoFontMeasures_InABlockDrawnOff_AreRefusedByName()
        {
            DxfBlockReference insert = Flipped(false);
            insert
                .BlockTableRecord.OfType<DxfPolyline>()
                .Single()
                .TransformBy(GeoTransform3.Translation(new GeoVector3(1, 2, 0)));
            insert = Insert(DxfDatabase.Parse(insert.Item.File.Database.ToText()));

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(insert, "W", 150.0));

            Assert.Contains("flipped words are not measured", refused.Message);
        }

        [Fact]
        public void AScale_ScalesWhatARadiusIsOffBy()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "S" };
            db.BlockTable.Add(block);
            var circle = new DxfCircle(At(20, 0), new GeoVector3(0, 0, 1), 5);
            block.AppendEntity(circle);
            DxfBlockLinearParameter width = block.AddLinearParameter("W", "", At(0, 0), At(100, 0), -20, null);
            block.AddScaleAction(width, new DxfEntity[] { circle });
            db = DxfDatabase.Parse(db.ToText());
            db.ModelSpace.AppendEntity(new DxfBlockReference(At(0, 0), db.BlockTable["S"]));
            Set(Insert(db), "W", 200.0);
            Circle(Insert(db)).Radius += 1;
            DxfBlockReference insert = Insert(DxfDatabase.Parse(db.ToText()));

            Set(insert, "W", 300.0);

            // 15 by the values, and the 1 it was off by scaled by 300 / 200.
            Assert.Equal(16.5, Circle(insert).Radius, 9);
        }

        [Fact]
        public void AnArray_IsRefusedByName_AndNothingIsWritten()
        {
            DxfBlockReference insert = Drawn("array");
            var db = insert.Item.File.Database;
            string before = db.ToText();

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() => Set(insert, "W", 170.0));

            Assert.Contains("drawn otherwise than its values give", refused.Message);
            Assert.Equal(before, db.ToText());
        }
    }
}
