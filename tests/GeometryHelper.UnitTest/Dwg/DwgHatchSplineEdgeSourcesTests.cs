using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// A HATCH of a drawing before R2010 whose boundary path ends in a spline edge has no fit points on the edge (R2010 added
    /// them, group 97), so the 97 that follows is the path's count of boundary objects: the DWG keeps that count and its
    /// handles, and the spline gets no fit points made of them.
    /// </summary>
    public class DwgHatchSplineEdgeSourcesTests
    {
        /// <summary>
        /// A drawing of R2000 with a line from (0, 0) to (10, 0) and an associative HATCH of one path of two edges, that line and
        /// a spline of degree 3 from (10, 0) to (0, 0) through four control points, the path naming the line as its boundary
        /// object, as R2000 writes it: no fit data on the spline.
        /// </summary>
        private static string Drawing(out string lineHandle)
        {
            var db = new DxfDatabase("AC1015");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            lineHandle = line.Handle;
            string dxf = db.ToText().Replace("\r\n", "\n");
            // The boundary object holds the hatch among its reactors, as AutoCAD wants of an associative one.
            string lineTag = "  5\n" + lineHandle + "\n";
            int lineAt = dxf.IndexOf(
                lineTag,
                dxf.IndexOf("ENTITIES\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            dxf = dxf.Insert(lineAt + lineTag.Length, "102\n{ACAD_REACTORS\n330\nFA01\n102\n}\n");
            string hatch =
                "  0\nHATCH\n  5\nFA01\n330\n"
                + db.ModelSpace.Handle
                + "\n100\nAcDbEntity\n  8\n0\n100\nAcDbHatch\n 10\n0\n 20\n0\n 30\n0\n210\n0\n220\n0\n230\n1\n"
                + "  2\nSOLID\n 70\n1\n 71\n1\n 91\n1\n 92\n1\n 93\n2\n"
                + " 72\n1\n 10\n0\n 20\n0\n 11\n10\n 21\n0\n"
                + " 72\n4\n 94\n3\n 73\n0\n 74\n0\n 95\n8\n 96\n4\n"
                + " 40\n0\n 40\n0\n 40\n0\n 40\n0\n 40\n1\n 40\n1\n 40\n1\n 40\n1\n"
                + " 10\n10\n 20\n0\n 10\n10\n 20\n10\n 10\n0\n 20\n10\n 10\n0\n 20\n0\n"
                + " 97\n1\n330\n"
                + lineHandle
                + "\n 75\n1\n 76\n1\n 98\n0\n";
            int end = dxf.IndexOf(
                "  0\nENDSEC\n",
                dxf.IndexOf("ENTITIES\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            return dxf.Insert(end, hatch);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ASplineEdgeLastInAnAssociativePath_KeepsTheBoundaryObjectsAndGetsNoFitPoints(string version)
        {
            string dxf = Drawing(out string lineHandle);

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);

            Assert.Empty(leftOut);
            DwgAnswerKey.Record hatch = Assert.Single(DwgAnswerKey.Parse(DwgReader.ToDxf(dwg)), r => r.Type == "HATCH");
            Assert.Contains(hatch.Groups, g => g.Key == 330 && g.Value.Trim() == lineHandle);
            Assert.Equal(1, hatch.Groups.Count(g => g.Key == 11));
            Assert.DoesNotContain(hatch.Groups, g => g.Key == 12 || g.Key == 13);
        }
    }
}
