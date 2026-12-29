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
    /// Constraint parameters and geometric constraints written into a dynamic block, the values set on an INSERT as AutoCAD 2021
    /// set them on the same blocks (their geometry below is what AutoCAD listed for the files these calls write).
    /// </summary>
    public class DxfDynamicBlockConstraintTests
    {
        private static DxfBlockTableRecord Block(DxfDatabase db, string name)
        {
            var block = new DxfBlockTableRecord { Name = name };
            db.BlockTable.Add(block);
            return block;
        }

        /// <summary>A rectangle 100 by 50, one closed polyline, its sides level and upright, Width and Height on it.</summary>
        private static DxfBlockTableRecord Rectangle(DxfDatabase db, out DxfPolyline rectangle, double wide = 100)
        {
            DxfBlockTableRecord block = Block(db, "R");
            rectangle = new DxfPolyline { Closed = true };
            rectangle.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            rectangle.AddVertexAt(1, new GeoPoint2(wide, 0), 0, 0, 0);
            rectangle.AddVertexAt(2, new GeoPoint2(wide, 50), 0, 0, 0);
            rectangle.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
            block.AppendEntity(rectangle);

            foreach (int side in new[] { 0, 2 })
            {
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Horizontal,
                    DxfConstraintReference.Segment(rectangle, side)
                );
            }

            foreach (int side in new[] { 1, 3 })
            {
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(rectangle, side)
                );
            }

            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.Vertex(rectangle, 0),
                DxfConstraintReference.Vertex(rectangle, 1),
                -20
            );
            block.AddVerticalConstraintParameter(
                "Height",
                "Its height",
                DxfConstraintReference.Vertex(rectangle, 1),
                DxfConstraintReference.Vertex(rectangle, 2),
                -20
            );
            return block;
        }

        private static DxfBlockReference Insert(DxfDatabase db, string block)
        {
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable[block]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static void Set(DxfBlockReference reference, string name, double value) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;

        /// <summary>The geometry an INSERT shows: each visible entity's points and radius.</summary>
        private static string Shown(DxfBlockReference reference)
        {
            var shown = new List<string>();

            foreach (DxfEntity entity in reference.BlockTableRecord)
            {
                if (entity is DxfPolyline polyline)
                {
                    shown.Add(
                        "P "
                            + string.Join(
                                " ",
                                Enumerable.Range(0, polyline.NumberOfVertices).Select(i => At(polyline.GetPoint2dAt(i)))
                            )
                    );
                }
                else if (entity is DxfLine line)
                {
                    shown.Add("L " + At(line.StartPoint) + " " + At(line.EndPoint));
                }
                else if (entity is DxfCircle circle)
                {
                    shown.Add("C " + At(circle.Center) + " r" + Number(circle.Radius));
                }
            }

            return string.Join("; ", shown);
        }

        private static string Number(double value) =>
            (Math.Round(value, 6) + 0.0).ToString(CultureInfo.InvariantCulture);

        private static string At(GeoPoint2 point) => Number(point.X) + "," + Number(point.Y);

        private static string At(GeoPoint3 point) => Number(point.X) + "," + Number(point.Y);

        private static DxfDatabase Reopen(DxfDatabase db, bool dwg, string version)
        {
            if (!dwg)
            {
                return DxfDatabase.Parse(db.ToText());
            }

            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dwg");

            try
            {
                DwgWriter.Write(db, path, version);
                return DwgReader.Open(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Theory]
        [InlineData("AC1024", false)]
        [InlineData("AC1027", false)]
        [InlineData("AC1032", false)]
        [InlineData("AC1024", true)]
        [InlineData("AC1027", true)]
        [InlineData("AC1032", true)]
        public void A_rectangle_stays_a_rectangle_at_a_new_width_and_height(string version, bool dwg)
        {
            var db = new DxfDatabase(version);
            Rectangle(db, out _);

            DxfBlockReference reference = Insert(Reopen(db, dwg, version), "R");
            Set(reference, "Width", 150);
            Set(reference, "Height", 80);

            Assert.Equal("P 0,0 150,0 150,80 0,80", Shown(reference));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void An_aligned_parameter_keeps_its_base_point_and_direction(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "A");
            var line = new DxfLine(new GeoPoint3(300, 0, 0), new GeoPoint3(330, 40, 0));
            block.AppendEntity(line);
            DxfBlockConstraintParameter added = block.AddAlignedConstraintParameter(
                "Long",
                string.Empty,
                DxfConstraintReference.StartOf(line),
                DxfConstraintReference.EndOf(line),
                18
            );
            Assert.Equal(50, added.Distance, 9);

            DxfBlockReference reference = Insert(Reopen(db, dwg, "AC1032"), "A");
            Set(reference, "Long", 100);

            Assert.Equal("L 300,0 360,80", Shown(reference));
        }

        [Fact]
        public void A_constraint_parameter_says_what_it_is_on()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db, out DxfPolyline rectangle);
            var circle = new DxfCircle(new GeoPoint3(50, 25, 0), new GeoVector3(0, 0, 1), 10);
            block.AppendEntity(circle);
            DxfBlockConstraintParameter added = block.AddRadialConstraintParameter(
                "Hole",
                string.Empty,
                DxfConstraintReference.Object(circle),
                5
            );

            DxfBlockTableRecord read = DxfDatabase.Parse(db.ToText()).BlockTable["R"];
            IReadOnlyList<DxfBlockConstraintParameter> parameters = read.ConstraintParameters;

            // Width is on the two lower vertices, in their order.
            DxfBlockConstraintParameter width = parameters.Single(p => p.Name == "Width");
            Assert.Equal(2, width.References.Count);
            Assert.All(width.References, r => Assert.Equal(rectangle.Handle, r.Entity.Handle));
            Assert.Equal(new[] { 0, 1 }, width.References.Select(r => r.SegmentIndex));
            DxfConstraintReference round = Assert.Single(parameters.Single(p => p.Name == "Hole").References);
            Assert.Equal(circle.Handle, round.Entity.Handle);
            Assert.Equal(circle.Handle, Assert.Single(added.References).Entity.Handle);
        }

        /// <summary>
        /// A rectangle 100 by 50 held level and upright, or with its right side a half circle that touches its top and bottom.
        /// </summary>
        private static DxfBlockTableRecord Slot(DxfDatabase db, out DxfPolyline slot, bool round = true)
        {
            DxfBlockTableRecord block = Block(db, "S");
            slot = new DxfPolyline { Closed = true };
            slot.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            slot.AddVertexAt(1, new GeoPoint2(100, 0), round ? 1 : 0, 0, 0);
            slot.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
            slot.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
            block.AppendEntity(slot);

            foreach (int side in new[] { 0, 2 })
            {
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Horizontal,
                    DxfConstraintReference.Segment(slot, side)
                );

                if (round)
                {
                    block.AddGeometricConstraint(
                        DxfGeometricConstraintType.Tangent,
                        DxfConstraintReference.Segment(slot, side),
                        DxfConstraintReference.Segment(slot, 1)
                    );
                }
            }

            foreach (int side in round ? new[] { 3 } : new[] { 1, 3 })
            {
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(slot, side)
                );
            }

            return block;
        }

        // AutoCAD 2021 gave each the same shape at the same value.
        [Theory]
        [InlineData("middle of a side", 100.0, "P 0,0 200,0 200,50 0,50")]
        [InlineData("centre of the arc", 150.0, "P 0,0 150,0 150,50 0,50")]
        [InlineData("middle of the arc", 150.0, "P 0,0 125,0 125,50 0,50")]
        public void A_parameter_to_the_middle_or_centre_of_a_polyline_segment_moves_it(
            string to,
            double value,
            string shown
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfPolyline outline;
            DxfBlockTableRecord block = Slot(db, out outline, to != "middle of a side");
            DxfConstraintReference end =
                to == "middle of a side" ? DxfConstraintReference.MiddleOf(outline, 2)
                : to == "centre of the arc" ? DxfConstraintReference.CentreOf(outline, 1)
                : DxfConstraintReference.MiddleOf(outline, 1);
            string name = "To";
            block.AddHorizontalConstraintParameter(
                name,
                string.Empty,
                DxfConstraintReference.Vertex(outline, 0),
                end,
                -30
            );

            DxfBlockReference reference = Insert(Reopen(db, false, "AC1032"), block.Name);
            Set(reference, name, value);

            Assert.Equal(shown, Shown(reference));
        }

        [Fact]
        public void A_straight_segment_has_no_centre()
        {
            var db = new DxfDatabase("AC1032");
            Rectangle(db, out DxfPolyline rectangle);

            Assert.Throws<ArgumentException>(() => DxfConstraintReference.CentreOf(rectangle, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => DxfConstraintReference.MiddleOf(rectangle, 4));
        }

        [Fact]
        public void Lines_joined_and_squared_stay_a_rectangle()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "L");
            DxfLine[] sides =
            {
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)),
                new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0)),
                new DxfLine(new GeoPoint3(100, 50, 0), new GeoPoint3(0, 50, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(0, 0, 0)),
            };

            foreach (DxfLine side in sides)
            {
                block.AppendEntity(side);
            }

            for (int i = 0; i < 4; i++)
            {
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Coincident,
                    DxfConstraintReference.EndOf(sides[i]),
                    DxfConstraintReference.StartOf(sides[(i + 1) % 4])
                );
            }

            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Horizontal,
                DxfConstraintReference.Object(sides[0])
            );
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Parallel,
                DxfConstraintReference.Object(sides[0]),
                DxfConstraintReference.Object(sides[2])
            );
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Perpendicular,
                DxfConstraintReference.Object(sides[0]),
                DxfConstraintReference.Object(sides[1])
            );
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Parallel,
                DxfConstraintReference.Object(sides[1]),
                DxfConstraintReference.Object(sides[3])
            );
            block.AddGeometricConstraint(DxfGeometricConstraintType.Fix, DxfConstraintReference.StartOf(sides[0]));
            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.StartOf(sides[0]),
                DxfConstraintReference.EndOf(sides[0]),
                -20,
                DxfBlockParameterValueSet.Increments(50, 300, 10),
                2
            );
            block.AddVerticalConstraintParameter(
                "Height",
                string.Empty,
                DxfConstraintReference.StartOf(sides[1]),
                DxfConstraintReference.EndOf(sides[1]),
                -20,
                grips: 0
            );

            DxfBlockReference reference = Insert(Reopen(db, false, "AC1032"), "L");
            Set(reference, "Width", 150);
            Set(reference, "Height", 80);

            Assert.Equal("L 0,0 150,0; L 150,0 150,80; L 150,80 0,80; L 0,80 0,0", Shown(reference));
        }

        [Fact]
        public void A_circle_tangent_to_a_level_line_takes_the_line_with_it()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "T");
            var foot = new DxfLine(new GeoPoint3(0, -30, 0), new GeoPoint3(10, -30, 0));
            var wheel = new DxfCircle(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 10);
            var lid = new DxfLine(new GeoPoint3(-20, 10, 0), new GeoPoint3(20, 10, 0));
            block.AppendEntity(foot);
            block.AppendEntity(wheel);
            block.AppendEntity(lid);
            block.AddGeometricConstraint(DxfGeometricConstraintType.Fix, DxfConstraintReference.StartOf(foot));
            block.AddGeometricConstraint(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(lid));
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Tangent,
                DxfConstraintReference.Object(wheel),
                DxfConstraintReference.Object(lid)
            );
            block.AddVerticalConstraintParameter(
                "Lift",
                string.Empty,
                DxfConstraintReference.StartOf(foot),
                DxfConstraintReference.CentreOf(wheel),
                20
            );

            DxfBlockReference reference = Insert(Reopen(db, false, "AC1032"), "T");
            Set(reference, "Lift", 50);

            Assert.Equal("L 0,-30 10,-30; C 0,20 r10; L -20,30 20,30", Shown(reference));
        }

        [Fact]
        public void A_distance_the_constraints_fix_already_is_refused_and_nothing_is_written()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db, out DxfPolyline rectangle);
            string before = db.ToText();

            Assert.Throws<InvalidOperationException>(() =>
                block.AddHorizontalConstraintParameter(
                    "Again",
                    string.Empty,
                    DxfConstraintReference.Vertex(rectangle, 3),
                    DxfConstraintReference.Vertex(rectangle, 2),
                    20
                )
            );
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void A_refused_constraint_leaves_the_drawing_as_it_was()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db, out DxfPolyline rectangle);
            var slant = new DxfLine(new GeoPoint3(0, 100, 0), new GeoPoint3(10, 110, 0));
            block.AppendEntity(slant);
            var elsewhere = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(elsewhere);
            string before = db.ToText();

            // Not met as it stands, held already, a kind not worked out, another block's entity, a name taken.
            Assert.Throws<ArgumentException>(() =>
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Horizontal,
                    DxfConstraintReference.Object(slant)
                )
            );
            Assert.Throws<InvalidOperationException>(() =>
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Horizontal,
                    DxfConstraintReference.Segment(rectangle, 0)
                )
            );
            Assert.Throws<NotSupportedException>(() =>
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Symmetric,
                    DxfConstraintReference.Object(slant),
                    DxfConstraintReference.Object(slant)
                )
            );
            Assert.Throws<ArgumentException>(() =>
                block.AddGeometricConstraint(
                    DxfGeometricConstraintType.Horizontal,
                    DxfConstraintReference.Object(elsewhere)
                )
            );
            Assert.Throws<ArgumentException>(() =>
                block.AddAlignedConstraintParameter(
                    "width",
                    string.Empty,
                    DxfConstraintReference.StartOf(slant),
                    DxfConstraintReference.EndOf(slant),
                    5
                )
            );
            Assert.Throws<ArgumentException>(() =>
                block.AddAlignedConstraintParameter(
                    "two words",
                    string.Empty,
                    DxfConstraintReference.StartOf(slant),
                    DxfConstraintReference.EndOf(slant),
                    5
                )
            );
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void A_vertex_a_constraint_names_is_given_an_identifier()
        {
            var db = new DxfDatabase("AC1032");
            Rectangle(db, out DxfPolyline rectangle);

            Assert.Equal(new[] { 1, 2, 3, 4 }, rectangle.VertexIds());
        }

        [Fact]
        public void A_parameter_taken_out_takes_its_variable_and_leaves_the_block_constrained()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db, out DxfPolyline rectangle);
            DxfBlockConstraints held = DxfBlockConstraints.Of(block);
            Assert.Null(held.Refusal);
            DxfBlockElement width = DxfBlockAuthoring.Elements(block).Single(e => e.Name == "Width");

            DxfDynamicBlockWriter.Erase(block, width.Node);

            DxfDatabase read = Reopen(db, false, "AC1032");
            DxfBlockReference reference = Insert(read, "R");
            Assert.DoesNotContain(reference.DynamicBlockReferencePropertyCollection, p => p.PropertyName == "Width");
            Set(reference, "Height", 80);
            Assert.Equal("P 0,0 100,0 100,80 0,80", Shown(reference));

            // The name and the distance are free again.
            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.Vertex(rectangle, 3),
                DxfConstraintReference.Vertex(rectangle, 2),
                20
            );
        }

        [Fact]
        public void A_block_table_takes_no_grip_or_one()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Block(db, "B");
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            Assert.Equal(new[] { 0, 1 }, DxfDynamicBlockWriter.GripCounts(DxfBlockElementKind.BlockTable));
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -40, 0),
                new[] { DxfBlockPropertiesTableColumn.Distance(width) },
                new[] { new DxfBlockPropertiesTableRow(100.0), new DxfBlockPropertiesTableRow(150.0) }
            );
            DxfBlockElement Table() =>
                DxfBlockAuthoring.Elements(block).Single(e => e.Kind == DxfBlockElementKind.BlockTable);

            DxfDynamicBlockWriter.SetGripCount(Table(), 0);
            Assert.Empty(DxfDynamicBlockWriter.GripsOf(Table()));
            DxfDynamicBlockWriter.SetGripCount(Table(), 1);
            Assert.Single(DxfDynamicBlockWriter.GripsOf(Table()));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ADynamicBlockGivenAnotherDrawingsDefinition_IsSetByIt_AndItsInsertsStayItsOwn(string version)
        {
            var db = new DxfDatabase(version);
            DxfBlockTableRecord own = Rectangle(db, out _);
            DxfBlockReference insert = Insert(db, "R");
            string handle = own.Handle;
            var other = new DxfDatabase(version);
            DxfBlockTableRecord source = Rectangle(other, out _, 150);
            source.Comments = "wider";

            own.RedefineDynamicBlock(source);

            Assert.Equal(handle, own.Handle);
            Assert.True(own.IsDynamicBlock);
            Assert.Equal("wider", own.Comments);
            Assert.Same(own, insert.BlockTableRecord);
            Assert.Equal(150.0, Width(insert), 9);

            foreach (bool dwg in new[] { false, true })
            {
                DxfDatabase read = Reopen(db, dwg, version);
                DxfBlockReference again = read.ModelSpace.OfType<DxfBlockReference>().Single();
                Assert.Equal(150.0, Width(again), 9);
                Set(again, "Width", 300);
                Assert.Contains("300,50", Shown(again), StringComparison.Ordinal);
            }

            Set(insert, "Width", 250);
            Assert.Contains("250,50", Shown(insert), StringComparison.Ordinal);

            // AutoCAD 2021's WblockCloneObjects with Replace (review of G55, 20 dynamic blocks of its samples) keeps a
            // changed INSERT's anonymous state as it is, and the new definition sets it from then on.
            own.RedefineDynamicBlock(source);

            Assert.Contains("250,50", Shown(insert), StringComparison.Ordinal);
            Assert.Equal(250.0, Width(insert), 9);
            Set(insert, "Width", 275);
            Assert.Contains("275,50", Shown(insert), StringComparison.Ordinal);
        }

        [Fact]
        public void ABlockNotDynamic_OrOfThisDrawing_IsNotRedefined()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord own = Rectangle(db, out _);
            DxfBlockTableRecord plain = Block(new DxfDatabase("AC1032"), "R");

            Assert.Throws<ArgumentException>(() => own.RedefineDynamicBlock(plain));
            Assert.Throws<ArgumentException>(() => own.RedefineDynamicBlock(own));
            Assert.Throws<ArgumentNullException>(() => own.RedefineDynamicBlock(null));
        }

        private static double Width(DxfBlockReference insert) =>
            (double)insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "Width").Value;
    }
}
