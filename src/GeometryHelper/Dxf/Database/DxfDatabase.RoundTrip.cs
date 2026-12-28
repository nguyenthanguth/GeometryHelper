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

        /// <summary>
        /// The file as it goes to a version before R2018 where an annotative MTEXT has its columns in its contexts alone: a copy
        /// whose records hold those of the scale shown, which the conversion then writes as AutoCAD 2021 does, in the extended
        /// data of ACAD and an MTEXT for each column after the first. Null where there is none, the file then saved as it stands.
        /// </summary>
        internal DxfFile WithColumnsInRecords(DxfFile file, int target)
        {
            if (target >= 1032 || target < 1015 || !file.Supports(1032))
            {
                return null;
            }

            // An MTEXT of no extension dictionary has no contexts, which leaves most drawings one look at each record.
            List<string> columned = file
                .Database?._blockTable.SelectMany(b => b.AllItems())
                .Where(i => !i.IsRemoved && i.Type == "MTEXT" && i.File.ExtensionDictionaryOf(i) != null)
                .Select(i => (DxfMText)DxfEntity.Of(i))
                .Where(m => m.HasColumnsInContextAlone)
                .Select(m => m.Handle)
                .ToList();

            if (columned == null || columned.Count == 0)
            {
                return null;
            }

            var copy = new DxfDatabase(file.Copy(), true);
            var wanted = new HashSet<string>(columned, StringComparer.OrdinalIgnoreCase);

            foreach (DxfItem item in copy._blockTable.SelectMany(b => b.AllItems()).ToList())
            {
                if (item.Type == "MTEXT" && DxfEntity.Of(item) is DxfMText mtext && wanted.Contains(mtext.Handle))
                {
                    mtext.PutColumnsInRecord();
                }
            }

            return copy.File;
        }

        private DxfFile Kept(DxfFile file, int target, bool dwg)
        {
            // A drawing of a newer version loses the groups of no gradient (450 of 0) in the conversion.
            bool old = !file.Supports(1018);

            // Every entity with something to keep, the attributes of an INSERT among them.
            IEnumerable<DxfEntity> Held(DxfDatabase of)
            {
                foreach (DxfItem item in of._blockTable.SelectMany(b => b.AllItems()).ToList())
                {
                    // A HATCH with the groups of a gradient; the background of an MTEXT, which the DWG writer keeps as it finds it in a drawing of R2000.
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
                            || (entity is DxfHatch hatch && (hatch.IsGradient || (old && hatch.HasGradientGroups)))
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
                else if (entity is DxfHatch plain && plain.HasGradientGroups)
                {
                    // Of a HATCH of a newer drawing: AutoCAD 2021 throws a DXF of R2000 away that has them.
                    plain.RemoveGradientGroups();
                }

                if (dwg && entity is DxfMText mtext)
                {
                    // The copy is of the drawing's own version still; the form wanted is that of R2000.
                    mtext.TakeForm(copy.File, false, target);
                }

                if (dwg && entity.TrueColor is int rgb)
                {
                    if (entity.ColorIndex < 1 || entity.ColorIndex > 255)
                    {
                        // TrueColor alone was set: AutoCAD writes the nearest index beside it, which an older program shows.
                        entity.Item.Colour = DxfColor.OfRgb(rgb, null).ColorIndex;
                    }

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
            );

            // Those of another colour, of a drawing that kept them as read: AutoCAD takes the first.
            for (int at; (at = data.FindIndex(g => g.TypeCode == 1000 && g.Value.Trim() == tag)) >= 0; )
            {
                int end = data.FindIndex(at + 1, g => g.TypeCode != 1070 && g.TypeCode != 1071);
                data.RemoveRange(
                    at,
                    (
                        end < 0 ? data.Count
                        : data[end].TypeCode == 1000 ? end + 1
                        : end
                    ) - at
                );
            }

            data.AddRange(
                new[]
                {
                    new DxfTypedValue(1000, tag),
                    new DxfTypedValue(1070, unchecked((short)index).ToString(CultureInfo.InvariantCulture)),
                    new DxfTypedValue(
                        1071,
                        unchecked((int)(0xC2000000u | (uint)(rgb & 0xFFFFFF))).ToString(CultureInfo.InvariantCulture)
                    ),
                    new DxfTypedValue(1000, string.IsNullOrEmpty(book) ? "$$NoName$$" : book),
                }
            );
            of.WriteXData(data, false);
        }

        private static bool OfColour(string key) => key.StartsWith("COLOR", StringComparison.Ordinal);

        private static bool OfGradient(string key) => key.StartsWith("Gradient", StringComparison.Ordinal);

        /// <summary>
        /// Takes the runs of an XRECORD of round-trip data, each a 102 with its name and what follows it, whose name is given,
        /// out of the record, and the record, its entry and a dictionary with no other where nothing is left.
        /// </summary>
        /// <returns>The groups left, empty for none.</returns>
        private static List<DxfTypedValue> WithoutRuns(DxfDBObject of, Func<string, bool> named)
        {
            var left = new List<DxfTypedValue>();
            DxfDBDictionary dictionary = of.ExtensionDictionary;

            if (dictionary == null || !dictionary.Contains(RoundTripEntry))
            {
                return left;
            }

            if (dictionary.GetAt(RoundTripEntry) is DxfXrecord record)
            {
                bool taken = false;

                foreach (DxfTypedValue group in record.Data)
                {
                    taken = group.TypeCode == 102 ? named(group.Value.Trim()) : taken;

                    if (!taken)
                    {
                        left.Add(group);
                    }
                }

                if (left.Count > 0)
                {
                    if (left.Count < record.Data.Count)
                    {
                        record.SetKept(left);
                    }

                    return left;
                }
            }

            dictionary.Remove(RoundTripEntry);

            if (dictionary.Count == 0)
            {
                of.ReleaseExtensionDictionary();
            }

            return left;
        }

        // Puts runs into the round-trip record of an object, in the place of those of the names given, after what else it holds.
        private static void Keep(DxfDBObject of, Func<string, bool> named, params DxfTypedValue[] runs)
        {
            List<DxfTypedValue> left = WithoutRuns(of, named);

            if (left.Count > 0)
            {
                ((DxfXrecord)of.ExtensionDictionary.GetAt(RoundTripEntry)).SetKept(left.Concat(runs));
                return;
            }

            of.CreateExtensionDictionary();
            of.ExtensionDictionary.Add(RoundTripEntry, "XRECORD", b =>
            {
                b.Group(100, "AcDbXrecord");
                b.Group(280, "1");

                foreach (DxfTypedValue group in runs)
                {
                    b.Group(group.TypeCode, group.Value);
                }
            });
        }

        /// <summary>
        /// Takes out the gradient a HATCH keeps as data, in a drawing that has them as read, for one filled anew: AutoCAD would
        /// give it back over the filling once the drawing is a DWG of R2000.
        /// </summary>
        internal static void DropGradientData(DxfHatch hatch)
        {
            if (hatch.IsResident)
            {
                WithoutRuns(hatch, OfGradient);
            }
        }

        // The colour of a layer goes into the round-trip record of its extension dictionary, beside what else that holds.
        private static void KeepLayerColour(DxfLayerTableRecord layer)
        {
            DxfColor colour = layer.Color;

            if (colour.ColorMethod != DxfColorMethod.ByColor)
            {
                return;
            }

            int index = Math.Abs(colour.ColorIndex);
            string book = colour.ColorName;
            var runs = new List<DxfTypedValue>
            {
                new DxfTypedValue(102, "COLORACI"),
                new DxfTypedValue(70, index.ToString(CultureInfo.InvariantCulture)),
                new DxfTypedValue(102, "COLORTRUE"),
                new DxfTypedValue(
                    90,
                    unchecked((int)(0xC2000000u | (uint)colour.ColorValue)).ToString(CultureInfo.InvariantCulture)
                ),
            };

            if (book != null)
            {
                runs.Add(new DxfTypedValue(102, "COLORNAME"));
                runs.Add(new DxfTypedValue(1, book));
            }

            Keep(layer, OfColour, runs.ToArray());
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
            hatch.Item.Colour = index;
            var runs = new List<DxfTypedValue>
            {
                new DxfTypedValue(102, "Gradient1"),
                new DxfTypedValue(1004, BitConverter.ToString(made1).Replace("-", string.Empty)),
            };

            if (named)
            {
                runs.Add(new DxfTypedValue(102, "Gradient4"));
                runs.Add(new DxfTypedValue(1004, BitConverter.ToString(name.ToArray()).Replace("-", string.Empty)));
            }

            Keep(hatch, OfGradient, runs.ToArray());
        }
    }
}
