using System;
using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// The variables of the dimension style a LEADER is drawn with, read and given whole, as AutoCAD's
    /// <c>GetDimstyleData</c> and <c>SetDimstyleData</c> of a <c>Leader</c> read and give them.
    /// </summary>
    public sealed partial class DxfLeader
    {
        /// <summary>
        /// Gets the variables the leader is drawn with, as AutoCAD's <c>GetDimstyleData</c>: a new
        /// <see cref="DxfDimStyleTableRecord"/> in no table, named as its <see cref="DimensionStyleName"/>, each of its 74
        /// variables as the leader reads it, its override (the list DSTYLE of its extended data of ACAD) where it has one, else
        /// its style's, else AutoCAD's own. A leader of the style ISO-25 given an arrow 3.5 long gives <c>Dimasz</c> 3.5 and
        /// <c>Dimtxt</c> 2.5, the style's.
        /// </summary>
        /// <returns>The record, to be read, or given to another leader or a dimension by their <c>SetDimstyleData</c>.</returns>
        public DxfDimStyleTableRecord GetDimstyleData()
        {
            var data = new DxfDimStyleTableRecord { Name = DimensionStyleName };
            StyleReading reading = ReadStyle();

            foreach (DxfDimVariable variable in DxfDimVariable.All)
            {
                data.Keep(variable, reading.Value(variable));
            }

            return data;
        }

        /// <summary>
        /// Gives the leader the variables of a record, as AutoCAD 2021's .NET <c>Leader.SetDimstyleData</c>: each that differs
        /// from what the leader reads written as an override, as AutoCAD writes one (<c>1070 41, 1040 3.5</c>), its dimension
        /// style left as it is; those it reads already change nothing, so that the record of its own style writes only where an
        /// override differs from the style. A block, linetype or text style is written by its handle, none by the handle 0; a
        /// record that names no text style leaves the leader's as it is. A variable the file's version has not is passed over
        /// where the record holds AutoCAD's own value of it, and refused where it holds another. Finite real and whole number
        /// values stored in the record are taken as written (including out-of-range values such as a <c>DIMTXT</c> of nought or a
        /// <c>DIMDEC</c> of 12), matching AutoCAD 2021's <c>Leader.SetDimstyleData</c>, while direct property setters on the
        /// leader enforce AutoCAD 2021's bounds. Every value is checked for finiteness, validity, version support and drawing
        /// ownership before any is written.
        /// </summary>
        /// <param name="style">The record: of a table, or made in code, as <see cref="GetDimstyleData"/> gives one.</param>
        /// <exception cref="ArgumentNullException">Thrown when the record is null, or holds a null text or colour.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when a value of the record is not finite or not a valid lineweight.</exception>
        /// <exception cref="ArgumentException">Thrown when a block, linetype or text style of the record is of another drawing,
        /// or the leader is in none; when a colour is a true colour.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the leader is erased, or the record holds another value than
        /// AutoCAD's own of a variable the leader's file is too old to hold.</exception>
        public void SetDimstyleData(DxfDimStyleTableRecord style)
        {
            if (style == null)
            {
                throw new ArgumentNullException(nameof(style));
            }

            StyleReading reading = ReadStyle();

            foreach (
                KeyValuePair<DxfDimVariable, object> change in DxfDimStyleTableRecord.CollectEntityOverrides(
                    this,
                    style,
                    reading.Value,
                    allowNonResidentReference: false,
                    ownerNoun: "leader"
                )
            )
            {
                WriteOverride(
                    change.Key.Code,
                    DxfDimStyleTableRecord.FormatEntityOverride(Item.File, change.Key, change.Value)
                );
            }
        }

        /// <summary>
        /// Takes away the leader's overrides of its dimension style, as AutoCAD's <c>SetFromStyle</c>: the list DSTYLE of its
        /// extended data of ACAD, the rest of that data kept, and the data of ACAD with it where nothing else is left; each
        /// variable then reads as its style has it, a leader of <c>Dimasz</c> 3.5 over the style Standard reading 2.5. A leader
        /// of no overrides changes nothing; the colour it writes for DIMCLRD BYBLOCK (77) is its own, not an override, and stays.
        /// </summary>
        /// <returns>Whether the leader's drawing (for a copy in no file, the drawing it was copied from) has the dimension style
        /// it names (<see cref="DimensionStyleName"/>); false, and nothing changed, where it has not, or the leader is in
        /// none.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the leader has overrides and is erased.</exception>
        public override bool SetFromStyle()
        {
            if (Style(DimensionStyleName) == null)
            {
                return false;
            }

            List<DxfTypedValue> data = Acad(out int open, out int close);

            if (open >= 0)
            {
                // The 1000 DSTYLE before the opening brace, the brace and what it holds, and the closing brace where it has one.
                data.RemoveRange(open - 1, Math.Min(close + 1, data.Count) - open + 1);
                var groups = new List<DxfTypedValue> { new DxfTypedValue(1001, "ACAD") };
                groups.AddRange(data);
                WriteXData(groups, false);
            }

            return true;
        }

        /// <summary>The leader's overrides and dimension style, read once for every variable.</summary>
        private StyleReading ReadStyle()
        {
            List<DxfTypedValue> data = Acad(out int open, out int close);
            DxfItem item = Style(DimensionStyleName);
            return new StyleReading(
                data,
                open,
                close,
                item == null ? null : DxfDimStyleTableRecord.Of(item),
                NamingDrawing()
            );
        }

        /// <summary>The overrides of a leader and its dimension style, as read.</summary>
        private sealed class StyleReading
        {
            private readonly List<DxfTypedValue> _data;
            private readonly int _open;
            private readonly int _close;
            private readonly DxfDimStyleTableRecord _style;
            private readonly DxfFile _naming;

            internal StyleReading(
                List<DxfTypedValue> data,
                int open,
                int close,
                DxfDimStyleTableRecord style,
                DxfFile naming
            )
            {
                _data = data;
                _open = open;
                _close = close;
                _style = style;
                _naming = naming;
            }

            /// <summary>
            /// The value of a variable as the leader draws with it: its override, a reference the record of its handle in the
            /// drawing the leader names its records in; else its style's; else AutoCAD's own.
            /// </summary>
            internal object Value(DxfDimVariable variable)
            {
                List<DxfTypedValue> pair = Override(_data, _open, _close, variable.Code);

                if (pair != null)
                {
                    return !variable.IsReference ? variable.Read(pair[1].Value)
                        : _naming == null ? null
                        : DxfDimStyleTableRecord.Resolve(_naming, variable, pair[1].Value);
                }

                if (_style != null)
                {
                    return _style.Get(variable);
                }

                return variable.IsReference ? null : variable.Read(null);
            }
        }
    }
}
