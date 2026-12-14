using System;
using System.Linq;
using GeometryHelper;
using GeometryHelper.Core;
using GeometryHelper.Enums;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Solid
{
    /// <summary>
    /// The operations that build their answer out of legs and sides shorter than the global equal-point distance, at a
    /// tolerance finer than the global one: a piece half a thousandth long is a piece at a millionth, not none, as
    /// <see cref="Merge3.Join(System.Collections.Generic.IEnumerable{GeoLine3}, Tolerance)"/> reads it.
    /// </summary>
    public class FineToleranceSitesTests
    {
        private static readonly Tolerance Fine = new Tolerance(1E-6, 1E-9, 1E-6, 1E-6);

        private static GeoPolyline3 ChainOf3(params double[] xs) =>
            new GeoPolyline3(xs.Select(x => new GeoPoint3(x, 0, 0)), Fine);

        private static GeoPolyline2 ChainOf2(params double[] xs) =>
            new GeoPolyline2(xs.Select(x => new GeoPoint2(x, 0)), Fine);

        [Fact]
        public void TwoChainsOfHalfAThousandthEach_MergedAtAMillionth_AreOneChainOfThreeVertices()
        {
            GeoPolyline3 chain = Merge3.Polylines(new[] { ChainOf3(0, 5E-4), ChainOf3(5E-4, 1E-3) }, Fine);

            Assert.Equal(3, chain.VertexCount);
            Assert.Equal(1E-3, chain.Length, 12);
        }

        [Fact]
        public void TwoChainsOfHalfAThousandthEach_MergedConsecutivelyAtAMillionth_AreOneChain()
        {
            GeoPolyline3 chain = Assert.Single(
                Merge3.ConsecutivePolylines(new[] { ChainOf3(0, 5E-4), ChainOf3(5E-4, 1E-3) }, Fine)
            );

            Assert.Equal(3, chain.VertexCount);
            Assert.Equal(1E-3, chain.Length, 12);
        }

        [Fact]
        public void ARunOfChainsWithAGapOfAThousandthBetweenThem_MergedConsecutivelyAtAMillionth_IsTwoChains()
        {
            GeoPolyline3[] chains = Merge3.ConsecutivePolylines(
                new[] { ChainOf3(0, 5E-4), ChainOf3(2E-3, 2.5E-3) },
                Fine
            );

            Assert.Equal(2, chains.Length);
            Assert.Equal(5E-4, chains[0].Length, 12);
            Assert.Equal(5E-4, chains[1].Length, 12);
        }

        [Fact]
        public void TwoSegmentsEachHalfAThousandthLong_MergedConsecutivelyAtAMillionth_AreOneSegment()
        {
            GeoLine3[] merged = Merge3.ConsecutiveLines(
                new[]
                {
                    new GeoLine3(GeoPoint3.Origin, new GeoPoint3(5E-4, 0, 0)),
                    new GeoLine3(new GeoPoint3(5E-4, 0, 0), new GeoPoint3(1E-3, 0, 0)),
                },
                Fine
            );

            GeoLine3 line = Assert.Single(merged);
            Assert.Equal(1E-3, line.Length, 12);
        }

        [Fact]
        public void ASquareHalfAThousandthWide_ExtrudedAHalfThousandthAtAMillionth_IsABoxOfThatVolume()
        {
            GeoPolygon3 square = new GeoPolygon3(
                new[]
                {
                    GeoPoint3.Origin,
                    new GeoPoint3(5E-4, 0, 0),
                    new GeoPoint3(5E-4, 5E-4, 0),
                    new GeoPoint3(0, 5E-4, 0),
                },
                Fine
            );

            GeoSolid3 box = GeoSolid3.Extrude(square, new GeoVector3(0, 0, 5E-4), Fine);

            Assert.Equal(6, box.Faces.Count);
            Assert.Equal(1.25E-10, box.GetVolume(Fine), 15);
        }

        [Fact]
        public void ACylinderHalfAThousandthLong_MadeAtAMillionth_HasItsVolume()
        {
            GeoSolid3 cylinder = GeoSolid3.Cylinder(GeoPoint3.Origin, new GeoPoint3(0, 0, 5E-4), 3E-4, 16, Fine);

            Assert.Equal(18, cylinder.Faces.Count);
            Assert.Equal(0.5 * 16 * Math.Sin(2.0 * Math.PI / 16) * 9E-8 * 5E-4, cylinder.GetVolume(Fine), 15);
        }

        [Fact]
        public void ASquareHalfAThousandthWide_SweptAlongAPathHalfAThousandthLongAtAMillionth_IsABoxOfThatVolume()
        {
            GeoPolygon2 profile = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(0, 0),
                    new GeoPoint2(5E-4, 0),
                    new GeoPoint2(5E-4, 5E-4),
                    new GeoPoint2(0, 5E-4),
                },
                Fine
            );
            GeoPolyline3 path = new GeoPolyline3(new[] { GeoPoint3.Origin, new GeoPoint3(0, 0, 5E-4) }, Fine);

            GeoSolid3 box = GeoSolid3.Sweep(profile, path, Fine);

            Assert.Equal(1.25E-10, box.GetVolume(Fine), 15);
        }

        [Fact]
        public void ASquareHalfAThousandthWide_RevolvedAtAMillionth_HasItsVolume()
        {
            GeoPolygon2 profile = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(1E-3, 0),
                    new GeoPoint2(1.5E-3, 0),
                    new GeoPoint2(1.5E-3, 5E-4),
                    new GeoPoint2(1E-3, 5E-4),
                },
                Fine
            );

            GeoSolid3 ring = GeoSolid3.Revolve(
                profile,
                new GeoCoordinateSystem3(GeoPoint3.Origin, GeoVector3.XAxis, GeoVector3.YAxis),
                2.0 * Math.PI,
                1E-5,
                Fine
            );

            // Pappus: the area times the way its centre travels, 2.5E-7 by 2 pi 1.25E-3, less what the chords cut off.
            Assert.InRange(
                ring.GetVolume(Fine),
                0.95 * 2.5E-7 * 2.0 * Math.PI * 1.25E-3,
                2.5E-7 * 2.0 * Math.PI * 1.25E-3
            );

            // Four sides to every step of a whole turn, and none of them lost to the global tolerance.
            int steps = Internal.Tessellation.SegmentsForArc(1.5E-3, 2.0 * Math.PI, 1E-5);
            Assert.Equal(4 * steps, ring.Faces.Count);
            Assert.True(ring.IsClosed(Fine));
        }

        [Fact]
        public void AChainOfLegsHalfAThousandthLong_ExtendedAtAMillionth_KeepsItsLegsAndGrows()
        {
            GeoPolyline2 grown = Lengthen2.Extend(ChainOf2(0, 5E-4, 1E-3), 5E-4, LineEnd.End, Fine);

            Assert.Equal(3, grown.VertexCount);
            Assert.Equal(1.5E-3, grown.Length, 12);
        }

        [Fact]
        public void AChainOfLegsHalfAThousandthLong_ExtendedInSpaceAtAMillionth_KeepsItsLegsAndGrows()
        {
            GeoPolyline3 grown = Lengthen3.Extend(ChainOf3(0, 5E-4, 1E-3), 5E-4, LineEnd.Start, Fine);

            Assert.Equal(3, grown.VertexCount);
            Assert.Equal(1.5E-3, grown.Length, 12);
        }

        [Fact]
        public void AChainOfLegsHalfAThousandthLong_TrimmedAtAMillionth_KeepsTheLegsBeforeThePoint()
        {
            bool trimmed = Lengthen2.TryTrimTo(
                ChainOf2(0, 5E-4, 1E-3),
                new GeoPoint2(5E-4, 0),
                LineEnd.End,
                out GeoPolyline2 result,
                Fine
            );

            Assert.True(trimmed);
            Assert.Equal(5E-4, result.Length, 12);
        }

        [Fact]
        public void ACurvedChainWithAnEndLegHalfAThousandthLong_ExtendedAtAMillionth_Grows()
        {
            GeoPolylineArc2 chain = new GeoPolylineArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(5E-4, 0), new GeoPoint2(1E-3, 0) },
                null,
                Fine
            );

            GeoPolylineArc2 grown = Lengthen2.Extend(chain, 5E-4, LineEnd.End, Fine);

            Assert.Equal(1.5E-3, grown.Length, 12);
        }

        [Fact]
        public void ASquareTwoThousandthsWide_ChamferedByAHalfThousandthAtAMillionth_IsAnOctagon()
        {
            GeoPolygon2 square = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(0, 0),
                    new GeoPoint2(2E-3, 0),
                    new GeoPoint2(2E-3, 2E-3),
                    new GeoPoint2(0, 2E-3),
                },
                Fine
            );

            GeoPolygon2 cut = Corner2.Chamfer(square, 5E-4, Fine);

            Assert.Equal(8, cut.VertexCount);
            Assert.Equal(4E-6 - 4 * 0.5 * 5E-4 * 5E-4, cut.Area, 15);
        }

        [Fact]
        public void AnLTwoThousandthsLong_ChamferedByAHalfThousandthAtAMillionth_LosesItsCorner()
        {
            GeoPolyline2 chain = new GeoPolyline2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(2E-3, 0), new GeoPoint2(2E-3, 2E-3) },
                Fine
            );

            GeoPolyline2 cut = Corner2.Chamfer(chain, 5E-4, Fine);

            Assert.Equal(4, cut.VertexCount);
        }

        [Fact]
        public void AnLTwoThousandthsLong_FilletedByAThousandthAtAMillionth_GainsAnArc()
        {
            GeoPolylineArc2 chain = new GeoPolylineArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(2E-3, 0), new GeoPoint2(2E-3, 2E-3) },
                null,
                Fine
            );

            GeoPolylineArc2 rounded = Corner2.Fillet(chain, 1E-3, Fine);

            Assert.Equal(3, rounded.EdgeCount);
            Assert.Contains(rounded.GetEdges(), e => e.IsArc);
        }

        [Fact]
        public void ASquareTwoThousandthsWide_FilletedByAHalfThousandthAtAMillionth_GainsFourArcs()
        {
            GeoPolygonArc2 square = new GeoPolygonArc2(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(2E-3, 0), new GeoPoint2(2E-3, 2E-3), new GeoPoint2(0, 2E-3) }
            );

            GeoPolygonArc2 rounded = Corner2.Fillet(square, 5E-4, Fine);

            Assert.Equal(4, rounded.GetEdges().Count(e => e.IsArc));
        }

        [Fact]
        public void ASlantedPlateFarFromTheOrigin_ExtrudedAtAToleranceOfNought_IsStillABox()
        {
            // The sides are four corners each, flat to the rounding of the coordinates and no better: a planar tolerance of
            // nought, kept as it is, would refuse them.
            Tolerance nought = new Tolerance(0.0, 0.0, 0.0, 0.0);
            GeoVector3 u = new GeoVector3(0.6, 0.8, 0.0);
            GeoVector3 v = new GeoVector3(-0.48, 0.36, 0.8);
            GeoPoint3 o = new GeoPoint3(1234.567, 7654.321, 999.999);
            GeoPolygon3 plate = new GeoPolygon3(
                new[]
                {
                    o,
                    o.Add(u.Multiply(300.7)),
                    o.Add(u.Multiply(300.7)).Add(v.Multiply(200.3)),
                    o.Add(v.Multiply(200.3)),
                },
                Tolerance.Default
            );
            GeoVector3 normal = u.CrossProduct(v);

            GeoSolid3 box = GeoSolid3.Extrude(plate, normal.Multiply(12.1), nought);

            Assert.Equal(6, box.Faces.Count);
            Assert.Equal(300.7 * 200.3 * 12.1, box.GetVolume(Tolerance.Default), 3);
        }

        [Fact]
        public void TwoChainsOfAMillimetreEach_MergedAtTheDefaultTolerance_AreMergedAsBefore()
        {
            GeoPolyline3 chain = Merge3.Polylines(
                new[]
                {
                    new GeoPolyline3(GeoPoint3.Origin, new GeoPoint3(1, 0, 0)),
                    new GeoPolyline3(new GeoPoint3(1, 0, 0), new GeoPoint3(1, 1, 0)),
                },
                Tolerance.Default
            );

            Assert.Equal(3, chain.VertexCount);
            Assert.Equal(2.0, chain.Length, 12);
        }

        [Fact]
        public void ABarOfARadiusOfThreeTenthsOfAThousandthAlongAStraightPath_PipedAtAMillionth_HasItsVolume()
        {
            GeoPolyline3 path = new GeoPolyline3(new[] { GeoPoint3.Origin, new GeoPoint3(0, 0, 2E-3) }, Fine);

            GeoSolid3 bar = GeoSolid3.Pipe(path, 3E-4, 0.0, Fine);

            // A polygon of about fifty sides in a circle: a little under pi r squared.
            double circle = Math.PI * 3E-4 * 3E-4 * 2E-3;
            Assert.InRange(bar.GetVolume(Fine), 0.98 * circle, circle);
        }

        [Fact]
        public void ABarOfARadiusOfThreeTenthsOfAThousandthAlongAChainOfArcsWithNoBend_PipedAtAMillionth_HasItsVolume()
        {
            GeoPolylineArc3 path = new GeoPolylineArc3(
                new[] { GeoPoint3.Origin, new GeoPoint3(0, 0, 2E-3) },
                null,
                null,
                Fine
            );

            GeoSolid3 bar = GeoSolid3.Pipe(path, 3E-4, 1E-5, Fine);

            double circle = Math.PI * 3E-4 * 3E-4 * 2E-3;
            // A polygon of 12 sides in the circle: about 0.95 of pi r squared.
            Assert.InRange(bar.GetVolume(Fine), 0.9 * circle, circle);
        }

        [Fact]
        public void ASquareHalfAThousandthWide_SweptAlongABendOfARadiusOfAThousandthAtAMillionth_HasItsVolume()
        {
            GeoPolygon2 profile = new GeoPolygon2(
                new[]
                {
                    new GeoPoint2(-2.5E-4, -2.5E-4),
                    new GeoPoint2(2.5E-4, -2.5E-4),
                    new GeoPoint2(2.5E-4, 2.5E-4),
                    new GeoPoint2(-2.5E-4, 2.5E-4),
                },
                Fine
            );

            // A half turn of a radius of a thousandth in the XY plane: 3.14E-3 long, cut into chords of under 0.0003.
            GeoPolylineArc3 path = new GeoPolylineArc3(
                new[] { GeoPoint3.Origin, new GeoPoint3(2E-3, 0, 0) },
                new[] { 1.0, 0.0 },
                new[] { GeoVector3.ZAxis, GeoVector3.ZAxis },
                Fine
            );

            GeoSolid3 bar = GeoSolid3.Sweep(profile, path, 1E-5, Fine);

            double reach = 2.5E-7 * Math.PI * 1E-3;
            Assert.InRange(bar.GetVolume(Fine), 0.9 * reach, 1.01 * reach);
        }
    }
}
