using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    // What a field or a formula in a cell came to. AutoCAD 2021 keeps it in the FIELD (ACFD_FIELD_VALUE and the words after
    // it, its status 95 of 2), the cell itself holding an empty text (93 1, 90 4); it shows the cell of the library's file
    // by the FIELD alone too, whatever the cell holds, and a DWG of R2010 on has nowhere in a field's cell to hold words. So
    // a value given to a cell with a field is kept in the FIELD as well, and a cell of no words of its own shows its FIELD's.
    public sealed partial class DxfTable
    {
        // The format AutoCAD 2021 gives the number a formula comes to: the drawing's units and places.
        private const string FormulaFormat = "%lu6";

        /// <summary>A cell as it shows: where it holds a field and no words of its own, with what the field came to.</summary>
        private CellView Shown(int row, int col)
        {
            CellView cell = Cell(row, col);
            string handle = cell.Head(344)?.Trim();

            if (
                handle == null
                || !IsResident
                || cell.Whole(171, 1) == (int)DxfTableCellType.BlockCell
                || cell.Text().Length > 0
            )
            {
                return cell;
            }

            DxfField field = CellField(handle, out DxfField wrapper);
            List<KeyValuePair<int, string>> value = null;
            string words = null;

            if (field == null)
            {
                // A text of several fields, or of words around one: what it shows, put together from theirs.
                words = wrapper == null ? null : FieldWords(handle);

                if (string.IsNullOrEmpty(words))
                {
                    return cell;
                }
            }
            else
            {
                value = field.KeptValue(out bool evaluated, out words);

                // A field not worked out yet shows nothing; a format given to it is the cell's all the same.
                if (value == null || (!evaluated && !value.Exists(g => g.Key == 300 && g.Value.Length > 0)))
                {
                    return cell;
                }

                if (!evaluated)
                {
                    words = string.Empty;
                }
            }

            var groups = new List<KeyValuePair<int, string>>();

            for (int i = cell.From, end = cell.ValueFrom < 0 ? cell.To : cell.ValueFrom; i < end; i++)
            {
                groups.Add(cell.Groups.List[i]);
            }

            if (cell.ValueFrom < 0)
            {
                groups.Add(new KeyValuePair<int, string>(1, words));
            }
            else
            {
                groups.Add(new KeyValuePair<int, string>(301, "CELL_VALUE"));
                groups.Add(new KeyValuePair<int, string>(93, "4"));

                if (value == null)
                {
                    groups.Add(new KeyValuePair<int, string>(90, "4"));
                }
                else
                {
                    groups.AddRange(value.FindAll(g => g.Key != 93 && g.Key != 302 && g.Key != 304));
                }

                groups.Add(new KeyValuePair<int, string>(302, words));
                groups.Add(new KeyValuePair<int, string>(304, "ACVALUE_END"));
            }

            return new CellView(new DxfDimGroups(groups), 0, groups.Count);
        }

        // The field whose value a cell's field shows: the field itself, or the one field a text field holds and nothing else,
        // as AutoCAD 2021 gives a cell its formula; null for a text of more, and for no FIELD. The text field, where there is
        // one, comes out too.
        private DxfField CellField(string handle, out DxfField wrapper)
        {
            wrapper = null;
            DxfItem item = Item.File.ObjectItem(handle);

            if (item?.Type != "FIELD")
            {
                return null;
            }

            var field = (DxfField)OfObject(item);

            if (!field.IsTextField)
            {
                return field;
            }

            wrapper = field;
            DxfField[] children = field.GetChildren();
            return children.Length == 1 && field.GetFieldCode().Trim() == "%<\\_FldIdx 0>%" ? children[0] : null;
        }

        // The format of the number a field's cell shows: the cell's own, else the one the field has, else that of its code
        // (\f), else AutoCAD's for a formula's number.
        private static string FieldFormat(CellView cell, DxfField field, object value)
        {
            string format = cell.InValue(300);

            if (string.IsNullOrEmpty(format))
            {
                format = field?.KeptValue(out _, out _)?.Find(g => g.Key == 300).Value;
            }

            if (string.IsNullOrEmpty(format) && field != null)
            {
                format = DxfField.FormatOf(field.GetFieldCode());
            }

            return !string.IsNullOrEmpty(format) ? format
                : value is double && field?.EvaluatorId == "AcExpr" ? FormulaFormat
                : string.Empty;
        }

        // Keeps in a cell's field the value given to the cell, as AutoCAD 2021 writes one worked out; the words given are as
        // the file writes them.
        private void KeepInField(string handle, Written value, string format, string shown)
        {
            DxfField field = CellField(handle, out DxfField wrapper);

            if (field == null)
            {
                return;
            }

            string words = DxfReader.Decode(shown);
            var kept = new DxfFieldValue
            {
                Flags = 4,
                Format = format,
                Shown = words,
            };

            switch (value.Kind)
            {
                case DxfDataType.Long:
                    kept.Type = 1;
                    kept.Long = (int)value.Value;
                    break;
                case DxfDataType.Double:
                    kept.Type = 2;
                    kept.Double = (double)value.Value;
                    break;
                default:
                    kept.Type = 4;
                    kept.Text = words;
                    break;
            }

            field.Keep(kept, DxfField.EvaluatedState, null);

            // The checksum of a text field is that of the words of the text that holds it, the MTEXT of the table's block,
            // which keeps them until the table is drawn again: AutoCAD 2021 shows the cell of a DXF of R2007 empty where
            // the two differ.
            wrapper?.Keep(null, DxfField.EvaluatedTextState, null);
        }

        // A format given to a cell of a field goes to the field, which keeps it where the cell has no words to hold it.
        private void KeepFormatInField(string handle, string format)
        {
            DxfField field = CellField(handle, out DxfField wrapper);
            List<KeyValuePair<int, string>> value = field?.KeptValue(out _, out _);

            if (value == null)
            {
                return;
            }

            field.KeptValue(out bool evaluated, out string shown);
            string type = value.Find(g => g.Key == 90).Value;

            if (
                evaluated
                && type?.Trim() == "2"
                && Numbers.TryRead(value.Find(g => g.Key == 140).Value, out double real)
                && Guard.IsFinite(real)
            )
            {
                shown = (format.Length == 0 ? null : Formatted(real, format)) ?? RealText(real, null);
                string words = DxfReader.Decode(shown);
                field.Keep(
                    new DxfFieldValue
                    {
                        Flags = 4,
                        Type = 2,
                        Double = real,
                        Format = format,
                        Shown = words,
                    },
                    null,
                    null
                );
            }
            else if (!evaluated)
            {
                field.Keep(DxfFieldValue.None(format), null, null);
            }
        }
    }
}
