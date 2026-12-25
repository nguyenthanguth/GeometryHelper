using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Distances from a point to a line and between two lines, DIMCONSTRAINT Aligned's Point &amp; line and 2Lines: set,
    /// converted and set on an INSERT. The blocks of <c>Dxf\Data\Constraints\lines.dxf.gz</c> AutoCAD 2021 made headless of
    /// our own lines, one a case, each with a d1: P a point and a level line, Q the line picked first, T to X other places of
    /// them, W to W4 and Wq a rectangle held by AUTOCONSTRAIN, K a circle's centre, F lines a Fix holds, H and I a corner,
    /// Q lines free to go with the point. The answers are those AutoCAD gave where -PARAMETERS set d1.
    /// </summary>
    public class DxfDynamicBlockLineDistanceTests
    {
        private static DxfDatabase Fixture(string name = "lines")
        {
            System.Reflection.Assembly assembly = typeof(DxfDynamicBlockLineDistanceTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints." + name + ".dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(found))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }

        // Lines ("L x y x y"), circles ("C x y r") and arcs ("A x y r"), a line's ends the lower first, in order.
        private static List<double[]> Shapes(DxfBlockTableRecord block)
        {
            var shapes = new List<double[]>();

            foreach (DxfEntity entity in block)
            {
                if (entity is DxfLine line)
                {
                    GeoPoint3 a = line.StartPoint,
                        b = line.EndPoint;

                    if (a.X > b.X + 1E-6 || Math.Abs(a.X - b.X) <= 1E-6 && a.Y > b.Y)
                    {
                        (a, b) = (b, a);
                    }

                    shapes.Add(new[] { 0.0, a.X, a.Y, b.X, b.Y });
                }
                else if (entity is DxfCircle circle)
                {
                    shapes.Add(new[] { 1.0, circle.Center.X, circle.Center.Y, circle.Radius });
                }
                else if (entity is DxfArc arc)
                {
                    shapes.Add(new[] { 2.0, arc.Center.X, arc.Center.Y, arc.Radius });
                }
            }

            return Sorted(shapes);
        }

        private static List<double[]> Read(string said) =>
            Sorted(
                said.Split(';')
                    .Select(part => part.Trim().Split(' '))
                    .Select(words =>
                        new[] { "LCA".IndexOf(words[0], StringComparison.Ordinal) + 0.0 }
                            .Concat(words.Skip(1).Select(w => double.Parse(w, CultureInfo.InvariantCulture)))
                            .ToArray()
                    )
                    .ToList()
            );

        private static List<double[]> Sorted(List<double[]> shapes) =>
            shapes
                .OrderBy(s => s[0])
                .ThenBy(s => Math.Round(s[1], 3))
                .ThenBy(s => Math.Round(s[2], 3))
                .ThenBy(s => Math.Round(s[3], 3))
                .ThenBy(s => s.Length > 4 ? Math.Round(s[4], 3) : 0.0)
                .ToList();

        private static void Same(string expected, DxfBlockTableRecord block)
        {
            List<double[]> wanted = Read(expected);
            List<double[]> found = Shapes(block);
            Assert.Equal(wanted.Count, found.Count);

            for (int i = 0; i < wanted.Count; i++)
            {
                Assert.Equal(wanted[i].Length, found[i].Length);

                for (int k = 0; k < wanted[i].Length; k++)
                {
                    Assert.Equal(wanted[i][k], found[i][k], 1E-5);
                }
            }
        }

        private static string Text(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            return Convert.ToBase64String(stream.ToArray());
        }

        public static TheoryData<string, string, string> Cases()
        {
            var data = new TheoryData<string, string, string>();

            foreach (object[] row in Rows())
            {
                data.Add((string)row[0], (string)row[1], (string)row[2]);
            }

            return data;
        }

        private static IEnumerable<object[]> Rows() =>
            new[]
            {
                new object[] { "P", "80", "L 0 -30 100 -30; L 30 50 60 70" },
                new object[] { "Q", "80", "L 0 0 100 0; L 30 80 60 100" },
                new object[] { "R", "20", "L 0 -30 100 -30; L 30 -50 60 -70" },
                new object[] { "S", "80", "L 0 50 20 90; L 24 -32 104 28" },
                new object[] { "X", "80", "L 0 -30 100 -30; L 150 50 180 70" },
                new object[] { "T", "80", "L 0 0 100 0; L 0 80 101.98039 80" },
                new object[] { "U", "80", "L 0 40 100 60; L 7.996983 -39.984916 106.055051 -20.373302" },
                new object[] { "V", "80", "L 0 0 100 0; L 20 80 150 80" },
                new object[] { "W", "80", "L 0 0 0 80; L 0 0 100 0; L 0 80 100 80; L 100 0 100 80" },
                new object[] { "W2", "80", "L 0 -30 0 50; L 0 -30 100 -30; L 0 50 100 50; L 100 -30 100 50" },
                new object[] { "W3", "150", "L 0 0 0 50; L 0 0 150 0; L 0 50 150 50; L 150 0 150 50" },
                new object[] { "W4", "150", "L -50 0 -50 50; L -50 0 100 0; L -50 50 100 50; L 100 0 100 50" },
                new object[] { "Wq", "80", "L 0 -30 0 50; L 0 -30 100 -30; L 0 50 100 50; L 100 -30 100 50" },
                new object[] { "K", "80", "C 40 60 10; L 0 -20 100 -20" },
                new object[] { "Kq", "80", "C 40 80 10; L 0 0 100 0" },
                new object[] { "F1", "80", "L 0 0 100 0; L 30 80 60 100" },
                new object[] { "F3", "80", "L 0 -40 100 -40; L 0 40 100 40" },
                new object[] { "F4", "80", "L 0 0 0 80; L 0 0 100 0; L 0 80 100 80; L 100 0 100 80" },
                new object[] { "G", "100", "L 0 -30 100 -30; L 30 50 60 70" },
                new object[] { "H", "80", "L 0 -40 100 -40; L 100 -40 130 40" },
                new object[] { "I", "80", "L 0 0 100 0; L 100 0 130 80" },
                new object[] { "Qh", "80", "L 0 0 100 0; L 30 80 60 80" },
                new object[] { "Qc", "80", "L 0 0 100 0; L 30 80 60 100; L 60 100 90 80" },
                new object[] { "Qj", "100", "L 0 -30 100 -30; L 30 50 60 70; L 60 70 90 50" },
                new object[] { "Qm", "90", "L 0 0 100 0; L 30 80 60 100" },
                new object[] { "Qe", "90", "L 0 0 100 0; L 30 70 60 90" },
                new object[] { "Qa", "80", "A 50 80 10; L 0 0 100 0" },
                new object[] { "Lh", "80", "L 0 0 100 0; L 30 80 60 100" },
                new object[] { "Ph", "80", "L 0 -30 100 -30; L 30 50 60 70" },
                new object[] { "Tp", "80", "L -17.6 86.8 62.4 146.8; L 0 0 80 60" },
                new object[] { "D2", "80", "L 0 0 100 0; L 30 80 60 100; L 50 30 90 30" },
            };

        [Theory]
        [MemberData(nameof(Cases))]
        public void ADistanceToALineSet_MovesTheBlockAsAutoCadMovedIt(string name, string value, string expected)
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable[name];

            block.SetDimensionalConstraint("d1", "d1", null, value);

            Same(expected, block);
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void ABlockOfADistanceToALineSolvedAgainUnedited_IsNotMoved(string name, string value, string expected)
        {
            Assert.NotEmpty(value + expected);
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable[name];
            List<double[]> before = Shapes(block);

            block.SolveConstraints();

            Assert.Equal(before, Shapes(block));
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void ADistanceToALineConverted_IsSetOnAnInsertAsAutoCadSetIt(string name, string value, string expected)
        {
            DxfDatabase db = Fixture();
            DxfBlockTableRecord block = db.BlockTable[name];

            DxfBlockConstraintParameter made = block.ConvertDimensionalConstraint("d1", 2);
            var reference = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(reference);
            var reopened = DxfDatabase.Parse(db.ToText());
            DxfBlockReference insert = reopened.ModelSpace.OfType<DxfBlockReference>().Last();
            DxfDynamicBlockReferenceProperty property = insert.DynamicBlockReferencePropertyCollection.Single(p =>
                p.PropertyName == "d1"
            );
            Assert.Equal(made.Distance, (double)property.Value, 1E-6);

            property.Value = double.Parse(value, CultureInfo.InvariantCulture);

            Assert.Equal(DxfConstraintParameterType.Aligned, made.Type);
            Same(expected, reopened.BlockTable[insert.Name]);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AParameterOfADistanceToALine_IsReadBackFromDxfAndDwg(bool dwg)
        {
            DxfDatabase db = Fixture();
            db.BlockTable["Q"].ConvertDimensionalConstraint("d1");

            DxfDatabase read;

            if (dwg)
            {
                string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".dwg");

                try
                {
                    DwgWriter.Write(db, path, "AC1032");
                    read = DwgReader.Open(path);
                }
                finally
                {
                    File.Delete(path);
                }
            }
            else
            {
                read = DxfDatabase.Parse(db.ToText());
            }

            // The line picked first: the base point is the foot on it, the end point the point.
            DxfBlockConstraintParameter parameter = read.BlockTable["Q"].ConstraintParameters.Single();
            Assert.Equal(50.0, parameter.Distance, 1E-9);
            Assert.Equal(30.0, parameter.BasePoint.X, 1E-9);
            Assert.Equal(0.0, parameter.BasePoint.Y, 1E-9);
            Assert.Equal(50.0, parameter.EndPoint.Y, 1E-9);
        }

        [Fact]
        public void APointOfALineAFixHolds_IsRefusedByNameAndNothingIsWritten()
        {
            DxfDatabase db = Fixture();
            string before = Text(db);

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() =>
                db.BlockTable["F2"].SetDimensionalConstraint("d1", "d1", null, "80")
            );

            Assert.Contains("F2", refused.Message);
            Assert.Equal(before, Text(db));
        }

        // B2 of dimensional.dxf.gz: a rectangle 100 by 50 with d1 from its lower left corner to its top and d2 between its
        // upright sides.
        [Theory]
        [InlineData("d1", "80", "L 0 0 0 80; L 0 0 100 0; L 0 80 100 80; L 100 0 100 80")]
        [InlineData("d2", "150", "L 0 0 0 50; L 0 0 150 0; L 0 50 150 50; L 150 0 150 50")]
        public void TheRectangleOfAutoCad_IsSolvedAndItsDistancesToLinesSet(string name, string value, string expected)
        {
            DxfDatabase db = Fixture("dimensional");
            DxfBlockTableRecord block = db.BlockTable["B2"];
            List<double[]> before = Shapes(block);

            block.SolveConstraints();
            Assert.Equal(before, Shapes(block));
            block.SetDimensionalConstraint(name, name, null, value);

            Same(expected, block);
        }
    }
}
