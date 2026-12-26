using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A scale whose base depends on its parameter and holds an offset (1011). The values expected are those AutoCAD 2021
    /// gave for the same blocks, a circle at (50, 40) of radius 10 scaled by D: it scaled about the parameter's base point.
    /// </summary>
    public class DxfDynamicBlockScaleBaseTests
    {
        private static DxfDatabase Block(bool moved, double offsetX, double offsetY, bool rotate = false)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "Scaled" };
            db.BlockTable.Add(block);
            var circle = new DxfCircle(new GeoPoint3(50, 40, 0), GeoVector3.ZAxis, 10);
            block.AppendEntity(circle);

            if (rotate)
            {
                DxfBlockRotationParameter angle = block.AddRotationParameter("D", null, new GeoPoint3(20, 5, 0), 30, 0);
                block.AddRotateAction(angle, new DxfEntity[] { circle });
            }
            else
            {
                DxfBlockLinearParameter d = block.AddLinearParameter(
                    "D",
                    null,
                    new GeoPoint3(20, 5, 0),
                    new GeoPoint3(120, 5, 0),
                    -20,
                    null
                );

                if (moved)
                {
                    DxfBlockLinearParameter w = block.AddLinearParameter(
                        "W",
                        null,
                        new GeoPoint3(0, -30, 0),
                        new GeoPoint3(100, -30, 0),
                        -20,
                        null
                    );
                    block.AddMoveAction(w, new DxfEntity[] { circle }, new IDxfBlockParameter[] { d });
                }

                block.AddScaleAction(d, new DxfEntity[] { circle });
            }

            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            return Offset(db, offsetX, offsetY);
        }

        // The offset of the action's base, which the library itself writes as nought.
        private static DxfDatabase Offset(DxfDatabase db, double x, double y)
        {
            string[] lines = db.ToText().Replace("\r\n", "\n").Split('\n');
            bool action = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    action = lines[i + 1].Trim() == "BLOCKSCALEACTION" || lines[i + 1].Trim() == "BLOCKROTATEACTION";
                }
                else if (action && code == "1011")
                {
                    lines[i + 1] = x.ToString("R", CultureInfo.InvariantCulture);
                }
                else if (action && code == "1021")
                {
                    lines[i + 1] = y.ToString("R", CultureInfo.InvariantCulture);
                }
            }

            return DxfDatabase.Parse(string.Join("\r\n", lines));
        }

        private static DxfBlockReference Set(DxfDatabase db, params (string Name, double Value)[] sets)
        {
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            foreach ((string name, double value) in sets)
            {
                insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;
            }

            return insert;
        }

        private static void Circle(DxfBlockReference insert, double x, double y, double radius)
        {
            DxfCircle circle = insert.BlockTableRecord.OfType<DxfCircle>().Single();
            Assert.Equal(x, circle.Center.X, 1E-6);
            Assert.Equal(y, circle.Center.Y, 1E-6);
            Assert.Equal(radius, circle.Radius, 1E-6);
        }

        [Theory]
        [InlineData(30, 12, 92.5, 47.75, 37.375, 9.25)]
        [InlineData(30, 12, 230, 89, 85.5, 23)]
        [InlineData(30, 12, 145, 63.5, 55.75, 14.5)]
        [InlineData(-20, 7, 145, 63.5, 55.75, 14.5)]
        [InlineData(-20, 7, 155, 66.5, 59.25, 15.5)]
        [InlineData(-20, 7, 300, 110, 110, 30)]
        public void ADependentScale_WorksAboutTheParametersBasePoint_WhateverOffsetItHolds(
            double offsetX,
            double offsetY,
            double value,
            double x,
            double y,
            double radius
        )
        {
            DxfDatabase db = Block(false, offsetX, offsetY);

            Circle(Set(db, ("D", value)), x, y, radius);
        }

        [Theory]
        [InlineData("W", 95, "D", 100, 45, 40, 10)]
        [InlineData("W", 81.25, "D", 47.5, 15.5, 21.625, 4.75)]
        [InlineData("D", 322.5, "W", 88.75, 105.5, 117.875, 32.25)]
        [InlineData("W", 126.25, "D", 205, 107.75, 76.75, 20.5)]
        [InlineData("D", 175, "W", 145, 117.5, 66.25, 17.5)]
        public void ADependentScaleWithAnOffset_GoesWithABaseAMoveTakes(
            string first,
            double one,
            string second,
            double two,
            double x,
            double y,
            double radius
        )
        {
            DxfDatabase db = Block(true, 30, 12);

            Circle(Set(db, (first, one), (second, two)), x, y, radius);
        }

        [Fact]
        public void ADependentRotateWithAnOffset_IsRefused_AndNothingWritten()
        {
            // Not measured in AutoCAD.
            DxfDatabase db = Block(false, 30, 12, true);
            string before = db.ToText();

            Assert.Throws<NotSupportedException>(() => Set(db, ("D", 1.0)));
            Assert.Equal(before, db.ToText());
        }
    }
}
