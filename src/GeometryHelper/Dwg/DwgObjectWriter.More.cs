using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dwg
{
    /// <content>The entities whose DXF groups come in runs that repeat: viewports, hatches, leaders, multilines; and tolerances.</content>
    internal sealed partial class DwgObjectWriter
    {
        private void WriteLeader()
        {
            DwgGroups leader = _record.Of("AcDbLeader");
            List<double[]> points = Points(leader, 10);
            int annotation = leader.Int(73, 3);
            int path = leader.Int(72);
            double[] horizontal = leader.Point(211, 1);

            // A DXF lists the end of the hook line among the vertices and a DWG does not, as AutoCAD 2021 keeps one: the reader
            // of a DWG tells the hook by the segment left.
            if (
                leader.Int(75, 0) == 1
                && DxfLeader.EndsInHook(
                    points.ConvertAll(p => new GeoPoint3(p[0], p[1], p[2])),
                    new GeoVector3(horizontal[0], horizontal[1], horizontal[2])
                )
            )
            {
                var bare = new List<double[]>(points);
                bare.RemoveAt(bare.Count - 2);

                if (DwgObjectReader.LeaderHasHookLine(annotation, path, bare, horizontal))
                {
                    points = bare;
                }
            }

            _data.Bit(false);
            _data.BitShort(annotation);
            _data.BitShort(path);
            _data.BitLong(points.Count);

            foreach (double[] point in points)
            {
                _data.Point3(point);
            }

            // The projected end point, which AutoCAD 2021 keeps as (0, 0, 0).
            _data.Point3(new double[3]);
            _data.Point3(leader.Point(210, 0, 0, 1));
            _data.Point3(horizontal);
            _data.Point3(leader.Point(212));
            _data.Point3(leader.Point(213));

            if (!R2010Plus)
            {
                _data.BitDouble(leader.Double(40));
                _data.BitDouble(leader.Double(41));
            }

            // AutoCAD stores hooklineonxdir=0 whenever the leader has no hookline, and defaults omitted 74 to 1 when it does.
            bool hasHook = DwgObjectReader.LeaderHasHookLine(annotation, path, points, horizontal);
            _data.Bit(hasHook && leader.Int(74, 1) != 0);
            _data.Bit(leader.Int(71, 1) != 0);
            _data.BitShort(0);
            _data.Bit(false);
            _data.Bit(false);
            H(5, leader.Handle(340));
            H(5, _drawing.HandleOf("DIMSTYLE", leader.Text(3, "Standard")));
        }

        private void WriteTolerance()
        {
            DwgGroups tolerance = _record.Of("AcDbFcf");
            _data.Point3(tolerance.Point(10));
            _data.Point3(tolerance.Point(11, 1));
            _data.Point3(tolerance.Point(210, 0, 0, 1));
            T(DxfReader.Carets(tolerance.Text(1)));
            H(5, _drawing.HandleOf("DIMSTYLE", tolerance.Text(3, "Standard")));
        }

        /// <summary>
        /// Writes an OLE2FRAME as <see cref="DwgObjectReader"/> reads it: the version, the tile mode (1 in model space, where
        /// DXF counts 0), the binary of the groups 310 and the plot quality.
        /// </summary>
        private void WriteOle2Frame()
        {
            DwgGroups frame = _record.Of("AcDbOle2Frame");
            var binary = new List<byte>();

            foreach (string line in frame.Each(310))
            {
                binary.AddRange(Unhex(line));
            }

            _data.BitShort(frame.Int(70, 2));
            _data.BitShort(frame.Int(72) == 0 ? 1 : 0);
            _data.BitLong(binary.Count);
            _data.Bytes(binary.ToArray());
            _data.RawChar(frame.Int(73, 2));
        }

        private void WriteMLine()
        {
            DwgGroups line = _record.Of("AcDbMline");
            var cursor = new Cursor(line);
            int count = Math.Min(Math.Max(0, line.Int(72)), cursor.Remaining);
            int rawLines = line.Int(73);
            int lines = Math.Max(0, Math.Min(255, rawLines));

            if (rawLines > 255)
            {
                WarnTruncated("element line count", rawLines, 255);
            }
            _data.BitDouble(line.Double(40, 1.0));
            _data.RawChar(line.Int(70));
            _data.Point3(line.Point(10));
            _data.Point3(line.Point(210, 0, 0, 1));
            _data.BitShort(line.Int(71));
            _data.RawChar(lines);
            _data.BitShort(count);

            for (int i = 0; i < count; i++)
            {
                cursor.SkipTo(11);
                _data.Point3(cursor.Point(11));
                _data.Point3(cursor.Point(12));
                _data.Point3(cursor.Point(13));

                for (int j = 0; j < lines; j++)
                {
                    foreach (int[] codes in new[] { new[] { 74, 41 }, new[] { 75, 42 } })
                    {
                        int parameters = cursor.Count(codes[0]);
                        _data.BitShort(parameters);

                        for (int k = 0; k < parameters; k++)
                        {
                            _data.BitDouble(cursor.Double(codes[1]));
                        }
                    }
                }
            }

            ulong style = line.Handle(340);
            H(5, style != 0 ? style : EntryOfStyle(line.Text(2, "Standard")));
        }

        /// <summary>An IMAGE or a WIPEOUT: its corner, its pixel vectors, its size, its display, its clip boundary, kept open.</summary>
        private void WriteRasterImage(string subclass)
        {
            DwgGroups image = _record.Of(subclass);
            _data.BitLong(image.Int(90));
            _data.Point3(image.Point(10));
            _data.Point3(image.Point(11, 1));
            _data.Point3(image.Point(12, 0, 1));
            _data.RawPoint2(image.Point(13, 1, 1));
            _data.BitShort(image.Int(70, 7));
            _data.Bit(image.Int(280) != 0);
            _data.RawChar(image.Int(281, 50));
            _data.RawChar(image.Int(282, 50));
            _data.RawChar(image.Int(283));

            if (R2010Plus)
            {
                _data.Bit(image.Int(290) != 0);
            }

            int clipType = image.Int(71, 1);
            List<double[]> vertices = Points(image, 14);
            _data.BitShort(clipType);

            if (clipType == 1)
            {
                _data.RawPoint2(vertices.Count > 0 ? vertices[0] : new double[3]);
                _data.RawPoint2(vertices.Count > 1 ? vertices[1] : new double[3]);
            }
            else if (clipType == 2)
            {
                // DXF closes the polygon with its first vertex again; the file keeps it open.
                int count = vertices.Count;

                if (count > 1 && vertices[0][0] == vertices[count - 1][0] && vertices[0][1] == vertices[count - 1][1])
                {
                    count--;
                }

                _data.BitLong(count);

                for (int i = 0; i < count; i++)
                {
                    _data.RawPoint2(vertices[i]);
                }
            }

            H(5, image.Handle(340));
            H(3, image.Handle(360));
        }

        /// <summary>A PDFUNDERLAY: its normal, corner, turn, scales, flags, contrast, fade and clip corners, its definition by handle.</summary>
        private void WritePdfUnderlay()
        {
            DwgGroups underlay = _record.Of("AcDbUnderlayReference");
            _data.Point3(underlay.Point(210, 0.0, 0.0, 1.0));
            _data.Point3(underlay.Point(10));
            _data.BitDouble(Radians(underlay.Double(50)));
            _data.Point3(new[] { underlay.Double(41, 1.0), underlay.Double(42, 1.0), underlay.Double(43, 1.0) });
            _data.RawChar(underlay.Int(280, 11));
            _data.RawChar(underlay.Int(281, 100));
            _data.RawChar(underlay.Int(282));
            List<double[]> vertices = Points(underlay, 11);
            _data.BitLong(vertices.Count);

            foreach (double[] vertex in vertices)
            {
                _data.RawPoint2(vertex);
            }

            H(5, underlay.Handle(340));
        }

        /// <summary>A PDFDEFINITION: the path of the PDF file and the name of the page.</summary>
        private void WritePdfDefinition()
        {
            DwgGroups definition = _record.Of("AcDbUnderlayDefinition");
            T(definition.Text(1));
            T(definition.Text(2));
        }

        private void WriteImageDefinition()
        {
            DwgGroups definition = _record.Of("AcDbRasterImageDef");
            _data.BitLong(definition.Int(90));
            _data.RawPoint2(definition.Point(10, 1, 1));
            T(definition.Text(1));
            _data.Bit(definition.Int(280, 1) != 0);
            _data.RawChar(definition.Int(281));
            _data.RawPoint2(definition.Point(11, 1, 1));
        }

        /// <summary>A LAYER_FILTER from the groups DXF gives, as the reader's <c>ReadLayerFilter</c> reads them: the count of the layers' names (8) and the names.</summary>
        private void WriteLayerFilter()
        {
            List<string> names = _record.Of("AcDbLayerFilter").Each(8);
            _data.BitLong(names.Count);

            foreach (string name in names)
            {
                T(name);
            }
        }

        /// <summary>
        /// A SPATIAL_FILTER from the groups DXF gives, as the reader's <c>ReadSpatialFilter</c> reads them: the points, the normal
        /// and origin, the flags with the distances of the planes, and the last twenty-four groups 40, the two matrices.
        /// </summary>
        private void WriteSpatialFilter()
        {
            DwgGroups filter = _record.Of("AcDbSpatialFilter");
            List<string> xs = filter.Each(10);
            List<string> ys = filter.Each(20);
            int count = Math.Min(xs.Count, ys.Count);
            _data.BitShort(count);

            for (int i = 0; i < count; i++)
            {
                _data.RawPoint2(new[] { DwgRecord.Double(xs[i]), DwgRecord.Double(ys[i]) });
            }

            _data.Point3(filter.Point(210, 0.0, 0.0, 1.0));
            _data.Point3(filter.Point(11));
            _data.BitShort(filter.Int(71, 1));
            bool front = false;
            bool back = false;
            bool wantFront = false;
            bool wantBack = false;
            double frontDist = 0.0;
            double backDist = 0.0;
            var matrices = new List<double>();

            foreach (KeyValuePair<int, string> group in filter.All)
            {
                switch (group.Key)
                {
                    case 72:
                        front = DwgRecord.Int(group.Value) != 0;
                        wantFront = front;
                        break;
                    case 73:
                        back = DwgRecord.Int(group.Value) != 0;
                        wantBack = back;
                        wantFront = false;
                        break;
                    case 41:
                        if (wantBack)
                        {
                            backDist = DwgRecord.Double(group.Value);
                            wantBack = false;
                        }

                        break;
                    case 40:
                        if (wantFront)
                        {
                            frontDist = DwgRecord.Double(group.Value);
                            wantFront = false;
                        }
                        else if (wantBack)
                        {
                            backDist = DwgRecord.Double(group.Value);
                            wantBack = false;
                        }
                        else
                        {
                            matrices.Add(DwgRecord.Double(group.Value));
                        }

                        break;
                }
            }

            _data.BitShort(front ? 1 : 0);

            if (front)
            {
                _data.BitDouble(frontDist);
            }

            _data.BitShort(back ? 1 : 0);

            if (back)
            {
                _data.BitDouble(backDist);
            }

            for (int i = 0; i < 24; i++)
            {
                int at = matrices.Count - 24 + i;
                int cell = i % 12;
                _data.BitDouble(
                    at >= 0 ? matrices[at]
                    : cell == 0 || cell == 5 || cell == 10 ? 1.0
                    : 0.0
                );
            }
        }

        /// <summary>The RASTERVARIABLES of the drawing: frames shown and pictures finely where its DXF does not say.</summary>
        private void WriteRasterVariables()
        {
            DwgGroups variables = _record.Of("AcDbRasterVariables");
            _data.BitLong(variables.Int(90));
            _data.BitShort(variables.Int(70, 1));
            _data.BitShort(variables.Int(71, 1));
            _data.BitShort(variables.Int(72));
        }

        /// <summary>The MLINESTYLE named <paramref name="name"/>: the entry of the dictionary ACAD_MLINESTYLE.</summary>
        private ulong EntryOfStyle(string name)
        {
            DwgRecord style = _drawing.Objects.Find(record =>
                record.Type == "MLINESTYLE"
                && string.Equals(
                    record.Of("AcDbMlineStyle").Text(2).Trim(),
                    name.Trim(),
                    StringComparison.OrdinalIgnoreCase
                )
            );
            return style?.Handle ?? 0;
        }

        private void WriteViewport()
        {
            DwgGroups viewport = _record.Of("AcDbViewport");
            List<string> frozen = viewport.Each(R2004Plus ? 331 : 341);

            if (frozen.Count == 0)
            {
                frozen = viewport.Each(R2004Plus ? 341 : 331);
            }

            List<ulong> layers = frozen.ConvertAll(DwgRecord.Hex).FindAll(handle => _written.Contains(handle));
            _data.Point3(viewport.Point(10));
            _data.BitDouble(viewport.Double(40));
            _data.BitDouble(viewport.Double(41));
            _data.Point3(viewport.Point(17));
            _data.Point3(viewport.Point(16, 0, 0, 1));
            _data.BitDouble(Radians(viewport.Double(51)));
            _data.BitDouble(viewport.Double(45));
            _data.BitDouble(viewport.Double(42, 50.0));
            _data.BitDouble(viewport.Double(43));
            _data.BitDouble(viewport.Double(44));
            _data.BitDouble(Radians(viewport.Double(50)));
            _data.RawPoint2(viewport.Point(12));
            _data.RawPoint2(viewport.Point(13));
            _data.RawPoint2(viewport.Point(14, 10, 10));
            _data.RawPoint2(viewport.Point(15, 10, 10));
            _data.BitShort(viewport.Int(72, 1000));

            if (R2007Plus)
            {
                _data.BitShort(viewport.Int(61, 5));
            }

            _data.BitLong(layers.Count);
            _data.BitLong(viewport.Int(90));
            T(viewport.Text(1));
            _data.RawChar(viewport.Int(281));
            _data.Bit(viewport.Int(74) != 0);
            _data.Bit(viewport.Int(71) != 0);
            _data.Point3(viewport.Point(110));
            _data.Point3(viewport.Point(111, 1));
            _data.Point3(viewport.Point(112, 0, 1));
            _data.BitDouble(viewport.Double(146));
            _data.BitShort(viewport.Int(79));

            if (R2004Plus)
            {
                int shadePlot = viewport.Int(170);

                if (R2007Plus && shadePlot == 4)
                {
                    ulong shadePlotId = viewport.Handle(333);

                    if (shadePlotId != 0 && !_written.Contains(shadePlotId))
                    {
                        shadePlot = 0;
                    }
                }

                _data.BitShort(shadePlot);
            }

            if (R2007Plus)
            {
                _data.Bit(viewport.Int(292, 1) != 0);
                _data.RawChar(viewport.Int(282, 1));
                _data.BitDouble(viewport.Double(141));
                _data.BitDouble(viewport.Double(142));
                WriteColour(viewport.Int(63, 250), viewport.Has(421) ? viewport.Int(421) : -1, viewport.Text(431));
            }

            foreach (ulong layer in layers)
            {
                H(R2004Plus ? 4 : 5, layer);
            }

            H(5, viewport.Handle(340));

            if (!R2004Plus)
            {
                H(5, ViewportHeaders.TryGetValue(_record.Handle, out ulong header) ? header : 0);
            }

            H(5, viewport.Handle(345));
            H(5, viewport.Handle(346));

            if (R2007Plus)
            {
                H(4, viewport.Handle(332));
                H(5, viewport.Handle(348));
                H(4, viewport.Handle(333));
                H(3, viewport.Handle(361));
            }
        }

        /// <summary>The groups of a run read in order: each value taken where the next group has its code, a default where not.</summary>
        private sealed class Cursor
        {
            private readonly List<KeyValuePair<int, string>> _groups;
            private int _at;

            public Cursor(DwgGroups groups)
            {
                _groups = new List<KeyValuePair<int, string>>(groups.All);
            }

            public Cursor(List<KeyValuePair<int, string>> groups, int at = 0)
            {
                _groups = groups;
                _at = at;
            }

            /// <summary>The handle of the code, in hex; 0 where the next group is not of the code.</summary>
            public ulong Handle(int code) => At(code) ? DwgRecord.Hex(_groups[_at++].Value) : 0;

            public bool At(int code) => _at < _groups.Count && _groups[_at].Key == code;

            /// <summary>The code of the group after the next, -1 where there is none.</summary>
            public int CodeAfterNext => _at + 1 < _groups.Count ? _groups[_at + 1].Key : -1;

            /// <summary>The code of the next group, -1 at the end.</summary>
            public int Code => _at < _groups.Count ? _groups[_at].Key : -1;

            /// <summary>The number of unread groups remaining.</summary>
            public int Remaining => _groups.Count - _at;

            public string Text(int code, string otherwise = "")
            {
                return At(code) ? _groups[_at++].Value : otherwise;
            }

            /// <summary>
            /// The value of the code, a text that is shown, with the caret form of a control character read as the character as a
            /// DWG holds it; <paramref name="otherwise"/> where the next group is not of the code. A name or a handle is taken by
            /// <see cref="Text"/>, as it stands.
            /// </summary>
            public string Words(int code, string otherwise = "") =>
                At(code) ? DxfReader.Carets(_groups[_at++].Value) : otherwise;

            public int Int(int code, int otherwise = 0) => At(code) ? DwgRecord.Int(_groups[_at++].Value) : otherwise;

            /// <summary>
            /// The true colour after a colour's index, where the next groups give one: 0xRRGGBB under
            /// <paramref name="code"/>, else -1; <paramref name="name"/> the name of a colour of a book, ten codes on, else null.
            /// </summary>
            public int TrueColour(int code, out string name)
            {
                int rgb = At(code) ? Int(code) & 0xFFFFFF : -1;
                name = At(code + 10) ? Text(code + 10) : null;
                return rgb;
            }

            /// <summary>
            /// The one number of a colour of a cell style whose index has just been read: its true colour where
            /// <see cref="TrueColour"/> finds one, 0xC8 for 257 (none), else that of the index.
            /// </summary>
            public int Raw(int index, int code, out string name)
            {
                int rgb = TrueColour(code, out name);
                return rgb >= 0 ? unchecked((int)0xC2000000) | rgb
                    : index == 257 ? unchecked((int)0xC8000000)
                    : RawOf(index);
            }

            /// <summary>Reads a non-negative count under <paramref name="code"/>, clamped to the unread groups remaining.</summary>
            public int Count(int code)
            {
                int value = Int(code);
                return value <= 0 ? 0 : Math.Min(value, Remaining);
            }

            public double Double(int code, double otherwise = 0.0) =>
                At(code) ? DwgRecord.Double(_groups[_at++].Value) : otherwise;

            /// <summary>A point of the code, the code plus 10 and, where it follows, plus 20.</summary>
            public double[] Point(int code)
            {
                double x = Double(code);
                double y = Double(code + 10);
                return new[] { x, y, Double(code + 20) };
            }

            /// <summary>Skips groups up to the next of <paramref name="code"/>, before any of <paramref name="stops"/>.</summary>
            public void SkipTo(int code, params int[] stops)
            {
                while (_at < _groups.Count && _groups[_at].Key != code && Array.IndexOf(stops, _groups[_at].Key) < 0)
                {
                    _at++;
                }
            }
        }

        private void WriteHatch()
        {
            var hatch = new Cursor(_record.Of("AcDbHatch"));
            DwgGroups all = _record.Of("AcDbHatch");

            if (R2004Plus)
            {
                _data.BitLong(all.Int(450));
                _data.BitLong(all.Int(451));
                _data.BitDouble(all.Double(460));
                _data.BitDouble(all.Double(461));
                _data.BitLong(all.Int(452));
                _data.BitDouble(all.Double(462));
                var gradient = new Cursor(all);
                gradient.SkipTo(453);
                int colours = gradient.Count(453);
                _data.BitLong(colours);

                for (int i = 0; i < colours; i++)
                {
                    gradient.SkipTo(463);
                    _data.BitDouble(gradient.Double(463));
                    int index = gradient.Int(63, 256);
                    WriteColour(index, gradient.TrueColour(421, out string named), named);
                }

                T(all.Text(470));
            }

            double[] elevation = hatch.Point(10);
            double[] normal = hatch.Point(210);
            _data.BitDouble(elevation[2]);
            _data.Point3(normal[0] == 0.0 && normal[1] == 0.0 && normal[2] == 0.0 ? ZAxis : normal);
            T(hatch.Text(2));
            bool solid = hatch.Int(70) != 0;
            if (hatch.At(63))
            {
                hatch.Int(63);
            }

            _data.Bit(solid);
            _data.Bit(hatch.Int(71) != 0);
            int paths = hatch.Count(91);
            _data.BitLong(paths);
            bool derived = false;
            var sources = new List<List<ulong>>();

            for (int i = 0; i < paths; i++)
            {
                hatch.SkipTo(92);
                int flags = hatch.Int(92);
                derived |= (flags & 4) != 0;
                _data.BitLong(flags);

                if ((flags & 2) != 0)
                {
                    bool bulges = hatch.Int(72) != 0;
                    bool closed = hatch.Int(73) != 0;
                    int count = hatch.Count(93);
                    _data.Bit(bulges);
                    _data.Bit(closed);
                    _data.BitLong(count);

                    for (int j = 0; j < count; j++)
                    {
                        double[] point = hatch.Point(10);
                        _data.RawPoint2(point);

                        if (bulges)
                        {
                            _data.BitDouble(hatch.Double(42));
                        }
                    }
                }
                else
                {
                    int edges = hatch.Count(93);
                    _data.BitLong(edges);

                    for (int j = 0; j < edges; j++)
                    {
                        WriteHatchEdge(hatch);
                    }
                }

                hatch.SkipTo(97, 92, 75);
                int count2 = hatch.Count(97);
                var path = new List<ulong>();

                for (int j = 0; j < count2; j++)
                {
                    path.Add(DwgRecord.Hex(hatch.Text(330, "0")));
                }

                path = path.FindAll(handle => _written.Contains(handle));
                _data.BitLong(path.Count);
                sources.Add(path);
            }

            hatch.SkipTo(75);
            _data.BitShort(hatch.Int(75));
            _data.BitShort(hatch.Int(76, 1));

            if (!solid)
            {
                _data.BitDouble(Radians(hatch.Double(52)));
                _data.BitDouble(hatch.Double(41, 1.0));
                _data.Bit(hatch.Int(77) != 0);
                int lines = hatch.Count(78);
                _data.BitShort(lines);

                for (int i = 0; i < lines; i++)
                {
                    _data.BitDouble(Radians(hatch.Double(53)));
                    _data.BitDouble(hatch.Double(43));
                    _data.BitDouble(hatch.Double(44));
                    _data.BitDouble(hatch.Double(45));
                    _data.BitDouble(hatch.Double(46));
                    int dashes = hatch.Count(79);
                    _data.BitShort(dashes);

                    for (int j = 0; j < dashes; j++)
                    {
                        _data.BitDouble(hatch.Double(49));
                    }
                }
            }

            if (derived)
            {
                hatch.SkipTo(47, 98);
                _data.BitDouble(hatch.Double(47));
            }

            hatch.SkipTo(98);
            int seeds = hatch.Count(98);
            _data.BitLong(seeds);

            for (int i = 0; i < seeds; i++)
            {
                _data.RawPoint2(hatch.Point(10));
            }

            foreach (List<ulong> path in sources)
            {
                foreach (ulong source in path)
                {
                    H(4, source);
                }
            }
        }

        private void WriteHatchEdge(Cursor hatch)
        {
            int kind = hatch.Int(72);
            _data.RawChar(kind);

            switch (kind)
            {
                case 1:
                    _data.RawPoint2(hatch.Point(10));
                    _data.RawPoint2(hatch.Point(11));
                    break;
                case 2:
                    _data.RawPoint2(hatch.Point(10));
                    _data.BitDouble(hatch.Double(40));
                    _data.BitDouble(Radians(hatch.Double(50)));
                    _data.BitDouble(Radians(hatch.Double(51)));
                    _data.Bit(hatch.Int(73, 1) != 0);
                    break;
                case 3:
                    _data.RawPoint2(hatch.Point(10));
                    _data.RawPoint2(hatch.Point(11));
                    _data.BitDouble(hatch.Double(40));
                    _data.BitDouble(Radians(hatch.Double(50)));
                    _data.BitDouble(Radians(hatch.Double(51)));
                    _data.Bit(hatch.Int(73, 1) != 0);
                    break;
                case 4:
                    _data.BitLong(hatch.Int(94, 3));
                    bool rational = hatch.Int(73) != 0;
                    _data.Bit(rational);
                    _data.Bit(hatch.Int(74) != 0);
                    int knots = hatch.Count(95);
                    int controls = hatch.Count(96);
                    _data.BitLong(knots);
                    _data.BitLong(controls);

                    for (int i = 0; i < knots; i++)
                    {
                        _data.BitDouble(hatch.Double(40));
                    }

                    for (int i = 0; i < controls; i++)
                    {
                        _data.RawPoint2(hatch.Point(10));

                        if (rational)
                        {
                            _data.BitDouble(hatch.Double(42, 1.0));
                        }
                    }

                    // A drawing before R2010 has no fit points on a spline edge: its 97 here is the path's count of boundary
                    // objects, which is followed by their handles (330), never by fit points (11).
                    int fits = hatch.At(97) && hatch.CodeAfterNext == 330 ? 0 : hatch.Count(97);
                    var fitPoints = new List<double[]>(Math.Min(fits, 1024));

                    for (int i = 0; i < fits; i++)
                    {
                        fitPoints.Add(hatch.Point(11));
                    }

                    double[] startTangent = fits > 0 ? hatch.Point(12) : null;
                    double[] endTangent = fits > 0 ? hatch.Point(13) : null;

                    if (R2010Plus)
                    {
                        _data.BitLong(fitPoints.Count);

                        foreach (double[] fit in fitPoints)
                        {
                            _data.RawPoint2(fit);
                        }

                        if (fitPoints.Count > 0)
                        {
                            _data.RawPoint2(startTangent);
                            _data.RawPoint2(endTangent);
                        }
                    }

                    break;
            }
        }
    }
}
