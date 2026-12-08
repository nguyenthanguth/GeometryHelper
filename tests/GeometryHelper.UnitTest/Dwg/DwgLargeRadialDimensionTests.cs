using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Reading and writing <c>LARGE_RADIAL_DIMENSION</c> (<see cref="DxfRadialDimensionLarge"/>) across every DWG version
    /// AutoCAD 2021 saves (<c>AC1015</c>–<c>AC1032</c>): round-trip parity with the DXF route, multi-line caret text,
    /// non-zero and zero jog angles, tilted normals, AutoCAD 2021 DWG readback, and automatic <c>CLASSES</c> synthesis.
    /// </summary>
    public class DwgLargeRadialDimensionTests
    {
        [Theory]
        [InlineData("jogdim_AC1015", false)]
        [InlineData("jogdim_AC1032", true)]
        public void AutoCadLargeRadialDimensionDwg_ReadsEveryVariantAndGroupMatchingAutoCad2021(
            string fixture,
            bool r2010Plus
        )
        {
            byte[] dwg = DwgAnswerKey.Dwg(fixture);
            byte[] dxfBytes = DwgReader.ToDxf(dwg);

            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(dxfBytes);
            DwgAnswerKey.Record cls = Assert.Single(records, r =>
                r.Type == "CLASS" && r.Groups.Exists(g => g.Key == 1 && g.Value.Trim() == "LARGE_RADIAL_DIMENSION")
            );
            Assert.Contains(cls.Groups, g => g.Key == 2 && g.Value.Trim() == "AcDbRadialDimensionLarge");
            Assert.Contains(cls.Groups, g => g.Key == 281 && g.Value.Trim() == "1");

            List<DwgAnswerKey.Record> jogRecords = records.FindAll(r => r.Type == "LARGE_RADIAL_DIMENSION");
            Assert.Equal(2, jogRecords.Count);

            foreach (DwgAnswerKey.Record rec in jogRecords)
            {
                List<KeyValuePair<int, string>> dim = DwgArcDimensionTests.SubclassGroups(rec, "AcDbDimension");
                Assert.Equal(169, DwgArcDimensionTests.GroupInt(dim, 70));
                Assert.Equal(r2010Plus, dim.Exists(g => g.Key == 280));
                Assert.Equal(r2010Plus, dim.Exists(g => g.Key == 73));
            }

            using (var ms = new MemoryStream(dwg, false))
            {
                DxfDatabase db = DwgReader.Open(ms);
                DxfRadialDimensionLarge[] dims = db.ModelSpace.OfType<DxfRadialDimensionLarge>().ToArray();
                Assert.Equal(2, dims.Length);

                // #0: circle at (400, 0, 0), radius 100
                DwgArcDimensionTests.AssertPointEqual(new GeoPoint3(400, 0, 0), dims[0].Center);
                DwgArcDimensionTests.AssertPointEqual(new GeoPoint3(380, 20, 0), dims[0].OverrideCenter);
                Assert.Equal(100.0, dims[0].Measurement, 6);
                Assert.Equal(string.Empty, dims[0].DimensionText);
                Assert.Equal(0.0, dims[0].JogAngle, 6);

                // #1: circle at (800, 0, 0), radius 80, custom text
                DwgArcDimensionTests.AssertPointEqual(new GeoPoint3(800, 0, 0), dims[1].Center);
                DwgArcDimensionTests.AssertPointEqual(new GeoPoint3(780, 10, 0), dims[1].OverrideCenter);
                Assert.Equal(80.0, dims[1].Measurement, 6);
                Assert.Equal("Jog<>", dims[1].DimensionText);
                Assert.Equal(0.0, dims[1].JogAngle, 6);
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void LargeRadialDimension_RoundTripsThroughEveryDwgVersion_MatchingDxfRouteAndCarets(string version)
        {
            var db = new DxfDatabase("AC1032");
            var customStyle = new DxfDimStyleTableRecord { Name = "JogStyle", Dimtxt = 3.5 };
            db.DimStyleTable.Add(customStyle);

            var block1 = new DxfBlockTableRecord { Name = "*D" };
            var block2 = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block1);
            db.BlockTable.Add(block2);
            block1.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            block2.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));

            var normal = new GeoVector3(0.0, 0.6, 0.8);
            var jogNonZero = new DxfRadialDimensionLarge(
                new GeoPoint3(450, 50, 10),
                new GeoPoint3(529, 62.7, 19.525),
                new GeoPoint3(480, 50, 10),
                new GeoPoint3(501, 55.8, 14.35),
                0.65,
                "Jog\nR <> mm",
                customStyle
            )
            {
                DimBlock = block1,
                Normal = normal,
                TextPosition = new GeoPoint3(495, 54, 13),
                TextRotation = 0.35,
                HorizontalRotation = 0.2,
                TextAttachment = DxfAttachmentPoint.TopCenter,
                TextLineSpacingStyle = DxfLineSpacingStyle.Exactly,
                TextLineSpacingFactor = 1.25,
                Dimasz = 4.25,
            };
            jogNonZero.FlipFirstArrow = true;
            jogNonZero.FlipSecondArrow = true;
            db.ModelSpace.AppendEntity(jogNonZero);

            var jogZero = new DxfRadialDimensionLarge(
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(150, 0, 0),
                new GeoPoint3(120, 0, 0),
                new GeoPoint3(135, 5, 0),
                0.0,
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = block2,
            };
            db.ModelSpace.AppendEntity(jogZero);

            byte[] dxfRouteBytes = DwgArcDimensionTests.SaveDxfBytes(db, version);
            byte[] dwgBytes = DwgArcDimensionTests.WriteDwgAndVerifyStreamingMatchesText(db, version);
            byte[] dwgRouteBytes = DwgReader.ToDxf(dwgBytes);

            List<DwgAnswerKey.Record> dxfRecs = DwgAnswerKey
                .Parse(dxfRouteBytes)
                .FindAll(r => r.Type == "LARGE_RADIAL_DIMENSION");
            List<DwgAnswerKey.Record> dwgRecs = DwgAnswerKey
                .Parse(dwgRouteBytes)
                .FindAll(r => r.Type == "LARGE_RADIAL_DIMENSION");
            Assert.Equal(2, dxfRecs.Count);
            Assert.Equal(2, dwgRecs.Count);

            bool r2007Plus = version != "AC1015" && version != "AC1018";

            for (int i = 0; i < 2; i++)
            {
                if (i == 0)
                {
                    DwgArcDimensionTests.AssertSubclassMatchesDxfRoute(
                        dxfRecs[i],
                        dwgRecs[i],
                        "AcDbDimension",
                        11,
                        21,
                        31,
                        71
                    );
                }
                else
                {
                    List<KeyValuePair<int, string>> dim = DwgArcDimensionTests.SubclassGroups(
                        dwgRecs[i],
                        "AcDbDimension"
                    );
                    Assert.Equal(0.0, DwgArcDimensionTests.GroupDouble(dim, 11), 6);
                    Assert.Equal(0.0, DwgArcDimensionTests.GroupDouble(dim, 21), 6);
                    Assert.Equal(0.0, DwgArcDimensionTests.GroupDouble(dim, 31), 6);
                    Assert.Equal(5, DwgArcDimensionTests.GroupInt(dim, 71));
                }

                DwgArcDimensionTests.AssertSubclassMatchesDxfRoute(
                    dxfRecs[i],
                    dwgRecs[i],
                    "AcDbDimension",
                    2,
                    3,
                    10,
                    20,
                    30,
                    70,
                    1,
                    72,
                    41,
                    53,
                    51,
                    210,
                    220,
                    230
                );
                DwgArcDimensionTests.AssertSubclassMatchesDxfRoute(
                    dxfRecs[i],
                    dwgRecs[i],
                    "AcDbRadialDimensionLarge",
                    13,
                    23,
                    33,
                    14,
                    24,
                    34,
                    15,
                    25,
                    35,
                    40
                );

                if (r2007Plus)
                {
                    if (i == 0)
                    {
                        DwgArcDimensionTests.AssertSubclassMatchesDxfRoute(
                            dxfRecs[i],
                            dwgRecs[i],
                            "AcDbDimension",
                            73,
                            74,
                            75
                        );
                    }
                    else
                    {
                        List<KeyValuePair<int, string>> dim = DwgArcDimensionTests.SubclassGroups(
                            dwgRecs[i],
                            "AcDbDimension"
                        );
                        Assert.Equal(0, DwgArcDimensionTests.GroupInt(dim, 73));
                        Assert.Equal(0, DwgArcDimensionTests.GroupInt(dim, 74));
                        Assert.Equal(0, DwgArcDimensionTests.GroupInt(dim, 75));
                    }
                }
            }

            using (var ms = new MemoryStream(dwgBytes, false))
            {
                DxfDatabase after = DwgReader.Open(ms);
                DxfRadialDimensionLarge[] read = after.ModelSpace.OfType<DxfRadialDimensionLarge>().ToArray();
                Assert.Equal(2, read.Length);

                DwgArcDimensionTests.AssertPointEqual(jogNonZero.Center, read[0].Center);
                DwgArcDimensionTests.AssertPointEqual(jogNonZero.ChordPoint, read[0].ChordPoint);
                DwgArcDimensionTests.AssertPointEqual(jogNonZero.OverrideCenter, read[0].OverrideCenter);
                DwgArcDimensionTests.AssertPointEqual(jogNonZero.JogPoint, read[0].JogPoint);
                DwgArcDimensionTests.AssertPointEqual(jogNonZero.TextPosition, read[0].TextPosition);
                DwgArcDimensionTests.AssertVectorEqual(jogNonZero.Normal, read[0].Normal);
                Assert.False(read[0].UsingDefaultTextPosition);
                Assert.Equal("Jog\nR <> mm", read[0].DimensionText);
                Assert.Equal(0.65, read[0].JogAngle, 6);
                Assert.Equal(0.35, read[0].TextRotation, 6);
                Assert.Equal(0.2, read[0].HorizontalRotation, 6);
                Assert.Equal(DxfAttachmentPoint.TopCenter, read[0].TextAttachment);
                Assert.Equal(DxfLineSpacingStyle.Exactly, read[0].TextLineSpacingStyle);
                Assert.Equal(1.25, read[0].TextLineSpacingFactor, 6);
                Assert.Equal("JogStyle", read[0].DimensionStyle.Name);
                Assert.Equal(4.25, read[0].Dimasz, 6);
                Assert.Equal(r2007Plus, read[0].FlipFirstArrow);
                Assert.Equal(r2007Plus, read[0].FlipSecondArrow);

                DwgArcDimensionTests.AssertPointEqual(jogZero.Center, read[1].Center);
                DwgArcDimensionTests.AssertPointEqual(jogZero.ChordPoint, read[1].ChordPoint);
                DwgArcDimensionTests.AssertPointEqual(jogZero.OverrideCenter, read[1].OverrideCenter);
                DwgArcDimensionTests.AssertPointEqual(jogZero.JogPoint, read[1].JogPoint);
                Assert.True(read[1].UsingDefaultTextPosition);
                Assert.Equal(0.0, read[1].JogAngle, 6);
                Assert.Equal(string.Empty, read[1].DimensionText);
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void LargeRadialDimensionInUserBlockAndPaperSpace_SynthesizesClassAndPreservesHandles(string version)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "JogHolder" };
            db.BlockTable.Add(block);

            var pic1 = new DxfBlockTableRecord { Name = "*D" };
            var pic2 = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(pic1);
            db.BlockTable.Add(pic2);

            var inBlock = new DxfRadialDimensionLarge(
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(50, 0, 0),
                new GeoPoint3(20, 0, 0),
                new GeoPoint3(35, 5, 0),
                0.7853981633974483,
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = pic1,
            };
            block.AppendEntity(inBlock);
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 200, 0), block));

            var inPaper = new DxfRadialDimensionLarge(
                new GeoPoint3(10, 10, 0),
                new GeoPoint3(40, 10, 0),
                new GeoPoint3(22, 10, 0),
                new GeoPoint3(30, 14, 0),
                0.5,
                "Paper R <>",
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = pic2,
            };
            db.PaperSpace.AppendEntity(inPaper);

            byte[] dwg = DwgArcDimensionTests.WriteDwgAndVerifyStreamingMatchesText(db, version);
            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));

            DwgAnswerKey.Record cls = Assert.Single(records, r =>
                r.Type == "CLASS" && r.Groups.Exists(g => g.Key == 1 && g.Value.Trim() == "LARGE_RADIAL_DIMENSION")
            );
            Assert.Contains(cls.Groups, g => g.Key == 2 && g.Value.Trim() == "AcDbRadialDimensionLarge");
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
                DxfRadialDimensionLarge blkDim = Assert.Single(
                    after.BlockTable["JogHolder"].OfType<DxfRadialDimensionLarge>()
                );
                DwgArcDimensionTests.AssertPointEqual(new GeoPoint3(50, 0, 0), blkDim.ChordPoint);
                Assert.Equal(0.7853981633974483, blkDim.JogAngle, 6);

                DxfRadialDimensionLarge psDim = Assert.Single(after.PaperSpace.OfType<DxfRadialDimensionLarge>());
                Assert.Equal("Paper R <>", psDim.DimensionText);
                Assert.Equal(0.5, psDim.JogAngle, 6);
            }
        }
    }
}
