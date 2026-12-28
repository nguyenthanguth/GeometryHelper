using System;
using System.Collections.Generic;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dwg
{
    /// <content>The entities: each writes its data in the order of the file from the groups of its DXF record.</content>
    internal sealed partial class DwgObjectWriter
    {
        private static readonly double[] ZAxis = { 0.0, 0.0, 1.0 };

        private void Point2Default(double[] point, double[] basis)
        {
            _data.BitDoubleDefault(point[0], basis[0]);
            _data.BitDoubleDefault(point[1], basis[1]);
        }

        private void Point3Default(double[] point, double[] basis)
        {
            _data.BitDoubleDefault(point[0], basis[0]);
            _data.BitDoubleDefault(point[1], basis[1]);
            _data.BitDoubleDefault(point[2], basis[2]);
        }

        /// <summary>
        /// BE: the extrusion, a set bit alone for (0, 0, 1). AutoCAD writes some of those whole too, a clear bit and three
        /// bit doubles, by what it keeps of how the entity was made, which DXF does not say; both read the same.
        /// </summary>
        private void Extrusion(double[] extrusion) => _data.BitExtrusion(extrusion);

        private void WriteLine()
        {
            DwgGroups line = _record.Of("AcDbLine");
            double[] start = line.Point(10);
            double[] end = line.Point(11);
            bool flat = start[2] == 0.0 && end[2] == 0.0;
            _data.Bit(flat);
            _data.RawDouble(start[0]);
            _data.BitDoubleDefault(end[0], start[0]);
            _data.RawDouble(start[1]);
            _data.BitDoubleDefault(end[1], start[1]);

            if (!flat)
            {
                _data.RawDouble(start[2]);
                _data.BitDoubleDefault(end[2], start[2]);
            }

            _data.BitThickness(line.Double(39));
            Extrusion(line.Point(210, 0, 0, 1));
        }

        private void WriteCircle(bool arc)
        {
            DwgGroups circle = _record.Of("AcDbCircle");
            _data.Point3(circle.Point(10));
            _data.BitDouble(circle.Double(40));
            _data.BitThickness(circle.Double(39));
            Extrusion(circle.Point(210, 0, 0, 1));

            if (arc)
            {
                DwgGroups angles = _record.Of("AcDbArc");
                _data.BitDouble(Radians(angles.Double(50)));
                _data.BitDouble(Radians(angles.Double(51)));
            }
        }

        private void WritePoint()
        {
            DwgGroups point = _record.Of("AcDbPoint");
            _data.Point3(point.Point(10));
            _data.BitThickness(point.Double(39));
            Extrusion(point.Point(210, 0, 0, 1));
            _data.BitDouble(Radians(point.Double(50)));
        }

        private ulong _shapeStyle = ulong.MaxValue;

        /// <summary>
        /// The number of the shape of a SHAPE: group 70, as AutoCAD writes a shape whose file of shapes it does not find,
        /// or group 2 where that is a number, as 135; 0 where group 2 names the shape, which is not looked up.
        /// </summary>
        private static int ShapeNumber(DwgRecord record)
        {
            DwgGroups shape = record.Of("AcDbShape");

            if (shape.Has(70))
            {
                return shape.Int(70);
            }

            return
                int.TryParse(
                    shape.Text(2).Trim(),
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out int number
                )
                && number <= short.MaxValue
                ? number
                : 0;
        }

        /// <summary>
        /// The text style a SHAPE given by its number is of, which DXF does not say: the first of the table that is of a
        /// file of shapes (flag 1); 0 where there is none.
        /// </summary>
        private ulong ShapeStyle()
        {
            if (_shapeStyle == ulong.MaxValue)
            {
                _shapeStyle = 0;

                foreach (DwgRecord style in _drawing.Table("STYLE")?.Records ?? new List<DwgRecord>())
                {
                    if ((style.Of("AcDbTextStyleTableRecord").Int(70) & 1) != 0)
                    {
                        _shapeStyle = style.Handle;
                        break;
                    }
                }
            }

            return _shapeStyle;
        }

        /// <summary>A SHAPE: its place, size, turn, width, slant, thickness, number and extrusion, then its text style.</summary>
        private void WriteShape()
        {
            DwgGroups shape = _record.Of("AcDbShape");
            _data.Point3(shape.Point(10));
            _data.BitDouble(shape.Double(40));
            _data.BitDouble(Radians(shape.Double(50)));
            _data.BitDouble(shape.Double(41, 1.0));
            _data.BitDouble(Radians(shape.Double(51)));
            _data.BitDouble(shape.Double(39));
            _data.BitShort(ShapeNumber(_record));
            _data.Point3(shape.Point(210, 0, 0, 1));
            H(5, ShapeStyle());
        }

        private void WriteEllipse()
        {
            DwgGroups ellipse = _record.Of("AcDbEllipse");
            _data.Point3(ellipse.Point(10));
            _data.Point3(ellipse.Point(11, 1));
            _data.Point3(ellipse.Point(210, 0, 0, 1));
            _data.BitDouble(ellipse.Double(40, 1.0));
            _data.BitDouble(ellipse.Double(41));
            _data.BitDouble(ellipse.Double(42, 2 * Math.PI));
        }

        private void WriteRay()
        {
            DwgGroups ray = _record.Of(_record.Type == "RAY" ? "AcDbRay" : "AcDbXline");
            _data.Point3(ray.Point(10));
            _data.Point3(ray.Point(11, 1));
        }

        /// <summary>The points of <paramref name="code"/> in the order of the record, each its x, then the y and z that follow it.</summary>
        private static List<double[]> Points(DwgGroups groups, int code)
        {
            var points = new List<double[]>();

            foreach (KeyValuePair<int, string> group in groups.All)
            {
                if (group.Key == code)
                {
                    points.Add(new[] { DwgRecord.Double(group.Value), 0.0, 0.0 });
                }
                else if (points.Count > 0 && group.Key == code + 10)
                {
                    points[points.Count - 1][1] = DwgRecord.Double(group.Value);
                }
                else if (points.Count > 0 && group.Key == code + 20)
                {
                    points[points.Count - 1][2] = DwgRecord.Double(group.Value);
                }
            }

            return points;
        }

        private void WriteHelix()
        {
            WriteSpline();
            DwgGroups helix = _record.Of("AcDbHelix");
            _data.BitLong(helix.Int(90, 33));
            _data.BitLong(helix.Int(91, 174));
            _data.Point3(helix.Point(10));
            _data.Point3(helix.Point(11));
            _data.Point3(helix.Point(12));
            _data.BitDouble(helix.Double(40, 0.0));
            _data.BitDouble(helix.Double(41, 0.0));
            _data.BitDouble(helix.Double(42, 0.0));
            _data.Bit(helix.Int(290) != 0);
            _data.RawChar((byte)helix.Int(280));
        }

        private void WriteSpline()
        {
            DwgGroups spline = _record.Of("AcDbSpline");
            int flags = spline.Int(70);
            int degree = spline.Int(71, 3);
            List<double[]> fits = Points(spline, 11);
            List<double[]> controls = Points(spline, 10);
            List<string> knots = spline.Each(40);
            List<string> weights = spline.Each(41);
            double[] startTangent = spline.Point(12);
            double[] endTangent = spline.Point(13);
            int knotParam =
                (flags & 64) != 0 ? 1
                : (flags & 128) != 0 ? 2
                : 0;

            // A spline fitted through its knots (flag 1024 without explicit 11 fit points, e.g. a closed fit-point spline)
            // keeps no 11 groups in DXF: evaluate the NURBS at its distinct domain knots and take its end derivatives so
            // DWG preserves the Fit method instead of degrading to a Control-Vertex spline.
            if (
                fits.Count == 0
                && (flags & 1024) != 0
                && (flags & 256) == 0
                && weights.Count == 0
                && controls.Count > 0
                && knots.Count > 0
                && (R2013Plus || knotParam == 0)
            )
            {
                TryEvaluateFitFromKnots(
                    degree,
                    knots,
                    controls,
                    spline.Double(42, 1E-9),
                    flags,
                    spline.Has(12),
                    spline.Has(13),
                    ref fits,
                    ref startTangent,
                    ref endTangent
                );
            }

            int scenario = fits.Count > 0 ? 2 : 1;

            // A periodic spline AutoCAD keeps by the points and knots of one period, marked periodic: its clamped form it
            // reads as not periodic, and the periodic form not marked so it refuses the drawing over.
            bool periodic = false;

            if (scenario == 1 && (flags & (2 | 2048)) != 0)
            {
                periodic = TryPeriodicForm(degree, flags, ref knots, ref controls, ref weights);
            }

            if (R2013Plus)
            {
                // From R2013 AutoCAD writes the kind 1 and says by the flags and the knot parameterisation which it is:
                // fit points 9, closed or not, and the parameterisation, control points 0 and 15. With 13 for a closed one
                // AutoCAD 2021 read other control points and tangents than it had written. The closed bit (4) is left for a
                // spline whose fit points do not themselves say what its flags say, closed or periodic.
                _data.BitLong(1);
                int shown = (flags & 512) != 0 ? 2 : 0;
                bool said = (flags & 1) != 0 && !ClosedByItsPoints(spline, flags, fits, startTangent, endTangent);
                _data.BitLong(shown | (scenario == 2 ? 1 | 8 | (said ? 4 : 0) : 0));
                _data.BitLong(scenario == 2 ? knotParam : 15);
            }
            else
            {
                _data.BitLong(scenario);
            }

            _data.BitLong(degree);

            if (scenario == 2)
            {
                _data.BitDouble(spline.Double(44, 1E-10));
                _data.Point3(startTangent);
                _data.Point3(endTangent);
                _data.BitLong(fits.Count);

                foreach (double[] fit in fits)
                {
                    _data.Point3(fit);
                }

                return;
            }

            bool weighted = weights.Count > 0;
            _data.Bit((flags & 4) != 0);
            _data.Bit((flags & 1) != 0);
            _data.Bit(periodic || (flags & 2) != 0 && !(R2013Plus && (flags & 1) != 0));
            _data.BitDouble(spline.Double(42, 1E-9));
            _data.BitDouble(spline.Double(43, 1E-10));
            _data.BitLong(knots.Count);
            _data.BitLong(controls.Count);
            _data.Bit(weighted);

            foreach (string knot in knots)
            {
                _data.BitDouble(DwgRecord.Double(knot));
            }

            for (int i = 0; i < controls.Count; i++)
            {
                _data.Point3(controls[i]);

                if (weighted)
                {
                    _data.BitDouble(i < weights.Count ? DwgRecord.Double(weights[i]) : 1.0);
                }
            }
        }

        /// <summary>
        /// Whether a fit spline is read closed from its points and tangents alone, as AutoCAD 2021 reads its own: the last fit
        /// point on the first, and for a periodic one the same tangent given at both ends.
        /// </summary>
        private static bool ClosedByItsPoints(
            DwgGroups spline,
            int flags,
            List<double[]> fits,
            double[] start,
            double[] end
        )
        {
            if (fits.Count < 3)
            {
                return false;
            }

            var first = new GeoPoint3(fits[0][0], fits[0][1], fits[0][2]);
            var last = new GeoPoint3(fits[fits.Count - 1][0], fits[fits.Count - 1][1], fits[fits.Count - 1][2]);

            if (first.DistanceTo(last) > Math.Max(spline.Double(44, 1E-10), 1E-10))
            {
                return false;
            }

            var tangent = new GeoVector3(start[0], start[1], start[2]);

            return (flags & 2) == 0
                || tangent.Length > 0.0
                    && tangent.IsEqualTo(new GeoVector3(end[0], end[1], end[2]), new Tolerance(1E-10, 1E-10));
        }

        /// <summary>
        /// Puts a spline that is periodic into the periodic form, the knots and control points of one period; true for one
        /// that stands in it already. False, nothing changed, for a spline that is not periodic.
        /// </summary>
        private static bool TryPeriodicForm(
            int degree,
            int flags,
            ref List<string> knots,
            ref List<double[]> controls,
            ref List<string> weights
        )
        {
            var u = knots.ConvertAll(k => DwgRecord.Double(k));
            var points = controls.ConvertAll(c => new GeoPoint3(c[0], c[1], c[2]));
            var w = weights.ConvertAll(k => DwgRecord.Double(k));

            if ((flags & 2) != 0 && DxfNurbsEdit.IsPeriodicFormRecord(degree, u, points.Count, w.Count))
            {
                return true;
            }

            // The flag 2048 of a periodic spline, on a curve that runs on round its seam.
            if ((flags & 2048) == 0 || u.Count != points.Count + degree + 1 || w.Count != 0 && w.Count != points.Count)
            {
                return false;
            }

            List<double> period;
            List<GeoPoint3> turn;
            List<double> turnWeights;

            try
            {
                if (
                    !new DxfNurbs(degree, u, points, w.Count > 0 ? w : null).TryPeriodicForm(
                        out period,
                        out turn,
                        out turnWeights
                    )
                )
                {
                    return false;
                }
            }
            catch (InvalidOperationException)
            {
                // Data that make no spline are written as they stand.
                return false;
            }

            knots = period.ConvertAll(Numbers.Exact);
            controls = turn.ConvertAll(q => new[] { q.X, q.Y, q.Z });
            weights = w.Count > 0 ? turnWeights.ConvertAll(Numbers.Exact) : new List<string>();
            return true;
        }

        /// <summary>
        /// Evaluates a FitByKnots spline (flag 1024 without explicit 11 fit points) at its distinct domain knots by reusing
        /// <see cref="DxfNurbs"/>, populating <paramref name="fits"/> and, where closed/periodic or non-chord without
        /// explicit tangents, the parametric start and end derivatives.
        /// </summary>
        private static void TryEvaluateFitFromKnots(
            int degree,
            List<string> knotTexts,
            List<double[]> controls,
            double knotTolerance,
            int flags,
            bool hasStartTangent,
            bool hasEndTangent,
            ref List<double[]> fits,
            ref double[] startTangent,
            ref double[] endTangent
        )
        {
            var knotValues = new List<double>(knotTexts.Count);

            foreach (string knot in knotTexts)
            {
                knotValues.Add(DwgRecord.Double(knot));
            }

            var controlPoints = new List<GeoPoint3>(controls.Count);

            foreach (double[] pt in controls)
            {
                controlPoints.Add(new GeoPoint3(pt[0], pt[1], pt[2]));
            }

            DxfNurbs nurbs;

            try
            {
                nurbs = new DxfNurbs(degree, knotValues, controlPoints, null);
            }
            catch (InvalidOperationException)
            {
                return;
            }

            double tol = knotTolerance > 0.0 ? knotTolerance : 1E-9;
            var distinct = new List<double>();
            double last = double.NaN;

            foreach (double knot in knotValues)
            {
                if (knot >= nurbs.Start - tol && knot <= nurbs.End + tol)
                {
                    double clamped = knot < nurbs.Start ? nurbs.Start : (knot > nurbs.End ? nurbs.End : knot);

                    if (double.IsNaN(last) || Math.Abs(clamped - last) > tol)
                    {
                        distinct.Add(clamped);
                        last = clamped;
                    }
                }
            }

            if (distinct.Count < 2)
            {
                return;
            }

            var evaluated = new List<double[]>(distinct.Count);

            foreach (double t in distinct)
            {
                GeoPoint3 p = nurbs.PointAt(t);
                evaluated.Add(new[] { p.X, p.Y, p.Z });
            }

            fits = evaluated;

            if ((flags & (1 | 2 | 64 | 128)) != 0)
            {
                if (!hasStartTangent)
                {
                    nurbs.Evaluate(nurbs.Start, out _, out GeoVector3 d0, out _);
                    startTangent = new[] { d0.X, d0.Y, d0.Z };
                }

                if (!hasEndTangent)
                {
                    nurbs.EvaluateArriving(nurbs.End, out _, out GeoVector3 d1, out _);
                    endTangent = new[] { d1.X, d1.Y, d1.Z };
                }
            }
        }

        /// <summary>A TEXT (<paramref name="kind"/> 0), an ATTRIB (1) or an ATTDEF (2), of one line or, from R2018, of several.</summary>
        private void WriteText(int kind)
        {
            DwgGroups text = _record.Of("AcDbText");
            int embedded = kind == 0 ? -1 : _record.Body.FindIndex(g => g.Key == 101);

            // The groups of an attribute of several lines end where those of its MTEXT begin, after 101.
            DwgGroups attribute = new DwgGroups(
                embedded < 0 ? _record.Body : _record.Body.GetRange(0, embedded),
                kind == 2 ? "AcDbAttributeDefinition" : "AcDbAttribute"
            );
            DwgGroups second = kind == 0 ? new DwgGroups(_record.Body.GetRange(0, 0), null) : attribute;

            if (kind == 0)
            {
                // A TEXT names its subclass twice; its vertical alignment is in the second. One of R12 names none, and its
                // alignment stands among the other groups.
                int first = _record.Body.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbText");
                int again =
                    first < 0
                        ? -1
                        : _record.Body.FindIndex(first + 1, g => g.Key == 100 && g.Value.Trim() == "AcDbText");
                second =
                    again >= 0 ? new DwgGroups(_record.Body.GetRange(again + 1, _record.Body.Count - again - 1), null)
                    : first < 0 ? text
                    : second;
            }

            double[] insertion = text.Point(10);
            double[] alignment = text.Point(11);

            // AutoCAD gives no alignment point where it is (0, 0), which the reader gives for none.
            bool hasAlignment = text.Has(11) && (alignment[0] != 0.0 || alignment[1] != 0.0);
            double oblique = Radians(text.Double(51));
            double rotation = Radians(text.Double(50));
            double width = text.Double(41, 1.0);
            int generation = text.Int(71);
            int horizontal = text.Int(72);
            int vertical = second.Int(kind == 0 ? 73 : 74);
            int flags =
                (insertion[2] == 0.0 ? 1 : 0)
                | (hasAlignment ? 0 : 2)
                | (oblique == 0.0 ? 4 : 0)
                | (rotation == 0.0 ? 8 : 0)
                | (width == 1.0 ? 0x10 : 0)
                | (generation == 0 ? 0x20 : 0)
                | (horizontal == 0 ? 0x40 : 0)
                | (vertical == 0 ? 0x80 : 0);
            _data.RawChar(flags);

            if ((flags & 1) == 0)
            {
                _data.RawDouble(insertion[2]);
            }

            _data.RawDouble(insertion[0]);
            _data.RawDouble(insertion[1]);

            if ((flags & 2) == 0)
            {
                Point2Default(alignment, insertion);
            }

            Extrusion(text.Point(210, 0, 0, 1));
            _data.BitThickness(text.Double(39));

            if ((flags & 4) == 0)
            {
                _data.RawDouble(oblique);
            }

            if ((flags & 8) == 0)
            {
                _data.RawDouble(rotation);
            }

            _data.RawDouble(text.Double(40));

            if ((flags & 0x10) == 0)
            {
                _data.RawDouble(width);
            }

            T(DxfReader.Carets(text.Text(1)));

            if ((flags & 0x20) == 0)
            {
                _data.BitShort(generation);
            }

            if ((flags & 0x40) == 0)
            {
                _data.BitShort(horizontal);
            }

            if ((flags & 0x80) == 0)
            {
                _data.BitShort(vertical);
            }

            ulong style = _drawing.HandleOf("STYLE", text.Text(7, "Standard"));

            if (kind != 0)
            {
                List<string> versions = attribute.Each(280);

                // The version (0) is the 280 before the tag, which only a DXF of R2010 or later gives; the 280 after the flags
                // is the lock of the position, the one a DXF of R2007 gives alone. Taken as the version, a lock of 1 was
                // refused by AutoCAD (ErrorStatus 53).
                int version = versions.Count > 1 ? DwgRecord.Int(versions[0]) : 0;

                if (R2010Plus)
                {
                    _data.RawChar(version);
                }

                if (R2018Plus && embedded >= 0)
                {
                    // An attribute of several lines (2, or 4 for a definition) holds an MTEXT of its own after its text's
                    // style: the MTEXT's entity data as the attribute's, its groups those after 101, no annotative data.
                    int attrType = attribute.Int(71, kind == 2 ? 4 : 2);
                    _data.RawChar(attrType == 2 || attrType == 4 ? attrType : (kind == 2 ? 4 : 2));
                    H(5, style);
                    WriteEmbeddedEntity();
                    var groups = _record.Body.GetRange(embedded + 1, _record.Body.Count - embedded - 1);
                    WriteMText(new DwgGroups(groups, null), true);
                    _data.BitShort(0);
                }
                else if (R2018Plus)
                {
                    _data.RawChar(1);
                }

                T(DxfReader.Carets(attribute.Text(2)));
                _data.BitShort(attribute.Int(73));
                _data.RawChar(attribute.Int(70));

                if (R2007Plus)
                {
                    _data.Bit(versions.Count > 0 && DwgRecord.Int(versions[versions.Count - 1]) != 0);
                }

                if (kind == 2)
                {
                    // An ATTDEF repeats the version before its prompt.
                    if (R2010Plus)
                    {
                        _data.RawChar(version);
                    }

                    T(DxfReader.Carets(attribute.Text(3)));
                }

                if (R2018Plus && embedded >= 0)
                {
                    return;
                }
            }

            H(5, style);
        }

        /// <summary>
        /// The entity data of the MTEXT of an attribute of several lines, as AutoCAD 2021 writes it: no proxy graphics, owner,
        /// reactors or extension dictionary, the attribute's colour, layer and lineweight, its linetype named by its record
        /// (ByLayer too) and its material where that is written.
        /// </summary>
        private void WriteEmbeddedEntity()
        {
            DwgGroups all = _record.Of("AcDbEntity");
            _data.Bits2(0);
            _handles.Handle(4, 0);
            _data.BitLong(0);
            _data.Bit(true);
            _data.Bit(false);
            WriteEntityColour(all);
            _data.BitDouble(all.Double(48, 1.0));
            H(5, _drawing.HandleOf("LAYER", all.Text(8, "0")));
            ulong linetype = _drawing.HandleOf("LTYPE", all.Text(6, "ByLayer").Trim());
            bool named = _written.Contains(linetype);
            _data.Bits2(named ? 3 : 0);

            if (named)
            {
                H(5, linetype);
            }

            ulong material = all.Handle(347);

            if (material == 0)
            {
                DwgRecord byLayer = _drawing.Objects.Find(record =>
                    record.Type == "MATERIAL"
                    && string.Equals(record.Of("AcDbMaterial").Text(1).Trim(), "ByLayer", StringComparison.Ordinal)
                );
                material = byLayer?.Handle ?? 0;
            }

            bool hasMaterial = _written.Contains(material);
            _data.Bits2(hasMaterial ? 3 : 0);

            if (hasMaterial)
            {
                H(5, material);
            }

            _data.RawChar(0);
            _data.Bits2(0);
            _data.Bit(false);
            _data.Bit(false);
            _data.Bit(false);
            _data.BitShort(all.Int(60, 0));
            _data.RawChar(LineWeightIndex(all.Int(370, -1)));
        }

        private void WriteMText()
        {
            // The MTEXT's own groups end where the object embedded for its columns begins (101), whose 44, 72 and 73 are
            // not the line spacing, the flow direction and the spacing style.
            int columns = _record.Body.FindIndex(g => g.Key == 101);
            WriteMText(
                columns < 0 ? _record.Of("AcDbMText") : new DwgGroups(_record.Body.GetRange(0, columns), "AcDbMText"),
                false
            );
        }

        /// <summary>
        /// The direction an MTEXT of an angle and no direction reads along, in world coordinates, as AutoCAD 2021 takes it:
        /// the x axis of its plane's system (the arbitrary axis of its normal) turned by the angle. Of the normal (1, 0, 0)
        /// and 30 degrees, (0, 0.866, 0.5); of the normal (0, 0, 1), (cos, sin, 0) as it was written before.
        /// </summary>
        private static double[] AlongPlane(double[] normal, double angle)
        {
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);

            if (normal[0] == 0.0 && normal[1] == 0.0 && normal[2] > 0.0)
            {
                return new[] { cos, sin, 0.0 };
            }

            double length = Math.Sqrt(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]);

            if (!(length > 0.0) || double.IsInfinity(length))
            {
                return new[] { cos, sin, 0.0 };
            }

            double[] z = { normal[0] / length, normal[1] / length, normal[2] / length };
            double[] x =
                Math.Abs(z[0]) < 1.0 / 64.0 && Math.Abs(z[1]) < 1.0 / 64.0
                    ? new[] { z[2], 0.0, -z[0] }
                    : new[] { -z[1], z[0], 0.0 };
            double size = Math.Sqrt(x[0] * x[0] + x[1] * x[1] + x[2] * x[2]);

            if (!(size > 0.0) || double.IsInfinity(size))
            {
                return new[] { cos, sin, 0.0 };
            }

            x = new[] { x[0] / size, x[1] / size, x[2] / size };
            double[] y = { z[1] * x[2] - z[2] * x[1], z[2] * x[0] - z[0] * x[2], z[0] * x[1] - z[1] * x[0] };
            return new[] { x[0] * cos + y[0] * sin, x[1] * cos + y[1] * sin, x[2] * cos + y[2] * sin };
        }

        // Whether an MTEXT's line spacing, text style, the style's look and its columns are as its size was read with.
        private bool IsSetAsRead(DwgMTextSize read, DwgGroups text, bool embedded)
        {
            if (
                read.Spacing is (int spacing, double factor)
                && (
                    text.Int(73, 1) != spacing
                    || Math.Abs(text.Double(44, 1.0) - factor) > Tolerance.Default.EqualVector
                )
            )
            {
                return false;
            }

            if (read.Style is (ulong style, string look) && _drawing.TextStyleLooks != null)
            {
                ulong now = _drawing.HandleOf("STYLE", text.Text(7, "Standard"));

                if (now != style || !_drawing.TextStyleLooks.TryGetValue(now, out string looks) || looks != look)
                {
                    return false;
                }
            }

            // The columns are asked of the drawing only where the MTEXT has some, or had.
            bool columned =
                read.Columns?.Length > 0
                || (
                    !embedded
                    && (
                        _record.Body.Exists(g => g.Key == 101)
                        || _record.XData.Exists(g => g.Value.StartsWith("ACAD_MTEXT_COLUMN", StringComparison.Ordinal))
                    )
                );
            return !columned
                || read.Columns == null
                || _drawing.ColumnsOfMText == null
                || _drawing.ColumnsOfMText(_record.Handle) == read.Columns;
        }

        /// <summary>The data of an MTEXT of <paramref name="text"/>, its own or, <paramref name="embedded"/>, an attribute's.</summary>
        private void WriteMText(DwgGroups text, bool embedded)
        {
            double[] insertion = text.Point(10);
            double[] direction = text.Point(11, 1);
            double[] normal = text.Point(210, 0, 0, 1);

            if (!text.Has(11) && text.Has(50))
            {
                direction = AlongPlane(normal, Radians(text.Double(50)));
            }

            _data.Point3(insertion);
            _data.Point3(normal);
            _data.Point3(direction);
            _data.BitDouble(text.Double(41));

            if (R2007Plus)
            {
                _data.BitDouble(text.Double(46));
            }

            _data.BitDouble(text.Double(40));
            _data.BitShort(text.Int(71, 1));
            _data.BitShort(text.Int(72, 5));

            // The extents of the text: a DXF of AutoCAD gives them for a leader's annotation as the leader's box (40, 41).
            double extentsHeight = text.Double(43);
            double extentsWidth = text.Double(42);

            string words = DxfReader.Carets(string.Concat(string.Concat(text.Each(3)), text.Text(1)));

            if (_drawing.MTextSizes != null && _drawing.MTextSizes.TryGetValue(_record.Handle, out DwgMTextSize read))
            {
                // As the DWG read gave them, while what they measure is as it was; measured anew otherwise.
                // Of one in columns the widths and the height are those of its columns, which the version written may give
                // otherwise: a column's width before R2018 for the width of them all.
                bool columned = !embedded && read.Columns?.Length > 0;
                (extentsWidth, extentsHeight) =
                    read.IsOf(
                        words,
                        text.Double(40),
                        columned ? (double?)null : text.Double(41),
                        !columned && R2007Plus && text.Has(46) ? text.Double(46) : (double?)null
                    ) && IsSetAsRead(read, text, embedded)
                        ? (read.ExtentsWidth, read.ExtentsHeight)
                        : _drawing.MeasureMText(_record.Handle);
            }
            else if (!embedded && !text.Has(43) && LeaderOf(_record.Handle) is DwgRecord leader)
            {
                extentsHeight = leader.Of("AcDbLeader").Double(40);
                extentsWidth = leader.Of("AcDbLeader").Double(41);
            }

            _data.BitDouble(extentsHeight);
            _data.BitDouble(extentsWidth);
            T(words);
            _data.BitShort(text.Int(73, 1));
            _data.BitDouble(text.Double(44, 1.0));
            H(5, _drawing.HandleOf("STYLE", text.Text(7, "Standard")));

            // The bit the specification does not name, after the line spacing factor from R2000 on.
            _data.Bit(false);

            if (R2004Plus)
            {
                int fill = text.Int(90);
                _data.BitLong(fill);

                if ((fill & 1) != 0 || (R2018Plus && (fill & 0x10) != 0))
                {
                    _data.BitDouble(text.Double(45, 1.5));
                    WriteColour(text.Int(63, 256), text.Has(421) ? text.Int(421) : -1, text.Text(431));
                    _data.BitLong(text.Int(441));
                }
            }

            if (R2018Plus)
            {
                if (!embedded && IsAnnotativeMText(_record))
                {
                    _data.Bit(false);
                }
                else
                {
                    int columns = embedded ? -1 : _record.Body.FindIndex(g => g.Key == 101);
                    _data.Bit(true);
                    _data.BitShort(4);
                    _data.Bit(true);
                    H(5, 0);

                    if (columns < 0)
                    {
                        _data.BitLong(text.Int(71, 1));
                        _data.Point3(direction);
                        _data.Point3(insertion);
                        _data.BitDouble(text.Double(41));
                        _data.BitDouble(text.Double(46));
                        _data.BitDouble(extentsWidth);
                        _data.BitDouble(extentsHeight);
                        _data.BitShort(0);
                    }
                    else
                    {
                        WriteMTextColumns(
                            new DwgGroups(_record.Body.GetRange(columns + 1, _record.Body.Count - columns - 1), null)
                        );
                    }
                }
            }
        }

        // The most columns written: AutoCAD 2021 keeps the count in 16 bits, reading 100 000 as -31 072 (measured, ghbg1).
        private const int MostColumns = short.MaxValue;

        /// <summary>
        /// The columns of an MTEXT of R2018, from the groups of the object its record embeds (101 on): the attachment (70),
        /// direction (10) and location (11) again, the width, defined height and the size of all the columns (40 to 43), then
        /// the type (71) and, for columns, their count (72), width (44), gutter (45), auto height (73), reversed flow (74) and
        /// the heights of manual dynamic columns (46).
        /// </summary>
        private void WriteMTextColumns(DwgGroups columns)
        {
            _data.BitLong(columns.Int(70, 1));
            _data.Point3(columns.Point(10));
            _data.Point3(columns.Point(11));

            for (int code = 40; code <= 43; code++)
            {
                _data.BitDouble(columns.Double(code));
            }

            int kind = columns.Int(71);
            var heights = new List<string>(columns.Each(46));
            bool autoHeight = columns.Int(73) != 0;
            int count = columns.Int(72);
            count = !autoHeight && kind == 2 ? heights.Count : count;

            // No columns for data of none: AutoCAD 2021 refuses the drawing or does not come back from it.
            if ((kind != 1 && kind != 2) || count < (kind == 1 ? 1 : 0) || count > MostColumns)
            {
                kind = 0;
            }

            _data.BitShort(kind);

            if (kind == 0)
            {
                return;
            }

            _data.BitLong(count);
            _data.BitDouble(columns.Double(44));
            _data.BitDouble(columns.Double(45));
            _data.Bit(autoHeight);
            _data.Bit(columns.Int(74) != 0);

            if (!autoHeight && kind == 2)
            {
                foreach (string height in heights)
                {
                    _data.BitDouble(DwgRecord.Double(height));
                }
            }
        }

        /// <summary>
        /// Whether an MTEXT record is annotative (carries written annotation scale context objects or active
        /// <c>AcadAnnotative</c> extended data): in R2018 AutoCAD writes <c>isNotAnnotative = false</c> (bit 0) and
        /// omits the inline default-context block so the <c>ACDB_MTEXTOBJECTCONTEXTDATA_CLASS</c> objects stay intact.
        /// </summary>
        private bool IsAnnotativeMText(DwgRecord record) =>
            HasWrittenAnnotationScaleContexts(record) || HasActiveAnnotativeXData(record);

        private bool HasWrittenAnnotationScaleContexts(DwgRecord record)
        {
            if (record == null || record.XDictionary == 0 || !_written.Contains(record.XDictionary))
            {
                return false;
            }

            DwgRecord manager = FindExtensionDictionaryEntry(record, "AcDbContextDataManager");
            DwgRecord scales = FindDictionaryEntry(manager, "ACDB_ANNOTATIONSCALES", out _);

            if (scales == null || scales.Type != "DICTIONARY")
            {
                return false;
            }

            foreach (KeyValuePair<int, string> group in scales.Of("AcDbDictionary").All)
            {
                if ((group.Key == 350 || group.Key == 360) && _written.Contains(DwgRecord.Hex(group.Value)))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasActiveAnnotativeXData(DwgRecord record)
        {
            if (record == null || record.XData.Count == 0)
            {
                return false;
            }

            bool inApp = false;
            bool named = false;
            int whole = 0;

            foreach (KeyValuePair<int, string> group in record.XData)
            {
                if (group.Key == 1001)
                {
                    inApp = string.Equals(group.Value.Trim(), "AcadAnnotative", StringComparison.OrdinalIgnoreCase);
                    named = false;
                    whole = 0;
                }
                else if (inApp && group.Key == 1000)
                {
                    named = string.Equals(group.Value.Trim(), "AnnotativeData", StringComparison.OrdinalIgnoreCase);
                    whole = 0;
                }
                else if (named && group.Key == 1070 && ++whole == 2)
                {
                    return DwgRecord.Int(group.Value) != 0;
                }
            }

            return false;
        }

        /// <summary>The LEADER whose annotation is the object of <paramref name="annotation"/>; null for none.</summary>
        private DwgRecord LeaderOf(ulong annotation)
        {
            if (_leaders == null)
            {
                _leaders = new Dictionary<ulong, DwgRecord>();

                foreach (DwgRecord record in _drawing.All)
                {
                    ulong target = record.Type == "LEADER" ? record.Of("AcDbLeader").Handle(340) : 0;

                    if (target != 0 && !_leaders.ContainsKey(target))
                    {
                        _leaders[target] = record;
                    }
                }
            }

            return _leaders.TryGetValue(annotation, out DwgRecord leader) ? leader : null;
        }

        private void WriteInsert(bool array)
        {
            DwgGroups insert = _record.Of(array ? "AcDbMInsertBlock" : "AcDbBlockReference");
            _data.Point3(insert.Point(10));
            double x = insert.Double(41, 1.0);
            double y = insert.Double(42, 1.0);
            double z = insert.Double(43, 1.0);

            if (x == 1.0 && y == 1.0 && z == 1.0)
            {
                _data.Bits2(3);
            }
            else if (x == 1.0)
            {
                _data.Bits2(1);
                _data.BitDoubleDefault(y, 1.0);
                _data.BitDoubleDefault(z, 1.0);
            }
            else if (x == y && x == z)
            {
                _data.Bits2(2);
                _data.RawDouble(x);
            }
            else
            {
                _data.Bits2(0);
                _data.RawDouble(x);
                _data.BitDoubleDefault(y, x);
                _data.BitDoubleDefault(z, x);
            }

            _data.BitDouble(Radians(insert.Double(50)));
            _data.Point3(insert.Point(210, 0, 0, 1));
            List<DwgRecord> attributes = OwnedEntities();
            bool hasAttributes = attributes.Count > 0;
            _data.Bit(hasAttributes);

            if (R2004Plus && hasAttributes)
            {
                _data.BitLong(attributes.Count);
            }

            if (array)
            {
                _data.BitShort(insert.Int(70, 1));
                _data.BitShort(insert.Int(71, 1));
                _data.BitDouble(insert.Double(44));
                _data.BitDouble(insert.Double(45));
            }

            H(5, _drawing.HandleOf("BLOCK_RECORD", insert.Text(2)));

            if (hasAttributes)
            {
                WriteOwnedHandles(attributes);
            }
        }

        /// <summary>The written vertices or attributes of the record, in order.</summary>
        private List<DwgRecord> OwnedEntities()
        {
            return _record.Owned == null
                ? new List<DwgRecord>()
                : _record.Owned.FindAll(entity => _written.Contains(entity.Handle));
        }

        /// <summary>The handles of owned entities: before R2004 the first and the last, from R2004 each; then the SEQEND.</summary>
        private void WriteOwnedHandles(List<DwgRecord> owned)
        {
            if (!R2004Plus)
            {
                H(4, owned.Count > 0 ? owned[0].Handle : 0);
                H(4, owned.Count > 0 ? owned[owned.Count - 1].Handle : 0);
            }
            else
            {
                foreach (DwgRecord entity in owned)
                {
                    H(3, entity.Handle);
                }
            }

            H(3, _record.SeqEnd?.Handle ?? 0);
        }

        private void WriteOwnedCount()
        {
            if (R2004Plus)
            {
                _data.BitLong(OwnedEntities().Count);
            }
        }

        private void WriteVertex2D()
        {
            DwgGroups vertex = _record.Of("AcDb2dVertex");
            DwgGroups polyline = (_drawing.Find(_record.Container) ?? _record).Of("AcDb2dPolyline");
            _data.RawChar(vertex.Int(70));
            _data.Point3(vertex.Point(10));
            double start = vertex.Double(40, polyline.Double(40));
            double end = vertex.Double(41, polyline.Double(41));

            if (double.IsNaN(start) || double.IsInfinity(start) || start < 0.0)
            {
                start = 0.0;
            }

            if (double.IsNaN(end) || double.IsInfinity(end) || end < 0.0)
            {
                end = 0.0;
            }

            if (start > 0.0 && BitConverter.DoubleToInt64Bits(start) == BitConverter.DoubleToInt64Bits(end))
            {
                _data.BitDouble(-start);
            }
            else
            {
                _data.BitDouble(start);
                _data.BitDouble(end);
            }

            _data.BitDouble(vertex.Double(42));

            if (R2010Plus)
            {
                // The vertex id, 0 where the vertex has none; it comes before the tangent direction.
                _data.BitLong(vertex.Int(91));
            }

            _data.BitDouble(Radians(vertex.Double(50)));
        }

        private void WriteVertex3D()
        {
            var vertex = new DwgGroups(_record.Body, null);
            _data.RawChar(vertex.Int(70));
            _data.Point3(vertex.Point(10));
        }

        private void WriteFaceRecord()
        {
            DwgGroups face = _record.Of("AcDbFaceRecord");

            for (int i = 0; i < 4; i++)
            {
                _data.BitShort(face.Int(71 + i));
            }
        }

        private void WritePolyline2D()
        {
            DwgGroups polyline = _record.Of("AcDb2dPolyline");
            _data.BitShort(polyline.Int(70));
            _data.BitShort(polyline.Int(75));
            _data.BitDouble(polyline.Double(40));
            _data.BitDouble(polyline.Double(41));
            _data.BitThickness(polyline.Double(39));
            _data.BitDouble(polyline.Double(30));
            Extrusion(polyline.Point(210, 0, 0, 1));
            WriteOwnedCount();
            WriteOwnedHandles(OwnedEntities());
        }

        private void WritePolyline3D()
        {
            DwgGroups polyline = _record.Of("AcDb3dPolyline");
            int flags = polyline.Int(70);
            int curve = polyline.Int(75);
            _data.RawChar(
                curve == 5 ? 1
                : curve == 6 ? 2
                : 0
            );
            _data.RawChar(flags & 1);
            WriteOwnedCount();
            WriteOwnedHandles(OwnedEntities());
        }

        private void WritePolygonMesh()
        {
            DwgGroups mesh = _record.Of("AcDbPolygonMesh");
            _data.BitShort(mesh.Int(70));
            _data.BitShort(mesh.Int(75));
            _data.BitShort(mesh.Int(71));
            _data.BitShort(mesh.Int(72));
            _data.BitShort(mesh.Int(73));
            _data.BitShort(mesh.Int(74));
            WriteOwnedCount();
            WriteOwnedHandles(OwnedEntities());
        }

        private void WritePolyfaceMesh()
        {
            DwgGroups mesh = _record.Of("AcDbPolyFaceMesh");
            _data.BitShort(mesh.Int(71));
            _data.BitShort(mesh.Int(72));
            WriteOwnedCount();
            WriteOwnedHandles(OwnedEntities());
        }

        /// <summary>
        /// Fills <paramref name="ids"/> from the XRECORD <c>VERTEXIDENTIFIER</c> of the polyline's extension dictionary
        /// (<c>ACAD_XREC_ROUNDTRIP</c>): the count of the numbers, itself one, then each identifier, as bytes. False where
        /// there is none for as many vertices.
        /// </summary>
        private bool RoundTripVertexIds(List<int> ids)
        {
            DwgRecord record = FindExtensionDictionaryEntry(_record, "ACAD_XREC_ROUNDTRIP");

            if (record == null || !record.Body.Exists(g => g.Key == 102 && g.Value.Trim() == "VERTEXIDENTIFIER"))
            {
                return false;
            }

            var bytes = new List<byte>();

            foreach (KeyValuePair<int, string> group in record.Body)
            {
                if (group.Key == 310)
                {
                    bytes.AddRange(Unhex(group.Value.Trim()));
                }
            }

            if (bytes.Count != (ids.Count + 1) * 4)
            {
                return false;
            }

            byte[] held = bytes.ToArray();

            for (int i = 0; i < ids.Count; i++)
            {
                ids[i] = BitConverter.ToInt32(held, (i + 1) * 4);
            }

            return true;
        }

        private void WriteLwPolyline()
        {
            DwgGroups polyline = _record.Of("AcDbPolyline");

            // The vertices: each starts at its 10, its widths and bulge up to the next.
            var points = new List<double[]>();
            var widths = new List<double[]>();
            var bulges = new List<double>();
            var ids = new List<int>();
            bool anyWidth = false;
            bool anyBulge = false;
            bool anyId = false;

            foreach (KeyValuePair<int, string> group in polyline.All)
            {
                switch (group.Key)
                {
                    case 10:
                        points.Add(new[] { DwgRecord.Double(group.Value), 0.0 });
                        widths.Add(new[] { 0.0, 0.0 });
                        bulges.Add(0.0);
                        ids.Add(0);
                        break;
                    case 91 when points.Count > 0:
                        // The vertex ids are a part of the object from R2010; a DXF of a later version given for an earlier one
                        // may still hold them, and AutoCAD refuses a file of R2004 that has them.
                        ids[ids.Count - 1] = DwgRecord.Int(group.Value);
                        anyId = R2010Plus;
                        break;
                    case 20 when points.Count > 0:
                        points[points.Count - 1][1] = DwgRecord.Double(group.Value);
                        break;
                    case 40 when points.Count > 0:
                        widths[widths.Count - 1][0] = DwgRecord.Double(group.Value);
                        anyWidth = true;
                        break;
                    case 41 when points.Count > 0:
                        widths[widths.Count - 1][1] = DwgRecord.Double(group.Value);
                        anyWidth = true;
                        break;
                    case 42 when points.Count > 0:
                        bulges[bulges.Count - 1] = DwgRecord.Double(group.Value);
                        anyBulge |= bulges[bulges.Count - 1] != 0.0;
                        break;
                }
            }

            // A polyline of a drawing of R2000 to R2007 keeps its vertex ids in a record, which the dependencies on its edges
            // need back where the file has room for them.
            if (R2010Plus && !anyId)
            {
                anyId = RoundTripVertexIds(ids);
            }

            double width = polyline.Double(43);
            double elevation = polyline.Double(38);
            double thickness = polyline.Double(39);
            double[] normal = polyline.Point(210, 0, 0, 1);
            int dxf = polyline.Int(70);
            int flags =
                (width != 0.0 ? 4 : 0)
                | (elevation != 0.0 ? 8 : 0)
                | (thickness != 0.0 ? 2 : 0)
                | (IsDefaultExtrusion(normal) ? 0 : 1)
                | (anyBulge ? 0x10 : 0)
                | (anyWidth ? 0x20 : 0)
                | (anyId ? 0x400 : 0)
                | ((dxf & 1) != 0 ? 0x200 : 0)
                | ((dxf & 128) != 0 ? 0x100 : 0);
            _data.BitShort(flags);

            if ((flags & 4) != 0)
            {
                _data.BitDouble(width);
            }

            if ((flags & 8) != 0)
            {
                _data.BitDouble(elevation);
            }

            if ((flags & 2) != 0)
            {
                _data.BitDouble(thickness);
            }

            if ((flags & 1) != 0)
            {
                _data.Point3(normal);
            }

            _data.BitLong(points.Count);

            if (anyBulge)
            {
                _data.BitLong(points.Count);
            }

            if (anyId)
            {
                _data.BitLong(points.Count);
            }

            if (anyWidth)
            {
                _data.BitLong(points.Count);
            }

            for (int i = 0; i < points.Count; i++)
            {
                if (i == 0)
                {
                    _data.RawPoint2(points[i]);
                }
                else
                {
                    Point2Default(points[i], points[i - 1]);
                }
            }

            if (anyBulge)
            {
                foreach (double bulge in bulges)
                {
                    _data.BitDouble(bulge);
                }
            }

            if (anyId)
            {
                foreach (int id in ids)
                {
                    _data.BitLong(id);
                }
            }

            if (anyWidth)
            {
                foreach (double[] pair in widths)
                {
                    _data.BitDouble(pair[0]);
                    _data.BitDouble(pair[1]);
                }
            }
        }

        private void WriteDimension(int type)
        {
            DwgGroups dimension = _record.Of("AcDbDimension");
            string subclass =
                type == 0x14 ? "AcDbOrdinateDimension"
                : type == 0x15 || type == 0x16 ? "AcDbAlignedDimension"
                : type == 0x17 ? "AcDb3PointAngularDimension"
                : type == 0x18 ? "AcDb2LineAngularDimension"
                : type == 0x19 ? "AcDbRadialDimension"
                : "AcDbDiametricDimension";
            DwgGroups kind = _record.Of(subclass);
            int flags = WriteDimensionHead(dimension);

            switch (type)
            {
                case 0x14:
                    _data.Point3(dimension.Point(10));
                    _data.Point3(kind.Point(13));
                    _data.Point3(kind.Point(14));
                    _data.RawChar((flags & 64) != 0 ? 1 : 0);
                    break;
                case 0x15:
                case 0x16:
                    _data.Point3(kind.Point(13));
                    _data.Point3(kind.Point(14));
                    _data.Point3(dimension.Point(10));
                    _data.BitDouble(Radians(kind.Double(52)));

                    if (type == 0x15)
                    {
                        _data.BitDouble(Radians(kind.Double(50)));
                    }

                    break;
                case 0x17:
                    _data.Point3(dimension.Point(10));
                    _data.Point3(kind.Point(13));
                    _data.Point3(kind.Point(14));
                    _data.Point3(kind.Point(15));
                    break;
                case 0x18:
                    _data.RawPoint2(kind.Point(16));
                    _data.Point3(kind.Point(13));
                    _data.Point3(kind.Point(14));
                    _data.Point3(kind.Point(15));
                    _data.Point3(dimension.Point(10));
                    break;
                case 0x19:
                    _data.Point3(dimension.Point(10));
                    _data.Point3(kind.Point(15));
                    _data.BitDouble(kind.Double(40));
                    break;
                default:
                    _data.Point3(kind.Point(15));
                    _data.Point3(dimension.Point(10));
                    _data.BitDouble(kind.Double(40));
                    break;
            }

            WriteDimensionHandles(dimension);
        }

        private void WriteArcDimension()
        {
            DwgGroups dimension = _record.Of("AcDbDimension");
            DwgGroups arc = _record.Of("AcDbArcDimension");
            WriteDimensionHead(dimension);
            _data.Point3(dimension.Point(10));
            _data.Point3(arc.Point(13));
            _data.Point3(arc.Point(14));
            _data.Point3(arc.Point(15));
            _data.Bit(arc.Int(70) != 0);
            _data.BitDouble(arc.Double(40));
            _data.BitDouble(arc.Double(41));
            _data.Bit(arc.Int(71) != 0);
            _data.Point3(arc.Point(16));
            _data.Point3(arc.Point(17));
            WriteDimensionHandles(dimension);
        }

        private void WriteLargeRadialDimension()
        {
            DwgGroups dimension = _record.Of("AcDbDimension");
            DwgGroups radial = _record.Of("AcDbRadialDimensionLarge");
            WriteDimensionHead(dimension);
            _data.Point3(dimension.Point(10));
            _data.Point3(radial.Point(15));
            _data.BitDouble(radial.Double(40));
            _data.Point3(radial.Point(13));
            _data.Point3(radial.Point(14));
            WriteDimensionHandles(dimension);
        }

        private int WriteDimensionHead(DwgGroups dimension)
        {
            int flags = dimension.Int(70);
            double[] middle = dimension.Point(11);

            if (R2010Plus)
            {
                _data.RawChar(dimension.Int(280));
            }

            double[] normal = dimension.Point(210, 0, 0, 1);
            _data.Point3(normal);
            _data.RawPoint2(middle);
            _data.BitDouble(middle[2]);
            // Bit 1 where the text is where the dimension puts it; bit 2 mirrors flag 32 of group 70 (the block belongs to
            // this dimension alone: clear for dimensional constraints and for dimensions inside a block shifted by group 12).
            _data.RawChar(((flags & 128) != 0 ? 0 : 1) | ((flags & 32) != 0 ? 2 : 0) | 8);
            T(DxfReader.Carets(dimension.Text(1)));
            _data.BitDouble(Radians(dimension.Double(53)));
            _data.BitDouble(Radians(dimension.Double(51)));
            _data.Point3(new[] { 1.0, 1.0, 1.0 });
            _data.BitDouble(0.0);
            _data.BitShort(dimension.Int(71, 5));
            _data.BitShort(dimension.Int(72, 1));
            _data.BitDouble(dimension.Double(41, 1.0));
            // A dimension of R12 that gives no measurement is read by AutoCAD as -1, and written so.
            _data.BitDouble(dimension.Double(42, _record.Body.Exists(g => g.Key == 100) ? 0.0 : -1.0));

            if (R2007Plus)
            {
                _data.Bit(dimension.Int(73) != 0);
                _data.Bit(dimension.Int(74) != 0);
                _data.Bit(dimension.Int(75) != 0);
            }

            if (dimension.Has(12))
            {
                double[] placed = dimension.Point(12);
                GeoPoint3 ocs = DxfEntity.WorldToOcs(
                    DxfEntity.UnitNormal(normal),
                    new GeoPoint3(placed[0], placed[1], placed[2])
                );
                _data.RawPoint2(new[] { ocs.X, ocs.Y });
            }
            else
            {
                _data.RawPoint2(new[] { 0.0, 0.0 });
            }

            return flags;
        }

        private void WriteDimensionHandles(DwgGroups dimension)
        {
            H(5, _drawing.HandleOf("DIMSTYLE", dimension.Text(3, "Standard")));
            H(5, _drawing.HandleOf("BLOCK_RECORD", dimension.Text(2)));
        }

        private void WriteSolid()
        {
            DwgGroups solid = _record.Of("AcDbTrace");
            double[] first = solid.Point(10);
            _data.BitThickness(solid.Double(39));
            _data.BitDouble(first[2]);

            for (int i = 0; i < 4; i++)
            {
                _data.RawPoint2(i == 3 && !solid.Has(13) ? solid.Point(12) : solid.Point(10 + i));
            }

            Extrusion(solid.Point(210, 0, 0, 1));
        }

        private void WriteFace()
        {
            DwgGroups face = _record.Of("AcDbFace");
            int flags = face.Int(70);
            var corners = new double[4][];

            for (int i = 0; i < 4; i++)
            {
                corners[i] = face.Point(10 + i);
            }

            bool flat = corners[0][2] == 0.0;
            _data.Bit(flags == 0);
            _data.Bit(flat);
            _data.RawDouble(corners[0][0]);
            _data.RawDouble(corners[0][1]);

            if (!flat)
            {
                _data.RawDouble(corners[0][2]);
            }

            for (int i = 1; i < 4; i++)
            {
                Point3Default(corners[i], corners[i - 1]);
            }

            if (flags != 0)
            {
                _data.BitShort(flags);
            }
        }
    }
}
