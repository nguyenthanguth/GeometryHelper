using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Two entities drawn by one block, as a file can hold them: one of them moved or turned is given a block of its own, and
    /// the other keeps its picture. A block an INSERT places too is the dimension's picture still, and moves with it.
    /// </summary>
    public class DxfSharedPictureTests
    {
        private static string Lines(DxfBlockTableRecord block) =>
            string.Join(
                "|",
                block
                    .OfType<DxfLine>()
                    .Select(line =>
                        $"{line.StartPoint.X:0.###},{line.StartPoint.Y:0.###} {line.EndPoint.X:0.###},{line.EndPoint.Y:0.###}"
                    )
            );

        // The drawing with the second entity of ENTITIES drawn by the block of the first, as its groups 2 and 343 say.
        private static DxfDatabase Sharing(
            DxfDatabase db,
            string second,
            string first,
            string secondRecord,
            string record
        )
        {
            var saved = new MemoryStream();
            db.Save(saved);
            string[] lines = Encoding.UTF8.GetString(saved.ToArray()).Replace("\r\n", "\n").Split('\n');
            bool entities = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                entities |= code == "2" && lines[i + 1] == "ENTITIES";

                if (entities && code == "2" && lines[i + 1] == second)
                {
                    lines[i + 1] = first;
                }
                else if (entities && code == "343" && lines[i + 1] == secondRecord)
                {
                    lines[i + 1] = record;
                }
            }

            return DxfDatabase.Open(new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\r\n", lines))));
        }

        private static DxfDatabase TwoDimensions()
        {
            var db = new DxfDatabase("AC1032");

            for (int i = 0; i < 2; i++)
            {
                var picture = new DxfBlockTableRecord { Name = "*D" };
                db.BlockTable.Add(picture);
                picture.AppendEntity(new DxfLine(new GeoPoint3(200 * i, 20, 0), new GeoPoint3(200 * i + 100, 20, 0)));
                db.ModelSpace.AppendEntity(
                    new DxfRotatedDimension
                    {
                        XLine1Point = new GeoPoint3(200 * i, 0, 0),
                        XLine2Point = new GeoPoint3(200 * i + 100, 0, 0),
                        DimLinePoint = new GeoPoint3(200 * i + 50, 20, 0),
                        DimBlock = picture,
                    }
                );
            }

            DxfDimension[] made = db.ModelSpace.OfType<DxfDimension>().ToArray();
            return Sharing(db, made[1].DimBlock.Name, made[0].DimBlock.Name, "-", "-");
        }

        [Fact]
        public void ADimensionMoved_TakesAPictureOfItsOwn_AndTheOtherKeepsIts()
        {
            DxfDatabase db = TwoDimensions();
            DxfDimension[] dimensions = db.ModelSpace.OfType<DxfDimension>().ToArray();
            Assert.Equal(dimensions[0].DimBlock.Name, dimensions[1].DimBlock.Name);
            string before = Lines(dimensions[0].DimBlock);

            dimensions[0].TransformBy(GeoTransform3.Translation(new GeoVector3(0, 500, 0)));

            Assert.NotEqual(dimensions[0].DimBlock.Name, dimensions[1].DimBlock.Name);
            Assert.Equal(before, Lines(dimensions[1].DimBlock));
            Assert.Equal("0,520 100,520", Lines(dimensions[0].DimBlock));

            // The other, alone now, moves its own.
            string name = dimensions[1].DimBlock.Name;
            dimensions[1].TransformBy(GeoTransform3.Translation(new GeoVector3(0, 100, 0)));
            Assert.Equal(name, dimensions[1].DimBlock.Name);
        }

        // Measured with AutoCAD 2021: a dimension moved (flag 32 of group 70 set) whose *D an INSERT places too has that
        // block drawn anew where it is, so that the INSERT shows the new picture.
        [Fact]
        public void ADimensionMovedWhoseBlockAnInsertPlaces_MovesTheBlockItself()
        {
            var db = new DxfDatabase("AC1032");
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 20, 0), new GeoPoint3(100, 20, 0)));
            var dimension = new DxfRotatedDimension
            {
                XLine1Point = new GeoPoint3(0, 0, 0),
                XLine2Point = new GeoPoint3(100, 0, 0),
                DimLinePoint = new GeoPoint3(50, 20, 0),
                DimBlock = picture,
            };
            db.ModelSpace.AppendEntity(dimension);
            var insert = new DxfBlockReference(new GeoPoint3(0, 200, 0), picture);
            db.ModelSpace.AppendEntity(insert);
            string name = dimension.DimBlock.Name;

            dimension.TransformBy(GeoTransform3.Translation(new GeoVector3(0, 500, 0)));

            Assert.Equal(name, dimension.DimBlock.Name);
            Assert.Equal(name, insert.Name);
            Assert.Equal("0,520 100,520", Lines(dimension.DimBlock));
        }

        [Fact]
        public void ATableTurned_TakesAPictureOfItsOwn_AndTheOtherKeepsIts()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfTable(new GeoPoint3(0, 0, 0), 3, 2, 10.0, 30.0));
            db.ModelSpace.AppendEntity(new DxfTable(new GeoPoint3(500, 0, 0), 3, 2, 10.0, 30.0));
            DxfTable[] made = db.ModelSpace.OfType<DxfTable>().ToArray();
            DxfDatabase read = Sharing(
                db,
                made[1].BlockTableRecord.Name,
                made[0].BlockTableRecord.Name,
                made[1].BlockTableRecord.Handle,
                made[0].BlockTableRecord.Handle
            );
            DxfTable[] tables = read.ModelSpace.OfType<DxfTable>().ToArray();
            Assert.Equal(tables[0].BlockTableRecord.Name, tables[1].BlockTableRecord.Name);
            string before = Lines(tables[0].BlockTableRecord);

            tables[0].TransformBy(GeoTransform3.RotationZ(System.Math.PI / 2));

            Assert.NotEqual(tables[0].BlockTableRecord.Name, tables[1].BlockTableRecord.Name);
            Assert.Equal(before, Lines(tables[1].BlockTableRecord));
            Assert.NotEqual(before, Lines(tables[0].BlockTableRecord));
            Assert.Equal(
                tables[0].BlockTableRecord.OfType<DxfLine>().Count(),
                tables[1].BlockTableRecord.OfType<DxfLine>().Count()
            );
        }

        [Fact]
        public void ATableMovedWithoutATurn_StillSharesThePicture()
        {
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfTable(new GeoPoint3(0, 0, 0), 3, 2, 10.0, 30.0));
            var first = db.ModelSpace.OfType<DxfTable>().Single();
            var second = (DxfTable)first.Clone();
            db.ModelSpace.AppendEntity(second);
            string name = first.BlockTableRecord.Name;
            Assert.Equal(name, second.BlockTableRecord.Name);
            string before = Lines(first.BlockTableRecord);

            second.TransformBy(GeoTransform3.Translation(new GeoVector3(0, 600, 0)));

            Assert.Equal(name, second.BlockTableRecord.Name);
            Assert.Equal(before, Lines(first.BlockTableRecord));
        }
    }
}
