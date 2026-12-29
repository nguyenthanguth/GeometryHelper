using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A Fix on objects moved by <c>TransformBy</c> goes with them, so that it stays met. The sample is AutoCAD 2021's
    /// drawing of lines, circles and arcs in small groups, fixed whole or at a point. AutoCAD itself keeps a fixed point where
    /// it was; the library solves nothing, and an unmet Fix is one AutoCAD's AUDIT counts and its DXF open removes.
    /// </summary>
    public class DxfConstraintTransformFixTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AllMoved_EveryNodeMeetsItsEntity_InTheFileWritten(bool dwg)
        {
            DxfDatabase drawing = Sample();
            GeoTransform3 move = GeoTransform3.Translation(new GeoVector3(3, 2, 0));

            foreach (DxfEntity entity in drawing.ModelSpace.ToList())
            {
                entity.TransformBy(move);
            }

            var file = new MemoryStream();

            if (dwg)
            {
                DwgWriter.Write(drawing, file);
            }
            else
            {
                drawing.Save(file);
            }

            file.Position = 0;
            DxfDatabase read = dwg ? DwgReader.Open(file) : DxfDatabase.Open(file);

            Assert.Equal(Entities(read), Nodes(read));
        }

        // Of each line its ends, of each circle and arc its centre and radius, in the order of model space.
        private static List<string> Entities(DxfDatabase drawing) =>
            drawing
                .ModelSpace.Select(e =>
                    e is DxfLine line ? Said(line.StartPoint.X, line.StartPoint.Y, line.EndPoint.X, line.EndPoint.Y)
                    : e is DxfCircle circle ? Said(circle.Center.X, circle.Center.Y, circle.Radius)
                    : Said(((DxfArc)e).Center.X, ((DxfArc)e).Center.Y, ((DxfArc)e).Radius)
                )
                .ToList();

        // The same of the geometry nodes of the constraint group, which stand in that order.
        private static List<string> Nodes(DxfDatabase drawing)
        {
            string[] lines = drawing.ToText().Replace("\r", string.Empty).Split('\n');
            int at = Enumerable
                .Range(0, lines.Length - 2)
                .First(i => lines[i] == "ACDBASSOC2DCONSTRAINTGROUP" && lines[i + 1].Trim() == "5");
            DxfConstraintGraph graph = DxfConstraintGraph.Read(
                drawing.File.TailOf(drawing.File.ObjectItem(lines[at + 2].Trim()), 0)
            );

            return graph
                .Nodes.Where(n => n.IsGeometry && !n.IsHelper)
                .Select(n =>
                {
                    double[] x = n
                        .Fields.Where(f => f.Key == 10 || f.Key == 20 || f.Key == 11 || f.Key == 21 || f.Key == 40)
                        .Select(f => Numbers.Parse(f.Value))
                        .ToArray();

                    // A line: base and direction, then start and end. A circle and an arc: centre, normal, reference, radius.
                    return n.Class == "AcConstrainedBoundedLine"
                        ? Said(x[4], x[5], x[6], x[7])
                        : Said(x[0], x[1], x[6]);
                })
                .ToList();
        }

        private static string Said(params double[] numbers) =>
            string.Join(" ", numbers.Select(n => (Math.Round(n, 4) + 0.0).ToString("R")));

        private static DxfDatabase Sample()
        {
            System.Reflection.Assembly assembly = typeof(DxfConstraintTransformFixTests).Assembly;
            string name = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Constraints.fix-base-2018.dxf.gz", StringComparison.Ordinal));

            using (Stream packed = assembly.GetManifestResourceStream(name))
            using (var unpack = new GZipStream(packed, CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DxfDatabase.Open(copy);
            }
        }
    }
}
