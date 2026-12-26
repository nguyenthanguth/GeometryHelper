using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfHatch
    {
        /// <summary>
        /// The lines <see cref="GetHatchLinesData"/> gives, kept as the stretches the loops cut the pattern's lines into rather
        /// than one by one: a wall 30000 by 150 of AR-CONC draws 75 540 lines and is kept in about a seventh of the 2.4 MB they
        /// take. The HATCH keeps the stretches, not the lines, and gives them again while it is not changed; where it holds its
        /// lines already, those are used. What is given does not change when the HATCH is changed, erased or its file left, and
        /// may be laid by several threads at once.
        /// </summary>
        /// <returns>The lines, to be laid as often as asked.</returns>
        /// <exception cref="NotSupportedException">Thrown for a pattern the HATCH holds no lines of, as <see cref="EvaluateHatch"/> says.</exception>
        /// <exception cref="InvalidOperationException">Thrown as <see cref="EvaluateHatch"/> says.</exception>
        internal LineRuns HatchLineRuns()
        {
            Snapshot snapshot = Snap();

            if (snapshot.HatchLineRuns != null)
            {
                return snapshot.HatchLineRuns;
            }

            if (snapshot.HatchLines != null)
            {
                return new LineRuns(snapshot.HatchLines);
            }

            List<Stretches> sets = Kept(snapshot, out long count);

            foreach (Stretches stretches in sets)
            {
                stretches.Trim();
            }

            return snapshot.HatchLineRuns = new LineRuns(sets.ToArray(), (int)count);
        }

        /// <summary>The lines of a HATCH's pattern as <see cref="HatchLineRuns"/> gives them.</summary>
        internal sealed class LineRuns
        {
            private readonly GeoLine2[] _lines;
            private readonly Stretches[] _sets;

            internal LineRuns(GeoLine2[] lines)
            {
                _lines = lines;
                Count = lines.Length;
            }

            internal LineRuns(Array sets, int count)
            {
                _sets = (Stretches[])sets;
                Count = count;
            }

            /// <summary>How many lines there are, as <see cref="NumberOfHatchLines"/> counts them.</summary>
            internal int Count { get; }

            /// <summary>Gives each line, from its start to its end, in the order and to the bit of <see cref="GetHatchLineDataAt"/>.</summary>
            internal void Lay(Action<GeoPoint2, GeoPoint2> line)
            {
                if (_lines != null)
                {
                    foreach (GeoLine2 held in _lines)
                    {
                        line(held.StartPoint, held.EndPoint);
                    }

                    return;
                }

                foreach (Stretches stretches in _sets)
                {
                    stretches.Lay(line);
                }
            }

            /// <summary>
            /// Gives, in the order of <see cref="Lay"/>, the lines of the stretches whose two ends <paramref name="near"/> takes,
            /// without laying the others: each line lies between the ends of its stretch, in each coordinate. A line may be given
            /// that <paramref name="near"/> would not take itself, and none it would take is left out where it takes a stretch
            /// whenever it takes a part of it.
            /// </summary>
            internal void LayNear(Func<GeoPoint2, GeoPoint2, bool> near, Action<GeoPoint2, GeoPoint2> line)
            {
                if (_lines != null)
                {
                    foreach (GeoLine2 held in _lines)
                    {
                        if (near(held.StartPoint, held.EndPoint))
                        {
                            line(held.StartPoint, held.EndPoint);
                        }
                    }

                    return;
                }

                foreach (Stretches stretches in _sets)
                {
                    stretches.LayNear(near, line);
                }
            }
        }
    }
}
