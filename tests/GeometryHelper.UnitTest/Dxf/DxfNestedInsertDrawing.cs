using System;
using System.IO;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing of blocks nested three deep for the tests of the extents of an INSERT: LEAF holds one of each shape the writer
    /// measures, MID inserts LEAF turned, mirrored and scaled unlike along x and y, and a MINSERT of it, TOP inserts MID and
    /// LEAF the same way, and model space inserts TOP and MID turned, mirrored, scaled unlike along x and y, once as a MINSERT
    /// and once with an attribute. It has no reference to a test library, so that the same file builds it in a probe that times
    /// an older build.
    /// </summary>
    internal static class DxfNestedInsertDrawing
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0.0);

        /// <summary>Makes the drawing, saves it and reads it again, so that every INSERT of it is one of a file.</summary>
        /// <param name="outer">How many INSERTs of TOP and MID model space holds besides the five of every kind.</param>
        internal static DxfDatabase Opened(int outer)
        {
            DxfDatabase db = Built(outer);

            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                stream.Position = 0;
                return DxfDatabase.Open(stream);
            }
        }

        private static DxfDatabase Built(int outer)
        {
            var db = new DxfDatabase("AC1032");
            var leaf = new DxfBlockTableRecord { Name = "LEAF" };
            db.BlockTable.Add(leaf);
            leaf.AppendEntity(new DxfLine(P(0, 0), P(10, 5)));
            leaf.AppendEntity(new DxfCircle(P(3, 2), new GeoVector3(0, 0, 1), 2.5));
            leaf.AppendEntity(new DxfArc(P(1, 1), 4.0, 0.3, 2.2));
            leaf.AppendEntity(
                new DxfEllipse(P(-6, 3), new GeoVector3(0, 0, 1), new GeoVector3(4, 1, 0), 0.5, 0.2, 4.0)
            );

            var bent = new DxfPolyline();
            bent.AddVertexAt(0, new GeoPoint2(0, -8), 0.0, 0.0, 0.0);
            bent.AddVertexAt(1, new GeoPoint2(6, -8), 0.7, 0.0, 0.0);
            bent.AddVertexAt(2, new GeoPoint2(6, -3), -0.4, 0.0, 0.0);
            leaf.AppendEntity(bent);

            leaf.AppendEntity(
                new DxfSpline(
                    2,
                    false,
                    false,
                    false,
                    new[] { P(0, 9), P(4, 14), P(9, 8) },
                    new[] { 0.0, 0.0, 0.0, 1.0, 1.0, 1.0 },
                    null,
                    1E-7,
                    1E-7
                )
            );
            leaf.AppendEntity(new DxfDBPoint(P(2, 2)));
            leaf.AppendEntity(
                new DxfDBText
                {
                    TextString = "LEAF",
                    Position = P(0, -12),
                    Height = 2.0,
                }
            );
            leaf.AppendEntity(new DxfAttributeDefinition(P(1, -2), "A", "TAG", "Tag", null));

            var mid = new DxfBlockTableRecord { Name = "MID" };
            db.BlockTable.Add(mid);
            mid.AppendEntity(new DxfLine(P(-5, -5), P(20, 30)));

            for (int i = 0; i < 4; i++)
            {
                mid.AppendEntity(Placed(new DxfBlockReference(P(i * 12, (i % 3) * 7), leaf), i * 0.37, i));
            }

            mid.AppendEntity(new DxfMInsertBlock(P(0, 50), leaf, 3, 2, 14.0, 9.0));

            var top = new DxfBlockTableRecord { Name = "TOP" };
            db.BlockTable.Add(top);
            top.AppendEntity(new DxfCircle(P(0, 0), new GeoVector3(0, 0, 1), 40.0));

            for (int i = 0; i < 3; i++)
            {
                top.AppendEntity(Placed(new DxfBlockReference(P(i * 90, 20), mid), i * 0.21 + 0.1, i + 1));
            }

            top.AppendEntity(Placed(new DxfBlockReference(P(-70, 15), leaf), 0.9, 2));

            db.ModelSpace.AppendEntity(new DxfBlockReference(P(0, 0), top));
            db.ModelSpace.AppendEntity(Scaled(new DxfBlockReference(P(500, 0), top), 0.7, 2.0, 2.0));
            db.ModelSpace.AppendEntity(Scaled(new DxfBlockReference(P(1000, 0), top), 0.0, -1.0, 1.0));
            db.ModelSpace.AppendEntity(Scaled(new DxfBlockReference(P(1500, 0), top), 0.4, 1.5, 0.6));
            db.ModelSpace.AppendEntity(Scaled(new DxfBlockReference(P(2000, 0), mid), 1.1, -0.8, 1.3));
            db.ModelSpace.AppendEntity(new DxfMInsertBlock(P(2500, 0), top, 2, 2, 600.0, 500.0));

            var tagged = new DxfBlockReference(P(3000, 0), top);
            db.ModelSpace.AppendEntity(tagged);
            tagged.AttributeCollection.AppendAttribute(new DxfAttributeReference(P(3000, -10), "v1", "TAG", null));

            for (int i = 0; i < outer; i++)
            {
                DxfBlockTableRecord block = i % 2 == 0 ? top : mid;
                db.ModelSpace.AppendEntity(Placed(new DxfBlockReference(P(4000 + i * 300, i * 3), block), i * 0.13, i));
            }

            return db;
        }

        /// <summary>Turns an INSERT and scales it by a little more along y than x, and by a mirror along x for every third.</summary>
        private static DxfBlockReference Placed(DxfBlockReference insert, double turn, int i)
        {
            insert.Rotation = turn;
            insert.ScaleFactors = new GeoVector3(i % 3 == 1 ? -1.2 : 1.5, 0.8 + 0.1 * i, 1.0);
            return insert;
        }

        private static DxfBlockReference Scaled(DxfBlockReference insert, double turn, double x, double y)
        {
            insert.Rotation = turn;
            insert.ScaleFactors = new GeoVector3(x, y, 1.0);
            return insert;
        }
    }
}
