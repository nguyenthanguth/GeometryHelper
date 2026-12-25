using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The box of an INSERT of a block that holds a 3DSOLID or a REGION, as AutoCAD 2021 gives it (accoreconsole, ZOOM Extents and
    /// $EXTMIN, $EXTMAX): the box of the body's faces where the INSERT puts them, uneven or mirrored too. It threw.
    /// </summary>
    public class DxfInsertBodyExtentsTests
    {
        // A region of 10 by 20 from (0, 0) to (10, 20), a body of ACIS data as a 3DSOLID is; its box in x and y is that of a
        // box of 30 high measured in AutoCAD.
        private static DxfEntity Region(DxfDatabase db)
        {
            var corners = new[]
            {
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(10, 20, 0),
                new GeoPoint3(0, 20, 0),
            };
            var sides = Enumerable
                .Range(0, 4)
                .Select(i => (DxfCurve)new DxfLine(corners[i], corners[(i + 1) % 4]))
                .ToList();
            return DxfUnknownEntity.CreateRegion(DxfRegionShape.Create(sides, null, Tolerance.Default), db);
        }

        private static DxfBlockReference Placed(double sx, double sy, bool nested)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "S" };
            db.BlockTable.Add(block);
            block.AppendEntity(Region(db));

            if (nested)
            {
                var outer = new DxfBlockTableRecord { Name = "T" };
                db.BlockTable.Add(outer);
                outer.AppendEntity(
                    new DxfBlockReference(new GeoPoint3(10, 0, 0), block) { Rotation = 15 * System.Math.PI / 180 }
                );
                block = outer;
            }

            var insert = new DxfBlockReference(nested ? new GeoPoint3(100, 50, 0) : new GeoPoint3(100, 0, 0), block)
            {
                ScaleFactors = new GeoVector3(sx, sy, 1),
                Rotation = (nested ? 40 : 30) * System.Math.PI / 180,
            };
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        [Theory]
        [InlineData(1, 1, false, 90, 0, 108.660254, 22.320508)]
        [InlineData(1, 3, false, 70, 0, 108.660254, 56.961524)]
        [InlineData(2, 1, true, 94.972510, 62.855752, 128.456074, 85.400339)]
        public void TheBoxIsThatOfAutoCad(
            double sx,
            double sy,
            bool nested,
            double minX,
            double minY,
            double maxX,
            double maxY
        )
        {
            GeoAabb3 box = Placed(sx, sy, nested).GeometricExtents;

            Assert.Equal(minX, box.Min.X, 5);
            Assert.Equal(minY, box.Min.Y, 5);
            Assert.Equal(maxX, box.Max.X, 5);
            Assert.Equal(maxY, box.Max.Y, 5);
            Assert.Equal(0, box.Min.Z, 6);
            Assert.Equal(0, box.Max.Z, 6);
        }

        [Fact]
        public void ABodyAndALine_GiveTheBoxOfBoth_AndFollowAChange()
        {
            DxfBlockReference insert = Placed(1, 1, false);
            DxfBlockTableRecord block = insert.BlockTableRecord;
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(-50, 0, 0)));

            GeoAabb3 box = insert.GeometricExtents;

            Assert.Equal(100 - 50 * System.Math.Cos(System.Math.PI / 6), box.Min.X, 5);
            Assert.Equal(108.660254, box.Max.X, 5);

            block.OfType<DxfUnknownEntity>().Single().Erase();
            Assert.Equal(100, insert.GeometricExtents.Max.X, 5);
        }

        // Block B0 holds a region and a line, each block after it two INSERTs of the one before: 2^levels regions.
        private static DxfBlockReference Nest(DxfDatabase db, int levels)
        {
            var block = new DxfBlockTableRecord { Name = "B0" };
            db.BlockTable.Add(block);
            block.AppendEntity(Region(db));

            for (int i = 1; i <= levels; i++)
            {
                var outer = new DxfBlockTableRecord { Name = "B" + i };
                db.BlockTable.Add(outer);
                outer.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
                outer.AppendEntity(new DxfBlockReference(new GeoPoint3(30, 0, 0), block));
                block = outer;
            }

            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);
            return insert;
        }

        [Fact]
        public void ADeepNestUnderTheBound_HasTheBoxOfAllItsBodies()
        {
            GeoAabb3 box = Nest(new DxfDatabase("AC1032"), 8).GeometricExtents;

            Assert.Equal(0, box.Min.X, 5);
            Assert.Equal(250, box.Max.X, 5);
        }

        [Fact]
        public void ANestPastTheBoundOfPlacedEntities_HasNoExtents_AndIsAnsweredAtOnce()
        {
            // 2^22 regions, past the 2 000 000 of DxfReadOptions.MaxPlacedEntities: the INSERT places nothing.
            var db = new DxfDatabase("AC1032");
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(500, 0, 0), new GeoPoint3(600, 10, 0)));
            DxfBlockReference insert = Nest(db, 22);
            var watch = System.Diagnostics.Stopwatch.StartNew();

            Assert.Throws<System.InvalidOperationException>(() => insert.GeometricExtents);
            db.UpdateExt(true);

            Assert.Equal(500, db.Extmin.X, 5);
            Assert.Equal(600, db.Extmax.X, 5);
            Assert.InRange(watch.Elapsed.TotalSeconds, 0.0, 60.0);
        }

        [Fact]
        public void AMInsert_GivesTheBoxOfItsFirstCell_ScaledUnevenlyToo_AndTheDrawingThatOfEveryCell()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "S" };
            db.BlockTable.Add(block);
            block.AppendEntity(Region(db));
            var grid = new DxfMInsertBlock(new GeoPoint3(100, 0, 0), block, 3, 2, 50, 90)
            {
                ScaleFactors = new GeoVector3(1, 3, 1),
                Rotation = System.Math.PI / 6,
            };
            db.ModelSpace.AppendEntity(grid);

            GeoAabb3 first = grid.GeometricExtents;
            db.UpdateExt(true);

            // AutoCAD 2021: GeometricExtents of the MINSERT, then $EXTMIN and $EXTMAX after ZOOM Extents.
            Assert.Equal(70.0, first.Min.X, 5);
            Assert.Equal(0.0, first.Min.Y, 5);
            Assert.Equal(108.660254, first.Max.X, 5);
            Assert.Equal(56.961524, first.Max.Y, 5);
            Assert.Equal(25.0, db.Extmin.X, 5);
            Assert.Equal(0.0, db.Extmin.Y, 5);
            Assert.Equal(195.262794, db.Extmax.X, 5);
            Assert.Equal(184.903811, db.Extmax.Y, 5);
        }
    }
}
