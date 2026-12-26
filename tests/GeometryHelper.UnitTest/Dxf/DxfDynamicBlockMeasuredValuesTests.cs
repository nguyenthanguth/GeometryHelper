using System;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Values AutoCAD 2021 was measured to draw otherwise than the library once drew them: the blocks of
    /// <c>Dxf\Data\Constraints\measured.dxf.gz</c> AutoCAD made headless of our own lines, one a case, and the answers are
    /// those it gave where -PARAMETERS set the values one after another.
    /// </summary>
    public class DxfDynamicBlockMeasuredValuesTests
    {
        [Theory]
        [InlineData("K40", "130;99.9;5;100;100.1", "d1")] // a chain from a corner of a triangle to another
        [InlineData("K515", "152;104", "d1")] // a hung line held by Equal, taken first
        [InlineData("N348", "190", "d1")] // a hung polyline held by Equal inside a side
        [InlineData("W26", "370", "d1")] // two distances, a hung line in one with a side
        [InlineData("W344", "48", "d1")] // the same beside a Fix
        [InlineData("Z180", "296", "d1")] // Equal beside a Fix
        [InlineData("Z32", "40.04", "d1")] // Equal beside a Fix, a line in one with a side
        [InlineData("Z350", "19.526;144.49", "d1")] // an open polyline held by Collinear and MidPoint
        [InlineData("RV117", "148;52;40;40.04", "d1")] // a chain between corners of a triangle with a circle
        [InlineData("RV397", "5", "d1")] // the only distance on a fixed side, taken by a hung line
        [InlineData("RV581", "2;99.9;40.04;100.1", "d1;d2")] // a side shrunk past a hung end
        [InlineData("RV582", "130", "d1")] // a hung line going on from a side that hangs twice
        [InlineData("RV631", "60.06;99.9", "d1;d2")] // two distances, hung lines in one with sides
        [InlineData("RV813", "50", "d1")] // a polyline gone back along itself
        [InlineData("RV960", "370", "d1")] // a circle on a hung chain from inside a side
        [InlineData("DR16", "32", "d1")] // a fix square to a side a line goes on from
        [InlineData("DR132", "260;100;260", "d1;d1;d1")] // a fixed side measured by a hung line
        [InlineData("GV146", "260;80", "d1;d1")] // a distance to a line, a polyline in one with a side
        [InlineData("GV198", "64", "d1")] // a distance to a line beside Equal
        [InlineData("K1", "104", "d1")] // Equal between a hung line and a side
        [InlineData("RV358", "7", "d1")] // two points neither level nor upright
        [InlineData("RV283", "99.9", "d1")] // the same
        public void AValueNoRuleIsKnownFor_IsRefused(string name, string values, string names)
        {
            DxfDatabase db = DxfDynamicBlockAngledShapesTests.Fixture("measured");

            Assert.Throws<NotSupportedException>(() => Set(db.BlockTable[name], values, names));
        }

        public static TheoryData<string, string, string, string> AsAutoCad() =>
            new TheoryData<string, string, string, string>
            {
                // a distance to a line taken by a hung line
                {
                    "K2",
                    "104",
                    "d1",
                    "L 25 80 0 80; L 10 110 25 80; L -40 -24 -40 80; L 0 -24 -40 -24; L 0 80 0 -24; L -40 80 0 80"
                },
                // the same, one hung line
                { "K4", "104", "d1", "L 25 80 0 80; L -40 -24 -40 80; L 0 -24 -40 -24; L 0 80 0 -24; L -40 80 0 80" },
                // the same, the line slanted
                { "K5", "104", "d1", "L 25 110 0 80; L -40 -24 -40 80; L 0 -24 -40 -24; L 0 80 0 -24; L -40 80 0 80" },
                // a vertex of a polyline on a side
                {
                    "DR242",
                    "104",
                    "d1",
                    "P -19 125 -59 100; L -155 5 -115 20; L -115 20 -115 100; L -11 20 -115 20; L -11 100 -11 20; L -115 100 -11 100"
                },
                // a distance to a line, nothing fixed
                {
                    "GV186",
                    "20",
                    "d1",
                    "L 4080 -2425 4060 -2415; L 4040 -2440 4080 -2425; L 4020 -2500 4040 -2500; L 4020 -2440 4020 -2500; L 4040 -2440 4020 -2440; L 4040 -2500 4040 -2440"
                },
                // two points neither level nor upright
                {
                    "GV25",
                    "114;156",
                    "d1;d1",
                    "P -160 95 -140 60; L -140 -96 0 -96; L -140 60 -140 -96; L 0 60 -140 60; L 0 -96 0 60"
                },
                // a distance to a line, a line in one with a side
                {
                    "GV378",
                    "48",
                    "d1",
                    "L 3900 -2500 3860 -2500; L 4000 -2548 3900 -2548; L 4000 -2500 4000 -2548; L 3900 -2500 4000 -2500; L 3900 -2548 3900 -2500"
                },
            };

        [Theory]
        [MemberData(nameof(AsAutoCad))]
        public void AValueSet_DrawsTheBlockAsAutoCad(string name, string values, string names, string expected)
        {
            DxfDatabase db = DxfDynamicBlockAngledShapesTests.Fixture("measured");
            DxfBlockTableRecord block = db.BlockTable[name];

            Set(block, values, names);

            DxfDynamicBlockAngledShapesTests.Same(expected, block);
        }

        private static void Set(DxfBlockTableRecord block, string values, string names)
        {
            string[] value = values.Split(';');
            string[] name = names.Split(';');

            for (int i = 0; i < value.Length; i++)
            {
                block.SetDimensionalConstraint(name[i % name.Length], name[i % name.Length], null, value[i]);
            }
        }
    }
}
