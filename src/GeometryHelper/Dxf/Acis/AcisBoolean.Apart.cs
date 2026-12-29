using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Geometry;
using GeometryHelper.Internal;

namespace GeometryHelper.Dxf
{
    internal static partial class AcisBoolean
    {
        // How far apart the boxes of two faces stand, in tolerances, for a union to leave both as they are.
        private const double ApartMargin = 10.0;

        /// <summary>
        /// The union of bodies in one plane; null where nothing is left. A face whose box comes to no other's is left as it is,
        /// as AutoCAD leaves it, and the booleans run on those that meet: 500 boxes united one by one ran them on 125,000 faces.
        /// </summary>
        /// <exception cref="ArgumentException">Thrown when the bodies do not lie in one plane.</exception>
        internal static AcisBody Unite(IReadOnlyList<AcisBody> bodies, Tolerance tolerance)
        {
            List<AcisFace> faces = bodies.SelectMany(b => b.Faces).ToList();
            var frame = new Frame(faces[0].Origin, faces[0].Normal);
            double point = tolerance.EqualPoint;
            bool[] left = faces.Count < 2 ? new bool[faces.Count] : Alone(faces, frame.Normal, point);

            if (!left.Contains(true))
            {
                return Run(bodies, Array.Empty<AcisBody>(), Kind.Union, tolerance);
            }

            foreach (AcisBody body in bodies)
            {
                if (!Lies(body, frame, point))
                {
                    throw new ArgumentException("The regions do not lie in one plane.");
                }
            }

            var rest = new List<AcisBody>();
            var made = new List<AcisFace>();
            int at = 0;

            foreach (AcisBody body in bodies)
            {
                var met = new List<AcisFace>();

                foreach (AcisFace face in body.Faces)
                {
                    (left[at++] ? made : met).Add(face);
                }

                if (met.Count > 0)
                {
                    rest.Add(new AcisBody(met));
                }
            }

            if (rest.Count > 0)
            {
                // The faces that meet, their frame that of the first face of all, whose normal the answer takes.
                AcisBody answer = Run(rest, Array.Empty<AcisBody>(), Kind.Union, tolerance, frame);

                if (answer != null)
                {
                    made.AddRange(answer.Faces);
                }
            }

            // In the order an answer of the booleans is built in: from the left, then from the bottom.
            var flat = new Frame(default(AcisVec), frame.Normal);
            return new AcisBody(
                made.Select(f => new KeyValuePair<GeoPoint2, AcisFace>(CornerOf(f, flat, point), f))
                    .OrderBy(p => p.Key.X)
                    .ThenBy(p => p.Key.Y)
                    .Select(p => p.Value)
                    .ToList()
            );
        }

        // Which faces a union leaves as they are: those of the answer's side, not slivers the booleans would take for nothing,
        // whose box comes to no other face's.
        private static bool[] Alone(List<AcisFace> faces, AcisVec normal, double tolerance)
        {
            int count = faces.Count;
            var low = new[] { new double[count], new double[count], new double[count] };
            var high = new[] { new double[count], new double[count], new double[count] };
            var alone = new bool[count];
            double pad = 0.5 * ApartMargin * tolerance;

            for (int i = 0; i < count; i++)
            {
                AcisFace face = faces[i];
                (AcisVec min, AcisVec max) = face.Box;
                low[0][i] = min.X - pad;
                low[1][i] = min.Y - pad;
                low[2][i] = min.Z - pad;
                high[0][i] = max.X + pad;
                high[1][i] = max.Y + pad;
                high[2][i] = max.Z + pad;
                alone[i] = face.Normal.Dot(normal) > 0.0 && face.Area > 2.0 * tolerance * face.Perimeter;
            }

            // Swept along the axis with the fewest pairs.
            int along = 0;
            long fewest = long.MaxValue;

            for (int axis = 0; axis < 3; axis++)
            {
                var lows = (double[])low[axis].Clone();
                Array.Sort(lows);
                long pairs = Sweeps.Tried(lows, high[axis]);

                if (pairs < fewest)
                {
                    fewest = pairs;
                    along = axis;
                }
            }

            var order = new int[count];

            for (int i = 0; i < count; i++)
            {
                order[i] = i;
            }

            var starts = (double[])low[along].Clone();
            Array.Sort(starts, order);

            // Which pairs there are says nothing of their order, so faces that start together may be swept either way.
            for (int a = 0; a < count; a++)
            {
                int i = order[a];

                for (int b = a + 1; b < count && low[along][order[b]] <= high[along][i]; b++)
                {
                    int j = order[b];

                    if (
                        low[0][j] <= high[0][i]
                        && low[0][i] <= high[0][j]
                        && low[1][j] <= high[1][i]
                        && low[1][i] <= high[1][j]
                        && low[2][j] <= high[2][i]
                        && low[2][i] <= high[2][j]
                    )
                    {
                        alone[i] = false;
                        alone[j] = false;
                    }
                }
            }

            return alone;
        }

        // The lower left corner of the box of a face's outline in the plane, worked out once for a face and a normal.
        private static GeoPoint2 CornerOf(AcisFace face, Frame frame, double tolerance)
        {
            if (
                face.CornerNormal.X == frame.Normal.X
                && face.CornerNormal.Y == frame.Normal.Y
                && face.CornerNormal.Z == frame.Normal.Z
            )
            {
                return face.Corner;
            }

            AcisLoop outer = face.Loops.FirstOrDefault(l => !l.IsHole) ?? face.Loops[0];
            face.Corner = Corner(Flatten(outer, frame, new Sources(), tolerance).Vertices);
            face.CornerNormal = frame.Normal;
            return face.Corner;
        }
    }
}
