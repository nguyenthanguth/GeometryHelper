using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    // The colours of a table's cells and lines and of its style's kinds of row, as AutoCAD 2021 writes them: the index (62 to
    // 69), then, for a true colour, its red, green and blue 358 codes on (420 to 427) and, for a colour of a book, its name 368
    // on (430 to 437).
    public sealed partial class DxfTable
    {
        /// <summary>Whether a group is a colour's true colour (420 to 427) or name (430 to 437).</summary>
        internal static bool IsColourGroup(int code) => (code >= 420 && code <= 427) || (code >= 430 && code <= 437);

        /// <summary>The colour of a group of the index and the groups that go with it; null where the index is not given.</summary>
        internal static DxfColor ColourFrom(string text, List<KeyValuePair<int, string>> with)
        {
            if (!int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
            {
                return null;
            }

            int? rgb = null;
            string name = null;

            foreach (KeyValuePair<int, string> group in with ?? new List<KeyValuePair<int, string>>())
            {
                if (group.Key >= 430)
                {
                    name = group.Value;
                }
                else if (
                    int.TryParse(group.Value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                )
                {
                    rgb = v;
                }
            }

            return rgb.HasValue ? DxfColor.OfRgb(rgb.Value, name, index) : DxfColor.OfIndex(index);
        }

        /// <summary>
        /// The text of the index a colour is written by and, for a true colour, the groups that go with it
        /// (<paramref name="code"/> the group of the index); none and, in a drawing that has no true colours, a true colour
        /// refused.
        /// </summary>
        internal static string ColourTexts(
            DxfColor color,
            int code,
            bool takesTrueColours,
            string parameter,
            out List<KeyValuePair<int, string>> with
        )
        {
            if (color == null)
            {
                throw new ArgumentNullException(parameter);
            }

            with = null;

            switch (color.ColorMethod)
            {
                case DxfColorMethod.ByAci:
                case DxfColorMethod.ByLayer:
                case DxfColorMethod.ByBlock:
                case DxfColorMethod.Foreground:
                    break;
                case DxfColorMethod.ByColor:
                    if (!takesTrueColours)
                    {
                        throw new InvalidOperationException(
                            "The drawing is older than R2004 (AC1018), which has no true colours: " + color + " is one."
                        );
                    }

                    with = new List<KeyValuePair<int, string>>
                    {
                        new KeyValuePair<int, string>(
                            code + 358,
                            color.ColorValue.ToString(CultureInfo.InvariantCulture)
                        ),
                    };

                    if (!string.IsNullOrEmpty(color.ColorName))
                    {
                        with.Add(new KeyValuePair<int, string>(code + 368, color.ColorName));
                    }

                    break;
                default:
                    throw new ArgumentException(
                        "A colour of a table is of the index, by layer, by block or a true colour: "
                            + color
                            + " is none of them.",
                        parameter
                    );
            }

            return color.ColorIndex.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The groups of a true colour as they go with the index of a group <paramref name="code"/>, each line's its own.</summary>
        internal static List<KeyValuePair<int, string>> ColourFor(List<KeyValuePair<int, string>> with, int code) =>
            with?.ConvertAll(group => new KeyValuePair<int, string>(
                code + (group.Key >= 430 ? 368 : 358),
                group.Value
            ));

        /// <summary>Whether two colours of one index have the same groups with it: the same true colour and name, or neither.</summary>
        private static bool SameColour(List<KeyValuePair<int, string>> a, List<KeyValuePair<int, string>> b)
        {
            int count = a?.Count ?? 0;

            if (count != (b?.Count ?? 0))
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                if (a[i].Value?.Trim() != b[i].Value?.Trim())
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Gives an entity of the picture its colour, with the name of a book's, which <see cref="DxfEntity.Color"/> does not set.</summary>
        private static void Paint(DxfEntity entity, DxfColor color)
        {
            entity.Color = color;

            if (!string.IsNullOrEmpty(color.ColorName))
            {
                entity.Item.File.SetCommon(entity.Item, 430, color.ColorName);
            }
        }

        /// <summary>
        /// The colours of the picture being made, each as a whole number its looks are compared by: an index as it is, a true
        /// colour past them all, its place among those met.
        /// </summary>
        private sealed class PictureColours
        {
            private const int First = 0x1000000;
            private readonly List<DxfColor> _true = new List<DxfColor>();

            internal string Text(string index, List<KeyValuePair<int, string>> with)
            {
                if (with == null || with.Count == 0)
                {
                    return index;
                }

                DxfColor color = ColourFrom(index, with);

                if (color == null || !color.IsByColor)
                {
                    return index;
                }

                int at = _true.IndexOf(color);

                if (at < 0)
                {
                    at = _true.Count;
                    _true.Add(color);
                }

                return (First + at).ToString(CultureInfo.InvariantCulture);
            }

            /// <summary>The number's text of a colour read already, as <see cref="Text(string, List{KeyValuePair{int, string}})"/> gives it.</summary>
            internal string Text(DxfColor color) =>
                color.IsByColor
                    ? Text(
                        color.ColorIndex.ToString(CultureInfo.InvariantCulture),
                        new List<KeyValuePair<int, string>>
                        {
                            new KeyValuePair<int, string>(420, color.ColorValue.ToString(CultureInfo.InvariantCulture)),
                            new KeyValuePair<int, string>(430, color.ColorName),
                        }
                    )
                    : color.ColorIndex.ToString(CultureInfo.InvariantCulture);

            internal DxfColor Of(int number) => number >= First ? _true[number - First] : DxfColor.OfIndex(number);
        }
    }
}
