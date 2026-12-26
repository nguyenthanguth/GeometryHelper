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
    /// The constraint parameters, geometric constraints and user parameters of a block listed, changed and removed.
    /// </summary>
    public class DxfDynamicBlockConstraintEditTests
    {
        /// <summary>A rectangle 100 by 50, one closed polyline, its sides level and upright, Width and Height on it.</summary>
        private static DxfBlockTableRecord Rectangle(DxfDatabase db)
        {
            var block = new DxfBlockTableRecord { Name = "R" };
            db.BlockTable.Add(block);
            var rectangle = new DxfPolyline { Closed = true };
            rectangle.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            rectangle.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            rectangle.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
            rectangle.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
            block.AppendEntity(rectangle);

            foreach (int side in new[] { 0, 1, 2, 3 })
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

        private static DxfBlockConstraintParameter Parameter(DxfBlockTableRecord block, string name) =>
            block.ConstraintParameters.Single(p => p.Name == name);

        private static void Express(DxfBlockTableRecord block, string name, string expression)
        {
            DxfBlockConstraintParameter parameter = Parameter(block, name);
            block.SetConstraintParameter(
                parameter,
                parameter.Name,
                parameter.Description,
                expression,
                null,
                parameter.Grips
            );
        }

        private static DxfBlockReference Insert(DxfDatabase db, string block)
        {
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable[block]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference, string name) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        private static string Shown(IEnumerable<DxfEntity> entities)
        {
            DxfPolyline polyline = entities.OfType<DxfPolyline>().Single();
            return string.Join(
                " ",
                Enumerable
                    .Range(0, polyline.NumberOfVertices)
                    .Select(i => polyline.GetPoint2dAt(i))
                    .Select(p => Number(p.X) + "," + Number(p.Y))
            );
        }

        private static string Number(double value) =>
            (Math.Round(value, 6) + 0.0).ToString(CultureInfo.InvariantCulture);

        private static DxfDatabase Reopen(DxfDatabase db, bool dwg)
        {
            if (!dwg)
            {
                return DxfDatabase.Parse(db.ToText());
            }

            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dwg");

            try
            {
                DwgWriter.Write(db, path, "AC1032");
                return DwgReader.Open(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static string Listed(DxfBlockTableRecord block) =>
            string.Join(
                "; ",
                block.ConstraintParameters.Select(p =>
                    p.Name + "=" + p.Expression + ">" + Number(p.Distance) + " " + p.Grips + " " + p.Description
                )
            )
            + " | "
            + string.Join(" ", block.GeometricConstraints.Select(c => c.Type))
            + " | "
            + string.Join(
                "; ",
                block.UserParameters.Select(p =>
                    p.Name + "=" + p.Expression + ">" + (p.Value is double number ? Number(number) : (string)p.Value)
                )
            );

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void The_parameters_and_constraints_of_a_block_are_listed_after_a_reopen(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            block.AddUserParameter("Half", DxfUserParameterType.Real, "Width*0.5", "Half of it");
            block.AddUserParameter("Mark", DxfUserParameterType.Text, "A1");

            DxfBlockTableRecord read = Reopen(db, dwg).BlockTable["R"];

            Assert.Equal(
                "Width=100>100 1 ; Height=50>50 1 Its height | Horizontal Coincident Vertical Coincident Horizontal Coincident Coincident Vertical | Half=Width*0.5>50; Mark=>A1",
                Listed(read)
            );
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_new_value_moves_the_block_geometry_and_an_expression_follows_it(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);

            Express(block, "Width", "150");
            Assert.Equal("0,0 150,0 150,50 0,50", Shown(block));

            Express(block, "Height", "Width*0.5");
            Assert.Equal("0,0 150,0 150,75 0,75", Shown(block));

            db = Reopen(db, dwg);
            block = db.BlockTable["R"];
            Express(block, "Width", "200");

            Assert.Equal("0,0 200,0 200,100 0,100", Shown(block));
            Assert.Equal("Width*0.5", Parameter(block, "Height").Expression);
            Assert.Equal(100, Parameter(block, "Height").Distance, 6);
        }

        [Fact]
        public void A_length_no_value_changes_is_held_to_the_last_digit()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var bottom = new DxfLine(new GeoPoint3(99, 0, 0), new GeoPoint3(0, 0, 0));
            var right = new DxfLine(new GeoPoint3(155, 84, 0), new GeoPoint3(99, 0, 0));
            var slope = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(155, 84, 0));

            foreach (DxfLine line in new[] { bottom, right, slope })
            {
                block.AppendEntity(line);
            }

            void Hold(DxfGeometricConstraintType type, params DxfConstraintReference[] on) =>
                block.AddGeometricConstraint(type, on);
            Hold(
                DxfGeometricConstraintType.Coincident,
                DxfConstraintReference.StartOf(bottom),
                DxfConstraintReference.EndOf(right)
            );
            Hold(
                DxfGeometricConstraintType.Coincident,
                DxfConstraintReference.StartOf(right),
                DxfConstraintReference.EndOf(slope)
            );
            Hold(
                DxfGeometricConstraintType.Coincident,
                DxfConstraintReference.StartOf(slope),
                DxfConstraintReference.EndOf(bottom)
            );
            Hold(DxfGeometricConstraintType.Fix, DxfConstraintReference.EndOf(bottom));
            Hold(DxfGeometricConstraintType.Horizontal, DxfConstraintReference.Object(bottom));

            foreach (DxfLine line in new[] { bottom, slope })
            {
                block.AddAlignedConstraintParameter(
                    line == bottom ? "A" : "S",
                    string.Empty,
                    DxfConstraintReference.EndOf(line),
                    DxfConstraintReference.StartOf(line),
                    -20
                );
            }

            DxfBlockReference reference = Insert(db, "B");

            foreach (double to in new[] { 130.0, 121.0 })
            {
                reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == "A").Value = to;
            }

            // S is not set: taken at twelve digits, 4.8E-10 off the line, its variable was dropped by AutoCAD 2021.
            DxfLine[] drawnLines = reference.BlockTableRecord.OfType<DxfLine>().ToArray();

            // The corners meet exactly: 1E-10 apart, AutoCAD 2021 took the coincidence out.
            for (int i = 0; i < 3; i++)
            {
                Assert.InRange(drawnLines[(i + 1) % 3].EndPoint.DistanceTo(drawnLines[i].StartPoint), 0.0, 1E-11);
            }

            DxfLine drawn = drawnLines[2];
            double length = Math.Sqrt((155.0 * 155.0) + (84.0 * 84.0));
            Assert.InRange(drawn.StartPoint.DistanceTo(drawn.EndPoint) - length, -1E-8, 1E-8);
            var text = new MemoryStream();
            db.Save(text);
            string[] saved = System
                .Text.Encoding.UTF8.GetString(text.ToArray())
                .Split('\n')
                .Select(l => l.Trim())
                .ToArray();
            // The last variable named S is the representation's own.
            int named = Enumerable
                .Range(1, saved.Length - 1)
                .Last(i => saved[i] == "S" && saved[i - 1] == "1" && saved[i - 4] == "AcDbAssocVariable");
            int value = Array.IndexOf(saved, "40", named);
            double kept = double.Parse(saved[value + 1], CultureInfo.InvariantCulture);
            Assert.InRange(kept - drawn.StartPoint.DistanceTo(drawn.EndPoint), -1E-11, 1E-11);
            double worked = double.Parse(saved[named + 2], CultureInfo.InvariantCulture);
            Assert.InRange(worked - drawn.StartPoint.DistanceTo(drawn.EndPoint), -1E-11, 1E-11);
        }

        [Fact]
        public void A_parameter_renamed_leaves_the_other_values_as_they_are_to_the_last_digit()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var second = new DxfLine(new GeoPoint3(172, 68, 0), new GeoPoint3(-23, 93, 0));
            block.AppendEntity(first);
            block.AppendEntity(second);

            foreach (DxfLine line in new[] { first, second })
            {
                block.AddGeometricConstraint(DxfGeometricConstraintType.Fix, DxfConstraintReference.StartOf(line));
                block.AddAlignedConstraintParameter(
                    line == first ? "A" : "L",
                    string.Empty,
                    DxfConstraintReference.StartOf(line),
                    DxfConstraintReference.EndOf(line),
                    -20
                );
            }

            DxfBlockConstraintParameter renamed = Parameter(block, "A");

            block.SetConstraintParameter(renamed, "Short", "changed", renamed.Expression, null, renamed.Grips);

            // 196.596032513375: written again to the twelve digits of an expression, it stood 3.8E-10 off its line, and
            // AutoCAD 2021 dropped the variable and its dependencies from a DXF without a word, and found them in a DWG.
            double length = Math.Sqrt((195.0 * 195.0) + (25.0 * 25.0));
            string kept = Parameter(block, "L").Expression;
            Assert.InRange(double.Parse(kept, CultureInfo.InvariantCulture) - length, -1E-11, 1E-11);
        }

        [Fact]
        public void A_width_set_on_an_insert_takes_a_height_that_follows_it()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            Express(block, "Height", "Width*0.5");

            DxfBlockReference reference = Insert(db, "R");
            Property(reference, "Width").Value = 160.0;

            Assert.Equal("0,0 160,0 160,80 0,80", Shown(reference.BlockTableRecord));
            Assert.Equal(80.0, (double)Property(reference, "Height").Value, 6);
            Assert.True(Property(reference, "Height").ReadOnly);
            Assert.Throws<InvalidOperationException>(() => Property(reference, "Height").Value = 90.0);
        }

        [Fact]
        public void A_user_parameter_set_on_an_insert_moves_what_an_expression_reads_it_by()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            block.AddUserParameter("Gap", DxfUserParameterType.Real, "10");
            Express(block, "Width", "Gap*12");
            block.AddUserParameter("Half", DxfUserParameterType.Real, "Width*0.5");

            DxfBlockReference reference = Insert(db, "R");
            Property(reference, "Gap").Value = 20.0;

            Assert.Equal("0,0 240,0 240,50 0,50", Shown(reference.BlockTableRecord));
            Assert.Equal(240.0, (double)Property(reference, "Width").Value, 6);
            Assert.Equal(120.0, (double)Property(reference, "Half").Value, 6);
            Assert.True(Property(reference, "Width").ReadOnly);
            Assert.True(Property(reference, "Half").ReadOnly);
        }

        [Fact]
        public void An_expression_the_library_does_not_evaluate_is_refused_and_nothing_is_written()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() => Express(block, "Width", "2*("));

            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void A_parameter_renamed_is_renamed_in_what_reads_it()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            block.AddUserParameter("Half", DxfUserParameterType.Real, "Width / 2");

            DxfBlockConstraintParameter width = Parameter(block, "Width");
            block.SetConstraintParameter(width, "W", "across", width.Expression, null, 0);

            Assert.Equal("W=100>100 0 across", Listed(block).Split(';')[0]);
            Assert.Equal("W / 2", block.UserParameters.Single().Expression);
        }

        [Fact]
        public void A_parameter_read_by_an_expression_is_removed_and_the_reader_keeps_its_value()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            block.AddUserParameter("Half", DxfUserParameterType.Real, "Width / 2");

            block.RemoveConstraintParameter(Parameter(block, "Width"));

            Assert.Equal("Height", Assert.Single(block.ConstraintParameters).Name);
            DxfBlockUserParameter half = Assert.Single(block.UserParameters);
            Assert.Equal(string.Empty, half.Expression);
            Assert.Equal(50.0, half.Value);
            Assert.Equal(8, block.GeometricConstraints.Count);
        }

        [Fact]
        public void A_parameter_removed_leaves_the_attributes_moved_by_a_parameter_where_they_stand()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            var definition = new DxfAttributeDefinition
            {
                Position = new GeoPoint3(10, 10, 0),
                Height = 5,
                Tag = "T",
                TextString = "v",
                LockPositionInBlock = true,
            };
            block.AppendEntity(definition);
            DxfBlockPointParameter point = block.AddPointParameter("Tag", null, new GeoPoint3(10, 10, 0));
            block.AddMoveAction(point, new DxfEntity[] { definition });
            DxfBlockReference insert = Insert(db, "R");
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
            insert.AttributeCollection.AppendAttribute(attribute);
            Property(insert, "Tag X").Value = 30.0;
            Assert.Equal(30.0, attribute.Position.X, 9);

            block.RemoveConstraintParameter(Parameter(block, "Height"));

            Assert.Equal(30.0, (double)Property(insert, "Tag X").Value, 9);
            Assert.Equal(30.0, attribute.Position.X, 9);
        }

        [Fact]
        public void A_geometric_constraint_taken_out_frees_its_side()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);

            block.RemoveGeometricConstraint(
                block.GeometricConstraints.Last(c => c.Type == DxfGeometricConstraintType.Vertical)
            );

            DxfBlockTableRecord read = Reopen(db, false).BlockTable["R"];
            Assert.Equal(7, read.GeometricConstraints.Count);
            Assert.Equal(2, read.ConstraintParameters.Count);
        }

        [Theory]
        [InlineData("Height", "100")]
        [InlineData("W", "Nothing*2")]
        [InlineData("W", "W*2")]
        [InlineData("W", "-5")]
        [InlineData("1W", "100")]
        public void A_change_that_cannot_be_is_refused_and_nothing_is_written(string name, string expression)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            string before = db.ToText();
            DxfBlockConstraintParameter width = Parameter(block, "Width");

            Assert.ThrowsAny<ArgumentException>(() =>
                block.SetConstraintParameter(width, name, string.Empty, expression, null, 1)
            );

            Assert.Equal(before, db.ToText());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_user_parameter_is_a_property_of_each_insert(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            block.AddUserParameter("Gap", DxfUserParameterType.Real, "12.5", "A gap");
            block.AddUserParameter("Mark", DxfUserParameterType.Text, "A1");
            Insert(db, "R");

            db = Reopen(db, dwg);
            DxfBlockReference reference = db.ModelSpace.OfType<DxfBlockReference>().Single();

            Assert.Equal(12.5, (double)Property(reference, "Gap").Value, 6);
            Assert.Equal("A gap", Property(reference, "Gap").Description);
            Property(reference, "Gap").Value = 30.0;
            Property(reference, "Mark").Value = "B2";
            Assert.Equal(30.0, (double)Property(reference, "Gap").Value, 6);
            Assert.Equal("B2", (string)Property(reference, "Mark").Value);
        }

        [Fact]
        public void A_user_parameter_that_a_width_reads_moves_the_block()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            block.AddUserParameter("Gap", DxfUserParameterType.Real, "10");
            Express(block, "Width", "Gap*12");
            Assert.Equal("0,0 120,0 120,50 0,50", Shown(block));

            block.SetUserParameter(block.UserParameters.Single(), "Gap", string.Empty, "20");

            Assert.Equal("0,0 240,0 240,50 0,50", Shown(block));
        }

        /// <summary>
        /// The values AutoCAD 2021 listed for a user parameter of 1.5 of each type on an INSERT of scale 2, and what it kept of
        /// 3 set there.
        /// </summary>
        [Theory]
        [InlineData(DxfUserParameterType.Distance, 3.0, DxfDynamicBlockReferencePropertyUnitsType.Distance)]
        [InlineData(DxfUserParameterType.Area, 6.0, DxfDynamicBlockReferencePropertyUnitsType.Area)]
        [InlineData(DxfUserParameterType.Volume, 12.0, DxfDynamicBlockReferencePropertyUnitsType.NoUnits)]
        [InlineData(DxfUserParameterType.Real, 1.5, DxfDynamicBlockReferencePropertyUnitsType.NoUnits)]
        [InlineData(DxfUserParameterType.Angle, Math.PI / 120, DxfDynamicBlockReferencePropertyUnitsType.Angular)]
        public void A_user_parameter_of_each_type_is_scaled_as_AutoCAD_scales_it(
            DxfUserParameterType type,
            double shown,
            DxfDynamicBlockReferencePropertyUnitsType units
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            block.AddUserParameter("P", type, "1.5");
            DxfBlockReference reference = Insert(db, "R");
            reference.ScaleFactors = new GeoVector3(2, 2, 2);

            Assert.Equal(shown, (double)Property(reference, "P").Value, 9);
            Assert.Equal(units, Property(reference, "P").UnitsType);
            Property(reference, "P").Value = 3.0;
            Assert.Equal(3.0, (double)Property(reference, "P").Value, 9);
            Assert.Equal(type, Reopen(db, false).BlockTable["R"].UserParameters.Single().Type);
        }

        /// <summary>A row of a table of Width, Height and Gap, as AutoCAD 2021 set each row of such a block it was given.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_row_of_a_table_of_constraint_and_user_parameters_is_set_on_an_insert(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            block.AddUserParameter("Gap", DxfUserParameterType.Distance, "1");
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -40, 0),
                new[]
                {
                    DxfBlockPropertiesTableColumn.Distance(Parameter(block, "Width")),
                    DxfBlockPropertiesTableColumn.Distance(Parameter(block, "Height")),
                    DxfBlockPropertiesTableColumn.UserParameter(block.UserParameters.Single()),
                },
                new[]
                {
                    new DxfBlockPropertiesTableRow(100.0, 50.0, 1.0),
                    new DxfBlockPropertiesTableRow(150.0, 60.0, 2.0),
                }
            );
            Insert(db, "R");
            db = Reopen(db, dwg);
            DxfBlockReference reference = db.ModelSpace.OfType<DxfBlockReference>().Single();

            Property(reference, "Block Table1").Value = (short)1;

            Assert.Equal("0,0 150,0 150,60 0,60", Shown(reference.BlockTableRecord));
            Assert.Equal(2.0, (double)Property(reference, "Gap").Value, 9);
            Property(reference, "Block Table1").Value = (short)0;
            Assert.Equal("0,0 100,0 100,50 0,50", Shown(reference.BlockTableRecord));
        }

        /// <summary>The labels AutoCAD 2021 showed of such a block, set by a label and by Width and Height.</summary>
        [Fact]
        public void A_lookup_table_of_constraint_parameters_sets_and_reads_its_label()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Rectangle(db);
            block.AddLookupParameter(
                "Model",
                string.Empty,
                new GeoPoint3(50, -40, 0),
                new[]
                {
                    DxfBlockLookupInput.Distance(Parameter(block, "Width")),
                    DxfBlockLookupInput.Distance(Parameter(block, "Height")),
                },
                new[] { new DxfBlockLookupRow("Small", 100, 50), new DxfBlockLookupRow("Big", 150, 60) }
            );
            DxfBlockReference reference = Insert(db, "R");
            Assert.Equal("Small", Property(reference, "Model").Value);

            Property(reference, "Model").Value = "Big";
            Assert.Equal("0,0 150,0 150,60 0,60", Shown(reference.BlockTableRecord));
            Property(reference, "Width").Value = 100.0;
            Assert.Equal("Custom", Property(reference, "Model").Value);
            Property(reference, "Height").Value = 50.0;
            Assert.Equal("Small", Property(reference, "Model").Value);
        }
    }
}
