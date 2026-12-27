using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfHatch
    {
        /// <summary>
        /// Gets the SOLIDs and LINEs a HATCH filled solid or with a gradient is written as in R12, as AutoCAD 2021 writes one saved
        /// as R12: each filled loop, less the loops within it that are holes, cut into horizontal trapezoids (see
        /// <see cref="DxfHatchStrips"/>), each trapezoid two triangles in a plane turned over (the normal (0, 0, -1), x negated),
        /// the third corner written again as the fourth, with the look of the HATCH. A rectangle 100 by 60 gives two SOLIDs and
        /// the two LINEs of its sides; the LINEs are the non-horizontal sides of the trapezoids. A gradient is the one colour of
        /// the HATCH, with no lines, not the bands AutoCAD makes of it. A HATCH whose normal is not (0, 0, 1) is cut in its own plane, the LINEs in the world and
        /// the SOLIDs' corners as the plane of the opposite normal reads the world points (a rectangle 100 by 60 on the normal (1, 1, 1)
        /// has its SOLIDs on the extrusion (-0.577, -0.577, -0.577)). A bulge, an arc and an ellipse are cut into the chords
        /// <see cref="Edge.Chords(double, double)"/> counts. A loop flagged <see cref="DxfHatchLoopTypes.NotClosed"/> is filled by
        /// nothing and cuts nothing out, as AutoCAD 2021 writes one: a rectangle 400 by 200 with a loose square 100 by 100 in it
        /// is filled 80 000 square units, and a HATCH of loose loops alone gives nothing. The outer style and the one ignoring
        /// islands fill the loops they take by their flags, as <see cref="Explode"/> says, by the even-odd rule. A loop of a
        /// polyline that is not closed and not flagged so is filled without its last vertex, as AutoCAD 2021 fills one: the
        /// vertices (50, 50), (150, 50), (150, 150), (50, 150) give the triangle of the first three, 5 000 square units. Loops
        /// that run through one another are filled together by the even-odd rule, as AutoCAD 2021 fills them.
        /// </summary>
        /// <returns>The SOLIDs, then the LINEs, in no file.</returns>
        /// <exception cref="InvalidOperationException">Thrown when a loop has an edge that is no shape.</exception>
        internal IReadOnlyList<DxfEntity> FillSolids()
        {
            Snapshot snapshot = Measured(Snap());
            var solids = new List<DxfEntity>();
            var lines = new List<DxfEntity>();
            GeoVector3 normal = snapshot.Normal;
            bool flat = Math.Abs(normal.X) <= 1E-9 && Math.Abs(normal.Y) <= 1E-9 && normal.Z > 0.0;

            int count = snapshot.Loops.Count;
            double tolerance = Tolerance.Default.EqualPoint;
            var depths = new int[count];

            var outlines = new IReadOnlyList<GeoPoint2>[count];
            var flags = new int[count];

            for (int i = 0; i < count; i++)
            {
                LoopData loop = LoopData.Read(snapshot.Loops[i]);
                flags[i] = loop.Flags;

                // A whole circle is cut as AutoCAD cuts it for a fill: into the chords of its radius.
                outlines[i] = loop.Outline(true);
            }

            // Left out: the loose loops and, beside the normal style, those the style does not take by their flags.
            DxfHatchStyle style = HatchStyle;
            const int notClosed = (int)DxfHatchLoopTypes.NotClosed;
            int wanted = style == DxfHatchStyle.Outer ? 17 : 1;
            bool[] leftOut = Array.ConvertAll(flags, f =>
                (f & notClosed) != 0 || (style != DxfHatchStyle.Normal && (f & wanted) == 0)
            );

            for (int i = 0; i < count; i++)
            {
                depths[i] = Depth(snapshot, i, tolerance, leftOut);
            }

            bool edges = !IsGradient;
            var look = new Look(this);
            double elevation = snapshot.Elevation;
            GeoVector3 turned = flat ? new GeoVector3(0.0, 0.0, -1.0) : normal.Multiply(-1.0);
            var trapezoids = new List<DxfHatchStrips.Trapezoid>();

            // Loops that run through one another have no depths: AutoCAD 2021 fills them all together by the even-odd rule, a
            // rectangle and a triangle half out of it filled but where they lie over each other.
            var kept = new List<IReadOnlyList<GeoPoint2>>();

            for (int i = 0; i < count; i++)
            {
                if (!leftOut[i] && outlines[i].Count > 2)
                {
                    kept.Add(outlines[i]);
                }
            }

            List<double> crossings = DxfHatchStrips.CrossingHeights(kept, tolerance);
            bool crossed = crossings.Count > 0;

            if (crossed)
            {
                trapezoids.AddRange(DxfHatchStrips.Cut(kept, Tolerance.Default, crossings));
            }

            for (int i = 0; i < count && !crossed; i++)
            {
                if (leftOut[i] || depths[i] % 2 != 0)
                {
                    continue;
                }

                var region = new List<IReadOnlyList<GeoPoint2>> { outlines[i] };

                for (int j = 0; j < count; j++)
                {
                    if (
                        !leftOut[j]
                        && depths[j] == depths[i] + 1
                        && Within(snapshot.Outlines[j], snapshot.Outlines[i], tolerance)
                    )
                    {
                        region.Add(outlines[j]);
                    }
                }

                trapezoids.AddRange(DxfHatchStrips.Cut(region, Tolerance.Default));
            }

            trapezoids.Sort(DxfHatchStrips.Compare);

            foreach (DxfHatchStrips.Trapezoid trapezoid in trapezoids)
            {
                if (!trapezoid.BottomPoint)
                {
                    solids.Add(
                        Triangle(
                            look,
                            trapezoid.TopLeft,
                            trapezoid.BottomRight,
                            trapezoid.BottomLeft,
                            elevation,
                            turned,
                            normal,
                            flat
                        )
                    );
                }

                if (!trapezoid.TopPoint)
                {
                    solids.Add(
                        Triangle(
                            look,
                            trapezoid.TopLeft,
                            trapezoid.TopRight,
                            trapezoid.BottomRight,
                            elevation,
                            turned,
                            normal,
                            flat
                        )
                    );
                }

                if (!edges)
                {
                    continue;
                }

                // The left side goes up and the right side down; of a triangle the right is written first.
                bool rightFirst = trapezoid.TopPoint || trapezoid.BottomPoint;

                for (int side = 0; side < 2; side++)
                {
                    bool right = (side == 0) == rightFirst;

                    if (right ? trapezoid.RightPointed : trapezoid.LeftPointed)
                    {
                        continue;
                    }

                    GeoPoint2 from = right ? trapezoid.TopRight : trapezoid.BottomLeft;
                    GeoPoint2 to = right ? trapezoid.BottomRight : trapezoid.TopLeft;
                    var line = new DxfLine(
                        flat
                            ? new GeoPoint3(from.X, from.Y, elevation)
                            : OcsToWorld(normal, new GeoPoint3(from.X, from.Y, elevation)),
                        flat
                            ? new GeoPoint3(to.X, to.Y, elevation)
                            : OcsToWorld(normal, new GeoPoint3(to.X, to.Y, elevation))
                    );
                    look.GiveTo(line);
                    lines.Add(line);
                }
            }

            solids.AddRange(lines);
            return solids.AsReadOnly();
        }

        /// <summary>A SOLID of three corners in the plane turned over, as AutoCAD writes the triangles of a fill: x negated and the height too, so that it stands at the elevation of the HATCH.</summary>
        private static DxfSolid Triangle(
            Look look,
            GeoPoint2 a,
            GeoPoint2 b,
            GeoPoint2 c,
            double elevation,
            GeoVector3 turned,
            GeoVector3 normal,
            bool flat
        )
        {
            // In a plane other than the drawing's the corners are the world points of the HATCH's plane, in the plane of the
            // normal turned the other way.
            var solid = flat
                ? new DxfSolid(
                    new GeoPoint3(-a.X, a.Y, -elevation),
                    new GeoPoint3(-b.X, b.Y, -elevation),
                    new GeoPoint3(-c.X, c.Y, -elevation)
                )
                : new DxfSolid(
                    WorldToOcs(turned, OcsToWorld(normal, new GeoPoint3(a.X, a.Y, elevation))),
                    WorldToOcs(turned, OcsToWorld(normal, new GeoPoint3(b.X, b.Y, elevation))),
                    WorldToOcs(turned, OcsToWorld(normal, new GeoPoint3(c.X, c.Y, elevation)))
                );

            // AutoCAD writes the extrusion on a SOLID of a HATCH in a plane other than the drawing's even where it comes to (0, 0, 1),
            // the plane of a HATCH turned the other way up: set from another direction first, so that the groups are written.
            if (!flat && Math.Abs(turned.X) <= 1E-9 && Math.Abs(turned.Y) <= 1E-9)
            {
                solid.Normal = new GeoVector3(0.0, 0.0, -turned.Z);
            }

            solid.Normal = turned;
            look.GiveTo(solid);
            return solid;
        }
    }
}
