using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing of R2018 brought into an earlier one by <see cref="DxfDatabase.Insert(GeoTransform3, DxfDatabase, bool)"/>,
    /// the other <c>Insert</c> and <see cref="DxfDatabase.WblockCloneObjects"/>: each record in the form of the version that
    /// holds it, as AutoCAD 2021 opens it. Copied as it stood, a HATCH of a spline edge kept its fit count (97), and AutoCAD
    /// discarded the whole drawing ("expected group code 92").
    /// </summary>
    public class DxfInsertOlderVersionTests
    {
        public static IEnumerable<object[]> Versions() =>
            from version in new[] { "AC1015", "AC1018", "AC1021", "AC1024" }
            from way in new[] { "insert", "block", "clone" }
            select new object[] { version, way };

        private static DxfDatabase Source()
        {
            var db = new DxfDatabase("AC1032");
            var hatch = new DxfHatch();
            var spline = new GeoSpline3(
                3,
                new[]
                {
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 20, 0),
                    new GeoPoint3(20, 20, 0),
                    new GeoPoint3(30, 0, 0),
                },
                new[] { 0.0, 0, 0, 0, 1, 1, 1, 1 }
            );
            hatch.AppendLoop(
                new DxfHatchLoop(
                    DxfHatchLoopTypes.External,
                    new object[] { spline, new GeoLine3(new GeoPoint3(30, 0, 0), new GeoPoint3(0, 0, 0)) }
                )
            );
            db.ModelSpace.AppendEntity(hatch);

            // The same hatch in a block an INSERT of another block brings, as a dynamic block's anonymous copy holds one.
            var inner = new DxfBlockTableRecord { Name = "INNER" };
            db.BlockTable.Add(inner);
            inner.AppendEntity((DxfEntity)hatch.Clone());

            var block = new DxfBlockTableRecord { Name = "PART" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), inner));
            block.AppendEntity(
                new DxfAttributeDefinition
                {
                    Position = new GeoPoint3(1, 2, 0),
                    Height = 2.5,
                    Tag = "POS",
                    Prompt = "Position",
                    TextString = "1",
                    LockPositionInBlock = true,
                }
            );
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(100, 0, 0), block));
            return db;
        }

        private static DxfDatabase Brought(DxfDatabase source, string version, string way)
        {
            var target = new DxfDatabase(version);

            switch (way)
            {
                case "insert":
                    target.Insert(GeoTransform3.Identity, source, true);
                    break;
                case "block":
                    target.Insert("GIVEN", source, true);
                    break;
                default:
                    source.WblockCloneObjects(source.ModelSpace.ToList(), target.ModelSpace);
                    break;
            }

            return target;
        }

        private static List<DxfEntity> Held(DxfDatabase db, string way) =>
            way == "block" ? db.BlockTable["GIVEN"].ToList() : db.ModelSpace.ToList();

        // The groups 97 of a HATCH record: the count of its loop's source objects, and before R2010 that alone.
        private static int FitAndSourceCounts(string record) =>
            record.Replace("\r\n", "\n").Split('\n').Where((line, i) => i % 2 == 0).Count(c => c.Trim() == "97");

        [Theory]
        [MemberData(nameof(Versions))]
        public void TheFitCountOfASplineEdge_StandsFromR2010Alone(string version, string way)
        {
            DxfDatabase source = Source();
            string before = source.ToText();

            DxfDatabase target = Brought(source, version, way);

            DxfHatch hatch = Held(target, way).OfType<DxfHatch>().Single();
            string record = Records(target.ToText()).Single(r => HandleOf(r) == hatch.Handle);
            Assert.Equal(version == "AC1024" ? 2 : 1, FitAndSourceCounts(record));
            Assert.Equal(before, source.ToText());

            DxfHatch nested = target.BlockTable["INNER"].OfType<DxfHatch>().Single();
            string held = Records(target.ToText()).Single(r => HandleOf(r) == nested.Handle);
            Assert.Equal(version == "AC1024" ? 2 : 1, FitAndSourceCounts(held));

            DxfDatabase again = DxfDatabase.Parse(target.ToText());
            Assert.Single(Held(again, way).OfType<DxfHatch>());
        }

        [Theory]
        [MemberData(nameof(Versions))]
        public void TheLockOfAnAttributeDefinition_IsKeptAsTheVersionKeepsIt(string version, string way)
        {
            DxfDatabase target = Brought(Source(), version, way);

            DxfAttributeDefinition definition = target.BlockTable["PART"].OfType<DxfAttributeDefinition>().Single();
            Assert.True(definition.LockPositionInBlock);
            string record = Records(target.ToText()).Single(r => HandleOf(r) == definition.Handle);
            // Before R2007 there is no group for the lock: AutoCAD keeps it in the extended data of AcDbAttr.
            Assert.Equal(
                version == "AC1015" || version == "AC1018",
                record.Replace("\r\n", "\n").Contains("1001\nAcDbAttr\n")
            );
        }

        [Fact]
        public void ADrawingCopiedOneEntityAtATime_IsReadAgainAfterAChange()
        {
            DxfDatabase source = Source();
            var target = new DxfDatabase("AC1021");
            DxfHatch hatch = source.ModelSpace.OfType<DxfHatch>().Single();
            source.WblockCloneObjects(new DxfEntity[] { hatch }, target.ModelSpace);

            source.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 0, 0)));
            DxfLine line = source.ModelSpace.OfType<DxfLine>().Single();
            var copy = (DxfLine)source.WblockCloneObjects(new DxfEntity[] { line }, target.ModelSpace).Single();

            Assert.Equal(5.0, copy.EndPoint.X, 6);
            Assert.Equal(2, target.ModelSpace.Count());
        }

        [Fact]
        public void AnEntityOfNoDrawingAmongThem_IsRefusedAsBefore()
        {
            DxfDatabase source = Source();
            var target = new DxfDatabase("AC1021");
            string before = target.ToText();

            Assert.Throws<ArgumentException>(() =>
                source.WblockCloneObjects(
                    new DxfEntity[] { source.ModelSpace.First(), new DxfLine() },
                    target.ModelSpace
                )
            );

            Assert.Equal(before, target.ToText());
        }
    }
}
