using System;
using System.Collections.Generic;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public partial class DxfDBText
    {
        // Set while the text's place is worked out from its words, so that what that writes does not work it out again.
        private bool _realigning;

        /// <summary>
        /// Gets the box the text's words fill, as AutoCAD's <c>GeometricExtents</c>: where the drawing's
        /// <see cref="DxfDatabase.FontSearchPath"/> finds the SHX font of its style, the box of the ink of the whole line of words
        /// upright, its four corners slanted by <see cref="Oblique"/>, turned and placed as the text stands at its
        /// <see cref="Position"/>, as AutoCAD 2021 boxes it (check F1a), the position itself not among them: " A" of txt.shx 4
        /// high at the origin from (4, 0, 0) to (6.667, 4, 0), "A" from (0, 0, 0) to (2.667, 4, 0), and slanted 15 degrees to
        /// (3.738, 4, 0), its top corner moved by 4 times the tangent. A text of no ink is boxed at its position. Of a TrueType
        /// font, the box from the start of the baseline to the last pen, the ink past it counted, each letter boxed from the
        /// lower of its bottom and the baseline as high as it is (check F2): "H" of arial.ttf 4 high from (0, 0, 0) to
        /// (4.035, 4, 0), its advance, and the degree sign from (0, 0, 0) to (2.235, 1.514, 0), though inked from 2.554 up.
        /// A text written backwards (<see cref="IsMirroredInX"/>) or upside down (<see cref="IsMirroredInY"/>) is boxed so,
        /// its box turned over about its position: "Plate fj" of arial.ttf 100 high written backwards at the origin from
        /// (-427.08, -29.4, 0) to (0, 101.71, 0). Elsewhere as <see cref="DxfEntity.GeometricExtents"/> gives it, the position
        /// alone.
        /// </summary>
        /// <exception cref="InvalidOperationException">Thrown, with no font, as <see cref="DxfEntity.GeometricExtents"/> throws.</exception>
        public override GeoAabb3 GeometricExtents
        {
            get
            {
                DxfTextLine line = Words(
                    Height,
                    WidthFactor,
                    out _,
                    out _,
                    out bool verticalStyle,
                    FittedWords,
                    turned: true
                );
                return line == null ? base.GeometricExtents : ExtentsOf(line, verticalStyle);
            }
        }

        // The words a text is fitted, aligned and boxed by. An attribute definition in model space or paper space is drawn as
        // its tag, and AutoCAD 2021 measures that, a constant one too; one in a block it measures by its default value, as an
        // INSERT draws a constant one: MC of "M1" tagged MID in txt.shx 5 high at 20 stands at 14.17 in model space and at
        // 16.67 once -BLOCK has taken it, one that holds a field no differently. A copy in no file is measured as its original.
        private string FittedWords =>
            this is DxfAttributeDefinition { PlacedInSpace: true } definition ? definition.Tag : TextString;

        /// <summary>
        /// The box the words <paramref name="line"/> holds fill as the text stands, as <see cref="GeometricExtents"/> gives it:
        /// for horizontal text, the box of their ink upright with its four corners slanted by <see cref="Oblique"/>; for vertical
        /// text, the box of their ink points already slanted by <see cref="Oblique"/>; turned and placed at its
        /// <see cref="Position"/>.
        /// </summary>
        private GeoAabb3 ExtentsOf(DxfTextLine line, bool verticalStyle = false)
        {
            GeoVector3 normal = Normal;
            GeoPoint3 position = Position;
            GeoPoint3 at = WorldToOcs(normal, position);
            double turn = Rotation;
            double slant = verticalStyle ? 0.0 : Math.Tan(Oblique);
            double cos = Math.Cos(turn);
            double sin = Math.Sin(turn);
            double minX = position.X,
                minY = position.Y,
                minZ = position.Z;
            double maxX = minX,
                maxY = minY,
                maxZ = minZ;

            if (line.Box(out double left, out double right, out double bottom, out double top))
            {
                double back = IsMirroredInX ? -1.0 : 1.0;
                double over = IsMirroredInY ? -1.0 : 1.0;

                // A slanted TrueType line AutoCAD 2021 boxes upright first, then turns that box: turned 30 degrees and
                // slanted 15, it is wider than the slanted letters' corners turned.
                bool boxed = slant != 0.0 && line.IsTrueType;

                if (boxed)
                {
                    left += Math.Min(bottom * slant, top * slant);
                    right += Math.Max(bottom * slant, top * slant);
                }

                minX = minY = minZ = double.PositiveInfinity;
                maxX = maxY = maxZ = double.NegativeInfinity;

                foreach (double x in new[] { left, right })
                {
                    foreach (double y in new[] { bottom, top })
                    {
                        double u = back * (boxed ? x : x + (y * slant));
                        double v = over * y;
                        GeoPoint3 corner = OcsToWorld(
                            normal,
                            new GeoPoint3(at.X + (u * cos) - (v * sin), at.Y + (u * sin) + (v * cos), at.Z)
                        );
                        minX = Math.Min(minX, corner.X);
                        minY = Math.Min(minY, corner.Y);
                        minZ = Math.Min(minZ, corner.Z);
                        maxX = Math.Max(maxX, corner.X);
                        maxY = Math.Max(maxY, corner.Y);
                        maxZ = Math.Max(maxZ, corner.Z);
                    }
                }
            }

            return new GeoAabb3(new GeoPoint3(minX, minY, minZ), new GeoPoint3(maxX, maxY, maxZ));
        }

        /// <summary>Whether the text has fonts to be measured by: its drawing's, or those of the drawing it was copied from.</summary>
        private protected bool HasFonts => DrawingFonts != null;

        /// <summary>The font resolver of the drawing holding this text (or the drawing it was copied from).</summary>
        private DxfFonts DrawingFonts =>
            _measuredIn?.Fonts ?? (IsResident ? Item.File : Item.File.Origin)?.Database?.Fonts;

        // The drawing a text in no file is measured in while it is placed for it, its style with it.
        private DxfDatabase _measuredIn;

        /// <summary>
        /// The box the text's words fill as <see cref="GeometryHelper.Dxf.DxfDBText.GeometricExtents"/> gives it, measured in the
        /// TrueType font arial.ttf where the drawing's <see cref="DxfDatabase.FontSearchPath"/> finds it, whatever the font of
        /// the text's style: the words as AutoCAD 2021 measures an attribute definition of a table's block cell, where it
        /// asks the room a block needs. False where the drawing finds no arial.ttf, or the words are not measured
        /// (<see cref="IsMeasured"/>).
        /// </summary>
        internal bool TryArialExtents(out GeoAabb3 extents)
        {
            extents = default(GeoAabb3);
            DxfFonts fonts = DrawingFonts;

            if (fonts == null || IsMirroredInX || IsMirroredInY || (IsAttribute && Embedded))
            {
                return false;
            }

            DxfTextLine line = fonts.Find("arial.ttf") is DxfTrueTypeFont arial
                ? DxfFonts.Text(arial, null, TextString, Height, WidthFactor)
                : null;

            if (line == null)
            {
                return false;
            }

            extents = ExtentsOf(line);
            return true;
        }

        /// <summary>
        /// The text's words measured in the SHX or TrueType font of its style at a height and width factor, where its drawing's
        /// <see cref="DxfDatabase.FontSearchPath"/> finds it, a copy in no file measured in the drawing it was copied from; null
        /// where it does not, the text is in no drawing, is written backwards or upside down, or is an attribute of several
        /// lines; and where its style's big font is read and its words hold a multibyte code (<c>\M+1D6D0</c>), which AutoCAD
        /// 2021 draws from the big font by its two bytes, whatever its code page (check F1a), and the words read in their own.
        /// </summary>
        private DxfTextLine Words(
            double height,
            double widthFactor,
            out DxfFont font,
            out DxfFonts.Big big,
            out bool verticalStyle,
            string text = null,
            bool turned = false,
            bool ofSeveral = false
        )
        {
            font = null;
            big = null;
            verticalStyle = false;
            DxfFonts fonts = DrawingFonts;

            if (
                fonts == null
                || (!turned && (IsMirroredInX || IsMirroredInY))
                || (!ofSeveral && IsAttribute && Embedded)
            )
            {
                return null;
            }

            DxfTextStyleTableRecord style =
                _measuredIn != null && _measuredIn.TextStyleTable.Has(TextStyleName)
                    ? _measuredIn.TextStyleTable[TextStyleName]
                    : TextStyle;
            verticalStyle = style != null && style.IsVertical;
            font = fonts.FontOf(style, out big, allowVertical: true);
            string raw = big?.Font != null ? GetString(1) ?? string.Empty : string.Empty;

            if (
                raw.IndexOf("\\M+", StringComparison.Ordinal) >= 0
                || raw.IndexOf("\\m+", StringComparison.Ordinal) >= 0
            )
            {
                return null;
            }

            double slant = verticalStyle ? Math.Tan(Oblique) : 0.0;
            return font == null
                ? null
                : DxfFonts.Text(font, big, text ?? TextString, height, widthFactor, verticalStyle, slant);
        }

        /// <summary>
        /// Puts the text where its words stand about its second point, as AutoCAD 2021's <c>AdjustAlignment</c> puts it, where the
        /// drawing's <see cref="DxfDatabase.FontSearchPath"/> finds the SHX or TrueType font of its style; nothing elsewhere, or for a text
        /// aligned left on its baseline. Its first point (10) is worked out from its second (11), its height, width factor,
        /// turn and modes: across, nought for the left, the middle of the box of its words for the centre and the middle, and
        /// the box's right for the right; up, the height down for the top, half of it for the middle, the font's depth below the
        /// baseline for the bottom, and the middle of the box for the middle of the words (72 of 4), the box of the ink, or
        /// from the baseline's start to the last pen where the words end in a space. An annotative text's every context is put
        /// so too, by its own second point, height, turn and horizontal mode. An aligned text (72 of 3) is given the height,
        /// and a fitted one (5) the width factor, its two points apart over the box's right gives the one it has.
        /// </summary>
        // A copy in no file is placed only where the library asks, measured in the fonts of the drawing it was copied from.
        internal void Realign(bool inNoFile = false, bool measured = false)
        {
            if (_realigning || (!IsResident && !inNoFile))
            {
                return;
            }

            // The angle is of the points alone, fonts or none.
            TurnAlongPoints();

            if (DrawingFonts == null)
            {
                return;
            }

            // AutoCAD 2021's AdjustAlignment gives the words of an attribute of several lines no width: its first point stands
            // above, on or below its second alone.
            // EXPLODE, which turns one over, gives them their width all the same (measured).
            bool noWidth = !measured && this is DxfAttributeReference && Embedded;
            string text = FittedWords;
            DxfTextLine words = Words(
                Height,
                WidthFactor,
                out DxfFont font,
                out DxfFonts.Big big,
                out bool verticalStyle,
                text,
                turned: true,
                ofSeveral: this is DxfAttributeReference && Embedded
            );

            // Written backwards or upside down, the words are drawn mirrored about the first point, so that the offset from
            // the second point is the other way along the baseline, or across it; in a vertical style, not measured.
            if (words == null || (verticalStyle && (IsMirroredInX || IsMirroredInY)))
            {
                return;
            }

            double alongSign = IsMirroredInX ? -1.0 : 1.0;
            double upSign = IsMirroredInY ? -1.0 : 1.0;

            _realigning = true;

            try
            {
                int vertical = TextInt(VerticalCode, 0);
                int horizontal = TextInt(72, 0);
                double height = TextDouble(40, 2.5);
                double widthFactor = WidthFactor;
                GeoPoint3 first = TextPoint(10) ?? Origin;
                GeoPoint3 second = TextPoint(11) ?? Origin;

                if ((horizontal == 3 || horizontal == 5) && vertical == 0)
                {
                    if (noWidth)
                    {
                        return;
                    }

                    Fit(font, big, text, horizontal, height, widthFactor, first, second, verticalStyle);
                    return;
                }

                double[] placed = Placed(
                    font,
                    big,
                    text,
                    horizontal,
                    vertical,
                    height,
                    widthFactor,
                    TextDouble(50, 0.0),
                    second.X,
                    second.Y,
                    BitConverter.DoubleToInt64Bits(height) == BitConverter.DoubleToInt64Bits(Height) ? words : null,
                    verticalStyle,
                    alongSign,
                    upSign,
                    noWidth
                );

                if (placed != null)
                {
                    SetText(TextPointGroups(10, new GeoPoint3(placed[0], placed[1], first.Z)));
                }

                ShownContexts contexts = TextContexts();

                if (contexts == null)
                {
                    return;
                }

                for (int i = 0; i < contexts.All.Count; i++)
                {
                    ContextGroups context = ContextText.Read(contexts.All[i]);
                    int mode = context.Has(ContextText.Horizontal)
                        ? (int)context.Value(ContextText.Horizontal, 0.0)
                        : horizontal;
                    double ratio = contexts.Ratios[i];
                    double tall =
                        Guard.IsFinite(ratio) && ratio > 0.0 ? height * contexts.DefaultRatio / ratio : height;
                    double degrees = context.Value(ContextText.Degrees, TextDouble(50, 0.0));
                    placed = Placed(
                        font,
                        big,
                        text,
                        mode,
                        vertical,
                        tall,
                        widthFactor,
                        degrees,
                        context.Value(ContextText.AlignedX, second.X),
                        context.Value(ContextText.AlignedY, second.Y),
                        null,
                        verticalStyle,
                        alongSign,
                        upSign,
                        noWidth
                    );

                    if (placed != null && context.Has(ContextText.X) && context.Has(ContextText.Y))
                    {
                        context.Write(ContextText.X, placed[0], ContextText.Y, placed[1]);
                    }
                }
            }
            finally
            {
                _realigning = false;
            }
        }

        // The angle (group 50, in degrees) of an aligned or fitted text is that of the line from its first point to its second,
        // a quarter turn more in a vertical style and half a turn more written backwards, as AutoCAD 2021 gives it whatever the
        // record says: points 40 along and 10 up give 14.04, 104.04 in a vertical style and 194.04 backwards; points that are
        // one give 0. AutoCAD 2021 reads such a text with no vertical mode, whatever its group 73 says. Null for any other
        // text, and where the record lacks a point.
        private double? DegreesAlongPoints()
        {
            int horizontal = TextInt(72, 0);

            if (
                (horizontal != 3 && horizontal != 5)
                || !(TextPoint(10) is GeoPoint3 first)
                || !(TextPoint(11) is GeoPoint3 second)
            )
            {
                return null;
            }

            return DegreesAlong(first, second, IsMirroredInX, TextStyleName);
        }

        private double DegreesAlong(GeoPoint3 first, GeoPoint3 second, bool backwards, string style)
        {
            if (first.DistanceTo(second) <= Tolerance.Default.EqualPoint)
            {
                return 0.0;
            }

            double radians = Math.Atan2(second.Y - first.Y, second.X - first.X);

            if (TextStyleNamed(style)?.IsVertical == true)
            {
                radians += Math.PI / 2.0;
            }

            // From 0 up to 360, as AutoCAD 2021 holds the angle: points going down and to the left give 225, not -135.
            double degrees = DxfOcsTransform.Degrees(backwards ? radians + Math.PI : radians);
            degrees += degrees < 0.0 ? 360.0 : 0.0;
            return degrees >= 360.0 ? degrees - 360.0 : degrees;
        }

        private void TurnAlongPoints()
        {
            if (DegreesAlongPoints() is double degrees)
            {
                double was = TextDouble(50, 0.0);

                if (!(Math.Abs(Math.IEEERemainder(degrees - was, 360.0)) <= 1E-9))
                {
                    SetText(NumberGroup(50, degrees, was));
                }
            }
        }

        // Group 50 in degrees. Of an aligned or fitted text whose record has none, the angle its points give; so too where the
        // record of a text of a DXF says another, which AutoCAD 2021 works out anew on opening it (of a DWG it keeps it).
        private double TextDegrees()
        {
            double held;

            // One walk over the record: a drawing is asked the angle of each of its texts, and reading the justification and
            // the points one by one after the angle took half as long again.
            if (!IsAttribute && Item.File.TryTextGroups(Item, out DxfFile.TextGroups g))
            {
                held = (g.Have & DxfFile.TextGroups.HasDegrees) != 0 ? g.Degrees : double.NaN;
                const int first = DxfFile.TextGroups.HasX | DxfFile.TextGroups.HasY | DxfFile.TextGroups.HasZ;
                const int second =
                    DxfFile.TextGroups.HasAlignedX | DxfFile.TextGroups.HasAlignedY | DxfFile.TextGroups.HasAlignedZ;
                bool asHeld =
                    g.Horizontal != 3 && g.Horizontal != 5
                    || (g.Have & first) == 0
                    || (g.Have & second) == 0
                    || (!double.IsNaN(held) && (!IsResident || Item.File.FromDwg));

                return asHeld
                    ? (double.IsNaN(held) ? 0.0 : held)
                    : Chosen(
                        held,
                        DegreesAlong(
                            new GeoPoint3(g.X, g.Y, g.Z),
                            new GeoPoint3(g.AlignedX, g.AlignedY, g.AlignedZ),
                            (g.Mirror & 2) != 0,
                            string.IsNullOrEmpty(g.Style) ? "Standard" : DxfReader.NameOf(g.Style)
                        )
                    );
            }

            held = TextDouble(50, double.NaN);

            if (!double.IsNaN(held) && (!IsResident || Item.File.FromDwg))
            {
                return held;
            }

            return DegreesAlongPoints() is double along ? Chosen(held, along)
                : double.IsNaN(held) ? 0.0
                : held;

            // The angle as written where it says what the points say, to the bit.
            double Chosen(double written, double points) =>
                !double.IsNaN(written) && Math.Abs(Math.IEEERemainder(points - written, 360.0)) <= 1E-9
                    ? written
                    : points;
        }

        /// <summary><see cref="Realign"/> for a text in no file, measured in the fonts and the style of a drawing.</summary>
        private protected void MeasureIn(DxfDatabase database)
        {
            _measuredIn = database;

            try
            {
                Realign(true);
            }
            finally
            {
                _measuredIn = null;
            }
        }

        /// <summary>
        /// Writes into the text what AutoCAD 2021 works out on opening a DXF, for a DWG written of one: a justified text whose
        /// first point is its second, as a DXF of R12 may give it, is placed as <see cref="Realign"/> places it, and one aligned
        /// or fitted takes the angle of its points. Any other is left as it is.
        /// </summary>
        internal void RealignAsADxfOpens()
        {
            int horizontal = TextInt(72, 0);

            if (horizontal == 3 || horizontal == 5)
            {
                TurnAlongPoints();
            }
            else if (
                (horizontal != 0 || TextInt(VerticalCode, 0) != 0)
                && TextPoint(10) is GeoPoint3 first
                && TextPoint(11) is GeoPoint3 second
                && first.DistanceTo(second) <= Tolerance.Default.EqualPoint
            )
            {
                Realign();
            }
        }

        /// <summary>Whether the drawing's fonts measure the text's words, as <see cref="GeometricExtents"/> measures them.</summary>
        internal bool IsMeasured => Words(Height, WidthFactor, out _, out _, out _) != null;

        // As IsMeasured, of a text written backwards or upside down too, which Realign places and a mirror turns over.
        private bool IsPlaceable => Words(Height, WidthFactor, out _, out _, out _, turned: true) != null;

        /// <summary>
        /// The move, or the turn and move, that a mirror gives the text where it keeps it readable, as a flip of AutoCAD 2021
        /// keeps an attribute definition (check F1b and G6). Across a line square to the baseline the text is moved and turned
        /// as before: one aligned right, aligned or fitted on its baseline (72 of 2, 3 and 5) so that its first point is the
        /// second mirrored, and its second the first; one held by the middle of its words (72 of 4) so that its second point
        /// is mirrored; any other so that the box of its ink is mirrored, "L1" of txt.shx 5 high at 20, inked 6.67 to the
        /// right of it, mirrored about x = 45 standing at 63.33; of a TrueType font, the ink of its words without the spaces
        /// at either end, as if they were not there (check F2), "L1 " and " L1" of Arial both as "L1". Across any other line
        /// the text is turned over as <see cref="TurnedOver"/> turns one over: "ABCD" turned 0.5 radians, flipped about a
        /// vertical line, is turned -0.5. Null where its words are not measured (<see cref="IsMeasured"/>), and across a line
        /// not square to the baseline of text written backwards, upside down, of several lines or in a vertical style, and of
        /// one whose mirrored baseline is upright though its own is not, where AutoCAD's choice rests on the last bit.
        /// </summary>
        internal GeoTransform3 Readable(GeoTransform3 mirror)
        {
            DxfTextLine words = Words(
                Height,
                WidthFactor,
                out DxfFont font,
                out DxfFonts.Big big,
                out bool verticalStyle
            );

            if (words != null && font is DxfTrueTypeFont)
            {
                words = DxfFonts.Text(font, big, TextString.Trim(' '), Height, WidthFactor);
            }

            if (words == null || !words.HasInk)
            {
                return null;
            }

            int horizontal = Horizontal();
            int vertical = TextInt(VerticalCode, 0);
            GeoVector3 along = Baseline();
            GeoVector3 up = Normal.CrossProduct(along);
            GeoVector3 mirroredAlong = mirror.Transform(along);
            GeoVector3 mirroredUp = mirror.Transform(up);

            if (!(mirroredAlong.DotProduct(along) < -1.0 + 1E-9) || !(mirroredUp.DotProduct(up) > 1.0 - 1E-9))
            {
                return TurnedReadable(mirror, along, mirroredAlong, verticalStyle);
            }

            if (verticalStyle)
            {
                return Moved(Position.GetVectorTo(mirror.Transform(Position)));
            }

            if (vertical == 0 && (horizontal == 2 || horizontal == 3 || horizontal == 5))
            {
                return Moved(Position.GetVectorTo(mirror.Transform(AlignmentPoint)));
            }

            if (vertical == 0 && horizontal == 4)
            {
                return Moved(AlignmentPoint.GetVectorTo(mirror.Transform(AlignmentPoint)));
            }

            GeoPoint3 placed = mirror.Transform(Position).Add(along.Multiply(-(words.InkLeft + words.InkRight)));
            return Moved(Position.GetVectorTo(placed));
        }

        private static GeoTransform3 Moved(GeoVector3 by) => GeoTransform3.Translation(by);

        /// <summary>The way the baseline runs, in world coordinates, of length 1.</summary>
        internal GeoVector3 Baseline()
        {
            GeoVector3 normal = Normal;
            GeoPoint3 at = WorldToOcs(normal, Position);
            double turn = Rotation;
            return OcsToWorld(normal, new GeoPoint3(at.X + Math.Cos(turn), at.Y + Math.Sin(turn), at.Z))
                .ToVector()
                .Subtract(Position.ToVector());
        }

        /// <summary><see cref="Readable"/> across a line not square to the baseline: the reflection of <see cref="Flip"/>, mirrored after.</summary>
        private GeoTransform3 TurnedReadable(
            GeoTransform3 mirror,
            GeoVector3 along,
            GeoVector3 mirroredAlong,
            bool verticalStyle
        )
        {
            var axes = new DxfOcsTransform.Axes(Normal);
            bool Upright(GeoVector3 v) => Math.Abs(axes.FromWorld(v).X) <= Tolerance.Default.EqualVector * v.Length;

            if (verticalStyle || !Turnable || (Upright(mirroredAlong) && !Upright(along)))
            {
                return null;
            }

            GeoTransform3 turn = Flip(
                mirror,
                Position,
                TextPoint(11) is GeoPoint3 second ? OcsToWorld(Normal, second) : Position,
                Rotation,
                Height,
                TextInt(72, 0),
                TextInt(VerticalCode, 0),
                out _
            );
            return turn == null ? null : mirror.Multiply(turn);
        }

        /// <summary>
        /// The turn-over a mirror gives a text so that its words stay readable, as AutoCAD 2021's <c>TransformBy</c> does it
        /// (probed in its console on texts of the planes (0, 0, 1), (0, 1, 0), (1, 1, 1) and (0, 0, -1) under 6 mirrors; the
        /// words measured in txt.shx 3 high): a reflection in the text's own plane before the mirror, across the upright of
        /// its words where its baseline mirrored and reversed reads in the half of the circle it reads in now, else across its
        /// baseline, through the middle of the box of its ink along it or up it. Mirrored after it, the transformation is a
        /// turn and a move, so that the words are not written backwards and its point moves with the width of its ink: "ABC"
        /// 3 high at (20, 40), its ink 8.445 wide, mirrored across x = 40 stands at (51.555, 40), still reading along x, and
        /// mirrored across the plane it lies in at (28.445, 40) on the normal (0, 0, -1), its first point (-28.445, 40) there.
        /// A text held by a second point is turned over with its first point (10) worked out from that point as
        /// <see cref="Realign"/> works it out, and both points carried, as AutoCAD 2021 carries them (probed on 196 texts, 14
        /// modes, in 4 planes at 3 angles, under 7 mirrors): those held by the left, the centre or the right of their ink at the
        /// baseline, the bottom, the middle or the top (72 of 0 to 2, 73 of 1 to 3, and 1 with 73 of nought) as one aligned left
        /// on its baseline is, "ABC" centred on (30, 45), its first point (26, 45), across x = 40 standing at (45.555, 45)
        /// held at (49.555, 45); and those whose two points are the ends of their baseline (72 of 3 and 5, and 2 with 73 of
        /// nought) across the middle of those two points, so that the first point is the second mirrored and the second the
        /// first, the ink not asked: "ABC" aligned on (20, 40) and (40, 48) across x = 40 runs from (60, 40) to (40, 48),
        /// reading from the first to the second as it did. A text held by its middle (72 of 4), where it is turned across its
        /// upright, is turned over about its second point, so that its second point is the middle of its words again and its
        /// first stands from it as it did, "ABC" held at (30, 45) with its first point (26, 43.5), mirrored about x = 40, at
        /// (46, 43.5) held at (50, 45), as AutoCAD 2021's MIRROR leaves it; across its baseline it is turned over like the
        /// others. An annotative text turns each of
        /// its contexts over so, by the words at that context's height (<see cref="TurnedContexts"/>), and its record as the
        /// default context. A text written backwards or upside down keeps its flags and is turned over so too, about its ink as
        /// it is drawn, mirrored about its first point: "Wpg 17" of Arial written backwards at (4, -6), turned 10 degrees,
        /// mirrored about x = 40 stands at (102.30, -10.64), on the normal (0, 0, 1). Where the words are not measured
        /// (<see cref="IsMeasured"/>), as with no fonts, the turn-over needs none for a turn across the baseline, about the
        /// middle of the height, and across the upright for a text its two points say the width of: "ABC" centred on (30, 45)
        /// from (26, 45), mirrored about x = 40, stands at (46, 45) held at (50, 45), as AutoCAD 2021 gives it. Null for
        /// one aligned left across its upright, which needs the width; unmeasured in a vertical style, backwards or upside
        /// down, but for the upright turn of a text held by its two ends or its middle; a text of several lines; and one of
        /// 72 of 3, 4 or 5 with a 73 not nought, which AutoCAD reads with no vertical mode.
        /// </summary>
        /// <param name="mirror">The mirror.</param>
        /// <param name="first">The point (world coordinates) the text's first point is to be left at after the mirror, where it
        /// is not where the turn-over and the mirror put it, as of a definition of model or paper space held by its middle;
        /// null elsewhere.</param>
        /// <returns>The turn-over, to be followed by the mirror; null where the text is mirrored as it is.</returns>
        internal GeoTransform3 TurnedOver(GeoTransform3 mirror, out GeoPoint3? first)
        {
            first = null;

            if (!Turnable)
            {
                return null;
            }

            int horizontal = TextInt(72, 0);
            int vertical = TextInt(VerticalCode, 0);

            // A text held by its second point has its first worked out from it first, as AutoCAD reads it.
            if (horizontal != 0 || vertical != 0)
            {
                Realign();
            }

            GeoVector3 normal = Normal;
            return Flip(
                mirror,
                OcsToWorld(normal, TextPoint(10) ?? Origin),
                OcsToWorld(normal, TextPoint(11) ?? Origin),
                TextDegrees() * (Math.PI / 180.0),
                TextDouble(40, 2.5),
                horizontal,
                vertical,
                out first
            );
        }

        /// <summary>Whether a mirror may turn the text over: it is not an attribute of several lines.</summary>
        private bool Turnable => !(IsAttribute && Embedded);

        /// <summary>
        /// The turn-over a mirror gives each context of an annotative text, as <see cref="TurnedOver"/> gives the record's: the
        /// context's point, second point, angle and horizontal mode, and the words at the height of its scale; each with the
        /// point to leave the first at, or none, where the context is mirrored as it is.
        /// </summary>
        /// <param name="mirror">The mirror.</param>
        /// <returns>One turn-over and one first point to each context, null for none; null for a text of no contexts.</returns>
        private List<KeyValuePair<GeoTransform3, GeoPoint3?>> TurnedContexts(GeoTransform3 mirror)
        {
            ShownContexts contexts = TextContexts();

            if (contexts == null)
            {
                return null;
            }

            var turns = new List<KeyValuePair<GeoTransform3, GeoPoint3?>>(contexts.All.Count);
            GeoVector3 normal = Normal;
            GeoPoint3 own = TextPoint(10) ?? Origin;
            GeoPoint3 ownSecond = TextPoint(11) ?? Origin;
            double height = TextDouble(40, 2.5);

            for (int i = 0; i < contexts.All.Count; i++)
            {
                GeoPoint3? first = null;
                GeoTransform3 turn = null;

                if (Turnable)
                {
                    ContextGroups context = ContextText.Read(contexts.All[i]);
                    double ratio = contexts.Ratios[i];
                    double tall =
                        Guard.IsFinite(ratio) && ratio > 0.0 ? height * contexts.DefaultRatio / ratio : height;
                    turn = Flip(
                        mirror,
                        OcsToWorld(
                            normal,
                            new GeoPoint3(
                                context.Value(ContextText.X, own.X),
                                context.Value(ContextText.Y, own.Y),
                                own.Z
                            )
                        ),
                        OcsToWorld(
                            normal,
                            new GeoPoint3(
                                context.Value(ContextText.AlignedX, ownSecond.X),
                                context.Value(ContextText.AlignedY, ownSecond.Y),
                                own.Z
                            )
                        ),
                        context.Value(ContextText.Degrees, TextDegrees()) * (Math.PI / 180.0),
                        tall,
                        (int)context.Value(ContextText.Horizontal, TextInt(72, 0)),
                        TextInt(VerticalCode, 0),
                        out first
                    );
                }

                turns.Add(new KeyValuePair<GeoTransform3, GeoPoint3?>(turn, first));
            }

            return turns;
        }

        /// <summary>
        /// The turn-over of a text at a place, as <see cref="TurnedOver"/> works it out: the text's first point, second point,
        /// angle (in radians), height and horizontal and vertical modes given, in the world.
        /// </summary>
        private GeoTransform3 Flip(
            GeoTransform3 mirror,
            GeoPoint3 position,
            GeoPoint3 second,
            double turn,
            double height,
            int horizontal,
            int vertical,
            out GeoPoint3? first
        )
        {
            first = null;

            if (horizontal >= 3 && horizontal <= 5 && vertical != 0)
            {
                return null;
            }

            bool ends = horizontal == 3 || horizontal == 5 || (horizontal == 2 && vertical == 0);
            bool middle = horizontal == 4;
            GeoVector3 normal = Normal;
            GeoPoint3 at = WorldToOcs(normal, position);

            GeoVector3 along = OcsToWorld(normal, new GeoPoint3(at.X + Math.Cos(turn), at.Y + Math.Sin(turn), at.Z))
                .ToVector()
                .Subtract(position.ToVector());
            GeoVector3 up = normal.CrossProduct(along);

            if (!(along.Length > 0.0) || !(up.Length > 0.0))
            {
                return null;
            }

            along = along.Divide(along.Length);
            up = up.Divide(up.Length);
            bool upright = DxfOcsTransform.AcrossUpright(along, normal, mirror);
            bool verticalWithFonts = DrawingFonts != null && TextStyle?.IsVertical == true;

            // An aligned or fitted text of a vertical style is turned a quarter on from the line between its points; where
            // no font places its words it is kept along that line, as one made here was before its angle was written: from
            // (20, 40) to (30, 40), mirrored about x = 40, its points come to (50, 40) and (60, 40), AutoCAD 2021's MIRROR's.
            if ((horizontal == 3 || horizontal == 5) && !verticalWithFonts && TextStyle?.IsVertical == true)
            {
                along = normal.CrossProduct(along).Multiply(-1.0);
                up = normal.CrossProduct(along);
                upright = DxfOcsTransform.AcrossUpright(along, normal, mirror);
            }

            if (upright && (middle || ends) && !verticalWithFonts)
            {
                if (middle)
                {
                    // The first point goes with the turn-over, so that it stands from the second as it did, as AutoCAD 2021's
                    // MIRROR leaves it; a definition of model or paper space has it worked out anew by its tag, and one of a
                    // vertical style, not measured, keeps the point the mirror gives it.
                    first =
                        this is DxfAttributeDefinition { PlacedInSpace: true } || TextStyle?.IsVertical == true
                            ? mirror.Transform(position)
                            : (GeoPoint3?)null;
                    return GeoTransform3.Mirror(new GeoPlane3(second, along));
                }

                return GeoTransform3.Mirror(
                    new GeoPlane3(
                        position.Add(along.Multiply(position.GetVectorTo(second).DotProduct(along) / 2.0)),
                        along
                    )
                );
            }

            // Written backwards or upside down, the words stand mirrored about their first point: their ink is that much the
            // other way along the baseline, or across it.
            DxfTextLine words = Words(
                height,
                WidthFactor,
                out DxfFont font,
                out DxfFonts.Big big,
                out bool verticalStyle,
                turned: true
            );

            if (words != null && font is DxfTrueTypeFont)
            {
                words = DxfFonts.Text(font, big, TextString.Trim(' '), height, WidthFactor);
            }

            if (words == null && TextStyle?.IsVertical != true && !IsMirroredInX && !IsMirroredInY)
            {
                return FlipUnmeasured(position, second, along, up, upright, height, horizontal, vertical);
            }

            if (words == null || !words.HasInk || (verticalStyle && (IsMirroredInX || IsMirroredInY)))
            {
                return null;
            }

            if (upright)
            {
                double shift = verticalStyle ? 0.0 : (words.InkLeft + words.InkRight) / 2.0;
                shift = IsMirroredInX ? -shift : shift;
                return GeoTransform3.Mirror(new GeoPlane3(position.Add(along.Multiply(shift)), along));
            }

            // A definition of model or paper space held by its middle stands by its tag, while its value is what is measured
            // here: AutoCAD 2021 keeps its second point where the mirror takes it.
            if (middle && this is DxfAttributeDefinition { PlacedInSpace: true })
            {
                return GeoTransform3.Mirror(new GeoPlane3(second, up));
            }

            double across = words.Box(out _, out _, out double bottom, out double top)
                ? (bottom + top) / 2.0
                : height / 2.0;
            across = IsMirroredInY ? -across : across;
            return GeoTransform3.Mirror(new GeoPlane3(position.Add(up.Multiply(across)), up));
        }

        // The turn-over of a text no font measures, neither aligned or fitted nor, across its upright, held by its right
        // end or its middle on the baseline. Across its baseline it is turned about the middle of its height, taken from its
        // second point where the mode says how far that is. Across its upright a centred one is turned about its second point,
        // and one held by the right of its top, middle or bottom about the middle of its two points. Null where the width of
        // the words is needed and no point says it (aligned left), and for the bottom held in the middle of its height.
        private static GeoTransform3 FlipUnmeasured(
            GeoPoint3 position,
            GeoPoint3 second,
            GeoVector3 along,
            GeoVector3 up,
            bool upright,
            double height,
            int horizontal,
            int vertical
        )
        {
            if (upright)
            {
                if (horizontal == 1)
                {
                    return GeoTransform3.Mirror(new GeoPlane3(second, along));
                }

                // The first point is to stand left of the second, within a letter and a half of its height: one never placed,
                // as of a text made with no fonts, says no width.
                double wide = position.GetVectorTo(second).DotProduct(along);
                double high = Math.Abs(position.GetVectorTo(second).DotProduct(up));
                return horizontal == 2 && wide >= 0.0 && high <= 1.5 * height
                    ? GeoTransform3.Mirror(new GeoPlane3(position.Add(along.Multiply(wide / 2.0)), along))
                    : null;
            }

            GeoPoint3 middle =
                horizontal == 4 || vertical == 2 ? second
                : vertical == 3 ? second.Add(up.Multiply(-height / 2.0))
                : vertical == 0 && horizontal != 0 ? second.Add(up.Multiply(height / 2.0))
                : position.Add(up.Multiply(height / 2.0));
            return GeoTransform3.Mirror(new GeoPlane3(middle, up));
        }

        /// <summary>The height of an aligned text, or the width factor of a fitted one, worked out anew after its first point is set, as <see cref="Realign"/> works it out; nothing for a text of another justification, whose first point is its own.</summary>
        private void Refit()
        {
            int horizontal = TextInt(72, 0);

            if (horizontal == 3 || horizontal == 5)
            {
                Realign();
            }
        }

        /// <summary>
        /// Where a text's first point stands, in the system of its plane, for its words held by its second point as its modes
        /// say, turned by an angle in degrees, as <see cref="Realign"/> works it out; null for modes AutoCAD has no place for, for
        /// words of no box, and for one at the bottom with a big font that is not read. One at the bottom with a big font that is
        /// stands on the big font's depth, as AutoCAD 2021 stands it whatever its letters (checks F1a and F3): txt and gbcbig 4
        /// high 32 up, its depth 64 over its height 8. The words measured already at the height and width factor are given where
        /// they are.
        /// </summary>
        private static double[] Placed(
            DxfFont font,
            DxfFonts.Big big,
            string text,
            int horizontal,
            int vertical,
            double height,
            double widthFactor,
            double degrees,
            double x,
            double y,
            DxfTextLine measured = null,
            bool verticalStyle = false,
            double alongSign = 1.0,
            double upSign = 1.0,
            bool noWidth = false
        )
        {
            if (
                horizontal < 0
                || horizontal > 4
                || horizontal == 3
                || vertical < 0
                || vertical > 3
                || (horizontal == 4 && vertical != 0)
                || (horizontal == 0 && vertical == 0)
            )
            {
                return null;
            }

            DxfTextLine line = measured ?? DxfFonts.Text(font, big, text, height, widthFactor, verticalStyle);

            if (
                line == null
                || !line.AlignmentBox(out double left, out double right, out double bottom, out double top)
                || (!verticalStyle && vertical == 1 && big != null && big.Font == null)
            )
            {
                return null;
            }

            double across;
            double up;

            if (verticalStyle)
            {
                across = 0.0;
                up =
                    horizontal == 0 ? 0.0
                    : horizontal == 2 ? -bottom
                    : -(bottom + top) / 2.0;
            }
            else
            {
                DxfFont deep = big?.Font ?? font;
                across =
                    horizontal == 0 ? 0.0
                    : horizontal == 2 ? -right
                    : -(left + right) / 2.0;
                up =
                    horizontal == 4 ? -(bottom + top) / 2.0
                    : vertical == 3 ? -height
                    : vertical == 2 ? -height / 2.0
                    : vertical == 1 ? height * deep.Below / deep.Above
                    : 0.0;
            }

            across *= noWidth ? 0.0 : alongSign;
            up *= upSign;
            double radians = degrees * (Math.PI / 180.0);
            double cos = Math.Cos(radians);
            double sin = Math.Sin(radians);
            return new[] { x + (across * cos) - (up * sin), y + (across * sin) + (up * cos) };
        }

        /// <summary>
        /// The height of an aligned text, or the width factor of a fitted one, its two points apart over the right of the box of
        /// its words (or over the downward reach <c>-bottom</c> for a vertical aligned text) gives the one it has, as AutoCAD 2021
        /// gives them (check F1a): "ABC" of txt.shx 4 high aligned on two points 30 apart is 11.25 high. Left as it is where its
        /// words have no box, or reach no way along its axis, or its points are one, or a vertical text is fitted (left as given;
        /// AutoCAD 2021 multiplies group 41 by <c>(apart / -bottom)^2</c> on each fit: 2.25, 0.5625 and 9 for txt.shx "AB1" at
        /// 60, 30 and 120 apart).
        /// </summary>
        private void Fit(
            DxfFont font,
            DxfFonts.Big big,
            string text,
            int horizontal,
            double height,
            double widthFactor,
            GeoPoint3 first,
            GeoPoint3 second,
            bool verticalStyle = false
        )
        {
            if (verticalStyle && horizontal == 5)
            {
                return;
            }

            DxfTextLine line = DxfFonts.Text(font, big, text, height, widthFactor, verticalStyle);
            double apart = Math.Sqrt(
                ((second.X - first.X) * (second.X - first.X)) + ((second.Y - first.Y) * (second.Y - first.Y))
            );

            if (line == null || !line.AlignmentBox(out _, out double right, out double bottom, out _) || !(apart > 0.0))
            {
                return;
            }

            double span = verticalStyle ? -bottom : right;

            if (!(span > 0.0))
            {
                return;
            }

            double factor = apart / span;

            if (horizontal == 3)
            {
                SetText(NumberGroup(40, height * factor, height));
            }
            else
            {
                SetText(NumberGroup(41, widthFactor * factor, widthFactor));
            }
        }
    }
}
