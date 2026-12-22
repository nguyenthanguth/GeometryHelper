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
    /// The cuts of a multiline whose scale or justification changes, as AutoCAD 2021 rewrote them (accoreconsole,
    /// <c>setpropertyvalue</c> of "Scale" and "Justification" after MLEDIT's cuts): a style of elements 1, 0 and -0.5 at
    /// scale 2, justified at its top. The numbers of each element are those after its offset: a start and a stop by turns.
    /// </summary>
    public class DxfMlineRestyleTests
    {
        private static readonly double[] Offsets = { 1.0, 0.0, -0.5 };

        /// <summary>A multiline through the points, its cuts set as written: segment, element and the numbers.</summary>
        private static DxfUnknownEntity Mline(
            GeoPoint3[] points,
            bool closed,
            params (int Segment, int Element, double[] Tail)[] cuts
        )
        {
            var db = new DxfDatabase("AC1032");
            var settings = new DxfMlineStyleSettings();
            settings.Elements.Clear();

            foreach (double offset in Offsets)
            {
                settings.Elements.Add(new DxfMlineStyleElement(offset, DxfColor.ByLayer, "BYLAYER"));
            }

            var builder = new DxfMlineBuilder(db.AddMlineStyle("GHS", settings)) { Scale = 2.0, IsClosed = closed };

            foreach (GeoPoint3 point in points)
            {
                builder.Points.Add(point);
            }

            foreach ((int segment, int element, double[] tail) in cuts)
            {
                var runs = new List<DxfMlineBuilder.Run>();

                for (int i = 0; i < tail.Length; i += 2)
                {
                    runs.Add(
                        new DxfMlineBuilder.Run(tail[i], i + 1 < tail.Length ? tail[i + 1] : double.PositiveInfinity)
                    );
                }

                builder.SetRuns(segment, element, runs);
            }

            DxfUnknownEntity mline = builder.Build();
            db.ModelSpace.AppendEntity(mline);
            return mline;
        }

        /// <summary>The numbers of the elements at a vertex, as "0 30 60 | 0 32 62 | 0 33 63", to a thousandth.</summary>
        private static string At(DxfUnknownEntity mline, int vertex)
        {
            var lists = new List<List<string>>();
            int count = 0;

            foreach (DxfTypedValue group in mline.MlineGroups())
            {
                if (group.TypeCode == 74)
                {
                    lists.Add(new List<string>());
                    count = 0;
                }
                else if (group.TypeCode == 41 && count++ > 0)
                {
                    double value = double.Parse(group.Value.ToString(), CultureInfo.InvariantCulture);
                    lists[lists.Count - 1].Add((Math.Round(value, 3) + 0.0).ToString(CultureInfo.InvariantCulture));
                }
            }

            return string.Join(
                " | ",
                lists.Skip(vertex * Offsets.Length).Take(Offsets.Length).Select(l => string.Join(" ", l))
            );
        }

        private static void Change(DxfUnknownEntity mline, double? scale, DxfMlineJustification? justification)
        {
            var builder = new DxfMlineBuilder(mline);

            if (scale != null)
            {
                builder.Scale = scale.Value;
            }

            if (justification != null)
            {
                builder.Justification = justification.Value;
            }

            builder.Rebuild(mline);
        }

        private static GeoPoint3[] Points(params double[] xy) =>
            Enumerable.Range(0, xy.Length / 2).Select(i => new GeoPoint3(xy[2 * i], xy[2 * i + 1], 0)).ToArray();

        [Theory]
        [InlineData(5.0, null, "0 30 60 | 0 35 65 | 0 37.5 67.5")]
        [InlineData(0.5, null, "0 30 60 | 0 30.5 60.5 | 0 30.75 60.75")]
        [InlineData(20.0, null, "0 30 60 | 0 50 80 | 0 60 90")]
        [InlineData(null, DxfMlineJustification.Top, "0 30 60 | 0 32 62 | 0 33 63")]
        [InlineData(null, DxfMlineJustification.Zero, "0 28 58 | 0 30 60 | 0 31 61")]
        [InlineData(null, DxfMlineJustification.Bottom, "0 27 57 | 0 29 59 | 0 30 60")]
        public void ACutAfterACorner_StaysWhereItStands(
            double? scale,
            DxfMlineJustification? justification,
            string expected
        )
        {
            DxfUnknownEntity mline = Mline(
                Points(0, 0, 100, 0, 100, 100),
                false,
                (1, 0, new double[] { 0, 30, 60 }),
                (1, 1, new double[] { 0, 32, 62 }),
                (1, 2, new double[] { 0, 33, 63 })
            );

            Change(mline, scale, justification);

            Assert.Equal(expected, At(mline, 1));
            Assert.Equal("0 | 0 | 0", At(mline, 0));
        }

        [Fact]
        public void ACutAcrossAVertex_KeepsItsFirstNumber_AndTheNextSegmentShifts()
        {
            // Cut from (60, 0) to (100, 40), and a second one on the segment it goes on over, from 60 to 75.
            DxfUnknownEntity mline = Mline(
                Points(0, 0, 100, 0, 100, 100, 200, 100),
                false,
                (0, 0, new double[] { 0, 60 }),
                (0, 1, new double[] { 0, 60 }),
                (0, 2, new double[] { 0, 60 }),
                (1, 0, new double[] { 40, 60, 75 }),
                (1, 1, new double[] { 42, 62, 77 }),
                (1, 2, new double[] { 43, 63, 78 }),
                (2, 0, new double[] { 0, 30, 50 }),
                (2, 1, new double[] { 0, 28, 48 }),
                (2, 2, new double[] { 0, 27, 47 })
            );

            Change(mline, 5.0, null);

            Assert.Equal("0 60 | 0 60 | 0 60", At(mline, 0));
            Assert.Equal("40 60 75 | 42 65 80 | 43 67.5 82.5", At(mline, 1));
            Assert.Equal("0 30 50 | 0 25 45 | 0 22.5 42.5", At(mline, 2));
        }

        [Theory]
        [InlineData(5.0, null, "0 40 60 | 0 45 65 | 0 47.5 67.5")]
        [InlineData(null, DxfMlineJustification.Zero, "0 38 58 | 0 40 60 | 0 41 61")]
        public void ACutOfAClosedMultiline_StaysWhereItStands(
            double? scale,
            DxfMlineJustification? justification,
            string expected
        )
        {
            DxfUnknownEntity mline = Mline(
                Points(0, 0, 100, 0, 100, 100, 0, 100),
                true,
                (0, 0, new double[] { 0, 40, 60 }),
                (0, 1, new double[] { 0, 42, 62 }),
                (0, 2, new double[] { 0, 43, 63 })
            );

            Change(mline, scale, justification);

            Assert.Equal(expected, At(mline, 0));
        }

        [Fact]
        public void TheFirstSegmentOfAClosedMultiline_IsMeasuredAnewFromTheElementOnTheLine()
        {
            // Cut across (0, 0) from (0, 35) to (12, 0), and from (50, 0) to (70, 0).
            DxfUnknownEntity mline = Mline(
                Points(0, 0, 100, 0, 100, 100, 0, 100),
                true,
                (0, 0, new double[] { 12, 50, 70 }),
                (0, 1, new double[] { 0, 2, 14, 52, 72 }),
                (0, 2, new double[] { 0, 3, 15, 53, 73 }),
                (3, 0, new double[] { 0, 65 }),
                (3, 1, new double[] { 0, 67 }),
                (3, 2, new double[] { 0, 68 })
            );

            Change(mline, 5.0, null);

            Assert.Equal("0 38 58 | -12 -7 5 43 63 | -12 -4.5 7.5 45.5 65.5", At(mline, 0));
            Assert.Equal("0 65 | 0 70 | 0 72.5", At(mline, 3));
        }

        [Theory]
        [InlineData(5.0, null, "0 | 0 | 0")]
        [InlineData(null, DxfMlineJustification.Zero, "0 | 0 | 0")]
        [InlineData(2.0, DxfMlineJustification.Top, "35 | 35 | 35")]
        public void ACutAtTheFirstVertex_GoesWithAChange_AsInAutoCad(
            double? scale,
            DxfMlineJustification? justification,
            string expected
        )
        {
            DxfUnknownEntity mline = Mline(
                Points(0, 0, 100, 0, 100, 100),
                false,
                (0, 0, new double[] { 35 }),
                (0, 1, new double[] { 35 }),
                (0, 2, new double[] { 35 })
            );

            Change(mline, scale, justification);

            Assert.Equal(expected, At(mline, 0));
        }

        [Fact]
        public void ATransformationThatScales_ScalesTheCutsWithThePoints()
        {
            DxfUnknownEntity mline = Mline(
                Points(0, 0, 100, 0, 100, 100),
                false,
                (1, 0, new double[] { 0, 30, 60 }),
                (1, 1, new double[] { 0, 32, 62 }),
                (1, 2, new double[] { 0, 33, 63 })
            );

            mline.TransformBy(GeoTransform3.Scaling(2.0));

            Assert.Equal("0 60 120 | 0 64 124 | 0 66 126", At(mline, 1));
        }

        /// <summary>
        /// A multiline at scale 2 of a style of the offsets through (0, 0), (100, 0) and (100, 100), or closed with (0, 100),
        /// the lists of its first vertex set to the numbers given, an element each.
        /// </summary>
        private static DxfUnknownEntity FromFirst(
            double[] offsets,
            DxfMlineJustification justification,
            bool closed,
            params double[][] tails
        )
        {
            var db = new DxfDatabase("AC1032");
            var settings = new DxfMlineStyleSettings();
            settings.Elements.Clear();

            foreach (double offset in offsets)
            {
                settings.Elements.Add(new DxfMlineStyleElement(offset, DxfColor.ByLayer, "BYLAYER"));
            }

            var builder = new DxfMlineBuilder(db.AddMlineStyle("S", settings))
            {
                Scale = 2.0,
                Justification = justification,
                IsClosed = closed,
            };

            foreach (GeoPoint3 point in Points(0, 0, 100, 0, 100, 100))
            {
                builder.Points.Add(point);
            }

            if (closed)
            {
                builder.Points.Add(new GeoPoint3(0, 100, 0));
            }

            DxfUnknownEntity mline = builder.Build();
            db.ModelSpace.AppendEntity(mline);

            // The numbers written as they stand, below nought too, as AutoCAD writes them after a change.
            var groups = new List<DxfTypedValue>();
            int element = -1;
            int count = 0;

            foreach (DxfTypedValue group in mline.MlineGroups())
            {
                if (group.TypeCode == 74 && ++element < offsets.Length)
                {
                    groups.Add(
                        new DxfTypedValue(74, (tails[element].Length + 1).ToString(CultureInfo.InvariantCulture))
                    );
                    count = 0;
                }
                else if (group.TypeCode == 41 && element < offsets.Length)
                {
                    if (count++ == 0)
                    {
                        groups.Add(group);
                        groups.AddRange(
                            tails[element]
                                .Select(v => new DxfTypedValue(41, v.ToString("R", CultureInfo.InvariantCulture)))
                        );
                    }
                }
                else
                {
                    groups.Add(group);
                }
            }

            mline.ReplaceMline(groups.ConvertAll(g => new KeyValuePair<int, string>(g.TypeCode, g.Value)));
            return mline;
        }

        private static string First(DxfUnknownEntity mline, int elements)
        {
            var lists = new List<List<string>>();
            int count = 0;

            foreach (DxfTypedValue group in mline.MlineGroups())
            {
                if (group.TypeCode == 74)
                {
                    lists.Add(new List<string>());
                    count = 0;
                }
                else if (group.TypeCode == 41 && count++ > 0)
                {
                    double value = double.Parse(group.Value, CultureInfo.InvariantCulture);
                    lists[lists.Count - 1].Add((Math.Round(value, 2) + 0.0).ToString(CultureInfo.InvariantCulture));
                }
            }

            return string.Join(" | ", lists.Take(elements).Select(l => string.Join(" ", l)));
        }

        [Theory]
        // A number below nought is taken as nought before the element on the line is measured from.
        [InlineData("1,0,-0.5", 0, false, "35;0;0", "0 | -35 | -35")]
        [InlineData("1,0,-0.5", 0, false, "0;-35;-35", "0 | 0 | 0")]
        [InlineData("1,0,-0.5", 0, false, "10;-35;-35", "0 | -10 | -10")]
        [InlineData("1,0,-0.5", 0, false, "0;-35 10 40;0", "0 | 0 10 40 | 0")]
        // No element on the line: measured from the one with the greatest first number.
        [InlineData("0.5,-0.5", 1, false, "0;35", "-35 | 0")]
        [InlineData("1,0.5,-0.5,-1", 1, false, "10;40;20;30", "-30 | 0 | -20 | -10")]
        // Closed, how far that element starts along the segment counts too: 2.5 to the one side or the other at its miter.
        // AutoCAD's closing segment was 1 in 100 off square, and it gave 2.475 with the same signs.
        [InlineData("0.5,-0.5", 1, true, "0;35", "-32.5 | 2.5")]
        [InlineData("0.5,-0.5", 1, true, "35;0", "-2.5 | -37.5")]
        public void TheFirstVertex_IsMeasuredAsAutoCadMeasuresIt(
            string offsets,
            int justification,
            bool closed,
            string tails,
            string expected
        )
        {
            double[] Numbers(string text, char by) =>
                text.Split(by).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();

            double[] elements = Numbers(offsets, ',');
            DxfUnknownEntity mline = FromFirst(
                elements,
                (DxfMlineJustification)justification,
                closed,
                tails.Split(';').Select(t => Numbers(t, ' ')).ToArray()
            );

            Change(mline, 5.0, null);

            Assert.Equal(expected, First(mline, elements.Length));
        }

        [Theory]
        [InlineData(20.0)]
        [InlineData(5.0)]
        public void ALaterNumber_NeverRunsBackBeforeTheStartOfItsList(double first)
        {
            // STANDARD, justified at its middle, closed, its second element cut from the first vertex to 35.
            DxfUnknownEntity mline = FromFirst(
                new[] { 0.5, -0.5 },
                (DxfMlineJustification)1,
                true,
                new[] { 0.0 },
                new[] { 0.0, 1.0, 36.0 }
            );

            Change(mline, first, null);
            Change(mline, 1.0, null);

            foreach (string list in First(mline, 2).Split('|'))
            {
                double[] numbers = list.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(v => double.Parse(v, CultureInfo.InvariantCulture))
                    .ToArray();
                Assert.Equal(numbers.OrderBy(v => v), numbers);
            }
        }
    }
}
