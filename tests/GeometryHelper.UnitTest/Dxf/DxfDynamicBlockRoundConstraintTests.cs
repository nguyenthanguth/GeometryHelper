using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The radius, diameter and angle constraint parameters of a dynamic block, written, listed and set on an INSERT.
    /// </summary>
    public class DxfDynamicBlockRoundConstraintTests
    {
        private static DxfBlockTableRecord Block(DxfDatabase db, string name)
        {
            var block = new DxfBlockTableRecord { Name = name };
            db.BlockTable.Add(block);
            return block;
        }

        /// <summary>A circle of radius 20 about (150, 100), D its diameter.</summary>
        private static DxfBlockTableRecord Washer(DxfDatabase db)
        {
            DxfBlockTableRecord block = Block(db, "Washer");
            var circle = new DxfCircle(new GeoPoint3(150, 100, 0), GeoVector3.ZAxis, 20);
            block.AppendEntity(circle);
            block.AddDiametricConstraintParameter("D", "a diameter", DxfConstraintReference.Object(circle), 30);
            return block;
        }

        /// <summary>An arc of radius 30 about (0, 150) from 0 to 90 degrees, R its radius.</summary>
        private static DxfBlockTableRecord Bend(DxfDatabase db)
        {
            DxfBlockTableRecord block = Block(db, "Bend");
            var arc = new DxfArc(new GeoPoint3(0, 150, 0), 30, 0, Math.PI / 2);
            block.AppendEntity(arc);
            block.AddRadialConstraintParameter("R", string.Empty, DxfConstraintReference.Object(arc), 45, null, 2);
            return block;
        }

        /// <summary>
        /// Lines from (0, 0) to (100, 0) and to (70, 70), their starts together, A the angle between them: at the start of the
        /// first, or of the second.
        /// </summary>
        private static DxfBlockTableRecord Wedge(DxfDatabase db, bool atSecond)
        {
            DxfBlockTableRecord block = Block(db, "Wedge");
            var first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var second = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(70, 70, 0));
            block.AppendEntity(first);
            block.AppendEntity(second);
            block.AddGeometricConstraint(
                DxfGeometricConstraintType.Coincident,
                DxfConstraintReference.StartOf(first),
                DxfConstraintReference.StartOf(second)
            );
            block.AddAngularConstraintParameter(
                "A",
                "an angle",
                DxfConstraintReference.StartOf(atSecond ? second : first),
                DxfConstraintReference.EndOf(first),
                DxfConstraintReference.EndOf(second),
                40
            );
            return block;
        }

        private static DxfBlockReference Insert(DxfDatabase db, string block)
        {
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), db.BlockTable[block]);
            db.ModelSpace.AppendEntity(reference);
            return reference;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference, string name) =>
            reference.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name);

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

        private static void Is(GeoPoint3 expected, GeoPoint3 actual) =>
            Assert.True(expected.DistanceTo(actual) <= 1E-6, "expected " + expected + " but got " + actual);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_diameter_set_on_an_insert_draws_the_circle_about_its_centre(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            Washer(db);
            Insert(db, "Washer");
            db = Reopen(db, dwg);

            DxfBlockConstraintParameter parameter = db.BlockTable["Washer"].ConstraintParameters.Single();
            Assert.Equal(DxfConstraintParameterType.Diametric, parameter.Type);
            Assert.Equal(40.0, parameter.Distance, 9);

            DxfBlockReference reference = db.ModelSpace.OfType<DxfBlockReference>().Single();
            Assert.Equal(40.0, (double)Property(reference, "D").Value, 9);
            Property(reference, "D").Value = 60.0;

            DxfCircle drawn = reference.BlockTableRecord.OfType<DxfCircle>().Single();
            Assert.Equal(30.0, drawn.Radius, 9);
            Is(new GeoPoint3(150, 100, 0), drawn.Center);
            Assert.Equal(60.0, (double)Property(reference, "D").Value, 9);
            Assert.Throws<ArgumentOutOfRangeException>(() => Property(reference, "D").Value = 0.0);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_radius_of_an_arc_set_on_an_insert_keeps_its_centre_and_its_angles(bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            Bend(db);
            Insert(db, "Bend");
            db = Reopen(db, dwg);

            DxfBlockReference reference = db.ModelSpace.OfType<DxfBlockReference>().Single();
            Assert.Equal(30.0, (double)Property(reference, "R").Value, 9);
            Property(reference, "R").Value = 50.0;

            DxfArc drawn = reference.BlockTableRecord.OfType<DxfArc>().Single();
            Assert.Equal(50.0, drawn.Radius, 9);
            Is(new GeoPoint3(0, 150, 0), drawn.Center);
            Is(new GeoPoint3(50, 150, 0), drawn.StartPoint);
            Is(new GeoPoint3(0, 200, 0), drawn.EndPoint);
            Assert.Equal(50.0, (double)Property(reference, "R").Value, 9);
        }

        [Fact]
        public void A_radius_parameter_is_renamed_and_given_a_value()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Bend(db);
            DxfBlockConstraintParameter parameter = block.ConstraintParameters.Single();

            block.SetConstraintParameter(
                parameter,
                "Bend",
                "new",
                "12",
                DxfBlockParameterValueSet.Increments(2, 40, 2),
                1
            );

            DxfBlockConstraintParameter now = block.ConstraintParameters.Single();
            Assert.Equal("Bend", now.Name);
            Assert.Equal(1, now.Grips);
            Assert.Equal(12.0, now.Distance, 9);
            Assert.Equal(12.0, block.OfType<DxfArc>().Single().Radius, 9);
            DxfBlockReference reference = Insert(db, "Bend");
            Property(reference, "Bend").Value = 13.0;
            Assert.Equal(12.0, (double)Property(reference, "Bend").Value, 9);
        }

        [Fact]
        public void A_second_parameter_on_a_radius_is_refused()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Washer(db);
            DxfCircle circle = block.OfType<DxfCircle>().Single();

            Assert.Throws<InvalidOperationException>(() =>
                block.AddRadialConstraintParameter("R", string.Empty, DxfConstraintReference.Object(circle), 10)
            );
            Assert.Throws<ArgumentException>(() =>
                block.AddRadialConstraintParameter("R", string.Empty, DxfConstraintReference.CentreOf(circle), 10)
            );
            Assert.Single(block.ConstraintParameters);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void An_angle_set_on_an_insert_turns_the_second_point_about_the_vertex(bool atSecond, bool dwg)
        {
            var db = new DxfDatabase("AC1032");
            Wedge(db, atSecond);
            Insert(db, "Wedge");
            db = Reopen(db, dwg);

            DxfBlockConstraintParameter parameter = db.BlockTable["Wedge"].ConstraintParameters.Single();
            Assert.Equal(DxfConstraintParameterType.Angular, parameter.Type);
            Assert.Equal(Math.PI / 4, parameter.Distance, 9);
            Assert.Equal(40.0, parameter.LabelOffset, 9);

            DxfBlockReference reference = db.ModelSpace.OfType<DxfBlockReference>().Single();
            double length = 70.0 * Math.Sqrt(2.0);

            foreach (double angle in new[] { Math.PI / 2, 2.5, 0.2, -1.0 })
            {
                Property(reference, "A").Value = angle;

                double taken = angle < 0 ? angle + 2 * Math.PI : angle;
                Assert.Equal(taken, (double)Property(reference, "A").Value, 9);
                DxfLine[] drawn = reference.BlockTableRecord.OfType<DxfLine>().ToArray();
                Is(new GeoPoint3(100, 0, 0), drawn[0].EndPoint);
                Is(new GeoPoint3(length * Math.Cos(taken), length * Math.Sin(taken), 0), drawn[1].EndPoint);
            }
        }

        [Fact]
        public void An_angle_taken_off_and_put_on_again_leaves_one_construction_line()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Wedge(db, false);
            DxfLine[] lines = block.OfType<DxfLine>().ToArray();

            block.RemoveConstraintParameter(block.ConstraintParameters.Single());
            block.AddAngularConstraintParameter(
                "A",
                string.Empty,
                DxfConstraintReference.StartOf(lines[0]),
                DxfConstraintReference.EndOf(lines[0]),
                DxfConstraintReference.EndOf(lines[1]),
                40
            );

            string text = db.ToText();
            int count =
                text.Split(new[] { "AcConstrained2PointsConstructionLine" }, StringSplitOptions.None).Length - 1;
            Assert.Equal(1, count);
        }

        [Fact]
        public void An_angle_takes_no_value_set_and_needs_an_arc()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = Wedge(db, false);
            DxfBlockConstraintParameter parameter = block.ConstraintParameters.Single();
            DxfLine[] lines = block.OfType<DxfLine>().ToArray();

            Assert.Throws<ArgumentException>(() =>
                block.SetConstraintParameter(
                    parameter,
                    "A",
                    string.Empty,
                    "45",
                    DxfBlockParameterValueSet.Increments(15, 90, 15),
                    1
                )
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                block.AddAngularConstraintParameter(
                    "B",
                    string.Empty,
                    DxfConstraintReference.StartOf(lines[0]),
                    DxfConstraintReference.EndOf(lines[1]),
                    DxfConstraintReference.EndOf(lines[0]),
                    0
                )
            );
        }
    }
}
