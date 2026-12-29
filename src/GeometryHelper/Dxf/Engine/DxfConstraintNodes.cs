using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The classes of the nodes of a constraint group (ACDBASSOC2DCONSTRAINTGROUP) that are known, and the groups each holds
    /// in its DXF past its byte, which the layout of AutoCAD 2018 (the version 2 of the group) and that of AutoCAD 2010 and
    /// 2007 (the version 1) share. The converter takes a group down from the one to the other and the DWG writer writes both.
    /// </summary>
    internal static class DxfConstraintNodes
    {
        private static readonly HashSet<string> Known = new HashSet<string>(StringComparer.Ordinal)
        {
            "AcConstrainedImplicitPoint",
            "AcConstrainedBoundedLine",
            "AcConstrainedArc",
            "AcConstrainedCircle",
            "AcConstrainedEllipse",
            "AcConstrainedBoundedEllipse",
            "AcConstrainedDatumLine",
            "AcConstrained2PointsConstructionLine",
            "AcPointCurveConstraint",
            "AcPointCoincidenceConstraint",
            "AcMidPointConstraint",
            "AcCenterPointConstraint",
            "AcConcentricConstraint",
            "AcColinearConstraint",
            "AcParallelConstraint",
            "AcPerpendicularConstraint",
            "AcTangentConstraint",
            "AcEqualLengthConstraint",
            "AcEqualRadiusConstraint",
            "AcFixedConstraint",
            "AcHorizontalConstraint",
            "AcVerticalConstraint",
            "AcSymmetricConstraint",
            "AcDistanceConstraint",
            "AcAngleConstraint",
            "Ac3PointAngleConstraint",
            "AcRadiusDiameterConstraint",
            "AcConstrainedPoint",
            "AcHelpParameter",
        };

        // The classes a spline, a block, an xline or a ray and a smooth constraint give: the library keeps them through its
        // saves, and writes no constraint of a block definition beside them.
        private static readonly HashSet<string> Kept = new HashSet<string>(StringComparer.Ordinal)
        {
            "AcConstrainedSpline",
            "AcConstrainedRigidSet",
            "AcConstrainedLine",
            "AcG2SmoothConstraint",
            "AcEqualCurvatureConstraint",
        };

        /// <summary>Whether <paramref name="kind"/> is the class of a node the library knows the groups of.</summary>
        internal static bool IsKnown(string kind) => Known.Contains(kind) || Kept.Contains(kind);

        /// <summary>Whether <paramref name="kind"/> is a class the library keeps but writes no constraint beside (<see cref="DxfConstraintSheet"/>).</summary>
        internal static bool IsOnlyKept(string kind) => Kept.Contains(kind);

        /// <summary>
        /// The codes of the groups a node of <paramref name="kind"/> holds past its byte, in the order of DXF; the circles and
        /// arcs of <paramref name="version2"/> have a fourth real after their three. Where what follows is told by a group (the
        /// lengths of the arrays of a spline, the count of the identifiers a smooth constraint or a rigid set names, the 280 of
        /// a distance, the 290 of a ray), <paramref name="last"/> gives the value of the group of the code asked for before: the caller takes
        /// each group as its code comes.
        /// </summary>
        internal static IEnumerable<int> FieldCodes(string kind, bool version2, Func<string> last)
        {
            // A count, never below 0; one past the groups there are ends at the first that is missing.
            int Count() => int.TryParse(last()?.Trim(), out int count) && count > 0 ? count : 0;

            var codes = new List<int>();

            void AddPoint(int code)
            {
                codes.AddRange(new[] { code, code + 10, code + 20 });
            }

            switch (kind)
            {
                case "AcHelpParameter":
                    // The parameter of a point on a curve, as of the two ends of an ellipse's axes, and a flag.
                    codes.AddRange(new[] { 40, 290 });
                    break;
                case "AcConstrainedPoint":
                    // The point of a TEXT or an MTEXT: its dependency and where it stands.
                    codes.AddRange(new[] { 330, 90 });
                    AddPoint(10);
                    break;
                case "AcConstrainedImplicitPoint":
                    codes.AddRange(new[] { 330, 90, 280, 90, 90 });
                    break;
                case "AcConstrainedBoundedLine":
                    codes.AddRange(new[] { 330, 90 });
                    AddPoint(10);
                    AddPoint(10);
                    codes.Add(290);

                    foreach (int code in codes)
                    {
                        yield return code;
                    }

                    // A ray (290 1) has its start alone, a segment its end too.
                    bool ray = last()?.Trim() == "1";
                    codes.Clear();
                    AddPoint(10);

                    if (!ray)
                    {
                        AddPoint(11);
                    }

                    break;
                case "AcConstrainedArc":
                case "AcConstrainedCircle":
                    codes.AddRange(new[] { 330, 90 });

                    for (int i = 0; i < 3; i++)
                    {
                        AddPoint(10);
                    }

                    for (int i = 0; i < (version2 ? 4 : 3); i++)
                    {
                        codes.Add(40);
                    }

                    if (kind == "AcConstrainedArc")
                    {
                        AddPoint(10);
                        AddPoint(11);
                    }

                    break;
                case "AcConstrainedEllipse":
                case "AcConstrainedBoundedEllipse":
                    // The centre, the major axis and the ratio, the same in both layouts; a bounded one adds its two end points.
                    codes.AddRange(new[] { 330, 90 });
                    AddPoint(10);
                    AddPoint(11);
                    codes.Add(40);

                    if (kind == "AcConstrainedBoundedEllipse")
                    {
                        AddPoint(10);
                        AddPoint(11);
                    }

                    break;
                case "AcConstrainedSpline":
                    // The pointer, a number, two flags, the degree and the knot tolerance; the knots, the weights and the
                    // control points, each with its length, its physical length and what it grows by; and the implicit points.
                    foreach (int code in new[] { 330, 90, 70, 70, 90, 40 })
                    {
                        yield return code;
                    }

                    for (int array = 0; array < 3; array++)
                    {
                        yield return 90;
                        int length = Count();
                        yield return 90;
                        yield return 90;

                        for (int i = 0; i < length; i++)
                        {
                            if (array < 2)
                            {
                                yield return 40;
                            }
                            else
                            {
                                yield return 10;
                                yield return 20;
                                yield return 30;
                            }
                        }
                    }

                    yield return 90;

                    for (int points = Count(); points > 0; points--)
                    {
                        yield return 90;
                    }

                    yield break;
                case "AcConstrainedRigidSet":
                    // The pointer, a number and a flag, the matrix of 4 by 4 by rows, and the identifiers of its members.
                    codes.AddRange(new[] { 330, 90, 290 });

                    for (int i = 0; i < 16; i++)
                    {
                        codes.Add(40);
                    }

                    codes.Add(90);

                    foreach (int code in codes)
                    {
                        yield return code;
                    }

                    for (int members = Count(); members > 0; members--)
                    {
                        yield return 90;
                    }

                    yield break;
                case "AcG2SmoothConstraint":
                    // A constraint made of others: its own number and flags, then the identifiers of its parts.
                    foreach (int code in new[] { 90, 290, 290, 90 })
                    {
                        yield return code;
                    }

                    for (int parts = Count(); parts > 0; parts--)
                    {
                        yield return 90;
                    }

                    yield break;
                case "AcConstrainedLine":
                case "AcConstrainedDatumLine":
                case "AcConstrained2PointsConstructionLine":
                    codes.AddRange(new[] { 330, 90 });
                    AddPoint(10);
                    AddPoint(10);
                    break;
                default:
                    codes.AddRange(new[] { 90, 290, 290 });

                    if (kind == "AcHorizontalConstraint" || kind == "AcVerticalConstraint")
                    {
                        codes.Add(90);
                    }
                    else if (
                        kind == "AcDistanceConstraint"
                        || kind == "AcAngleConstraint"
                        || kind == "Ac3PointAngleConstraint"
                        || kind == "AcRadiusDiameterConstraint"
                    )
                    {
                        codes.AddRange(new[] { 340, 340, 280 });
                    }

                    break;
            }

            foreach (int code in codes)
            {
                yield return code;
            }

            // A distance of 280 0, measured from point to point, has no direction (10), as AutoCAD writes an aligned one.
            if (kind == "AcDistanceConstraint" && last()?.Trim() != "0")
            {
                yield return 10;
                yield return 20;
                yield return 30;
            }
        }
    }
}
