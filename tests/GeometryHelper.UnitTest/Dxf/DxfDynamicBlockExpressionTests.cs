using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using Column = GeometryHelper.Dxf.DxfBlockPropertiesTableColumn;
using Row = GeometryHelper.Dxf.DxfBlockPropertiesTableRow;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The expressions of a block's variables as AutoCAD 2021 writes and works them, and the geometry where one value set
    /// changes several distances: each figure is AutoCAD's own, read with accoreconsole from blocks made as here.
    /// </summary>
    public class DxfDynamicBlockExpressionTests
    {
        /// <summary>
        /// A box 100 by 50, one closed polyline, its sides level and upright; Width is measured from its left or its right
        /// side, Height at the right side from the bottom or from the top.
        /// </summary>
        private static DxfBlockTableRecord Box(DxfDatabase db, bool fromLeft = true, bool fromBottom = true)
        {
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var box = new DxfPolyline { Closed = true };
            box.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            box.AddVertexAt(1, new GeoPoint2(100, 0), 0, 0, 0);
            box.AddVertexAt(2, new GeoPoint2(100, 50), 0, 0, 0);
            box.AddVertexAt(3, new GeoPoint2(0, 50), 0, 0, 0);
            block.AppendEntity(box);

            for (int side = 0; side < 4; side++)
            {
                block.AddGeometricConstraint(
                    side % 2 == 0 ? DxfGeometricConstraintType.Horizontal : DxfGeometricConstraintType.Vertical,
                    DxfConstraintReference.Segment(box, side)
                );
            }

            block.AddHorizontalConstraintParameter(
                "Width",
                string.Empty,
                DxfConstraintReference.Vertex(box, fromLeft ? 0 : 1),
                DxfConstraintReference.Vertex(box, fromLeft ? 1 : 0),
                -20
            );
            block.AddVerticalConstraintParameter(
                "Height",
                string.Empty,
                DxfConstraintReference.Vertex(box, fromBottom ? 1 : 2),
                DxfConstraintReference.Vertex(box, fromBottom ? 2 : 1),
                -20
            );
            return block;
        }

        private static DxfBlockConstraintParameter Parameter(DxfBlockTableRecord block, string name) =>
            block.ConstraintParameters.Single(p => p.Name == name);

        private static DxfBlockUserParameter User(DxfBlockTableRecord block, string name) =>
            block.UserParameters.Single(p => p.Name == name);

        private static void Express(DxfBlockTableRecord block, string name, string expression) =>
            block.SetConstraintParameter(Parameter(block, name), name, string.Empty, expression, null, 1);

        private static DxfBlockReference Insert(DxfDatabase db)
        {
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable["B"]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference, string name) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

        private static double Number(DxfBlockReference reference, string name) =>
            Math.Round((double)Property(reference, name).Value, 6);

        private static string Corners(DxfBlockReference reference)
        {
            DxfPolyline box = reference.BlockTableRecord.OfType<DxfPolyline>().Single();
            return string.Join(
                " ",
                Enumerable.Range(0, 4).Select(i => box.GetPoint2dAt(i)).Select(p => Written(p.X) + "," + Written(p.Y))
            );
        }

        private static string Written(double value) =>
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

        /// <summary>The groups of a variable's record after its name, a handle written as #, the pairs joined as code:value.</summary>
        private static string Variable(DxfDatabase db, string name)
        {
            string[] lines = db.ToText().Replace("\r\n", "\n").Split('\n');
            List<KeyValuePair<string, string>> groups = Enumerable
                .Range(0, lines.Length / 2)
                .Select(i => new KeyValuePair<string, string>(lines[2 * i].Trim(), lines[2 * i + 1]))
                .ToList();

            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].Key == "100" && groups[i].Value == "AcDbAssocVariable" && groups[i + 2].Value == name)
                {
                    return string.Join(
                        " ",
                        groups
                            .Skip(i + 3)
                            .TakeWhile(g => g.Key != "0")
                            .Select(g => g.Key + ":" + (g.Key == "360" ? "#" : g.Value.Trim()))
                    );
                }
            }

            return null;
        }

        [Theory]
        [InlineData("Width+K", "90:2 360:# 90:0 360:# 90:1")]
        [InlineData("K+K*2", "90:2 360:# 90:0 360:# 90:1")]
        [InlineData("sin(30)*K", "90:1 360:# 90:1")]
        [InlineData("sqrt(K)+K", "90:2 360:# 90:0 360:# 90:2")]
        [InlineData("pi*K", "90:1 360:# 90:0")]
        [InlineData("2*3", "90:0")]
        public void An_expression_lists_each_variable_it_names_with_its_place(string expression, string read)
        {
            // AutoCAD 2021 wrote these when it was given the expressions; written otherwise it said "Unexpected symbol
            // evaluation error" at AUDIT and the block lost its properties.
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db);
            block.AddUserParameter("K", DxfUserParameterType.Real, "4");

            block.AddUserParameter("R", DxfUserParameterType.Real, expression);

            string written = Variable(db, "R");
            Assert.StartsWith("1:" + expression + " 1:AcDbCalc:1.0 1: ", written, StringComparison.Ordinal);
            Assert.EndsWith(" 290:0 290:0 " + read, written, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void An_expression_and_a_text_keep_a_caret(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db);
            block.AddUserParameter("G", DxfUserParameterType.Real, "10");
            block.AddUserParameter("P", DxfUserParameterType.Real, "G^2/2", "in ^ out");
            block.AddUserParameter("S", DxfUserParameterType.Text, "a^b", "d^e");
            Express(block, "Width", "P*2");
            DxfBlockReference set = Insert(db);
            Property(set, "S").Value = "c^d";

            // AutoCAD reads a ^ in a DXF file with the letter after it as one control character.
            Assert.Contains("\nG^ 2/2\n", db.ToText().Replace("\r\n", "\n"));
            Assert.DoesNotContain("c^d", db.ToText());

            DxfDatabase read = Reopen(db, dwg);
            DxfBlockTableRecord kept = read.BlockTable["B"];
            Assert.Equal("G^2/2", User(kept, "P").Expression);
            Assert.Equal("in ^ out", User(kept, "P").Description);
            Assert.Equal("a^b", User(kept, "S").Value);
            DxfBlockReference reference = read.ModelSpace.OfType<DxfBlockReference>().Single();
            Assert.Equal("c^d", Property(reference, "S").Value);
            Assert.Equal("d^e", Property(reference, "S").Description);

            Property(reference, "G").Value = 12.0;
            Assert.Equal(144.0, Number(reference, "Width"));
            Assert.Equal("c^d", Property(reference, "S").Value);
        }

        [Fact]
        public void The_description_of_a_user_parameter_is_written_where_autocad_reads_it()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db);
            DxfBlockUserParameter gap = block.AddUserParameter("Gap", DxfUserParameterType.Real, "4", "Between holes");
            Assert.Contains("\n301\nBetween holes\n", db.ToText().Replace("\r\n", "\n"));

            block.SetUserParameter(gap, "Gap", "Between bolts", "4");

            Assert.Contains("\n301\nBetween bolts\n", db.ToText().Replace("\r\n", "\n"));
            Assert.Equal("Between bolts", Property(Insert(db), "Gap").Description);
        }

        [Fact]
        public void An_expression_of_no_variable_is_set_on_an_insert()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db);
            block.AddUserParameter("P", DxfUserParameterType.Real, "2^3^2");
            Express(block, "Width", "60*2");
            DxfBlockReference reference = Insert(db);

            Assert.False(Property(reference, "P").ReadOnly);
            Assert.False(Property(reference, "Width").ReadOnly);
            Property(reference, "P").Value = 5.0;
            Property(reference, "Width").Value = 150.0;

            Assert.Equal(5.0, Number(reference, "P"));
            Assert.Equal("0,0 150,0 150,50 0,50", Corners(reference));

            // The network of the INSERT's own block holds 5 in the expression's place, or AutoCAD would work P out to 64 again.
            Assert.Contains("\nP\n  1\n5\n", db.ToText().Replace("\r\n", "\n"));
        }

        [Fact]
        public void A_whole_number_past_thirty_two_bits_is_written_as_a_real()
        {
            // Written as a whole number (90), AutoCAD 2021 read 3000000000 as -1294967296.
            var db = new DxfDatabase("AC1032");
            Box(db).AddUserParameter("N", DxfUserParameterType.Real, "3000000000");

            Assert.Contains(" 40:3000000000", Variable(db, "N"), StringComparison.Ordinal);
            Assert.Equal(3000000000.0, Number(Insert(Reopen(db, false)), "N"));
        }

        [Fact]
        public void A_parameter_listed_before_is_set_back_to_its_value_then()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db);
            DxfBlockConstraintParameter width = Parameter(block, "Width");
            DxfBlockUserParameter gap = block.AddUserParameter("Gap", DxfUserParameterType.Real, "4");

            block.SetConstraintParameter(width, "Width", string.Empty, "150", null, 1);
            block.SetConstraintParameter(width, "Width", string.Empty, "100", null, 1);
            block.SetUserParameter(gap, "Gap", string.Empty, "7");
            block.SetUserParameter(gap, "Gap", string.Empty, "4");

            Assert.Equal(100.0, Number(Insert(db), "Width"));
            Assert.Equal(4.0, User(block, "Gap").Value);
        }

        [Fact]
        public void A_name_changed_leaves_the_function_of_that_name()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db);
            DxfBlockUserParameter sin = block.AddUserParameter("sin", DxfUserParameterType.Real, "40");
            block.AddUserParameter("R", DxfUserParameterType.Real, "sin(30)*sin");

            block.SetUserParameter(sin, "K", string.Empty, "40");

            Assert.Equal("sin(30)*K", User(block, "R").Expression);
            Assert.Equal(20.0, Math.Round((double)User(block, "R").Value, 9));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void What_read_a_parameter_removed_keeps_its_value(bool dwg)
        {
            // AutoCAD 2021 emptied the expressions that read a variable erased, each at the value it had.
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db);
            block.AddUserParameter("K", DxfUserParameterType.Real, "4");
            block.AddUserParameter("A", DxfUserParameterType.Real, "Width+K");
            block.AddUserParameter("C", DxfUserParameterType.Real, "K*2");
            Express(block, "Height", "A/2");

            block.RemoveConstraintParameter(Parameter(block, "Width"));

            DxfDatabase read = Reopen(db, dwg);
            DxfBlockTableRecord kept = read.BlockTable["B"];
            Assert.Equal(string.Empty, User(kept, "A").Expression);
            Assert.Equal(104.0, User(kept, "A").Value);
            Assert.Equal("K*2", User(kept, "C").Expression);
            Assert.Equal("A/2", Parameter(kept, "Height").Expression);

            kept.RemoveUserParameter(User(kept, "K"));

            Assert.Equal(string.Empty, User(kept, "C").Expression);
            Assert.Equal(8.0, User(kept, "C").Value);
            DxfBlockReference reference = Insert(read);
            Property(reference, "A").Value = 60.0;
            Assert.Equal("0,0 100,0 100,30 0,30", Corners(reference));
        }

        [Theory]
        [InlineData(true, true, "0,0 200,0 200,100 0,100")]
        [InlineData(true, false, "0,0 200,0 200,100 0,100")]
        [InlineData(false, true, "-100,0 100,0 100,100 -100,100")]
        public void A_user_parameter_that_changes_two_distances_keeps_the_leftmost_base_point(
            bool fromLeft,
            bool fromBottom,
            string corners
        )
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db, fromLeft, fromBottom);
            block.AddUserParameter("G", DxfUserParameterType.Real, "10");
            Express(block, "Width", "G*10");
            Express(block, "Height", "G*5");
            DxfBlockReference reference = Insert(db);

            Property(reference, "G").Value = 20.0;

            Assert.Equal(corners, Corners(reference));
        }

        [Fact]
        public void Rows_and_values_are_set_from_where_the_ones_before_left_the_insert()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db, fromBottom: false);
            block.AddBlockPropertiesTable(
                new GeoPoint3(0, -40, 0),
                new[] { Column.Distance(Parameter(block, "Width")), Column.Distance(Parameter(block, "Height")) },
                new[] { new Row(100.0, 50.0), new Row(200.0, 100.0), new Row(120.0, 70.0) }
            );
            DxfBlockReference reference = Insert(db);

            string After(string name, object value)
            {
                Property(reference, name).Value = value;
                return Corners(reference);
            }

            Assert.Equal("0,0 200,0 200,100 0,100", After("Block Table1", (short)1));
            Assert.Equal("0,20 200,20 200,100 0,100", After("Height", 80.0));
            Assert.Equal("0,20 130,20 130,100 0,100", After("Width", 130.0));
            Assert.Equal("0,20 120,20 120,90 0,90", After("Block Table1", (short)2));
            Assert.Equal("0,20 200,20 200,90 0,90", After("Width", 200.0));
            Assert.Equal("0,20 100,20 100,70 0,70", After("Block Table1", (short)0));
        }

        [Fact]
        public void A_label_keeps_the_base_point_of_its_first_column()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Box(db, fromBottom: false);
            block.AddLookupParameter(
                "Model",
                string.Empty,
                new GeoPoint3(50, -40, 0),
                new[]
                {
                    DxfBlockLookupInput.Distance(Parameter(block, "Width")),
                    DxfBlockLookupInput.Distance(Parameter(block, "Height")),
                },
                new[] { new DxfBlockLookupRow("Small", 100, 50), new DxfBlockLookupRow("Big", 200, 100) }
            );
            DxfBlockReference reference = Insert(db);

            Property(reference, "Model").Value = "Big";
            Assert.Equal("0,0 200,0 200,100 0,100", Corners(reference));
            Property(reference, "Height").Value = 30.0;
            Assert.Equal("0,70 200,70 200,100 0,100", Corners(reference));
            Property(reference, "Model").Value = "Small";
            Assert.Equal("0,70 100,70 100,120 0,120", Corners(reference));
        }

        /// <summary>The box with the user parameters G, whose five times Height is, and Name, and a table of three rows.</summary>
        private static DxfBlockReference Rowed(DxfDatabase db, bool mustMatch, object unmatched = null)
        {
            DxfBlockTableRecord block = Box(db);
            block.AddUserParameter("G", DxfUserParameterType.Real, "10");
            block.AddUserParameter("Name", DxfUserParameterType.Text, "a");
            Express(block, "Height", "G*5");
            Column name = Column.UserParameter(User(block, "Name"));
            var columns = new[]
            {
                Column.Distance(Parameter(block, "Width")),
                Column.UserParameter(User(block, "G")),
                unmatched == null ? name : name.WithUnmatchedValue(unmatched),
            };
            var rows = new[] { new Row(100.0, 10.0, "a"), new Row(200.0, 5.0, "b"), new Row(300.0, 7.0, "b") };
            block.AddBlockPropertiesTable(new GeoPoint3(0, -40, 0), columns, rows);
            DxfBlockPropertiesTable table = block.BlockPropertiesTable;
            block.SetBlockPropertiesTable(table.Name, table.Description, mustMatch, columns, rows);
            return Insert(db);
        }

        private static string Shown(DxfBlockReference reference) =>
            string.Join(
                " ",
                reference
                    .DynamicBlockReferencePropertyCollection.Where(p => p.PropertyName != "Origin")
                    .Select(p =>
                        p.PropertyName
                        + "="
                        + (
                            p.Value is double number
                                ? Written(number)
                                : Convert.ToString(p.Value, CultureInfo.InvariantCulture)
                        )
                        + (p.ReadOnly ? "!" : string.Empty)
                    )
            );

        [Theory]
        [InlineData("Width", 200.0, "Width=200 Height=25! G=5 Name=b! Block Table1=1", "0,0 200,0 200,25 0,25")]
        [InlineData("Width", 140.0, "Width=100 Height=50! G=10 Name=a! Block Table1=0", "0,0 100,0 100,50 0,50")]
        [InlineData("G", 7.0, "Width=300 Height=35! G=7 Name=b! Block Table1=2", "0,0 300,0 300,35 0,35")]
        [InlineData("G", 6.0, "Width=100 Height=30! G=6 Name=a! Block Table1=-1", "0,0 100,0 100,30 0,30")]
        [InlineData("Name", "b", "Width=100 Height=50! G=10 Name=b! Block Table1=-1", "0,0 100,0 100,50 0,50")]
        public void A_table_to_match_takes_constraint_and_user_parameters_to_a_row(
            string name,
            object value,
            string shown,
            string corners
        )
        {
            // A column that holds a value twice is read only, one that does not is set, to the row of the nearest distance or
            // of the user parameter's own value.
            DxfBlockReference reference = Rowed(new DxfDatabase("AC1032"), true);
            Assert.Equal("Width=100 Height=50! G=10 Name=a! Block Table1=0", Shown(reference));

            Property(reference, name).Value = value;

            Assert.Equal(shown, Shown(reference));
            Assert.Equal(corners, Corners(reference));
        }

        [Fact]
        public void A_user_parameter_set_off_the_rows_gives_the_others_their_value_of_no_match()
        {
            DxfBlockReference reference = Rowed(new DxfDatabase("AC1032"), false, "none");

            Property(reference, "G").Value = 6.0;

            Assert.Equal("Width=100 Height=30! G=6 Name=none Block Table1=-1", Shown(reference));
        }
    }
}
