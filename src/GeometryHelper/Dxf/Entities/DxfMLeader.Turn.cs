using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Geometry;
using static GeometryHelper.Dxf.DxfLeaderGroups;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfMLeader
    {
        /// <summary>
        /// Turns the sides the leaders meet the words on, as AutoCAD 2021 does where <c>TextAttachmentDirection</c> is set in
        /// its Properties palette: group 271 as <see cref="TextAttachmentDirection"/> sets it, and, for words of MTEXT that were
        /// attached the other way, the content base, the ends and doglegs of the leaders and the corner the words are held at,
        /// the words left where they stand. From above and below, each leader ends under the middle of the words by the landing
        /// gap, its dogleg's direction (11) along them, or, where its arrow is above the middle of the words, over them by the
        /// gap, its direction turned back. From the sides, it ends a dogleg away from a point the gap beside the words, at the
        /// height the side is attached at, its direction towards the words from the side its arrow is on, and the content base
        /// is held beside their left. Words lined up on a side are then lined up on the side their first leader's direction
        /// points from. Words 10 wide and 2 high at a landing gap of 0.5, turned to the top and bottom, end their leader from an
        /// arrow below them 2.5 under their top, and from one above them 0.5 over it, the words then held at their top right.
        /// </summary>
        /// <param name="direction">The sides: the left and the right, or the top and the bottom.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the direction is not one of <see cref="DxfTextAttachmentDirection"/>.</exception>
        /// <exception cref="InvalidOperationException">Thrown when it is changed in a file older than R2010 (AC1024), when the
        /// MULTILEADER has no context data, or is erased.</exception>
        /// <remarks>
        /// Not public: turned to the top and bottom the points are AutoCAD 2021's in 40 cases of 40, turned back to the sides in
        /// 28, the other 12 off by 0.3 to 52 where AutoCAD lays the words out anew.
        /// The words are measured as <see cref="DxfMText.ActualWidth"/> and <see cref="DxfMText.ActualHeight"/> measure them,
        /// with the fonts the drawing's <see cref="DxfDatabase.FontSearchPath"/> finds.
        /// </remarks>
        internal void TurnTextAttachment(DxfTextAttachmentDirection direction)
        {
            DxfMText words = ContentType == DxfContentType.MTextContent ? MText : null;

            // The words of a MULTILEADER stand in no drawing, and are measured in the fonts of its own.
            if (words != null)
            {
                words.MeasuredIn = Database();
            }

            TurnTextAttachment(direction, words?.ActualWidth ?? 0.0, words?.ActualHeight ?? 0.0);
        }

        // As TurnTextAttachment, for words a caller has measured: the width and the height of their words.
        internal void TurnTextAttachment(DxfTextAttachmentDirection direction, double width, double height)
        {
            bool vertical = direction == DxfTextAttachmentDirection.AttachmentVertical;
            bool was = AttachedVertically();
            TextAttachmentDirection = direction;
            DxfMText words = ContentType == DxfContentType.MTextContent ? MText : null;

            // Nothing moves where the words are attached so already.
            if (was == vertical || words == null)
            {
                return;
            }

            double line = Math.Min(words.TextHeight, height);
            GeoVector3 along = words.Direction.Normalize();
            GeoVector3 up = words.Normal.CrossProduct(along);
            double gap = LandingGap * Scale;
            int column = ((int)words.Attachment - 1) % 3;
            GeoPoint3 left = words.Location - along * (width * column / 2.0);
            GeoPoint3 under = left + along * (width / 2.0) - up * (height + gap);
            GeoPoint3 over = left + along * (width / 2.0) + up * gap;
            GeoPoint3 middle = left + along * (width / 2.0) - up * (height / 2.0);
            Rec rec = Read();
            Ctx ctx = Context(rec);
            GeoPoint3? based = null;

            // Whether the words are held on their right, as the first leader that has an arrow says.
            bool? right = null;

            foreach (LeaderPart leader in ctx.Leaders)
            {
                Put(leader.Tail, 271, vertical ? "1" : "0", new[] { 271 });

                // The arrow is the first point of the first line of the leader.
                GeoPoint3? arrow = null;

                if (leader.Lines.Count > 0)
                {
                    arrow = PointOf(leader.Lines[0].Groups, 10, middle);
                }

                if (vertical)
                {
                    if (arrow != null)
                    {
                        // AutoCAD 2021 points the dogleg's direction (11) of a leader above the middle of the words back
                        // along them, and holds the words on their right; below it, along them and on their left.
                        bool above = (arrow.Value - middle).DotProduct(up) > 0.0;
                        MovePoint(leader.Head, 10, above ? over : under);
                        Aim(leader.Head, 11, above ? -along : along);
                        right = right ?? above;
                    }

                    based = based ?? under;
                    continue;
                }

                // The arrow says on which side of the words the leader stands: the dogleg's direction of a leader attached
                // from above or below says nothing of it, and is written again towards the words.
                bool fromLeft;

                if (arrow != null)
                {
                    fromLeft = (arrow.Value - middle).DotProduct(along) < 0.0;
                    Aim(leader.Head, 11, fromLeft ? along : -along);
                    right = right ?? !fromLeft;
                }
                else
                {
                    GeoPoint3 way = PointOf(leader.Head, 11, new GeoPoint3(1.0, 0.0, 0.0));
                    fromLeft = along.X * way.X + along.Y * way.Y + along.Z * way.Z >= 0.0;
                }

                DxfTextAttachmentType type = ShownAttachment(
                    ctx,
                    fromLeft ? DxfLeaderDirectionType.LeftLeader : DxfLeaderDirectionType.RightLeader
                );
                GeoPoint3 beside =
                    left + along * (fromLeft ? -gap : width + gap) - up * AttachmentDepth(type, line, height);
                string held = Text(leader.Head, 40);
                double length = EnableDogleg && held != null ? Num(held, 0.0) : 0.0;
                MovePoint(leader.Head, 10, beside + along * (fromLeft ? -length : length));

                // AutoCAD 2021 holds the content base beside the left of the words, at the height the left side is attached
                // at, though the leader may stand on their right.
                DxfTextAttachmentType onLeft = ShownAttachment(ctx, DxfLeaderDirectionType.LeftLeader);
                based = based ?? left - along * gap - up * AttachmentDepth(onLeft, line, height);
            }

            if (based != null)
            {
                MovePoint(ctx.Head, 10, based.Value);
            }

            // Words lined up on a side are lined up again on the side their first leader says (176, 171), and held at its
            // top corner (12) there, where they stand, as AutoCAD 2021 does turning either way; words in the middle stay.
            if (right != null && column != 1 && Whole(Text(ctx.Head, 176), 0) != 1)
            {
                int held = right.Value ? 2 : 0;
                Put(ctx.Head, 176, held.ToString(CultureInfo.InvariantCulture), ContextOrder);
                Section(ctx.Head, 290, MTextCodes, out int from, out int to);

                if (from >= 0)
                {
                    Put(ctx.Head, 171, (held + 1).ToString(CultureInfo.InvariantCulture), ContextOrder, from, to);
                    MovePoint(ctx.Head, 12, left + along * (width * held / 2.0));
                }
            }

            Write(rec);
        }

        // Whether the words are attached from above and below: by the direction (271) of the first leader of an annotative
        // multileader's context data, which each scale keeps, else by that of its record.
        private bool AttachedVertically()
        {
            if (Annotative == DxfAnnotativeStates.True)
            {
                Rec rec = Read();

                if (rec.Context != null && rec.Context.Leaders.Count > 0)
                {
                    string held = Text(rec.Context.Leaders[0].Tail, 271);

                    if (held != null)
                    {
                        return held.Trim() == "1";
                    }
                }
            }

            return TextAttachmentDirection == DxfTextAttachmentDirection.AttachmentVertical;
        }

        // Where the leaders of a side meet the words as the context data of an annotative multileader holds it (groups 174 and
        // 175), which each scale keeps, else as the record does.
        private DxfTextAttachmentType ShownAttachment(Ctx ctx, DxfLeaderDirectionType side)
        {
            if (Annotative == DxfAnnotativeStates.True)
            {
                AttachmentCodes(side, out _, out int code, out _, out _);

                if (Text(ctx.Head, code) is string held)
                {
                    return (DxfTextAttachmentType)Whole(held, 1);
                }
            }

            return GetTextAttachmentType(side);
        }

        // How far below the top of the words a side's leader meets them.
        private static double AttachmentDepth(DxfTextAttachmentType type, double line, double height)
        {
            switch (type)
            {
                case DxfTextAttachmentType.AttachmentTopOfTop:
                    return 0.0;
                case DxfTextAttachmentType.AttachmentMiddleOfTop:
                    return line / 2.0;
                case DxfTextAttachmentType.AttachmentBottomOfTop:
                case DxfTextAttachmentType.AttachmentBottomOfTopLine:
                    return line;
                case DxfTextAttachmentType.AttachmentMiddleOfBottom:
                    return height - line / 2.0;
                case DxfTextAttachmentType.AttachmentBottomOfBottom:
                case DxfTextAttachmentType.AttachmentBottomLine:
                    return height;
                default:
                    return height / 2.0;
            }
        }

        // Writes a direction over the one a run of context groups holds; nought is added so that no -0 is written.
        private static void Aim(List<KeyValuePair<int, string>> groups, int code, GeoVector3 way)
        {
            MovePoint(groups, code, new GeoPoint3(way.X + 0.0, way.Y + 0.0, way.Z + 0.0));
        }

        // Writes a point over the one a run of context groups holds, coordinate by coordinate; a run without it is left.
        private static void MovePoint(List<KeyValuePair<int, string>> groups, int code, GeoPoint3 at)
        {
            double[] values = { at.X, at.Y, at.Z };

            for (int c = 0; c < 3; c++)
            {
                int i = groups.FindIndex(g => g.Key == code + 10 * c);

                if (i >= 0)
                {
                    groups[i] = G(code + 10 * c, values[c]);
                }
            }
        }
    }
}
