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
    /// Binary DWG reading and writing of AcDbDimAssoc point references: apparent intersection (72 = 11) carries the second
    /// intersection object block, insertion (72 = 7) does not, and Xref handles (301 and 302) are stored as text strings.
    /// </summary>
    public class DwgDimAssocTests
    {
        private static DxfDatabase BuildApparentIntersectionAndInsertionDrawing(
            out DxfLine first,
            out DxfLine second,
            out DxfDBText text,
            out DxfRotatedDimension dimension
        )
        {
            var db = new DxfDatabase("AC1032");
            first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(40, 0, 0));
            second = new DxfLine(new GeoPoint3(60, 20, 0), new GeoPoint3(60, 60, 0));
            text = new DxfDBText
            {
                Position = new GeoPoint3(100, 0, 0),
                Height = 5.0,
                TextString = "HI",
            };
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            db.ModelSpace.AppendEntity(text);

            var block = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block);

            dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(60, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(80, 30, 0),
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = block,
            };
            db.ModelSpace.AppendEntity(dimension);
            return db;
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ApparentIntersectionAndInsertionDimAssoc_RoundTripsThroughDwgWithoutLoss(string version)
        {
            DxfDatabase db = BuildApparentIntersectionAndInsertionDrawing(
                out DxfLine first,
                out DxfLine second,
                out DxfDBText text,
                out DxfRotatedDimension dimension
            );

            dimension.SetDimAssoc(
                new[]
                {
                    new DxfOsnapPointRef(
                        0,
                        DxfOsnapType.ApparentIntersection,
                        first.Handle,
                        0,
                        1.5,
                        new GeoPoint3(60, 0, 0),
                        second.Handle
                    ),
                    new DxfOsnapPointRef(
                        1,
                        DxfOsnapType.Insertion,
                        text.Handle,
                        0,
                        0.0,
                        new GeoPoint3(100, 0, 0),
                        null
                    ),
                }
            );

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            byte[] roundTrippedDxf = DwgReader.ToDxf(dwg);
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(roundTrippedDxf);
            DwgAnswerKey.Record assoc = Assert.Single(records, r => r.Type == "DIMASSOC");
            Assert.Equal(1, assoc.Groups.Count(g => g.Key == 332));
            Assert.Equal(1, assoc.Groups.Count(g => g.Key == 74));
            Assert.Equal(1, assoc.Groups.Count(g => g.Key == 92));

            DxfDatabase again = DxfDatabase.Open(roundTrippedDxf, roundTrippedDxf.Length);
            var read = (DxfRotatedDimension)again.GetObject(dimension.Handle);
            DxfOsnapPointRef[] refs = read.DimAssoc.PointReferences.ToArray();
            Assert.Equal(2, refs.Length);
            Assert.Equal(DxfOsnapType.ApparentIntersection, refs[0].OsnapType);
            Assert.Equal(first.Handle, refs[0].ObjectHandle);
            Assert.Equal(second.Handle, refs[0].IntersectionObjectHandle);
            Assert.Equal(DxfOsnapType.Insertion, refs[1].OsnapType);
            Assert.Equal(text.Handle, refs[1].ObjectHandle);
            Assert.Null(refs[1].IntersectionObjectHandle);
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void XrefDimAssocHandles301And302_RoundTripThroughDwgAsText(string version)
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(line);
            var block = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block);
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(50, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(75, 30, 0),
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = block,
            };
            db.ModelSpace.AppendEntity(dimension);

            string dxf = db.ToText().Replace("\r\n", "\n");
            string dimHandle = dimension.Handle;
            string lineHandle = line.Handle;
            string dimTag = "  5\n" + dimHandle + "\n";
            int dimAt = dxf.IndexOf(dimTag, StringComparison.Ordinal);
            Assert.True(dimAt >= 0);
            dxf = dxf.Insert(dimAt + dimTag.Length, "102\n{ACAD_XDICTIONARY\n360\nFA01\n102\n}\n");

            // External Xref handles 9A55 and 9A56 do not exist in this drawing; AutoCAD stores them as text in 301/302.
            string objectsAdd =
                "  0\nDICTIONARY\n  5\nFA01\n330\n"
                + dimHandle
                + "\n100\nAcDbDictionary\n280\n1\n281\n1\n  3\nACAD_DIMASSOC\n360\nFA02\n"
                + "  0\nDIMASSOC\n  5\nFA02\n102\n{ACAD_REACTORS\n330\nFA01\n102\n}\n330\nFA01\n"
                + "100\nAcDbDimAssoc\n330\n"
                + dimHandle
                + "\n 90\n3\n 70\n0\n 71\n0\n"
                + "  1\nAcDbOsnapPointRef\n 72\n6\n331\n"
                + lineHandle
                + "\n 73\n2\n 91\n0\n301\n9A55\n 40\n0.5\n 10\n0.0\n 20\n0.0\n 30\n0.0\n332\n"
                + lineHandle
                + "\n 74\n2\n 92\n0\n302\n9A56\n 75\n0\n"
                + "  1\nAcDbOsnapPointRef\n 72\n1\n331\n"
                + lineHandle
                + "\n 73\n2\n 91\n0\n301\n9A55\n 40\n1.0\n 10\n0.0\n 20\n0.0\n 30\n2E+50\n 75\n0\n";
            int objEnd = dxf.IndexOf(
                "  0\nENDSEC\n",
                dxf.IndexOf("OBJECTS\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            dxf = dxf.Insert(objEnd, objectsAdd);

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record assoc = Assert.Single(records, r => r.Type == "DIMASSOC");
            Assert.Equal(
                new[] { "9A55", "9A55" },
                assoc.Groups.Where(g => g.Key == 301).Select(g => g.Value.Trim()).ToArray()
            );
            Assert.Equal(new[] { "9A56" }, assoc.Groups.Where(g => g.Key == 302).Select(g => g.Value.Trim()).ToArray());
        }
    }
}
