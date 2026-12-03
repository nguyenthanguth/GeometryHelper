using System;
using System.Collections.Generic;
using System.Text;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public static partial class DxfReader
    {
        /// <summary>
        /// The shape of a LINE, ARC, CIRCLE, LWPOLYLINE, TEXT or MTEXT read straight from the bytes of its record, as
        /// <see cref="ShapesOf(Record, Tolerance)"/> reads it, to the bit, with no group made a string (but the words of a
        /// text, which <paramref name="decoding"/> reads from their bytes as the file does) and no reading object made, for
        /// <see cref="DxfFile"/>. False where it is not sure of reading it as the reader does: another type, a number
        /// that is not one or has a letter beyond ASCII (<see cref="DxfFastNumber"/> reads the rest, and leaves the odd one to
        /// the reader's own number reader), a group code that is not a number, a record that leaves out what places the entity,
        /// one of no length, no radius, no height or fewer than two distinct vertices, or any exception; the record is then
        /// read the long way, which gives the shapes, or none, and the reasons.
        /// </summary>
        internal static bool TryFastShape(
            byte[] bytes,
            int start,
            int end,
            string type,
            Tolerance tolerance,
            TextDecoding decoding,
            out object shape
        )
        {
            bool read;

            try
            {
                switch (type)
                {
                    case "LINE":
                        read = Reading.FastLine(bytes, start, end, tolerance, out shape);
                        break;
                    case "CIRCLE":
                        read = Reading.FastCircle(bytes, start, end, tolerance, out shape);
                        break;
                    case "ARC":
                        read = Reading.FastArc(bytes, start, end, tolerance, out shape);
                        break;
                    case "LWPOLYLINE":
                        read = Reading.FastLightweight(bytes, start, end, tolerance, out shape);
                        break;
                    case "TEXT":
                        read = Reading.FastText(bytes, start, end, false, decoding, out shape);
                        break;
                    case "MTEXT":
                        read = Reading.FastText(bytes, start, end, true, decoding, out shape);
                        break;
                    default:
                        shape = null;
                        return false;
                }
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                shape = null;
                return false;
            }

            return read;
        }

        /// <summary>
        /// Whether an entity type is one <see cref="DxfReader"/> reads into shapes (other than an INSERT, which places its
        /// block): any other type (HATCH, DIMENSION, ATTDEF, ATTRIB, VIEWPORT, REGION and the rest) produces no shapes when an
        /// INSERT is placed.
        /// </summary>
        internal static bool IsReadEntityType(string type)
        {
            switch (type)
            {
                case "POINT":
                case "LINE":
                case "RAY":
                case "XLINE":
                case "CIRCLE":
                case "ARC":
                case "ELLIPSE":
                case "SPLINE":
                case "LWPOLYLINE":
                case "POLYLINE":
                case "3DFACE":
                case "SOLID":
                case "TRACE":
                case "TEXT":
                case "MTEXT":
                case "LEADER":
                case "MULTILEADER":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// A guaranteed conservative axis-aligned bounding box in the record's own coordinates, read straight from its bytes
        /// without constructing shapes or decoding text strings, for <see cref="DxfFile"/> to bound a block without placing it.
        /// Includes degenerate curves (such as a zero-length LINE or tiny CIRCLE) so scaling an INSERT up cannot reveal geometry
        /// outside the returned box. Returns <c>false</c> when the entity type is not handled by the fast path or any number or
        /// group code cannot be read cleanly, in which case the caller falls back to reading the record the long way.
        /// </summary>
        internal static bool TryFastBounds(
            byte[] bytes,
            int start,
            int end,
            string type,
            out GeoAabb3 box,
            out bool empty
        )
        {
            box = GeoAabb3.Empty;
            empty = false;

            try
            {
                switch (type)
                {
                    case "LINE":
                        return Reading.FastLineBounds(bytes, start, end, out box, out empty);
                    case "POINT":
                    case "RAY":
                    case "XLINE":
                        return Reading.FastPointBounds(bytes, start, end, out box, out empty);
                    case "CIRCLE":
                        return Reading.FastRoundBounds(bytes, start, end, false, out box, out empty);
                    case "ARC":
                        return Reading.FastRoundBounds(bytes, start, end, true, out box, out empty);
                    case "LWPOLYLINE":
                        return Reading.FastLightweightBounds(bytes, start, end, out box, out empty);
                    case "TEXT":
                        return Reading.FastTextBounds(bytes, start, end, false, out box, out empty);
                    case "MTEXT":
                        return Reading.FastTextBounds(bytes, start, end, true, out box, out empty);
                    case "SOLID":
                    case "TRACE":
                        return Reading.FastQuadBounds(bytes, start, end, true, out box, out empty);
                    case "3DFACE":
                        return Reading.FastQuadBounds(bytes, start, end, false, out box, out empty);
                    case "ELLIPSE":
                        return Reading.FastEllipseBounds(bytes, start, end, out box, out empty);
                    default:
                        return false;
                }
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                box = GeoAabb3.Empty;
                empty = false;
                return false;
            }
        }

        private sealed partial class Reading
        {
            /// <summary>A LINE: its two points, the segment of space between them.</summary>
            internal static bool FastLine(byte[] b, int start, int end, Tolerance tolerance, out object shape)
            {
                shape = null;

                if (
                    !FastLinePoints(b, start, end, out GeoPoint3 first, out GeoPoint3 last, out bool incomplete)
                    || incomplete
                    || first.IsEqualTo(last, tolerance)
                )
                {
                    return false;
                }

                shape = new GeoLine3(first, last);
                return true;
            }

            /// <summary>Conservative box of a LINE directly from its bytes, keeping zero-length lines so scaling up stays bounded.</summary>
            internal static bool FastLineBounds(byte[] b, int start, int end, out GeoAabb3 box, out bool empty)
            {
                box = GeoAabb3.Empty;
                empty = false;

                if (!FastLinePoints(b, start, end, out GeoPoint3 first, out GeoPoint3 last, out bool incomplete))
                {
                    return false;
                }

                if (incomplete)
                {
                    empty = true;
                    return true;
                }

                box = new GeoAabb3(first, last);
                return true;
            }

            private static bool FastLinePoints(
                byte[] b,
                int start,
                int end,
                out GeoPoint3 first,
                out GeoPoint3 last,
                out bool incomplete
            )
            {
                first = default(GeoPoint3);
                last = default(GeoPoint3);
                incomplete = false;
                double x0 = 0.0,
                    y0 = 0.0,
                    z0 = 0.0,
                    x1 = 0.0,
                    y1 = 0.0,
                    z1 = 0.0;
                int have = 0;
                var groups = new Groups(b, start, end);

                while (groups.Next(out int code, out int from, out int to))
                {
                    if (IsReal(code))
                    {
                        if (!DxfFastNumber.TryReal(b, from, to, out double v))
                        {
                            return false;
                        }

                        switch (code)
                        {
                            case 10:
                                First(ref have, 1, ref x0, v);
                                break;
                            case 20:
                                First(ref have, 2, ref y0, v);
                                break;
                            case 30:
                                First(ref have, 4, ref z0, v);
                                break;
                            case 11:
                                First(ref have, 8, ref x1, v);
                                break;
                            case 21:
                                First(ref have, 16, ref y1, v);
                                break;
                            case 31:
                                First(ref have, 32, ref z1, v);
                                break;
                        }
                    }
                    else if (IsWhole(code) && !DxfFastNumber.TryWhole(b, from, to, out _))
                    {
                        return false;
                    }
                }

                if (groups.Failed)
                {
                    return false;
                }

                if ((have & 7) == 0 || (have & 56) == 0)
                {
                    incomplete = true;
                    return true;
                }

                first = new GeoPoint3(x0, y0, z0);
                last = new GeoPoint3(x1, y1, z1);
                return true;
            }

            /// <summary>Conservative box of a POINT, RAY or XLINE directly from its bytes (its origin point).</summary>
            internal static bool FastPointBounds(byte[] b, int start, int end, out GeoAabb3 box, out bool empty)
            {
                box = GeoAabb3.Empty;
                empty = false;
                double x = 0.0,
                    y = 0.0,
                    z = 0.0;
                int have = 0;
                var groups = new Groups(b, start, end);

                while (groups.Next(out int code, out int from, out int to))
                {
                    if (IsReal(code))
                    {
                        if (!DxfFastNumber.TryReal(b, from, to, out double v))
                        {
                            return false;
                        }

                        switch (code)
                        {
                            case 10:
                                First(ref have, 1, ref x, v);
                                break;
                            case 20:
                                First(ref have, 2, ref y, v);
                                break;
                            case 30:
                                First(ref have, 4, ref z, v);
                                break;
                        }
                    }
                    else if (IsWhole(code) && !DxfFastNumber.TryWhole(b, from, to, out _))
                    {
                        return false;
                    }
                }

                if (groups.Failed)
                {
                    return false;
                }

                if ((have & 7) == 0)
                {
                    empty = true;
                    return true;
                }

                var point = new GeoPoint3(x, y, z);
                box = new GeoAabb3(point, point);
                return true;
            }

            /// <summary>Conservative box of a CIRCLE or ARC directly from its bytes.</summary>
            internal static bool FastRoundBounds(
                byte[] b,
                int start,
                int end,
                bool arc,
                out GeoAabb3 box,
                out bool empty
            )
            {
                box = GeoAabb3.Empty;
                empty = false;

                if (
                    !FastRound(
                        b,
                        start,
                        end,
                        arc,
                        out GeoPoint3 centre,
                        out double radius,
                        out double startDegrees,
                        out double endDegrees,
                        out Ocs ocs
                    )
                )
                {
                    return false;
                }

                if (!(radius >= 0.0))
                {
                    empty = true;
                    return true;
                }

                if (arc && radius > 0.0 && (ocs.IsWorld || IsDown(ocs.Normal)))
                {
                    double from = startDegrees * (Math.PI / 180.0);
                    double to = endDegrees * (Math.PI / 180.0);
                    double span = (to - from) % (Math.PI * 2.0);

                    if (span < 0.0)
                    {
                        span += Math.PI * 2.0;
                    }

                    if (span == 0.0)
                    {
                        span = Math.PI * 2.0;
                    }

                    double x0 = centre.X + radius * Math.Cos(from);
                    double y0 = centre.Y + radius * Math.Sin(from);
                    double x1 = centre.X + radius * Math.Cos(from + span);
                    double y1 = centre.Y + radius * Math.Sin(from + span);
                    double minX = Math.Min(x0, x1);
                    double maxX = Math.Max(x0, x1);
                    double minY = Math.Min(y0, y1);
                    double maxY = Math.Max(y0, y1);

                    for (int quarter = 0; quarter < 4; quarter++)
                    {
                        double offset = (quarter * (Math.PI * 0.5) - from) % (Math.PI * 2.0);

                        if (offset < 0.0)
                        {
                            offset += Math.PI * 2.0;
                        }

                        if (offset <= span)
                        {
                            double qx =
                                quarter == 0 ? centre.X + radius
                                : quarter == 2 ? centre.X - radius
                                : centre.X;
                            double qy =
                                quarter == 1 ? centre.Y + radius
                                : quarter == 3 ? centre.Y - radius
                                : centre.Y;
                            minX = Math.Min(minX, qx);
                            maxX = Math.Max(maxX, qx);
                            minY = Math.Min(minY, qy);
                            maxY = Math.Max(maxY, qy);
                        }
                    }

                    GeoPoint3 a = ocs.World(minX, minY, centre.Z);
                    GeoPoint3 c = ocs.World(maxX, maxY, centre.Z);

                    if (!IsFinite(a) || !IsFinite(c))
                    {
                        return false;
                    }

                    box = new GeoAabb3(a, c);
                    return true;
                }

                GeoPoint3 world = ocs.World(centre);
                GeoVector3 n = ocs.Normal;
                double reachX = radius * Math.Sqrt(Math.Max(0.0, 1.0 - n.X * n.X));
                double reachY = radius * Math.Sqrt(Math.Max(0.0, 1.0 - n.Y * n.Y));
                double reachZ = radius * Math.Sqrt(Math.Max(0.0, 1.0 - n.Z * n.Z));
                var lo = new GeoPoint3(world.X - reachX, world.Y - reachY, world.Z - reachZ);
                var hi = new GeoPoint3(world.X + reachX, world.Y + reachY, world.Z + reachZ);

                if (!IsFinite(lo) || !IsFinite(hi))
                {
                    return false;
                }

                box = new GeoAabb3(lo, hi);
                return true;
            }

            /// <summary>A CIRCLE: its centre, radius and extrusion, the circle of space about that normal.</summary>
            internal static bool FastCircle(byte[] b, int start, int end, Tolerance tolerance, out object shape)
            {
                shape = null;

                if (
                    !FastRound(b, start, end, false, out GeoPoint3 centre, out double radius, out _, out _, out Ocs ocs)
                )
                {
                    return false;
                }

                if (!(radius > tolerance.EqualPoint))
                {
                    return false;
                }

                shape = new GeoCircle3(ocs.World(centre), ocs.Normal, radius);
                return true;
            }

            /// <summary>An ARC: its centre, radius, angles in degrees and extrusion, the arc of space about that normal.</summary>
            internal static bool FastArc(byte[] b, int start, int end, Tolerance tolerance, out object shape)
            {
                shape = null;

                if (
                    !FastRound(
                        b,
                        start,
                        end,
                        true,
                        out GeoPoint3 centre,
                        out double radius,
                        out double startDegrees,
                        out double endDegrees,
                        out Ocs ocs
                    )
                )
                {
                    return false;
                }

                if (!(radius > tolerance.EqualPoint))
                {
                    return false;
                }

                shape = SpaceArc(centre, radius, startDegrees, endDegrees, ocs);
                return true;
            }

            /// <summary>
            /// The groups a CIRCLE or an ARC is placed by: the centre (10, 20, 30, one of them at least), the radius (40) and,
            /// of an arc, its two angles (50, 51), each of them there; and the extrusion (210, 220, 230).
            /// </summary>
            private static bool FastRound(
                byte[] b,
                int start,
                int end,
                bool arc,
                out GeoPoint3 centre,
                out double radius,
                out double startDegrees,
                out double endDegrees,
                out Ocs ocs
            )
            {
                centre = default(GeoPoint3);
                radius = 0.0;
                startDegrees = 0.0;
                endDegrees = 0.0;
                ocs = default(Ocs);
                double x = 0.0,
                    y = 0.0,
                    z = 0.0,
                    nx = 0.0,
                    ny = 0.0,
                    nz = 0.0;
                int have = 0;
                var groups = new Groups(b, start, end);

                while (groups.Next(out int code, out int from, out int to))
                {
                    if (IsReal(code))
                    {
                        if (!DxfFastNumber.TryReal(b, from, to, out double v))
                        {
                            return false;
                        }

                        switch (code)
                        {
                            case 10:
                                First(ref have, 1, ref x, v);
                                break;
                            case 20:
                                First(ref have, 2, ref y, v);
                                break;
                            case 30:
                                First(ref have, 4, ref z, v);
                                break;
                            case 40:
                                First(ref have, 8, ref radius, v);
                                break;
                            case 50:
                                First(ref have, 16, ref startDegrees, v);
                                break;
                            case 51:
                                First(ref have, 32, ref endDegrees, v);
                                break;
                            case 210:
                                First(ref have, 64, ref nx, v);
                                break;
                            case 220:
                                First(ref have, 128, ref ny, v);
                                break;
                            case 230:
                                First(ref have, 256, ref nz, v);
                                break;
                        }
                    }
                    else if (IsWhole(code) && !DxfFastNumber.TryWhole(b, from, to, out _))
                    {
                        return false;
                    }
                }

                if (groups.Failed || (have & 7) == 0 || (have & 8) == 0 || (arc && (have & 48) != 48))
                {
                    return false;
                }

                centre = new GeoPoint3(x, y, z);
                ocs = new Ocs((have & 448) == 0 ? new GeoVector3(0.0, 0.0, 1.0) : Extrusion(nx, ny, nz));
                return true;
            }

            /// <summary>
            /// A LWPOLYLINE: its vertices (each 10, 20) and their bulges (42) in the plane of its extrusion at its elevation
            /// (38), closed where the flag 1 of group 70 is set, made a chain or a loop of space as
            /// <see cref="ReadLightweight"/> makes it.
            /// </summary>
            internal static bool FastLightweight(byte[] b, int start, int end, Tolerance tolerance, out object shape)
            {
                shape = null;

                if (
                    !FastLightweightData(
                        b,
                        start,
                        end,
                        out List<GeoPoint3> points,
                        out List<double> bulges,
                        out double elevation,
                        out int flags,
                        out Ocs ocs
                    )
                    || points == null
                )
                {
                    return false;
                }

                // The vertices lie at the elevation, in the plane of the extrusion, and are turned into the world.
                for (int i = 0; i < points.Count; i++)
                {
                    points[i] = new GeoPoint3(points[i].X, points[i].Y, elevation);

                    if (!ocs.IsWorld)
                    {
                        points[i] = ocs.World(points[i]);
                    }
                }

                int opened = 0;

                return TryChain(
                    tolerance,
                    null,
                    false,
                    points,
                    bulges,
                    (flags & 1) != 0,
                    false,
                    ocs.Normal,
                    true,
                    out shape,
                    ref opened
                );
            }

            /// <summary>Conservative box of a LWPOLYLINE (vertices and any bulge arcs) directly from its bytes.</summary>
            internal static bool FastLightweightBounds(byte[] b, int start, int end, out GeoAabb3 box, out bool empty)
            {
                box = GeoAabb3.Empty;
                empty = false;

                if (
                    !FastLightweightData(
                        b,
                        start,
                        end,
                        out List<GeoPoint3> points,
                        out List<double> bulges,
                        out double elevation,
                        out int flags,
                        out Ocs ocs
                    )
                )
                {
                    return false;
                }

                if (points == null || points.Count == 0)
                {
                    empty = true;
                    return true;
                }

                double minX = double.PositiveInfinity;
                double minY = double.PositiveInfinity;
                double maxX = double.NegativeInfinity;
                double maxY = double.NegativeInfinity;

                for (int i = 0; i < points.Count; i++)
                {
                    GeoPoint3 p = points[i];
                    minX = Math.Min(minX, p.X);
                    maxX = Math.Max(maxX, p.X);
                    minY = Math.Min(minY, p.Y);
                    maxY = Math.Max(maxY, p.Y);
                }

                bool closed = (flags & 1) != 0;
                int edges = closed ? points.Count : points.Count - 1;

                for (int i = 0; i < edges; i++)
                {
                    double bulge = bulges[i];

                    if (bulge == 0.0)
                    {
                        continue;
                    }

                    GeoPoint3 p0 = points[i];
                    GeoPoint3 p1 = points[(i + 1) % points.Count];
                    double dx = p1.X - p0.X;
                    double dy = p1.Y - p0.Y;
                    double chord = Math.Sqrt(dx * dx + dy * dy);

                    if (!(chord > 0.0))
                    {
                        continue;
                    }

                    double absBulge = Math.Abs(bulge);

                    if (absBulge <= 1.0)
                    {
                        double sagitta = absBulge * chord * 0.5;
                        minX = Math.Min(minX, Math.Min(p0.X, p1.X) - sagitta);
                        maxX = Math.Max(maxX, Math.Max(p0.X, p1.X) + sagitta);
                        minY = Math.Min(minY, Math.Min(p0.Y, p1.Y) - sagitta);
                        maxY = Math.Max(maxY, Math.Max(p0.Y, p1.Y) + sagitta);
                    }
                    else
                    {
                        double radius = chord * (1.0 + bulge * bulge) / (4.0 * absBulge);
                        double offset = chord * (1.0 - bulge * bulge) / (4.0 * bulge);
                        double cx = (p0.X + p1.X) * 0.5 - (dy / chord) * offset;
                        double cy = (p0.Y + p1.Y) * 0.5 + (dx / chord) * offset;

                        if (
                            double.IsNaN(radius)
                            || double.IsInfinity(radius)
                            || double.IsNaN(cx)
                            || double.IsInfinity(cx)
                            || double.IsNaN(cy)
                            || double.IsInfinity(cy)
                        )
                        {
                            return false;
                        }

                        minX = Math.Min(minX, cx - radius);
                        maxX = Math.Max(maxX, cx + radius);
                        minY = Math.Min(minY, cy - radius);
                        maxY = Math.Max(maxY, cy + radius);
                    }
                }

                if (ocs.IsWorld)
                {
                    var lo = new GeoPoint3(minX, minY, elevation);
                    var hi = new GeoPoint3(maxX, maxY, elevation);

                    if (!IsFinite(lo) || !IsFinite(hi))
                    {
                        return false;
                    }

                    box = new GeoAabb3(lo, hi);
                    return true;
                }

                GeoPoint3 c0 = ocs.World(minX, minY, elevation);
                GeoPoint3 c1 = ocs.World(maxX, minY, elevation);
                GeoPoint3 c2 = ocs.World(minX, maxY, elevation);
                GeoPoint3 c3 = ocs.World(maxX, maxY, elevation);

                if (!IsFinite(c0) || !IsFinite(c1) || !IsFinite(c2) || !IsFinite(c3))
                {
                    return false;
                }

                box = new GeoAabb3(c0, c1).Union(c2).Union(c3);
                return true;
            }

            private static bool FastLightweightData(
                byte[] b,
                int start,
                int end,
                out List<GeoPoint3> points,
                out List<double> bulges,
                out double elevation,
                out int flags,
                out Ocs ocs
            )
            {
                points = null;
                bulges = null;
                elevation = 0.0;
                flags = 0;
                ocs = default(Ocs);
                double nx = 0.0,
                    ny = 0.0,
                    nz = 0.0;
                int have = 0;
                bool atVertex = false;
                var groups = new Groups(b, start, end);

                while (groups.Next(out int code, out int from, out int to))
                {
                    if (IsReal(code))
                    {
                        if (!DxfFastNumber.TryReal(b, from, to, out double v))
                        {
                            return false;
                        }

                        switch (code)
                        {
                            case 10:
                                if (points == null)
                                {
                                    // The lists are a thread's own, emptied for each polyline: the shape made of them copies what
                                    // it keeps, and a list of its own for the vertices of each polyline was some 450 bytes of
                                    // garbage, with its room for the bulges.
                                    points = ScratchPoints();
                                    bulges = ScratchBulges();
                                }

                                points.Add(new GeoPoint3(v, 0.0, 0.0));
                                bulges.Add(0.0);
                                atVertex = true;
                                break;
                            case 20:
                                if (atVertex)
                                {
                                    GeoPoint3 last = points[points.Count - 1];
                                    points[points.Count - 1] = new GeoPoint3(last.X, v, 0.0);
                                }

                                break;
                            case 42:
                                if (atVertex)
                                {
                                    bulges[bulges.Count - 1] = v;
                                }

                                break;
                            case 38:
                                First(ref have, 1, ref elevation, v);
                                break;
                            case 210:
                                First(ref have, 2, ref nx, v);
                                break;
                            case 220:
                                First(ref have, 4, ref ny, v);
                                break;
                            case 230:
                                First(ref have, 8, ref nz, v);
                                break;
                        }
                    }
                    else if (IsWhole(code))
                    {
                        if (!DxfFastNumber.TryWhole(b, from, to, out int n))
                        {
                            return false;
                        }

                        if (code == 70 && (have & 16) == 0)
                        {
                            have |= 16;
                            flags = n;
                        }
                    }
                }

                if (groups.Failed)
                {
                    return false;
                }

                ocs = new Ocs((have & 14) == 0 ? new GeoVector3(0.0, 0.0, 1.0) : Extrusion(nx, ny, nz));
                return true;
            }

            /// <summary>
            /// A TEXT or an MTEXT: where it stands, how tall, turned and wide, and its words, as <see cref="ReadText"/> reads it
            /// from the groups. An MTEXT's own groups are those before an object embedded in it (the first 101), as there; the
            /// groups after it are checked for a number and no more. The words are made of the bytes as the file's decoding
            /// reads the text of a group, then taken through the reader's own functions.
            /// </summary>
            internal static bool FastText(
                byte[] b,
                int start,
                int end,
                bool multiline,
                TextDecoding decoding,
                out object shape
            )
            {
                shape = null;
                double x = 0.0,
                    y = 0.0,
                    z = 0.0,
                    ax = 0.0,
                    ay = 0.0,
                    az = 0.0,
                    height = 0.0,
                    factor = 0.0,
                    degrees = 0.0,
                    nx = 0.0,
                    ny = 0.0,
                    nz = 0.0;
                int have = 0;
                int horizontal = 0;
                int vertical = 0;
                string first = null;
                StringBuilder pieces = null;
                bool embedded = false;
                var groups = new Groups(b, start, end);

                while (groups.Next(out int code, out int from, out int to))
                {
                    if (IsReal(code))
                    {
                        if (!DxfFastNumber.TryReal(b, from, to, out double v))
                        {
                            return false;
                        }

                        if (embedded)
                        {
                            continue;
                        }

                        switch (code)
                        {
                            case 10:
                                First(ref have, 1, ref x, v);
                                break;
                            case 20:
                                First(ref have, 2, ref y, v);
                                break;
                            case 30:
                                First(ref have, 4, ref z, v);
                                break;
                            case 11:
                                First(ref have, 8, ref ax, v);
                                break;
                            case 21:
                                First(ref have, 16, ref ay, v);
                                break;
                            case 31:
                                First(ref have, 32, ref az, v);
                                break;
                            case 40:
                                First(ref have, 64, ref height, v);
                                break;
                            case 41:
                                First(ref have, 128, ref factor, v);
                                break;
                            case 50:
                                First(ref have, 256, ref degrees, v);
                                break;
                            case 210:
                                First(ref have, 512, ref nx, v);
                                break;
                            case 220:
                                First(ref have, 1024, ref ny, v);
                                break;
                            case 230:
                                First(ref have, 2048, ref nz, v);
                                break;
                        }
                    }
                    else if (IsWhole(code))
                    {
                        if (!DxfFastNumber.TryWhole(b, from, to, out int n))
                        {
                            return false;
                        }

                        if (!embedded && code == 72 && (have & 4096) == 0)
                        {
                            have |= 4096;
                            horizontal = n;
                        }
                        else if (!embedded && code == 73 && (have & 8192) == 0)
                        {
                            have |= 8192;
                            vertical = n;
                        }
                    }
                    else if (embedded)
                    {
                        continue;
                    }
                    else if (code == 101 && multiline)
                    {
                        embedded = true;
                    }
                    else if (code == 1 && first == null)
                    {
                        first = decoding.GetString(b, from, to - from);
                    }
                    else if (code == 3 && multiline)
                    {
                        pieces = pieces ?? new StringBuilder();
                        pieces.Append(decoding.GetString(b, from, to - from));
                    }
                }

                // The point, as the reader takes it, a part the file leaves out being nought, and the height, above nought.
                if (groups.Failed || (have & 7) == 0 || (have & 64) == 0 || !(height > 0.0))
                {
                    return false;
                }

                var at = new GeoPoint3(x, y, z);
                GeoVector3 normal = (have & 3584) == 0 ? new GeoVector3(0.0, 0.0, 1.0) : Extrusion(nx, ny, nz);
                var ocs = new Ocs(normal);
                double rotation;
                double widthFactor = 1.0;
                double width = 0.0;
                string value;

                if (multiline)
                {
                    var direction = new GeoVector3(ax, ay, az);
                    rotation =
                        (have & 56) != 0 && direction.Length > 0.0
                            ? Math.Atan2(direction.DotProduct(ocs.V), direction.DotProduct(ocs.U))
                            : degrees * Math.PI / 180.0;
                    width = Math.Max(0.0, (have & 128) != 0 ? factor : 0.0);
                    value = MText(
                        pieces == null ? first ?? string.Empty : pieces.Append(first ?? string.Empty).ToString()
                    );
                }
                else
                {
                    bool fromFirst = vertical == 0 && (horizontal == 0 || horizontal == 3 || horizontal == 5);

                    if (!fromFirst && (have & 56) != 0)
                    {
                        at = new GeoPoint3(ax, ay, az);
                    }

                    at = ocs.World(at);
                    rotation = degrees * Math.PI / 180.0;
                    double given = (have & 128) != 0 ? factor : 1.0;
                    widthFactor = given > 0.0 ? given : 1.0;
                    value = OneLine(Signs(Decode(Carets(first ?? string.Empty)), false));
                }

                shape = DxfText.Read(at, normal, height, DxfText.Turn(rotation), value, multiline, widthFactor, width);
                return true;
            }

            /// <summary>Conservative box of a TEXT or MTEXT directly from its bytes, without decoding its words.</summary>
            internal static bool FastTextBounds(
                byte[] b,
                int start,
                int end,
                bool multiline,
                out GeoAabb3 box,
                out bool empty
            )
            {
                box = GeoAabb3.Empty;
                empty = false;
                double x = 0.0,
                    y = 0.0,
                    z = 0.0,
                    ax = 0.0,
                    ay = 0.0,
                    az = 0.0,
                    height = 0.0,
                    nx = 0.0,
                    ny = 0.0,
                    nz = 0.0;
                int have = 0;
                int horizontal = 0;
                int vertical = 0;
                bool embedded = false;
                var groups = new Groups(b, start, end);

                while (groups.Next(out int code, out int from, out int to))
                {
                    if (IsReal(code))
                    {
                        if (!DxfFastNumber.TryReal(b, from, to, out double v))
                        {
                            return false;
                        }

                        if (embedded)
                        {
                            continue;
                        }

                        switch (code)
                        {
                            case 10:
                                First(ref have, 1, ref x, v);
                                break;
                            case 20:
                                First(ref have, 2, ref y, v);
                                break;
                            case 30:
                                First(ref have, 4, ref z, v);
                                break;
                            case 11:
                                First(ref have, 8, ref ax, v);
                                break;
                            case 21:
                                First(ref have, 16, ref ay, v);
                                break;
                            case 31:
                                First(ref have, 32, ref az, v);
                                break;
                            case 40:
                                First(ref have, 64, ref height, v);
                                break;
                            case 210:
                                First(ref have, 512, ref nx, v);
                                break;
                            case 220:
                                First(ref have, 1024, ref ny, v);
                                break;
                            case 230:
                                First(ref have, 2048, ref nz, v);
                                break;
                        }
                    }
                    else if (IsWhole(code))
                    {
                        if (!DxfFastNumber.TryWhole(b, from, to, out int n))
                        {
                            return false;
                        }

                        if (!embedded && code == 72 && (have & 4096) == 0)
                        {
                            have |= 4096;
                            horizontal = n;
                        }
                        else if (!embedded && code == 73 && (have & 8192) == 0)
                        {
                            have |= 8192;
                            vertical = n;
                        }
                    }
                    else if (!embedded && code == 101 && multiline)
                    {
                        embedded = true;
                    }
                }

                if (groups.Failed)
                {
                    return false;
                }

                if ((have & 7) == 0 || (have & 64) == 0 || !(height > 0.0))
                {
                    empty = true;
                    return true;
                }

                var at = new GeoPoint3(x, y, z);

                if (!multiline)
                {
                    bool fromFirst = vertical == 0 && (horizontal == 0 || horizontal == 3 || horizontal == 5);

                    if (!fromFirst && (have & 56) != 0)
                    {
                        at = new GeoPoint3(ax, ay, az);
                    }

                    var ocs = new Ocs((have & 3584) == 0 ? new GeoVector3(0.0, 0.0, 1.0) : Extrusion(nx, ny, nz));
                    at = ocs.World(at);
                }

                if (!IsFinite(at))
                {
                    return false;
                }

                box = new GeoAabb3(at, at);
                return true;
            }

            /// <summary>Conservative box of a SOLID, TRACE (in OCS) or 3DFACE (in world coordinates) directly from its bytes.</summary>
            internal static bool FastQuadBounds(
                byte[] b,
                int start,
                int end,
                bool inOcs,
                out GeoAabb3 box,
                out bool empty
            )
            {
                box = GeoAabb3.Empty;
                empty = false;
                double x0 = 0.0,
                    y0 = 0.0,
                    z0 = 0.0,
                    x1 = 0.0,
                    y1 = 0.0,
                    z1 = 0.0,
                    x2 = 0.0,
                    y2 = 0.0,
                    z2 = 0.0,
                    x3 = 0.0,
                    y3 = 0.0,
                    z3 = 0.0,
                    nx = 0.0,
                    ny = 0.0,
                    nz = 0.0;
                int have = 0;
                var groups = new Groups(b, start, end);

                while (groups.Next(out int code, out int from, out int to))
                {
                    if (IsReal(code))
                    {
                        if (!DxfFastNumber.TryReal(b, from, to, out double v))
                        {
                            return false;
                        }

                        switch (code)
                        {
                            case 10:
                                First(ref have, 1 << 0, ref x0, v);
                                break;
                            case 20:
                                First(ref have, 1 << 1, ref y0, v);
                                break;
                            case 30:
                                First(ref have, 1 << 2, ref z0, v);
                                break;
                            case 11:
                                First(ref have, 1 << 3, ref x1, v);
                                break;
                            case 21:
                                First(ref have, 1 << 4, ref y1, v);
                                break;
                            case 31:
                                First(ref have, 1 << 5, ref z1, v);
                                break;
                            case 12:
                                First(ref have, 1 << 6, ref x2, v);
                                break;
                            case 22:
                                First(ref have, 1 << 7, ref y2, v);
                                break;
                            case 32:
                                First(ref have, 1 << 8, ref z2, v);
                                break;
                            case 13:
                                First(ref have, 1 << 9, ref x3, v);
                                break;
                            case 23:
                                First(ref have, 1 << 10, ref y3, v);
                                break;
                            case 33:
                                First(ref have, 1 << 11, ref z3, v);
                                break;
                            case 210:
                                First(ref have, 1 << 12, ref nx, v);
                                break;
                            case 220:
                                First(ref have, 1 << 13, ref ny, v);
                                break;
                            case 230:
                                First(ref have, 1 << 14, ref nz, v);
                                break;
                        }
                    }
                    else if (IsWhole(code) && !DxfFastNumber.TryWhole(b, from, to, out _))
                    {
                        return false;
                    }
                }

                if (groups.Failed)
                {
                    return false;
                }

                if ((have & 7) == 0 || (have & (7 << 3)) == 0 || (have & (7 << 6)) == 0)
                {
                    empty = true;
                    return true;
                }

                bool hasFourth = (have & (7 << 9)) != 0;
                var p0 = new GeoPoint3(x0, y0, z0);
                var p1 = new GeoPoint3(x1, y1, inOcs && (have & (1 << 5)) == 0 ? z0 : z1);
                var p2 = new GeoPoint3(x2, y2, inOcs && (have & (1 << 8)) == 0 ? z0 : z2);
                var p3 = hasFourth ? new GeoPoint3(x3, y3, inOcs && (have & (1 << 11)) == 0 ? z0 : z3) : p2;

                if (inOcs)
                {
                    var ocs = new Ocs((have & (7 << 12)) == 0 ? new GeoVector3(0.0, 0.0, 1.0) : Extrusion(nx, ny, nz));
                    p0 = ocs.World(p0);
                    p1 = ocs.World(p1);
                    p2 = ocs.World(p2);
                    p3 = hasFourth ? ocs.World(p3) : p2;
                }

                if (!IsFinite(p0) || !IsFinite(p1) || !IsFinite(p2) || !IsFinite(p3))
                {
                    return false;
                }

                box = new GeoAabb3(p0, p1).Union(p2).Union(p3);
                return true;
            }

            /// <summary>Conservative box of an ELLIPSE (whole or partial) directly from its bytes.</summary>
            internal static bool FastEllipseBounds(byte[] b, int start, int end, out GeoAabb3 box, out bool empty)
            {
                box = GeoAabb3.Empty;
                empty = false;
                double cx = 0.0,
                    cy = 0.0,
                    cz = 0.0,
                    ax = 0.0,
                    ay = 0.0,
                    az = 0.0,
                    ratio = 0.0,
                    nx = 0.0,
                    ny = 0.0,
                    nz = 0.0;
                int have = 0;
                var groups = new Groups(b, start, end);

                while (groups.Next(out int code, out int from, out int to))
                {
                    if (IsReal(code))
                    {
                        if (!DxfFastNumber.TryReal(b, from, to, out double v))
                        {
                            return false;
                        }

                        switch (code)
                        {
                            case 10:
                                First(ref have, 1, ref cx, v);
                                break;
                            case 20:
                                First(ref have, 2, ref cy, v);
                                break;
                            case 30:
                                First(ref have, 4, ref cz, v);
                                break;
                            case 11:
                                First(ref have, 8, ref ax, v);
                                break;
                            case 21:
                                First(ref have, 16, ref ay, v);
                                break;
                            case 31:
                                First(ref have, 32, ref az, v);
                                break;
                            case 40:
                                First(ref have, 64, ref ratio, v);
                                break;
                            case 210:
                                First(ref have, 128, ref nx, v);
                                break;
                            case 220:
                                First(ref have, 256, ref ny, v);
                                break;
                            case 230:
                                First(ref have, 512, ref nz, v);
                                break;
                        }
                    }
                    else if (IsWhole(code) && !DxfFastNumber.TryWhole(b, from, to, out _))
                    {
                        return false;
                    }
                }

                if (groups.Failed)
                {
                    return false;
                }

                if ((have & 7) == 0 || (have & 56) == 0 || (have & 64) == 0 || !(ratio > 0.0) || ratio > 1.0 + 1E-9)
                {
                    empty = true;
                    return true;
                }

                var axis = new GeoVector3(ax, ay, az);
                double major = axis.Length;

                if (double.IsNaN(major) || double.IsInfinity(major))
                {
                    return false;
                }

                GeoVector3 normal = (have & 896) == 0 ? new GeoVector3(0.0, 0.0, 1.0) : Extrusion(nx, ny, nz);
                double reachX;
                double reachY;
                double reachZ;

                if (Math.Abs(axis.DotProduct(normal)) <= 1E-9 * major)
                {
                    double clamped = Math.Min(ratio, 1.0);
                    double mx = (normal.Y * az - normal.Z * ay) * clamped;
                    double my = (normal.Z * ax - normal.X * az) * clamped;
                    double mz = (normal.X * ay - normal.Y * ax) * clamped;
                    reachX = Math.Sqrt(ax * ax + mx * mx);
                    reachY = Math.Sqrt(ay * ay + my * my);
                    reachZ = Math.Sqrt(az * az + mz * mz);
                }
                else
                {
                    reachX = major;
                    reachY = major;
                    reachZ = major;
                }

                var lo = new GeoPoint3(cx - reachX, cy - reachY, cz - reachZ);
                var hi = new GeoPoint3(cx + reachX, cy + reachY, cz + reachZ);

                if (!IsFinite(lo) || !IsFinite(hi))
                {
                    return false;
                }

                box = new GeoAabb3(lo, hi);
                return true;
            }

            /// <summary>The most vertices a thread keeps room for between two polylines: a polyline of more than that gives its room back.</summary>
            private const int MostScratch = 4096;

            [ThreadStatic]
            private static List<GeoPoint3> _scratchPoints;

            [ThreadStatic]
            private static List<double> _scratchBulges;

            [ThreadStatic]
            private static List<GeoVector3> _scratchNormals;

            /// <summary>The thread's list for the vertices of the polyline being read, empty; the shapes made of it copy it.</summary>
            private static List<GeoPoint3> ScratchPoints()
            {
                List<GeoPoint3> list = _scratchPoints;

                if (list == null || list.Capacity > MostScratch)
                {
                    list = _scratchPoints = new List<GeoPoint3>(16);
                }

                list.Clear();
                return list;
            }

            /// <summary>The thread's list for the bulges of the polyline being read, empty.</summary>
            private static List<double> ScratchBulges()
            {
                List<double> list = _scratchBulges;

                if (list == null || list.Capacity > MostScratch)
                {
                    list = _scratchBulges = new List<double>(16);
                }

                list.Clear();
                return list;
            }

            /// <summary>The thread's list for the normals of the edges of the chain being made, empty.</summary>
            private static List<GeoVector3> ScratchNormals()
            {
                List<GeoVector3> list = _scratchNormals;

                if (list == null || list.Capacity > MostScratch)
                {
                    list = _scratchNormals = new List<GeoVector3>(16);
                }

                list.Clear();
                return list;
            }

            /// <summary>Takes a value for the first group of its code: <paramref name="seen"/> keeps which of them came.</summary>
            private static void First(ref int seen, int bit, ref double slot, double value)
            {
                if ((seen & bit) == 0)
                {
                    seen |= bit;
                    slot = value;
                }
            }

            /// <summary>Whether a group code holds a real, as <see cref="Record"/> reads it: 10 to 59, 110 to 149, 210 to 239.</summary>
            private static bool IsReal(int c) =>
                (c >= 10 && c <= 59) || (c >= 110 && c <= 149) || (c >= 210 && c <= 239);

            /// <summary>
            /// Whether a group code holds a whole number the reader checks for: 60 to 99, 170 to 179, 270 to 289, 370 to 379
            /// and 420 to 429, bar the colour (62), the line weight (370) and the true colour (420), which the look takes or
            /// leaves.
            /// </summary>
            private static bool IsWhole(int c) =>
                c != 62
                && c != 370
                && c != 420
                && (
                    (c >= 60 && c <= 99)
                    || (c >= 170 && c <= 179)
                    || (c >= 270 && c <= 289)
                    || (c >= 370 && c <= 379)
                    || (c >= 420 && c <= 429)
                );

            /// <summary>
            /// The groups of a record in bytes after its group 0, one at a time, comments (999) left out, as
            /// <c>DxfFile.GroupWalk</c> gives them: the code, and where its value is, a carriage return at the end of the
            /// line taken off. A code that is not a number stops it, <see cref="Failed"/> set.
            /// </summary>
            private struct Groups
            {
                private readonly byte[] _bytes;
                private readonly int _end;
                private int _at;

                internal Groups(byte[] bytes, int start, int end)
                {
                    _bytes = bytes;
                    _end = end;
                    Failed = false;

                    // The group 0 that names the record: its two lines.
                    _at = start;

                    for (int line = 0; line < 2 && _at < end; line++)
                    {
                        LineEnd(bytes, _at, end, out _at);
                    }
                }

                /// <summary>Whether a group code was not a number.</summary>
                internal bool Failed { get; private set; }

                internal bool Next(out int code, out int valueStart, out int valueEnd)
                {
                    byte[] bytes = _bytes;
                    int end = _end;
                    int at = _at;

                    while (at < end)
                    {
                        int codeEnd = LineEnd(bytes, at, end, out valueStart);

                        if (!Code(bytes, at, codeEnd, out code))
                        {
                            Failed = true;
                            break;
                        }

                        valueEnd = LineEnd(bytes, valueStart, end, out at);

                        if (code != 999)
                        {
                            _at = at;
                            return true;
                        }
                    }

                    _at = end;
                    code = 0;
                    valueStart = 0;
                    valueEnd = 0;
                    return false;
                }

                /// <summary>The end of the line from a byte, a carriage return before its line feed left out, and where the next begins.</summary>
                private static int LineEnd(byte[] bytes, int at, int end, out int next)
                {
                    int feed = at;

                    while (feed < end && bytes[feed] != (byte)'\n')
                    {
                        feed++;
                    }

                    next = feed < end ? feed + 1 : end;
                    return feed > at && bytes[feed - 1] == (byte)'\r' ? feed - 1 : feed;
                }

                /// <summary>A group code: a whole number of up to nine digits, a sign before it, padded with spaces or tabs.</summary>
                private static bool Code(byte[] bytes, int start, int end, out int code)
                {
                    code = 0;

                    while (start < end && (bytes[start] == (byte)' ' || bytes[start] == (byte)'\t'))
                    {
                        start++;
                    }

                    while (end > start && (bytes[end - 1] == (byte)' ' || bytes[end - 1] == (byte)'\t'))
                    {
                        end--;
                    }

                    bool negative = start < end && bytes[start] == (byte)'-';

                    if (negative)
                    {
                        start++;
                    }

                    if (start == end || end - start > 9)
                    {
                        return false;
                    }

                    for (int i = start; i < end; i++)
                    {
                        int d = bytes[i] - '0';

                        if (d < 0 || d > 9)
                        {
                            return false;
                        }

                        code = code * 10 + d;
                    }

                    code = negative ? -code : code;
                    return true;
                }
            }
        }
    }
}
