using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    public sealed partial class DxfDatabase
    {
        // What a drawing of R2000 has no place for, as AutoCAD 2021 keeps it saving one: RTTcAl of an entity of a true colour,
        // DBColXD of a DBCOLOR, the XRECORD of a layer's colour and that of a gradient of a HATCH (measured with drawings it
        // saved as R2000). Reading a DWG of R2000 gives them back (DwgTranscoder.RoundTrip); writing one keeps them again.

        private const string RoundTripEntry = "ACAD_XREC_ROUNDTRIP";

        /// <summary>
        /// The file as it is saved in R2000: what only a later version holds kept as round-trip data. Null where the version
        /// is another or there is nothing to keep, the file then saved as it stands. A copy: the drawing is not changed.
        /// </summary>
        /// <param name="file">The file about to be saved.</param>
        /// <param name="target">The number of the version it is saved in, as 1015.</param>
        /// <param name="dwg">Whether a DWG is written. A DXF keeps its true colours, which AutoCAD reads in one of R2000 and
        /// does not read from the data; a gradient, which it throws the whole DXF away for, becomes data.</param>
        internal DxfFile WithRoundTripData(DxfFile file, int target, bool dwg) =>
            // A DXF has only a gradient to keep, which most drawings have none of. A method apart from the work, so that a
            // save with none allocates nothing for it.
            target != 1015
            || (!dwg && !file.HasGradient())
                ? null
                : Kept(file, target, dwg);

        private DxfFile Kept(DxfFile file, int target, bool dwg)
        {
            // Every entity with something to keep, the attributes of an INSERT among them.
            IEnumerable<DxfEntity> Held(DxfDatabase of)
            {
                foreach (DxfItem item in of._blockTable.SelectMany(b => b.AllItems()).ToList())
                {
                    // The background of an MTEXT, which the DWG writer keeps as it finds it in a drawing of R2000.
                    bool masked = dwg && item.Type == "MTEXT" && item.File.ValueOf(item, 90) != null;

                    if (
                        masked
                        || (dwg && item.TrueColour.HasValue)
                        || item.Type == "HATCH"
                        || (dwg && item.Type == "INSERT")
                    )
                    {
                        DxfEntity entity = DxfEntity.Of(item);

                        if (
                            masked
                            || (dwg && entity.TrueColor.HasValue)
                            || (entity is DxfHatch hatch && hatch.IsGradient)
                        )
                        {
                            yield return entity;
                        }

                        if (dwg && entity is DxfBlockReference insert)
                        {
                            foreach (DxfAttributeReference attribute in insert.AttributeCollection)
                            {
                                if (attribute.TrueColor.HasValue)
                                {
                                    yield return attribute;
                                }
                            }
                        }
                    }
                }
            }

            if (!Held(this).Any() && !(dwg && LayerTable.Any(l => l.Color.ColorMethod == DxfColorMethod.ByColor)))
            {
                return null;
            }

            var copy = new DxfDatabase(file.Copy(), true);

            foreach (DxfEntity entity in Held(copy).ToList())
            {
                if (entity is DxfHatch hatch && hatch.IsGradient)
                {
                    KeepGradient(hatch);
                }

                if (dwg && entity is DxfMText mtext)
                {
                    // The copy is of the drawing's own version still; the form wanted is that of R2000.
                    mtext.TakeForm(copy.File, false, target);
                }

                if (dwg && entity.TrueColor is int rgb)
                {
                    string book = entity.Color.ColorName;
                    KeepColour(entity, "RTTcAl", (book == null ? 0x8000 : 0xC000) | entity.ColorIndex, rgb, book);
                }
            }

            if (dwg)
            {
                foreach (DxfLayerTableRecord layer in copy.LayerTable.ToList())
                {
                    KeepLayerColour(layer);
                }

                if (copy.NamedObjectsDictionary.Contains("ACAD_COLOR"))
                {
                    var books = (DxfDBDictionary)copy.NamedObjectsDictionary.GetAt("ACAD_COLOR");

                    foreach (DxfDBObject book in books.Select(e => e.Value).Where(v => v != null).ToList())
                    {
                        DxfItem item = book.Item;

                        if (item.File.ValueOf(item, 420) is string rgb && item.File.ValueOf(item, 62) is string index)
                        {
                            KeepColour(
                                book,
                                "DBColXD",
                                int.Parse(index.Trim(), CultureInfo.InvariantCulture),
                                int.Parse(rgb.Trim(), CultureInfo.InvariantCulture),
                                item.File.ValueOf(item, 430)
                            );
                        }
                    }
                }
            }

            copy.File.CurrentTrueColor = file.CurrentTrueColor;
            copy.File.DwgIsolines = file.DwgIsolines;
            return copy.File;
        }

        private static void KeepColour(DxfDBObject of, string tag, int index, int rgb, string book)
        {
            var data = new List<DxfTypedValue>(
                of.GetXDataForApplication("ACAD") ?? new[] { new DxfTypedValue(1001, "ACAD") }
            )
            {
                new DxfTypedValue(1000, tag),
                new DxfTypedValue(1070, unchecked((short)index).ToString(CultureInfo.InvariantCulture)),
                new DxfTypedValue(
                    1071,
                    unchecked((int)(0xC2000000u | (uint)(rgb & 0xFFFFFF))).ToString(CultureInfo.InvariantCulture)
                ),
                new DxfTypedValue(1000, string.IsNullOrEmpty(book) ? "$$NoName$$" : book),
            };
            of.WriteXData(data, false);
        }

        // The colour of a layer goes into an XRECORD alone in an extension dictionary of its own.
        private static void KeepLayerColour(DxfLayerTableRecord layer)
        {
            DxfColor colour = layer.Color;

            if (colour.ColorMethod != DxfColorMethod.ByColor || layer.ExtensionDictionary != null)
            {
                return;
            }

            layer.CreateExtensionDictionary();
            int index = Math.Abs(colour.ColorIndex);
            string book = colour.ColorName;
            layer.ExtensionDictionary.Add(RoundTripEntry, "XRECORD", b =>
            {
                b.Group(100, "AcDbXrecord");
                b.Group(280, "1");
                b.Group(102, "COLORACI");
                b.Group(70, index.ToString(CultureInfo.InvariantCulture));
                b.Group(102, "COLORTRUE");
                b.Group(
                    90,
                    unchecked((int)(0xC2000000u | (uint)colour.ColorValue)).ToString(CultureInfo.InvariantCulture)
                );

                if (book != null)
                {
                    b.Group(102, "COLORNAME");
                    b.Group(1, book);
                }
            });
        }

        // The gradient as the bytes DwgTranscoder.RoundTrip reads, and the HATCH left filled solid.
        private static void KeepGradient(DxfHatch hatch)
        {
            DxfTypedValue[] groups = hatch.GradientGroups();
            var bytes = new MemoryStream();
            var name = new MemoryStream();
            bool named = groups.Any(g => g.TypeCode == 431);

            void Text(MemoryStream into, string text)
            {
                byte[] made = text.Length == 0 ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(text + "\0");
                into.Write(BitConverter.GetBytes(made.Length), 0, 4);
                into.Write(made, 0, made.Length);
            }

            void Put(MemoryStream into, byte[] made) => into.Write(made, 0, made.Length);
            string Of(int code) => groups.FirstOrDefault(g => g.TypeCode == code).Value ?? "0";
            int Int(string value) => int.Parse(value.Trim(), CultureInfo.InvariantCulture);
            double Real(string value) => Numbers.Parse(value);

            Put(bytes, BitConverter.GetBytes(0));
            Put(bytes, BitConverter.GetBytes(named ? 3 : 2));
            Put(bytes, BitConverter.GetBytes(Int(Of(450))));
            Put(bytes, BitConverter.GetBytes(Int(Of(451))));
            Put(bytes, BitConverter.GetBytes(Real(Of(460))));
            Put(bytes, BitConverter.GetBytes(Real(Of(461))));
            Put(bytes, BitConverter.GetBytes(Int(Of(452))));
            Put(bytes, BitConverter.GetBytes(Real(Of(462))));
            Put(bytes, BitConverter.GetBytes(Int(Of(453))));

            for (int i = 0; i < groups.Length; i++)
            {
                if (groups[i].TypeCode != 463)
                {
                    continue;
                }

                int rgb = 0;
                string book = string.Empty;

                for (int j = i + 1; j < groups.Length && groups[j].TypeCode != 463 && groups[j].TypeCode != 470; j++)
                {
                    if (groups[j].TypeCode == 421)
                    {
                        rgb = Int(groups[j].Value);
                    }
                    else if (groups[j].TypeCode == 431)
                    {
                        book = groups[j].Value;
                    }
                }

                int split = book.IndexOf('$');
                var stop = new MemoryStream();
                Put(stop, BitConverter.GetBytes(1));
                Put(stop, BitConverter.GetBytes(unchecked((int)(0xC2000000u | (uint)(rgb & 0xFFFFFF)))));
                Put(stop, BitConverter.GetBytes(split < 0 ? 0 : 3));
                Text(stop, split < 0 ? string.Empty : book.Substring(split + 1));
                Text(stop, split < 0 ? string.Empty : book.Substring(0, split));
                Put(bytes, BitConverter.GetBytes(Real(groups[i].Value)));
                Put(bytes, BitConverter.GetBytes((int)stop.Length + 4));
                Put(bytes, stop.ToArray());
            }

            string gradient = groups.FirstOrDefault(g => g.TypeCode == 470).Value ?? string.Empty;
            // The index of the first stop: its 63, which comes before its 421, else the nearest to its true colour.
            DxfTypedValue first = groups.FirstOrDefault(g => g.TypeCode == 63 || g.TypeCode == 421);
            short index =
                first.TypeCode == 63
                    ? (short)Int(first.Value)
                    : (short)DxfColor.OfRgb(Int(first.Value ?? "0"), null).ColorIndex;

            if (named)
            {
                Text(name, gradient);
                var whole = new MemoryStream();
                Put(whole, BitConverter.GetBytes((int)name.Length + 8));
                Put(whole, BitConverter.GetBytes(4));
                Put(whole, name.ToArray());
                name = whole;
            }
            else
            {
                Text(bytes, gradient);
            }

            byte[] made1 = bytes.ToArray();
            // The length AutoCAD writes first: the whole, less 24 where the name is apart.
            Array.Copy(BitConverter.GetBytes(made1.Length - (named ? 24 : 0)), made1, 4);
            hatch.HatchObjectType = DxfHatchObjectType.HatchObject;
            // AutoCAD leaves the hatch of R2000 in the index of the gradient's first colour.
            hatch.ColorIndex = index;

            if (hatch.ExtensionDictionary == null)
            {
                hatch.CreateExtensionDictionary();
            }

            hatch.ExtensionDictionary.Add(RoundTripEntry, "XRECORD", b =>
            {
                b.Group(100, "AcDbXrecord");
                b.Group(280, "1");
                b.Group(102, "Gradient1");
                b.Group(1004, BitConverter.ToString(made1).Replace("-", string.Empty));

                if (named)
                {
                    b.Group(102, "Gradient4");
                    b.Group(1004, BitConverter.ToString(name.ToArray()).Replace("-", string.Empty));
                }
            });
        }
    }
}
