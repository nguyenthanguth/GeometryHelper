using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GeometryHelper.Geometry;
using GeometryHelper.Internal.Nurbs;
using static GeometryHelper.Dxf.DxfLeaderGroups;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfMLeader
    {
        // The arrows ezdxf draws from their insertion point, with no length to take off the line: by name, the "_" left off.
        private static readonly HashSet<string> NoLength = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ARCHTICK",
            "OBLIQUE",
            "DOTSMALL",
            "SMALL",
            "INTEGRAL",
            "NONE",
        };

        /// <summary>
        /// Gets the entities the multileader breaks into, as AutoCAD 2021's <c>Explode</c> gives them from its context data: its
        /// content first, an MTEXT of its words (<see cref="MText"/>, as wide as the context data says, which the scale has
        /// scaled already, as AutoCAD 2021 writes it, in its text style and text colour) or an INSERT of its block
        /// (<see cref="BlockContent"/> at <see cref="BlockPosition"/>, scaled, turned and coloured so, its attributes given the
        /// values the multileader holds), either in the multileader's own linetype and lineweight, as AutoCAD 2021 gives them;
        /// then, leader by leader, its dogleg, a LINE from the last point of the leader along its direction, of no length where
        /// the dogleg has none, as AutoCAD 2021 draws it, where the multileader has one, its leader lines are not splined and
        /// the leader runs left or right of the words, a leader of no line giving its dogleg alone and one of no landing yet
        /// (<see cref="AddLeader"/>) nothing, as AutoCAD 2021 draws them; then line by line, unless the line is invisible, an LWPOLYLINE
        /// through the vertices to the last point of the leader, and the arrowhead at the first vertex. A splined line is one
        /// SPLINE fitted through the same points, leaving along its first segment and reaching along its dogleg, its knots the
        /// lengths of the chords, as AutoCAD's. Without a dogleg, a line on the left or right of the words runs on to the end the
        /// dogleg would have; so does every line of a multileader whose leader lines are splined (<see cref="LeaderLineType"/>),
        /// which AutoCAD 2021 draws with no dogleg: two lines splined from (0, 0) and (0, 100) to a dogleg from (90, 48) to
        /// (98, 48) give two SPLINEs fitted from the backs of their arrows to (98, 48) and no LINE. The arrowhead is drawn where
        /// the first segment is more than twice as long as the arrow, as AutoCAD draws it: an INSERT of the line's or the
        /// multileader's arrow block, turned to point away from the line, by an angle from nought to a whole turn, and scaled to
        /// the arrow's size, or AutoCAD's closed filled arrow as a SOLID a third as wide as long, its corners the one on the
        /// right of the line, the tip and the one on its left; the line then starts at the back of the arrow. Each part is on
        /// the multileader's layer, and a colour of BYBLOCK, as the style Standard gives the words and the lines, or of BYLAYER is
        /// the multileader's own colour, as AutoCAD 2021 gives it; the arrowhead has the multileader's own linetype, and the SOLID its
        /// own lineweight, the INSERT the lineweight of its line, as AutoCAD 2021 gives them: a multileader of lineweight 0.30
        /// and linetype Continuous of its own, its leader lines 0.50, gives a SOLID of 0.30 or an INSERT of 0.50, both
        /// Continuous.
        /// A line is drawn with the type, colour, linetype, lineweight and arrow size of its own where its flags (93) say it has
        /// them, BYBLOCK among them, and its colour where it has no flags and its colour is not BYBLOCK, as ezdxf writes one;
        /// else with the multileader's (<see cref="GetLeaderLineType"/>, <see cref="GetLeaderLineColor"/>,
        /// <see cref="GetLeaderLineWeight"/>): a line splined of its own is one SPLINE among the straight lines of the others, one
        /// invisible of its own gives nothing, and a line of arrows 2 of its own under arrows 4 starts 2 from its tip; a size of
        /// its own is unscaled, as the multileader's own (42), and drawn times the scale of the context data, 4 at a scale of 2,
        /// where a line of none is drawn with the size of the context data (140). The words on the right of two leader lines
        /// with a dogleg of 8 give an MTEXT, the dogleg's LINE, and for each line an LWPOLYLINE and a SOLID. A multileader scaled
        /// to nothing gives nothing. A multileader with a text frame
        /// (<see cref="EnableFrameText"/>) gives it last, where a font measures its words: an LWPOLYLINE of the colour BYBLOCK
        /// round them, as AutoCAD 2021 gives it; BYBLOCK is what its EXPLODE gives, AutoCAD drawing the frame of a
        /// multileader in the leader lines' colour, the multileader's own where that is BYBLOCK or BYLAYER. No frame is given
        /// where the words are not measured (see <see cref="DxfMText.InkFrame"/>). Where <see cref="DxfDatabase.FontSearchPath"/>
        /// is set, a framed multileader therefore gives one entity more, and its extents are larger by the frame. The lines AutoCAD draws under or over the words, as long as the words are
        /// wide, are AutoCAD's to work out from its fonts, and are not among them. A copy in no file, made
        /// by <see cref="DxfEntity.Clone"/>, finds the blocks, the linetype and the text style its record names in the drawing it
        /// was copied from, as a dimension's copy finds its block, and gives what the original gives, the values of its attributes
        /// among it; where that drawing has erased a block it names since, it is refused, rather than drawn without it.
        /// </summary>
        /// <returns>The entities, in no file, to be added to a drawing by <see cref="DxfBlockTableRecord.AppendEntity(DxfEntity)"/>.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the multileader has no context data, which AutoCAD draws it from;
        /// or is a copy in no file whose content or arrows are a block the drawing it was copied from has erased since, the
        /// handle of the block said.</exception>
        public override IReadOnlyList<DxfEntity> Explode() => ExplodeParts(false);

        /// <summary>What <see cref="Explode"/> gives, the lines of the leaders cut at their breaks where <paramref name="broken"/> says (<see cref="ExplodeBroken"/>).</summary>
        private IReadOnlyList<DxfEntity> ExplodeParts(bool broken)
        {
            Rec rec = Read();
            Ctx ctx = Context(rec);
            var parts = new List<DxfEntity>();
            double scale = Num(Text(ctx.Head, 40), 1.0);

            if (!(Math.Abs(scale) > 1E-9))
            {
                return parts.AsReadOnly();
            }

            string layer = Layer;

            // A copy in no file reads what its record names in the drawing it was copied from.
            DxfDatabase database =
                IsResident ? Database()
                : Item.File.IsDetached ? Item.File.NamingDrawing?.Database
                : null;
            Content(rec, ctx, layer, database, parts);
            int ownColour = ColorIndex;
            int? ownTrueColour = TrueColor;
            DxfLineWeight entityWeight = LineWeight;
            string entityLinetype = Linetype;
            DxfLeaderType type = LeaderLineType;

            if (
                type == DxfLeaderType.InVisibleLeader
                && !ctx.Leaders.Exists(l =>
                    l.Lines.Exists(line => LineType(line.Groups, type) != DxfLeaderType.InVisibleLeader)
                )
            )
            {
                AddTextFrame(rec, ctx, parts);
                return parts.AsReadOnly();
            }

            string linetype = LinetypeName(database, Text(rec.After, 341));
            DxfLineWeight weight = LeaderLineWeight;
            string leaderColour = Text(rec.After, 91) ?? ByBlock;
            double size = Num(Text(ctx.Head, 140), ArrowSize);
            GeoVector3 normal = Normal;
            double tolerance = Tolerance.Default.EqualPoint;
            var arrows = Arrows(rec.After);
            string arrowHandle = Text(rec.After, 342);
            DxfBlockTableRecord arrow = arrowHandle == null ? null : Block(database, arrowHandle, "its arrows");

            foreach (LeaderPart leader in ctx.Leaders)
            {
                // A leader of no landing yet draws nothing, as AutoCAD 2021 draws it (a1-addleader-line).
                if (!HasLanding(leader))
                {
                    continue;
                }

                Landing(leader, out GeoPoint3 last, out bool horizontal, out GeoVector3 along);
                bool landed = Doglegged(rec.After) && horizontal;

                // The dogleg, once for the leader, in the multileader's look, where a line of it is drawn or it has none: of no
                // length too (a1-k-right-negdogleg-only).
                if (
                    landed
                    && (
                        leader.Lines.Count == 0
                        || leader.Lines.Exists(l => LineType(l.Groups, type) != DxfLeaderType.InVisibleLeader)
                    )
                )
                {
                    var dogleg = new DxfLine(last, last.Add(along)) { Layer = layer };
                    Colour(dogleg, leaderColour, ownColour, ownTrueColour);

                    if (linetype != null)
                    {
                        dogleg.Linetype = linetype;
                    }

                    dogleg.LineWeight = weight;
                    parts.Add(dogleg);
                }

                foreach (LinePart line in leader.Lines)
                {
                    // The line's own look where its flags say it has one, else the multileader's.
                    List<KeyValuePair<int, string>> own = line.Groups;
                    DxfLeaderType lineType = LineType(own, type);

                    if (lineType == DxfLeaderType.InVisibleLeader)
                    {
                        continue;
                    }

                    string ownWeight = Own(own, LineWeightFlag, 171);
                    DxfLineWeight lineWeight = ownWeight == null ? weight : (DxfLineWeight)Whole(ownWeight, -2);
                    string ownLinetype = Own(own, LinetypeFlag, 340);
                    string lineLinetype =
                        ownLinetype == null ? linetype : LinetypeName(database, ownLinetype) ?? linetype;
                    // A line's own size is unscaled, as the multileader's own (42), and drawn times the scale.
                    string ownSize = Own(own, ArrowSizeFlag, 40);
                    double lineSize = ownSize == null ? size : Num(ownSize, 4.0) * scale;
                    string colour = LineColour(own) ?? leaderColour;

                    void Give(DxfEntity part, DxfLineWeight partWeight)
                    {
                        part.Layer = layer;
                        Colour(part, colour, ownColour, ownTrueColour);

                        if (lineLinetype != null)
                        {
                            part.Linetype = lineLinetype;
                        }

                        part.LineWeight = partWeight;
                        parts.Add(part);
                    }

                    // To the last point of the leader where its dogleg is drawn apart; else on to where the dogleg would end.
                    List<GeoPoint3> vertices = landed ? line.Vertices() : Path(line, last, horizontal, false, along);

                    if (landed)
                    {
                        vertices.Add(last);
                    }

                    if (vertices.Count < 2)
                    {
                        continue;
                    }

                    GeoVector3 first = vertices[0].GetVectorTo(vertices[1]);
                    double run = first.Length;
                    GeoVector3 direction = run > 0.0 ? first.Multiply(1.0 / run) : new GeoVector3(1.0, 0.0, 0.0);

                    DxfEntity head = null;

                    if (run * lineSize > 0.0 && run > 2.0 * lineSize)
                    {
                        string ownArrow = Own(own, ArrowFlag, 341);
                        DxfBlockTableRecord block =
                            (Whole(Text(own, 93), 0) & ArrowFlag) != 0
                                ? (ownArrow == null ? null : Block(database, ownArrow, "the arrow of a leader line"))
                            : arrows.TryGetValue(Whole(Text(line.Groups, 91), 0), out string handle)
                                ? Block(database, handle, "the arrow of a leader line")
                            : arrow;
                        head = Arrowhead(vertices[0], direction, lineSize, normal, block);
                        string name = block?.Name.TrimStart('_');
                        vertices[0] = vertices[0]
                            .Add(direction.Multiply(name != null && NoLength.Contains(name) ? 0.0 : lineSize));
                    }

                    if (lineType == DxfLeaderType.SplineLeader)
                    {
                        GeoVector3 end = horizontal
                            ? along
                            : vertices[vertices.Count - 2].GetVectorTo(vertices[vertices.Count - 1]);
                        DxfSpline spline = DxfLeader.ParameterSpline(
                            vertices,
                            tolerance,
                            direction,
                            end.Length > 0.0 ? end : (GeoVector3?)null,
                            true
                        );

                        if (spline != null)
                        {
                            Give(spline, lineWeight);
                        }
                    }
                    else
                    {
                        List<DxfLeaderBreak> cuts = broken ? line.Breaks() : null;

                        // Each stretch the breaks leave, or the whole line where it has none.
                        foreach (
                            List<GeoPoint3> stretch in cuts != null && cuts.Count > 0
                                ? Pieces(vertices, cuts)
                                : new List<List<GeoPoint3>> { vertices }
                        )
                        {
                            if (DxfLeader.PlanePolyline(stretch, normal, tolerance) is DxfPolyline polyline)
                            {
                                Give(polyline, lineWeight);
                            }
                            else
                            {
                                // Off the multileader's plane, which a polyline cannot hold: a LINE between each two points.
                                for (int i = 0; i + 1 < stretch.Count; i++)
                                {
                                    if (stretch[i].DistanceTo(stretch[i + 1]) > tolerance)
                                    {
                                        Give(new DxfLine(stretch[i], stretch[i + 1]), lineWeight);
                                    }
                                }
                            }
                        }
                    }

                    if (head != null)
                    {
                        // The multileader's own linetype; a SOLID of its own lineweight, an INSERT of its line's, as AutoCAD 2021 gives them.
                        Give(head, head is DxfSolid ? entityWeight : lineWeight);
                        head.Linetype = entityLinetype;
                    }
                }
            }

            AddTextFrame(rec, ctx, parts);
            return parts.AsReadOnly();
        }

        /// <summary>
        /// Runs the dogleg of a multileader whose words have no frame and are held at the middle or the right on to the ink of
        /// their first line, as AutoCAD writes it into an R12: the words "Short" and "A longer second line" held at the middle
        /// from a landing at (30, 20), whose dogleg is 0.36 long, have it run from (30, 20) to (47.03, 20), the ink of "Short"
        /// beginning at 46.67; held at the right, to (63.69, 20). Left as it is where the words are held at the left, have a
        /// frame, or no font measures them.
        /// </summary>
        /// <param name="parts">What <see cref="Explode"/> gave, among them the words and the dogleg, which this changes.</param>
        internal void R12Landing(IReadOnlyList<DxfEntity> parts)
        {
            if (EnableFrameText)
            {
                return;
            }

            DxfMText words = null;
            DxfLine dogleg = null;

            foreach (DxfEntity part in parts)
            {
                words = words ?? part as DxfMText;
                dogleg = dogleg ?? part as DxfLine;
            }

            double? offset = words?.FirstInkOffset();

            if (dogleg == null || offset == null || Math.Abs(offset.Value) < Tolerance.Default.EqualPoint)
            {
                return;
            }

            GeoVector3 along = words.ReadingDirection;
            GeoPoint3 start = dogleg.StartPoint;

            if (dogleg.Delta.DotProduct(along) <= 0.0)
            {
                return;
            }

            double reach = start.GetVectorTo(words.Location.Add(along.Multiply(offset.Value))).DotProduct(along);

            if (reach > 0.0)
            {
                dogleg.EndPoint = dogleg.EndPoint.Add(along.Multiply(reach));
            }
        }

        /// <summary>
        /// Adds after the parts of a multileader with a text frame that frame, as AutoCAD 2021's <c>EXPLODE</c> gives it, last:
        /// an LWPOLYLINE of five corners, the first written again, round the ink of the words and the landing gap of the
        /// context data off it (see <see cref="DxfMText.InkFrame"/>), of the colour BYBLOCK, the multileader's linetype and
        /// linetype scale, and the lineweight of its leader lines. "Note" of txt 2.5 high held at the middle left at (30, 20),
        /// with a gap of 0.09, gives a frame from (29.91, 18.57) to (39.26, 21.25). Nothing is added where the multileader
        /// holds no words, or no font measures them (<see cref="DxfDatabase.FontSearchPath"/>).
        /// </summary>
        private void AddTextFrame(Rec rec, Ctx ctx, List<DxfEntity> parts)
        {
            // The words, where the multileader holds them, are the first of its parts.
            if (Whole(Text(rec.After, 292), 0) == 0 || parts.Count == 0 || !(parts[0] is DxfMText words))
            {
                return;
            }

            List<GeoPoint3> corners = words.InkFrame(Num(Text(ctx.Head, 145), 2.0));
            DxfPolyline frame =
                corners == null ? null : DxfLeader.PlanePolyline(corners, Normal, Tolerance.Default.EqualPoint);

            if (frame == null)
            {
                return;
            }

            frame.SetPropertiesFrom(words);
            frame.Color = DxfColor.ByBlock;
            frame.LineWeight = LeaderLineWeight;
            frame.LinetypeScale = LinetypeScale;
            parts.Add(frame);
        }

        /// <summary>How a leader line is drawn: its own type (170) where its flags (93) say it has one, else the multileader's.</summary>
        private static DxfLeaderType LineType(List<KeyValuePair<int, string>> line, DxfLeaderType type)
        {
            string own = Own(line, LineTypeFlag, 170);
            return own == null ? type : (DxfLeaderType)Whole(own, 1);
        }

        /// <summary>The name of the linetype of a handle in the drawing given; null where it has none.</summary>
        private static string LinetypeName(DxfDatabase database, string handle)
        {
            handle = handle?.Trim();
            return
                handle != null
                && database != null
                && database.TryGetObject(handle, out DxfDBObject found)
                && found is DxfLinetypeTableRecord record
                ? record.Name
                : null;
        }

        /// <summary>
        /// Whether the doglegs of a multileader are drawn, as AutoCAD 2021 draws them: where it has them (291) and its leader lines
        /// are not splined (170), which AutoCAD draws with none, its <c>EnableDogleg</c> false.
        /// </summary>
        private static bool Doglegged(List<KeyValuePair<int, string>> after) =>
            Whole(Text(after, 291), 1) != 0 && Whole(Text(after, 170), 1) != (int)DxfLeaderType.SplineLeader;

        /// <summary>
        /// Where the lines of a leader end, as <see cref="Explode"/> draws them: the last point of the leader (10), whether its
        /// dogleg runs left or right of the content (271 of 0), and the dogleg, along the leader's direction (11, where 291 gives
        /// one), else x, its length (40) long.
        /// </summary>
        private static void Landing(LeaderPart leader, out GeoPoint3 last, out bool horizontal, out GeoVector3 along)
        {
            last = PointOf(leader.Head, 10, new GeoPoint3(0.0, 0.0, 0.0));
            horizontal = Whole(Text(leader.Head, 271) ?? Text(leader.Tail, 271), 0) == 0;
            double length = Num(Text(leader.Head, 40), 1.0);
            along =
                Whole(Text(leader.Head, 291), 0) != 0
                    ? PointOf(leader.Head, 11, new GeoPoint3(1.0, 0.0, 0.0)).ToVector()
                    : new GeoVector3(1.0, 0.0, 0.0);
            along =
                along.Length > 0.0
                    ? DxfOcsTransform.Normalized(along).Multiply(length)
                    : new GeoVector3(length, 0.0, 0.0);
        }

        /// <summary>
        /// The points a leader line runs through, as <see cref="Explode"/> draws it before it steps back for its arrow: its
        /// vertices, the last point of its leader where the dogleg runs left or right and is drawn, and the end of the dogleg
        /// there, else the last point.
        /// </summary>
        private static List<GeoPoint3> Path(
            LinePart line,
            GeoPoint3 last,
            bool horizontal,
            bool dogleg,
            GeoVector3 along
        )
        {
            List<GeoPoint3> vertices = line.Vertices();

            if (horizontal && dogleg)
            {
                vertices.Add(last);
            }

            vertices.Add(horizontal ? last.Add(along) : last);
            return vertices;
        }

        /// <summary>
        /// The lines of the leaders of a MULTILEADER's record, for <see cref="DxfReader"/>, which reads a MULTILEADER as them: for
        /// each leader line, along the path <see cref="Explode"/> draws (<see cref="Path"/>) from its first vertex, where its arrow
        /// points, the points it runs through or, splined, the curve fitted through them with the tangents <see cref="Explode"/>
        /// fits it with, leaving along its first segment and reaching along the dogleg or its last segment; from the arrow's
        /// point, where <see cref="Explode"/> starts at the back of the arrow, so that the two part by up to the arrow's size near
        /// it; each line of its own type where its flags (93) say it has one, as <see cref="Explode"/> draws it. None for an invisible
        /// line, a multileader scaled to nothing, or one with no context data.
        /// </summary>
        /// <param name="groups">The groups of the record as the file holds them, its type left out.</param>
        /// <param name="tolerance">The point tolerance a vertex on the one before it is left out within, in the fitting.</param>
        internal static List<LinePath> LinesOf(IReadOnlyList<KeyValuePair<int, string>> groups, double tolerance)
        {
            var lines = new List<LinePath>();
            Rec rec = Rec.Read(OwnRun(groups));
            Ctx ctx = rec.Context;
            var type = (DxfLeaderType)Whole(Text(rec.After, 170), 1);

            if (ctx == null || !(Math.Abs(Num(Text(ctx.Head, 40), 1.0)) > 1E-9))
            {
                return lines;
            }

            bool landed = Doglegged(rec.After);

            foreach (LeaderPart leader in ctx.Leaders)
            {
                if (!HasLanding(leader))
                {
                    continue;
                }

                Landing(leader, out GeoPoint3 last, out bool horizontal, out GeoVector3 along);

                foreach (LinePart line in leader.Lines)
                {
                    // The line's own type where its flags say it has one, as Explode draws it.
                    DxfLeaderType lineType = LineType(line.Groups, type);

                    if (lineType == DxfLeaderType.InVisibleLeader)
                    {
                        continue;
                    }

                    List<GeoPoint3> vertices = Path(
                        line,
                        last,
                        horizontal,
                        landed && lineType != DxfLeaderType.SplineLeader,
                        along
                    );

                    if (vertices.Count < 2)
                    {
                        continue;
                    }

                    if (lineType != DxfLeaderType.SplineLeader)
                    {
                        lines.Add(new LinePath(vertices, null));
                        continue;
                    }

                    GeoVector3 first = vertices[0].GetVectorTo(vertices[1]);
                    double run = first.Length;
                    GeoVector3 direction = run > 0.0 ? first.Multiply(1.0 / run) : new GeoVector3(1.0, 0.0, 0.0);
                    GeoVector3 end = horizontal
                        ? along
                        : vertices[vertices.Count - 2].GetVectorTo(vertices[vertices.Count - 1]);
                    lines.Add(
                        new LinePath(
                            vertices,
                            DxfLeader.FittedCurve(
                                vertices,
                                tolerance,
                                direction,
                                end.Length > 0.0 ? end : (GeoVector3?)null
                            )
                        )
                    );
                }
            }

            return lines;
        }

        /// <summary>
        /// The own groups of a record, as <see cref="Read"/> reads them: from its first subclass marker past AcDbEntity, that
        /// marker left out, or from its first group where it has no such marker, as a record written without them, to its
        /// extended data, the groups of the applications and the comments left out.
        /// </summary>
        private static List<KeyValuePair<int, string>> OwnRun(IReadOnlyList<KeyValuePair<int, string>> groups)
        {
            int data = groups.Count;
            int body = -1;
            bool braced = false;

            for (int i = 0; i < groups.Count; i++)
            {
                if (groups[i].Key == 1001)
                {
                    data = i;
                    break;
                }

                if (groups[i].Key == 102)
                {
                    braced = groups[i].Value.Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (body < 0 && !braced && groups[i].Key == 100 && groups[i].Value.Trim() != "AcDbEntity")
                {
                    body = i;
                }
            }

            var run = new List<KeyValuePair<int, string>>(data);
            braced = false;

            for (int i = body + 1; i < data; i++)
            {
                if (groups[i].Key == 102)
                {
                    braced = groups[i].Value.Trim().StartsWith("{", StringComparison.Ordinal);
                }
                else if (!braced && groups[i].Key != 999)
                {
                    run.Add(groups[i]);
                }
            }

            return run;
        }

        /// <summary>A leader line as <see cref="LinesOf"/> gives it: the points it runs through, and the curve fitted through them where it is splined.</summary>
        internal sealed class LinePath
        {
            internal LinePath(List<GeoPoint3> points, NurbsCurve curve)
            {
                Points = points;
                Curve = curve;
            }

            /// <summary>The points of the line, its first where the arrow points.</summary>
            internal List<GeoPoint3> Points { get; }

            /// <summary>The curve of a splined line; null for a straight one, or a splined one whose points are all one.</summary>
            internal NurbsCurve Curve { get; }
        }

        /// <summary>
        /// The content of the multileader as <see cref="Explode"/> gives it: its MTEXT or its INSERT, on its layer; none where it
        /// has neither. Its text style and block are read in the drawing given, the one a copy in no file was copied from.
        /// </summary>
        private void Content(Rec rec, Ctx ctx, string layer, DxfDatabase database, List<DxfEntity> parts)
        {
            if (HasSection(ctx, 290, MTextCodes))
            {
                DxfMText mtext = MText;
                Section(ctx.Head, 290, MTextCodes, out int from, out int to);
                List<KeyValuePair<int, string>> m = ctx.Head.GetRange(from, to - from);
                mtext.Layer = layer;
                mtext.MeasuredIn = database;

                // The multileader's own linetype and lineweight, as AutoCAD 2021 gives its words.
                mtext.Linetype = Linetype;
                mtext.LineWeight = LineWeight;
                // Their colour is the text colour (92): the context's MTEXT colour (90) AutoCAD 2021 does not read.
                Colour(mtext, Text(rec.After, 92) ?? ByBlock, ColorIndex, TrueColor);
                string style = Text(m, 340)?.Trim();

                if (
                    style != null
                    && database != null
                    && database.TryGetObject(style, out DxfDBObject found)
                    && found is DxfTextStyleTableRecord record
                )
                {
                    mtext.TextStyleName = record.Name;
                }

                parts.Add(mtext);
                return;
            }

            string handle = HasSection(ctx, 296, BlockCodes) ? BlockText(rec, 341) ?? Text(rec.After, 344) : null;
            DxfBlockTableRecord block = handle == null ? null : Block(database, handle, "its content");

            if (block == null)
            {
                return;
            }

            List<KeyValuePair<int, string>> b = BlockGroups(rec, out _, out _);
            GeoVector3 normal = PointOf(b, 14, new GeoPoint3(0.0, 0.0, 1.0)).ToVector();
            // The block as it is drawn: its scale times the multileader's (16), else its own (10), and its turn (46), else its own (43).
            var insert = new DxfBlockReference(BlockPosition, block)
            {
                ScaleFactors = PointOf(b, 16, PointOf(rec.After, 10, new GeoPoint3(1.0, 1.0, 1.0))).ToVector(),
                Rotation = Num(Text(b, 46), Num(Text(rec.After, 43), 0.0)),
            };

            if (normal.Length > 0.0)
            {
                insert.SetNormalKeepingPlace(normal);
            }

            insert.Layer = layer;
            Colour(insert, Text(b, 93) ?? ByBlock, ColorIndex, TrueColor);

            // The multileader's own linetype and lineweight, as AutoCAD 2021 gives its block.
            insert.Linetype = Linetype;
            insert.LineWeight = LineWeight;

            List<AttrEntry> entries = ReadAttributeEntries(rec.After);
            int attDefPosition = 0;

            foreach (DxfEntity entity in block)
            {
                if (entity is DxfAttributeDefinition definition)
                {
                    attDefPosition++;

                    if (definition.Constant)
                    {
                        continue;
                    }

                    int found = FindAttributeEntry(entries, definition, attDefPosition);

                    if (found >= 0)
                    {
                        var attribute = new DxfAttributeReference();
                        attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
                        int textAt = entries[found].TextAt;
                        attribute.SetWrittenText(textAt >= 0 ? rec.After[textAt].Value : string.Empty);
                        insert.AttributeCollection.AppendAttribute(attribute);
                    }
                }
            }

            parts.Add(insert);
        }

        /// <summary>
        /// The block of a handle the record names, in the drawing given: null where it has none, or the handle is nought, as for a
        /// multileader of a drawing.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown, for a copy in no file, where the drawing it was copied from has
        /// erased the block of the handle since: what it would be drawn with is gone.</exception>
        private DxfBlockTableRecord Block(DxfDatabase database, string handle, string what)
        {
            string trimmed = handle.Trim();
            DxfBlockTableRecord block = BlockByHandle(database, trimmed);

            if (
                block == null
                && !IsResident
                && Item.File.IsDetached
                && Item.File.NamingDrawing is DxfFile origin
                && origin.WasRemoved(trimmed)
            )
            {
                throw new InvalidOperationException(
                    "The MULTILEADER, a copy in no drawing, draws "
                        + what
                        + " with the block of handle "
                        + trimmed
                        + ", which the drawing it was copied from has erased since: append the copy to a drawing that has the block, or explode the original."
                );
            }

            return block;
        }

        /// <summary>The arrow blocks of the leader lines of their own (94 the index of a line, 345 the block), by the index.</summary>
        private static Dictionary<int, string> Arrows(List<KeyValuePair<int, string>> after)
        {
            var arrows = new Dictionary<int, string>();

            for (int i = 0; i + 1 < after.Count; i++)
            {
                if (after[i].Key == 94 && after[i + 1].Key == 345)
                {
                    arrows[Whole(after[i].Value, 0)] = after[i + 1].Value.Trim();
                }
            }

            return arrows;
        }

        /// <summary>
        /// An arrowhead at a point, pointing away from a direction, of a size: an INSERT of its block on the normal, turned so by
        /// an angle from nought to a whole turn, as AutoCAD 2021 turns it,
        /// or, of no block, AutoCAD's closed filled arrow as a SOLID a third as wide as long, as a straight LEADER's: its corner
        /// on the right of the line, the tip, and its corner on the left, as AutoCAD 2021 gives them.
        /// </summary>
        private static DxfEntity Arrowhead(
            GeoPoint3 tip,
            GeoVector3 direction,
            double size,
            GeoVector3 normal,
            DxfBlockTableRecord block
        )
        {
            if (block == null)
            {
                GeoPoint3 back = tip.Add(direction.Multiply(size));
                GeoVector3 side = SideUnit(normal, direction).Multiply(size / 6.0);
                var solid = new DxfSolid(back.Add(side.Negate()), tip, back.Add(side));
                solid.SetNormalKeepingPlace(normal);
                return solid;
            }

            OcsAxes(normal, out GeoVector3 x, out GeoVector3 y);
            GeoVector3 away = direction.Negate();
            double angle = Math.Atan2(away.DotProduct(y), away.DotProduct(x));
            var arrow = new DxfBlockReference(tip, block);
            arrow.SetNormalKeepingPlace(normal);
            arrow.ScaleFactors = new GeoVector3(size, size, size);
            arrow.Rotation = angle < 0.0 ? angle + 2.0 * Math.PI : angle;
            return arrow;
        }

        /// <summary>
        /// Gives the words of a multileader their mask as AutoCAD 2021 explodes them: the flags (90) the fill (292) and the
        /// colour of the drawing's background (291), and with a fill the context's colour (91), scale (141) and transparency
        /// (92).
        /// </summary>
        private static void Mask(DxfMText words, List<KeyValuePair<int, string>> content)
        {
            int flags = (Text(content, 292)?.Trim() == "1" ? 1 : 0) | (Text(content, 291)?.Trim() == "1" ? 2 : 0);

            if (flags == 0)
            {
                return;
            }

            DxfColor colour = DxfMLeaderColors.Of(Text(content, 91));
            words.TakeMask(flags, colour, Text(content, 141)?.Trim() ?? "1.5", Text(content, 92)?.Trim() ?? "0");
        }

        /// <summary>
        /// Puts the mask of the words given into their groups of the context data, as AutoCAD 2021 writes it: the fill (292), the
        /// colour of the drawing's background (291), and with a fill the colour (91), scale (141) and transparency (92), the
        /// last three left as they were without one.
        /// </summary>
        private static void PutMask(List<KeyValuePair<int, string>> content, DxfMText words)
        {
            Put(content, 292, words.BackgroundFill ? "1" : "0", ContextOrder);
            Put(content, 291, words.UseBackgroundColor ? "1" : "0", ContextOrder);

            if (!words.BackgroundFill)
            {
                return;
            }

            DxfColor colour = words.BackgroundFillColor;

            if (colour != null)
            {
                Put(content, 91, DxfMLeaderColors.Text(colour, "value"), ContextOrder);
            }

            PutNumber(content, 141, words.BackgroundScaleFactor, 1.5, ContextOrder);
            Put(content, 92, words.MaskTransparency, ContextOrder);
        }

        /// <summary>
        /// Gives the words of a multileader their columns: the type (173), static or dynamic, the width (142) and gutter (143),
        /// whether dynamic columns are all of one height (293), whether they run from right to left (294), a height for each
        /// (144), and the MTEXT's defined height (44). Two static columns 30 wide with a gutter of 5 are an MTEXT 65 wide, as
        /// AutoCAD 2021 gives it.
        /// </summary>
        private static void Columns(DxfMText words, List<KeyValuePair<int, string>> content)
        {
            int type = Whole(Text(content, 173), 0);
            double width = Num(Text(content, 142), 0.0);
            double gutter = Math.Max(0.0, Num(Text(content, 143), 0.0));

            if ((type != 1 && type != 2) || !(width > 0.0))
            {
                return;
            }

            List<double> heights = content
                .Where(g => g.Key == 144)
                .Select(g => Math.Max(0.0, Num(g.Value, 0.0)))
                .ToList();
            int count = Math.Max(1, heights.Count);
            double height = Num(Text(content, 44), 0.0);

            if (height > 0.0)
            {
                words.Height = height;
            }

            if (type == 1)
            {
                words.SetStaticColumns(width, gutter, count);
            }
            else
            {
                bool auto = Whole(Text(content, 293), 0) != 0;
                words.SetDynamicColumns(width, gutter, auto);
                words.ColumnCount = count;

                for (int i = 0; !auto && i < heights.Count; i++)
                {
                    words.SetColumnHeight(i, heights[i]);
                }
            }

            words.ColumnFlowReversed = Whole(Text(content, 294), 0) != 0;
        }

        /// <summary>
        /// Puts the columns of the words given into their groups of the context data, as <see cref="Columns"/> reads them,
        /// written as AutoCAD 2021 writes them: a 144 for each column, its height for dynamic columns of their own heights and
        /// nought for the others, and the defined height (44) but for those. Words of no columns take the columns the data had
        /// out; a record that had none is left as it was.
        /// </summary>
        private static void PutColumns(List<KeyValuePair<int, string>> content, DxfMText words)
        {
            DxfColumnType type = words.ColumnType;

            if (type == DxfColumnType.NoColumns && Whole(Text(content, 173), 0) == 0)
            {
                return;
            }

            bool own = type == DxfColumnType.DynamicColumns && !words.ColumnAutoHeight;
            Put(content, 173, ((int)type).ToString(CultureInfo.InvariantCulture), ContextOrder);
            Put(content, 293, type == DxfColumnType.DynamicColumns && !own ? "1" : "0", ContextOrder);
            PutNumber(content, 142, words.ColumnWidth, 0.0, ContextOrder);
            PutNumber(content, 143, words.ColumnGutterWidth, 0.0, ContextOrder);
            Put(content, 294, words.ColumnFlowReversed ? "1" : "0", ContextOrder);
            PutNumber(content, 44, own ? 0.0 : words.Height, 0.0, ContextOrder);
            content.RemoveAll(g => g.Key == 144);
            int count = type == DxfColumnType.NoColumns ? 0 : Math.Max(1, words.ColumnCount);
            int after = content.FindIndex(g => g.Key == 294) + 1;

            for (int i = 0; i < count; i++)
            {
                content.Insert(after + i, G(144, Real(own ? words.GetColumnHeight(i) : 0.0)));
            }
        }

        /// <summary>
        /// Gives a part a colour as the multileader writes one (a raw colour): of the index or true; BYBLOCK and BYLAYER the
        /// multileader's own colour (its index and true colour), as AutoCAD 2021's <c>Explode</c> gives them: a BYLAYER leader
        /// line colour on a red multileader gives red lines. One an entity cannot hold is left as it is.
        /// </summary>
        private static void Colour(DxfEntity part, string raw, int ownIndex, int? ownTrue)
        {
            DxfColor colour = DxfMLeaderColors.Of(raw);

            if (colour.ColorMethod == DxfColorMethod.ByBlock || colour.ColorMethod == DxfColorMethod.ByLayer)
            {
                part.ColorIndex = ownIndex;
                part.TrueColor = ownTrue;
            }
            else if (colour.ColorMethod == DxfColorMethod.ByAci || colour.ColorMethod == DxfColorMethod.ByColor)
            {
                part.Color = colour;
            }
        }
    }
}
