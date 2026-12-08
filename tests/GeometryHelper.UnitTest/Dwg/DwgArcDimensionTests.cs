using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Reading and writing <c>ARC_DIMENSION</c> (<see cref="DxfArcDimension"/>) across every DWG version AutoCAD 2021
    /// saves (<c>AC1015</c>–<c>AC1032</c>): round-trip parity with the DXF route, multi-line caret text, AutoCAD 2021
    /// group <c>70</c> readback, tilted normals, block placement, and automatic <c>CLASSES</c> synthesis.
    /// </summary>
    public class DwgArcDimensionTests
    {
        internal static readonly Tolerance Tol = new Tolerance(1E-6, 1E-6);

        internal static void AssertPointEqual(GeoPoint3 expected, GeoPoint3 actual) =>
            Assert.True(expected.IsEqualTo(actual, Tol), "Expected " + expected + ", got " + actual);

        internal static void AssertVectorEqual(GeoVector3 expected, GeoVector3 actual) =>
            Assert.True(expected.IsEqualTo(actual, Tol), "Expected " + expected + ", got " + actual);

        /// <summary>
        /// Splits a parsed DXF record's groups into the sub-groups of a single subclass marker (<paramref name="subclass"/>).
        /// </summary>
        internal static List<KeyValuePair<int, string>> SubclassGroups(DwgAnswerKey.Record record, string subclass)
        {
            var result = new List<KeyValuePair<int, string>>();
            bool inside = false;

            foreach (KeyValuePair<int, string> group in record.Groups)
            {
                if (group.Key == 100)
                {
                    inside = string.Equals(group.Value.Trim(), subclass, StringComparison.Ordinal);
                    continue;
                }

                if (group.Key == 1001)
                {
                    break;
                }

                if (inside)
                {
                    result.Add(group);
                }
            }

            return result;
        }

        internal static string GroupValue(List<KeyValuePair<int, string>> groups, int code) =>
            groups.First(g => g.Key == code).Value.Trim();

        internal static double GroupDouble(List<KeyValuePair<int, string>> groups, int code) =>
            double.Parse(GroupValue(groups, code), CultureInfo.InvariantCulture);

        internal static int GroupInt(List<KeyValuePair<int, string>> groups, int code) =>
            int.Parse(GroupValue(groups, code), CultureInfo.InvariantCulture);

        internal static void AssertSubclassMatchesDxfRoute(
            DwgAnswerKey.Record dxfRoute,
            DwgAnswerKey.Record dwgRoute,
            string subclass,
            params int[] codes
        )
        {
            List<KeyValuePair<int, string>> expected = SubclassGroups(dxfRoute, subclass);
            List<KeyValuePair<int, string>> actual = SubclassGroups(dwgRoute, subclass);

            foreach (int code in codes)
            {
                bool hasExpected = expected.Exists(g => g.Key == code);
                bool hasActual = actual.Exists(g => g.Key == code);
                Assert.True(
                    hasExpected == hasActual,
                    subclass + " group " + code + " presence differed (DXF=" + hasExpected + ", DWG=" + hasActual + ")"
                );

                if (!hasExpected)
                {
                    continue;
                }

                string ev = GroupValue(expected, code);
                string av = GroupValue(actual, code);

                if (
                    double.TryParse(ev, NumberStyles.Float, CultureInfo.InvariantCulture, out double ed)
                    && double.TryParse(av, NumberStyles.Float, CultureInfo.InvariantCulture, out double ad)
                )
                {
                    Assert.True(
                        Math.Abs(ed - ad) <= 1E-6,
                        subclass + " group " + code + " differed: DXF=" + ev + ", DWG=" + av
                    );
                }
                else
                {
                    Assert.Equal(ev, av);
                }
            }
        }

        internal static byte[] SaveDxfBytes(DxfDatabase db, string version)
        {
            using (var ms = new MemoryStream())
            {
                db.Save(ms, version);
                return ms.ToArray();
            }
        }

        internal static byte[] WriteDwgAndVerifyStreamingMatchesText(DxfDatabase db, string version)
        {
            byte[] fromText = DwgWriter.ToDwg(db.ToText(), version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            using (var ms = new MemoryStream())
            {
                DwgWriter.Write(db, ms, version);
                byte[] streamed = ms.ToArray();
                Assert.Equal(fromText, streamed);
                return streamed;
            }
        }

        [Theory]
        [InlineData("arcdim_AC1015", false)]
        [InlineData("arcdim_AC1032", true)]
        public void AutoCadArcDimensionDwg_ReadsEveryVariantAndGroupMatchingAutoCad2021(string fixture, bool r2010Plus)
        {
            byte[] dwg = DwgAnswerKey.Dwg(fixture);
            byte[] dxfBytes = DwgReader.ToDxf(dwg);

            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(dxfBytes);
            DwgAnswerKey.Record cls = Assert.Single(records, r =>
                r.Type == "CLASS" && r.Groups.Exists(g => g.Key == 1 && g.Value.Trim() == "ARC_DIMENSION")
            );
            Assert.Contains(cls.Groups, g => g.Key == 2 && g.Value.Trim() == "AcDbArcDimension");
            Assert.Contains(cls.Groups, g => g.Key == 281 && g.Value.Trim() == "1");

            List<DwgAnswerKey.Record> arcRecords = records.FindAll(r => r.Type == "ARC_DIMENSION");
            Assert.Equal(3, arcRecords.Count);

            // AutoCAD 2021 writes AcDbDimension group 70 as 37 (32 | 5) in every version AC1015-AC1032, including AC1032.
            foreach (DwgAnswerKey.Record rec in arcRecords)
            {
                List<KeyValuePair<int, string>> dim = SubclassGroups(rec, "AcDbDimension");
                Assert.Equal(37, GroupInt(dim, 70));
                Assert.Equal(r2010Plus, dim.Exists(g => g.Key == 280));
                Assert.Equal(r2010Plus, dim.Exists(g => g.Key == 73));
            }

            using (var ms = new MemoryStream(dwg, false))
            {
                DxfDatabase db = DwgReader.Open(ms);
                DxfArcDimension[] dims = db.ModelSpace.OfType<DxfArcDimension>().ToArray();
                Assert.Equal(3, dims.Length);

                // #0: full arc, no leader
                AssertPointEqual(new GeoPoint3(0, 50, 0), dims[0].CenterPoint);
                AssertPointEqual(new GeoPoint3(0, 0, 0), dims[0].XLine1Point);
                AssertPointEqual(new GeoPoint3(0, 100, 0), dims[0].XLine2Point);
                Assert.False(dims[0].IsPartial);
                Assert.False(dims[0].HasLeader);
                Assert.Equal(50.0 * Math.PI, dims[0].Measurement, 6);

                // #1: partial arc
                AssertPointEqual(new GeoPoint3(200, 20, 0), dims[1].CenterPoint);
                AssertPointEqual(new GeoPoint3(220, 20, 0), dims[1].XLine1Point);
                AssertPointEqual(new GeoPoint3(200, 0, 0), dims[1].XLine2Point);
                Assert.True(dims[1].IsPartial);
                Assert.Equal(4.712388980384689, dims[1].ArcStartParam, 6);
                Assert.Equal(6.283185307179586, dims[1].ArcEndParam, 6);
                Assert.False(dims[1].HasLeader);
                Assert.Equal(10.0 * Math.PI, dims[1].Measurement, 6);

                // #2: full arc with leader
                AssertPointEqual(new GeoPoint3(600, 50, 0), dims[2].CenterPoint);
                AssertPointEqual(new GeoPoint3(600, 0, 0), dims[2].XLine1Point);
                AssertPointEqual(new GeoPoint3(600, 100, 0), dims[2].XLine2Point);
                Assert.False(dims[2].IsPartial);
                Assert.True(dims[2].HasLeader);
                AssertPointEqual(new GeoPoint3(600, 0, 0), dims[2].Leader1Point);
                AssertPointEqual(new GeoPoint3(600, 100, 0), dims[2].Leader2Point);
                Assert.Equal(50.0 * Math.PI, dims[2].Measurement, 6);
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ArcDimension_RoundTripsThroughEveryDwgVersion_MatchingDxfRouteAndCarets(string version)
        {
            var db = new DxfDatabase("AC1032");
            var customStyle = new DxfDimStyleTableRecord { Name = "ArcStyle", Dimtxt = 3.5 };
            db.DimStyleTable.Add(customStyle);

            var dimBlock = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(dimBlock);
            dimBlock.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));

            var normal = new GeoVector3(0.0, 0.6, 0.8);
            var arcDim = new DxfArcDimension(
                new GeoPoint3(300, 0, 10),
                new GeoPoint3(360, 0, 10),
                new GeoPoint3(300, 48, 46),
                new GeoPoint3(345, 30, 32.5),
                "Arc\nLength <> mm",
                customStyle
            )
            {
                DimBlock = dimBlock,
                Normal = normal,
                TextPosition = new GeoPoint3(340, 28, 31),
                TextRotation = 0.25,
                HorizontalRotation = 0.15,
                TextAttachment = DxfAttachmentPoint.TopCenter,
                TextLineSpacingStyle = DxfLineSpacingStyle.Exactly,
                TextLineSpacingFactor = 1.25,
                IsPartial = true,
                ArcStartParam = 0.2,
                ArcEndParam = 1.4,
                HasLeader = true,
                Leader1Point = new GeoPoint3(311, 12, 19),
                Leader2Point = new GeoPoint3(322, 44, 43),
                Dimasz = 4.25,
            };
            arcDim.FlipFirstArrow = true;
            arcDim.FlipSecondArrow = true;
            db.ModelSpace.AppendEntity(arcDim);

            byte[] dxfRouteBytes = SaveDxfBytes(db, version);
            byte[] dwgBytes = WriteDwgAndVerifyStreamingMatchesText(db, version);
            byte[] dwgRouteBytes = DwgReader.ToDxf(dwgBytes);

            DwgAnswerKey.Record dxfRec = Assert.Single(DwgAnswerKey.Parse(dxfRouteBytes), r =>
                r.Type == "ARC_DIMENSION"
            );
            DwgAnswerKey.Record dwgRec = Assert.Single(DwgAnswerKey.Parse(dwgRouteBytes), r =>
                r.Type == "ARC_DIMENSION"
            );

            AssertSubclassMatchesDxfRoute(
                dxfRec,
                dwgRec,
                "AcDbDimension",
                2,
                3,
                10,
                20,
                30,
                11,
                21,
                31,
                1,
                70,
                71,
                72,
                41,
                53,
                51,
                210,
                220,
                230
            );
            AssertSubclassMatchesDxfRoute(
                dxfRec,
                dwgRec,
                "AcDbArcDimension",
                13,
                23,
                33,
                14,
                24,
                34,
                15,
                25,
                35,
                70,
                40,
                41,
                71,
                16,
                26,
                36,
                17,
                27,
                37
            );

            bool r2007Plus = version != "AC1015" && version != "AC1018";
            if (r2007Plus)
            {
                AssertSubclassMatchesDxfRoute(dxfRec, dwgRec, "AcDbDimension", 73, 74, 75);
            }

            // AutoCAD 2021 writes group 70 as 165 (128 | 32 | 5) in every version AC1015-AC1032.
            Assert.Equal(165, GroupInt(SubclassGroups(dwgRec, "AcDbDimension"), 70));

            using (var ms = new MemoryStream(dwgBytes, false))
            {
                DxfDatabase after = DwgReader.Open(ms);
                DxfArcDimension read = Assert.Single(after.ModelSpace.OfType<DxfArcDimension>());
                AssertPointEqual(arcDim.CenterPoint, read.CenterPoint);
                AssertPointEqual(arcDim.XLine1Point, read.XLine1Point);
                AssertPointEqual(arcDim.XLine2Point, read.XLine2Point);
                AssertPointEqual(arcDim.ArcPoint, read.ArcPoint);
                AssertPointEqual(arcDim.TextPosition, read.TextPosition);
                AssertVectorEqual(arcDim.Normal, read.Normal);
                Assert.False(read.UsingDefaultTextPosition);
                Assert.Equal("Arc\nLength <> mm", read.DimensionText);
                Assert.Equal(0.25, read.TextRotation, 6);
                Assert.Equal(0.15, read.HorizontalRotation, 6);
                Assert.Equal(DxfAttachmentPoint.TopCenter, read.TextAttachment);
                Assert.Equal(DxfLineSpacingStyle.Exactly, read.TextLineSpacingStyle);
                Assert.Equal(1.25, read.TextLineSpacingFactor, 6);
                Assert.True(read.IsPartial);
                Assert.Equal(0.2, read.ArcStartParam, 6);
                Assert.Equal(1.4, read.ArcEndParam, 6);
                Assert.True(read.HasLeader);
                AssertPointEqual(arcDim.Leader1Point, read.Leader1Point);
                AssertPointEqual(arcDim.Leader2Point, read.Leader2Point);
                Assert.Equal("ArcStyle", read.DimensionStyle.Name);
                Assert.Equal(4.25, read.Dimasz, 6);
                Assert.Equal(r2007Plus, read.FlipFirstArrow);
                Assert.Equal(r2007Plus, read.FlipSecondArrow);
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void ArcDimensionInUserBlockAndPaperSpace_SynthesizesClassAndPreservesHandles(string version)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "ArcHolder" };
            db.BlockTable.Add(block);

            var pic1 = new DxfBlockTableRecord { Name = "*D" };
            var pic2 = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(pic1);
            db.BlockTable.Add(pic2);

            var inBlock = new DxfArcDimension(
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(40, 0, 0),
                new GeoPoint3(0, 40, 0),
                new GeoPoint3(35, 35, 0),
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = pic1,
            };
            block.AppendEntity(inBlock);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 200, 0), block));

            var inPaper = new DxfArcDimension(
                new GeoPoint3(10, 10, 0),
                new GeoPoint3(30, 10, 0),
                new GeoPoint3(10, 30, 0),
                new GeoPoint3(28, 28, 0),
                "Paper <>",
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = pic2,
            };
            db.PaperSpace.AppendEntity(inPaper);

            byte[] dwg = WriteDwgAndVerifyStreamingMatchesText(db, version);
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));

            DwgAnswerKey.Record cls = Assert.Single(records, r =>
                r.Type == "CLASS" && r.Groups.Exists(g => g.Key == 1 && g.Value.Trim() == "ARC_DIMENSION")
            );
            Assert.Contains(cls.Groups, g => g.Key == 2 && g.Value.Trim() == "AcDbArcDimension");
            Assert.Contains(cls.Groups, g => g.Key == 3 && g.Value.Trim() == "ObjectDBX Classes");
            Assert.Contains(cls.Groups, g => g.Key == 90 && g.Value.Trim() == "1025");
            Assert.Contains(cls.Groups, g => g.Key == 281 && g.Value.Trim() == "1");

            if (version != "AC1015")
            {
                Assert.Contains(cls.Groups, g => g.Key == 91 && g.Value.Trim() == "2");
            }

            using (var ms = new MemoryStream(dwg, false))
            {
                DxfDatabase after = DwgReader.Open(ms);
                DxfArcDimension blkDim = Assert.Single(after.BlockTable["ArcHolder"].OfType<DxfArcDimension>());
                AssertPointEqual(new GeoPoint3(40, 0, 0), blkDim.XLine1Point);

                DxfArcDimension psDim = Assert.Single(after.PaperSpace.OfType<DxfArcDimension>());
                Assert.Equal("Paper <>", psDim.DimensionText);
                AssertPointEqual(new GeoPoint3(10, 10, 0), psDim.CenterPoint);
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1032")]
        public void PlainLinearDimension_RoundTripsCaretEscapedTextThroughDwg(string version)
        {
            var db = new DxfDatabase("AC1032");
            var dimBlock = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(dimBlock);
            dimBlock.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));

            var linear = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(50, 20, 0),
                "A^2\nB <>",
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = dimBlock,
            };
            db.ModelSpace.AppendEntity(linear);

            byte[] dxfRouteBytes = SaveDxfBytes(db, version);
            byte[] dwgBytes = WriteDwgAndVerifyStreamingMatchesText(db, version);
            byte[] dwgRouteBytes = DwgReader.ToDxf(dwgBytes);

            DwgAnswerKey.Record dxfRec = Assert.Single(DwgAnswerKey.Parse(dxfRouteBytes), r => r.Type == "DIMENSION");
            DwgAnswerKey.Record dwgRec = Assert.Single(DwgAnswerKey.Parse(dwgRouteBytes), r => r.Type == "DIMENSION");
            AssertSubclassMatchesDxfRoute(dxfRec, dwgRec, "AcDbDimension", 1);

            using (var ms = new MemoryStream(dwgBytes, false))
            {
                DxfDatabase after = DwgReader.Open(ms);
                DxfRotatedDimension read = Assert.Single(after.ModelSpace.OfType<DxfRotatedDimension>());
                Assert.Equal("A^2\nB <>", read.DimensionText);
            }
        }
    }
}
