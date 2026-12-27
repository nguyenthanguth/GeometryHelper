using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// The container of a damaged file, taken apart as far as it can be: a wrong check sum is reported and read past; what
    /// the format says twice (the file header of AutoCAD 2004 and later, the maps of AutoCAD 2007) is read from the other
    /// copy; a lost map is replaced by a walk over the file, as the pages of AutoCAD 2004 and later say what they are and
    /// every object ends with its own check sum. AutoCAD 2000 is in this file, its objects and the sections common to every
    /// version too; the pages of AutoCAD 2004 and of 2007 are in DwgContainer.Salvage.R2004.cs and
    /// DwgContainer.Salvage.R2007.cs.
    /// </content>
    internal sealed partial class DwgContainer
    {
        /// <summary>The header variables of a file whose own could not be read; null to read those of <see cref="Header"/>.</summary>
        public DwgHeaderVariables SalvagedHeader { get; private set; }

        /// <summary>The classes of a damaged file as they were read; null to read those of <see cref="Classes"/>.</summary>
        public List<DwgClass> SalvagedClasses { get; private set; }

        /// <summary>
        /// Takes a damaged file apart, what is found wrong told to <paramref name="log"/>. Throws
        /// <see cref="NotSupportedException"/> for a version that is not read and a file protected by a password, and
        /// <see cref="FormatException"/> where the data is not a DWG or nothing of it can be read.
        /// </summary>
        public static DwgContainer Salvage(byte[] file, DwgSalvage log)
        {
            string version = VersionOf(file);

            if (version == null)
            {
                throw new FormatException(
                    "The data is not a DWG file: it does not start with a version such as AC1015."
                );
            }

            switch (version)
            {
                case "AC1015":
                    return SalvageR15(file, version, log);
                case "AC1018":
                case "AC1024":
                case "AC1027":
                case "AC1032":
                    return SalvageR18(file, version, log);
                case "AC1021":
                    return SalvageR21(file, version, log);
                default:
                    // The refusal of the reader, which names the version.
                    return Read(file);
            }
        }

        /// <summary>
        /// Whether a file of AutoCAD 2004 or later that reads whole ends before what its header names last, its copy of the
        /// header: nothing of the drawing is missed, but the file was cut.
        /// </summary>
        public static bool IsShorterThanItSays(byte[] file)
        {
            switch (VersionOf(file))
            {
                case "AC1021":
                    byte[] meta = MetaAt(file, 0x80);
                    return meta != null && U64(meta, 0x08) > file.LongLength;
                case "AC1018":
                case "AC1024":
                case "AC1027":
                case "AC1032":
                    byte[] head = HeaderAt(file, 0x80);
                    return head != null && U64(head, 0x34) > file.LongLength - 0x6C;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The header variables of a damaged file: its own where they read, else those of a new drawing of its version, as a
        /// header with a wrong value in it says nothing to be trusted.
        /// </summary>
        public void TakeHeader(DwgSalvage log)
        {
            if (Header != null)
            {
                try
                {
                    SalvagedHeader = DwgHeaderVariables.Read(this);
                    return;
                }
                catch (FormatException) { }
            }

            DwgContainer blank = Read(DwgWriter.ToDwg(new Dxf.DxfDatabase(Version), Version));
            SalvagedHeader = DwgHeaderVariables.Read(blank);

            // The handles of the new drawing name nothing of this one.
            foreach (string item in DwgHeaderVariables.Layout.Split(';'))
            {
                string[] words = item.Split(' ');

                if (words.Length >= 2 && words[words.Length - 2] == "H")
                {
                    SalvagedHeader.Set(words[words.Length - 1], 0UL);
                }
            }

            log.Rebuilt(
                "The header variables could not be read; those of a new drawing were taken, so the units (INSUNITS), the "
                    + "linetype scale (LTSCALE) and the other settings may not be the drawing's own."
            );
        }

        private static DwgContainer SalvageR15(byte[] file, string version, DwgSalvage log)
        {
            if (file.Length < 0x61)
            {
                throw new FormatException("The DWG file is cut short: nothing of the drawing can be read.");
            }

            int codePage = file[0x13] | (file[0x14] << 8);
            var seekers = new long[6];
            var sizes = new long[6];
            uint count = U32(file, 0x15);
            bool located = count >= 3 && count <= 6;

            bool cut = false;

            for (int i = 0; located && i < count; i++)
            {
                int at = 0x19 + (9 * i);
                int number = file[at];
                long seeker = U32(file, at + 1);
                long size = U32(file, at + 5);

                if (number < seekers.Length)
                {
                    seekers[number] = seeker;
                    sizes[number] = size;
                }

                cut |= seeker + size > file.LongLength;
            }

            if (cut)
            {
                log.CutShort("The file ends before a section its header places: it was cut short.");
            }

            int crcAt = 0x19 + (9 * (located ? (int)count : 0));
            int[] masks = { 0, 0, 0, 0xA598, 0x8101, 0x3CC4, 0x8461 };

            if (
                !located
                || (file[crcAt] | (file[crcAt + 1] << 8)) != (DwgCrc.Of(file, 0, crcAt, 0) ^ masks[count])
                || !Matches(file, crcAt + 2, FileHeaderEnd)
            )
            {
                log.Map("The file header, which places the sections, is broken; they were looked for in the file.");
            }

            var container = new DwgContainer
            {
                Version = version,
                MaintenanceVersion = file[0x0B],
                CodePage = codePage >= 0 && codePage < CodePageNames.Length ? CodePageNames[codePage] : "ANSI_1252",
                Measurement = -1,
                Objects = file,
            };

            container.Header = SentinelSection(
                file,
                seekers[0],
                HeaderStart,
                HeaderEnd,
                false,
                log,
                "header variables",
                false
            );
            container.Classes = SentinelSection(file, seekers[1], ClassesStart, ClassesEnd, false, log, "classes");

            List<KeyValuePair<ulong, long>> map = null;
            bool whole = false;

            if (seekers[2] > 0 && seekers[2] < file.LongLength)
            {
                map = SalvageObjectMap(file, seekers[2], Math.Min(sizes[2], file.LongLength - seekers[2]), out whole);
            }

            // The file says where its sections stand twice: the second header, near its end, is asked before the map is
            // looked for.
            if ((map == null || map.Count == 0) && SecondHeaderPlace(file, out long secondAt, out long secondSize))
            {
                map = SalvageObjectMap(file, secondAt, Math.Min(secondSize, file.LongLength - secondAt), out whole);

                if (map.Count > 0)
                {
                    log.Map("The object map was not where the file header places it; its second header was read.");
                }
            }

            if (map == null || map.Count == 0)
            {
                map = FindObjectMap(file, log);
                whole = map != null;

                if (map != null)
                {
                    log.Map("The object map was not where the file header places it; it was found by its check sums.");
                }
            }

            container.TakeClasses(log);
            container.TakeObjects(map, whole, log);

            if (sizes[4] >= 4 && seekers[4] + sizes[4] <= file.LongLength)
            {
                long at = seekers[4];
                int length = file[at] | (file[at + 1] << 8);

                if (2L + length + 2 <= sizes[4])
                {
                    container.Measurement = file[at + 2 + length] | (file[at + 3 + length] << 8);
                    container.TemplateDescription = Dxf
                        .DxfReader.TextDecoding.OfPage(container.CodePage)
                        .GetString(file, (int)at + 2, length)
                        .TrimEnd('\0');

                    if (container.Measurement > 1)
                    {
                        container.Measurement = -1;
                        container.TemplateDescription = string.Empty;
                    }
                }
            }

            container.Preview = DwgPreview.Block(file, U32(file, 0x0D));
            return container;
        }

        // What the second header of a file of R2000 begins with.
        private static readonly byte[] SecondHeaderStart =
        {
            0xD4,
            0x7B,
            0x21,
            0xCE,
            0x28,
            0x93,
            0x9F,
            0xBF,
            0x53,
            0x24,
            0x40,
            0x09,
            0x12,
            0x3C,
            0xAA,
            0x01,
        };

        /// <summary>
        /// Where the second header of a file of R2000 places the object map. Its records stand in the bits after its
        /// version, as number, place and size: they are known by the numbers 0, 1 and 2 standing in turn.
        /// </summary>
        private static bool SecondHeaderPlace(byte[] file, out long at, out long size)
        {
            at = 0;
            size = 0;

            for (long from = file.LongLength - SecondHeaderStart.Length; from >= 0; from--)
            {
                if (!Matches(file, from, SecondHeaderStart))
                {
                    continue;
                }

                long first = (from + SecondHeaderStart.Length) * 8;
                long end = Math.Min(file.LongLength * 8, first + 1200);

                for (long bit = first; bit + 80 < end; bit++)
                {
                    var reader = new DwgBitReader(file, bit, end);

                    try
                    {
                        int number = 0;

                        for (; number < 3 && reader.RawChar() == number; number++)
                        {
                            at = (uint)reader.BitLong();
                            size = (uint)reader.BitLong();
                        }

                        if (number == 3 && at > 0 && at < file.LongLength)
                        {
                            return true;
                        }
                    }
                    catch (FormatException)
                    {
                        // Not the records: the next bit is tried.
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// The data of a section between its two sentinels, looked for at <paramref name="at"/> and then everywhere in the
        /// bytes; where its check sum is wrong everywhere, the data as they are, reported. Null where there is none.
        /// </summary>
        private static byte[] SentinelSection(
            byte[] bytes,
            long at,
            byte[] start,
            byte[] end,
            bool hasUnknown,
            DwgSalvage log,
            string name,
            bool takeDoubtful = true
        )
        {
            int extra = hasUnknown ? 4 : 0;
            byte[] doubtful = null;

            for (long i = -1; i < bytes.LongLength - 38; i++)
            {
                long from = i < 0 ? at : i;

                if (from < 0 || from > bytes.LongLength - 38 || !Matches(bytes, from, start))
                {
                    continue;
                }

                long size = U32(bytes, from + 16);
                long crcAt = from + 20 + extra + size;

                if (size > bytes.LongLength || crcAt + 2 > bytes.LongLength)
                {
                    continue;
                }

                var data = new byte[size];
                Array.Copy(bytes, from + 20 + extra, data, 0, size);
                int crc = bytes[crcAt] | (bytes[crcAt + 1] << 8);

                if (crc == DwgCrc.Of(bytes, from + 16, 4 + extra + size, DwgCrc.Seed) && Matches(bytes, crcAt + 2, end))
                {
                    return data;
                }

                doubtful = doubtful ?? data;
            }

            if (doubtful != null)
            {
                log.WrongCheckSum("The check sum of the " + name + " is wrong.");
            }

            return takeDoubtful ? doubtful : null;
        }

        /// <summary>
        /// The object map from <paramref name="at"/>, page by page, every pair a page gives even where its check sum is
        /// wrong: each is proved by the object it names. <paramref name="whole"/> is whether every page was sound and the
        /// map ended with its empty page.
        /// </summary>
        private static List<KeyValuePair<ulong, long>> SalvageObjectMap(
            byte[] bytes,
            long at,
            long size,
            out bool whole
        )
        {
            var map = new List<KeyValuePair<ulong, long>>();
            long end = at + size;
            whole = true;

            while (at + 4 <= end)
            {
                int pageSize = (bytes[at] << 8) | bytes[at + 1];

                if (pageSize < 2 || at + pageSize + 2 > end)
                {
                    break;
                }

                if (
                    ((bytes[at + pageSize] << 8) | bytes[at + pageSize + 1])
                    != DwgCrc.Of(bytes, at, pageSize, DwgCrc.Seed)
                )
                {
                    whole = false;
                }

                if (pageSize == 2)
                {
                    return map;
                }

                var reader = new DwgBitReader(bytes, (at + 2) * 8, (at + pageSize) * 8);
                ulong handle = 0;
                long offset = 0;

                try
                {
                    while (reader.Remaining >= 16)
                    {
                        handle += (ulong)reader.ModularChar(false);
                        offset += reader.ModularChar();
                        map.Add(new KeyValuePair<ulong, long>(handle, offset));
                    }
                }
                catch (FormatException)
                {
                    whole = false;
                }

                at += pageSize + 2;
            }

            whole = false;
            return map;
        }

        /// <summary>The longest run of pages of an object map in <paramref name="bytes"/> that ends with the empty page, by their check sums; null where there is none.</summary>
        private static List<KeyValuePair<ulong, long>> FindObjectMap(byte[] bytes, DwgSalvage log)
        {
            List<KeyValuePair<ulong, long>> best = null;

            for (long at = 0; at + 4 <= bytes.LongLength; at++)
            {
                if ((at & 0xFFFF) == 0)
                {
                    log.Stop.ThrowIfCancellationRequested();
                }

                long p = at;
                int pages = 0;

                while (p + 4 <= bytes.LongLength)
                {
                    int pageSize = (bytes[p] << 8) | bytes[p + 1];

                    // A page of the map holds at most 2032 bytes, so a chance run of bytes is not followed far.
                    if (
                        pageSize < 2
                        || pageSize > 2040
                        || p + pageSize + 2 > bytes.LongLength
                        || ((bytes[p + pageSize] << 8) | bytes[p + pageSize + 1])
                            != DwgCrc.Of(bytes, p, pageSize, DwgCrc.Seed)
                    )
                    {
                        break;
                    }

                    if (pageSize == 2)
                    {
                        if (pages > 0)
                        {
                            List<KeyValuePair<ulong, long>> map = SalvageObjectMap(bytes, at, p + 4 - at, out _);

                            if (best == null || map.Count > best.Count)
                            {
                                best = map;
                            }

                            at = p + 3;
                        }

                        break;
                    }

                    p += pageSize + 2;
                    pages++;
                }
            }

            return best;
        }

        /// <summary>
        /// Takes as the object map those pairs of <paramref name="map"/> that lead to a whole object of their handle. Where
        /// the map is not <paramref name="whole"/> or a pair leads nowhere, the objects are walked: what is found is taken for
        /// the handles that had no place, and, where the map is not whole, for those the map does not name.
        /// </summary>
        private void TakeObjects(List<KeyValuePair<ulong, long>> map, bool whole, DwgSalvage log)
        {
            bool r2010 = NumberOf(Version) >= 1024;
            var places = new SortedDictionary<ulong, long>();
            var lacking = new SortedDictionary<ulong, long>();
            var taken = new SortedDictionary<long, long>();
            int looked = 0;

            foreach (KeyValuePair<ulong, long> one in map ?? new List<KeyValuePair<ulong, long>>())
            {
                if ((looked++ & 0xFFF) == 0)
                {
                    log.LookInMap();

                    // The check sums of 1 000 000 objects take some 1 s: the first half of the stage, the walk the second.
                    log.Steps?.Report(0.5 * looked / map.Count);
                }

                if (places.ContainsKey(one.Key))
                {
                    continue;
                }

                if (
                    DwgObjectReader.TryHead(Objects, one.Value, r2010, out ulong handle, out long total)
                    && handle == one.Key
                    && DwgObjectReader.HasItsCheckSum(Objects, one.Value, total)
                )
                {
                    places.Add(handle, one.Value);
                    taken[one.Value] = total;
                }
                else
                {
                    lacking[one.Key] = one.Value;
                }
            }

            if (!whole)
            {
                log.Map(
                    map == null || map.Count == 0
                        ? "The object map could not be read; the objects were found by walking over them."
                        : "The object map is broken; the objects it could not place were looked for one after another."
                );
                log.Lost(
                    "Objects whose place was lost with them cannot all be named; more may be missing than is listed."
                );
            }

            if (!whole || lacking.Count > 0)
            {
                Walk(r2010, places, lacking, taken, whole, log);
            }

            foreach (KeyValuePair<ulong, long> one in lacking)
            {
                if (!places.ContainsKey(one.Key))
                {
                    string kind = new DwgObjectReader(Objects, SalvagedClasses ?? new List<DwgClass>(), Version).NameAt(
                        Math.Max(0, Math.Min(one.Value, Objects.LongLength - 1))
                    );
                    log.LostObject(one.Key, kind, "no whole object of this handle is in the file.");
                }
            }

            ObjectMap = new List<KeyValuePair<ulong, long>>(places.Count);

            foreach (KeyValuePair<ulong, long> one in places)
            {
                if ((ObjectMap.Count & 0xFFF) == 0)
                {
                    log.LookInMap();
                }

                ObjectMap.Add(new KeyValuePair<ulong, long>(one.Key, one.Value));
            }

            if (ObjectMap.Count == 0)
            {
                throw new FormatException("The DWG file is broken: not one object of the drawing can be read.");
            }
        }

        // The handle the header says is given out next; no bound where the header is lost.
        private ulong HandleSeed()
        {
            ulong seed = 0;

            if (Header != null)
            {
                try
                {
                    seed = DwgHeaderVariables.Read(this).Handle("HANDSEED");
                }
                catch (FormatException) { }
            }

            return seed == 0 ? ulong.MaxValue : seed;
        }

        private void Walk(
            bool r2010,
            SortedDictionary<ulong, long> places,
            SortedDictionary<ulong, long> lacking,
            SortedDictionary<long, long> taken,
            bool whole,
            DwgSalvage log
        )
        {
            // A run of bytes may pass for an object, and what is left in a file of an older one is whole objects. The header
            // says which handle the drawing gives out next: at it and past it nothing is its own.
            ulong seed = HandleSeed();

            // The check sums of chance runs of bytes are not to cost more than a few readings of the whole.
            long budget = (Objects.LongLength * 64) + Allowance;
            int added = 0;
            long at = 0;
            long look = 0;

            while (at < Objects.LongLength)
            {
                // Every 4 096 bytes, counted from the last look: an object stepped over whole passes over any fixed mark.
                if (at >= look)
                {
                    look = at + 0x1000;
                    log.LookInWalk();
                    log.Steps?.Report(0.5 + (0.5 * at / Objects.LongLength));
                }

                if (taken.TryGetValue(at, out long known))
                {
                    at += Math.Max(1, known);
                    continue;
                }

                if (
                    budget > 0
                    && DwgObjectReader.TryHead(Objects, at, r2010, out ulong handle, out long total)
                    && handle < seed
                    && !places.ContainsKey(handle)
                    && (!whole || lacking.ContainsKey(handle))
                )
                {
                    budget -= total;

                    if (DwgObjectReader.HasItsCheckSum(Objects, at, total))
                    {
                        places.Add(handle, at);
                        added++;
                        at += total;
                        continue;
                    }
                }

                at++;
            }

            if (added > 0)
            {
                log.Map(
                    added.ToString(CultureInfo.InvariantCulture)
                        + (
                            added == 1
                                ? " object was found by walking over the file, its place lost."
                                : " objects were found by walking over the file, their places lost."
                        )
                );
            }
        }
    }
}
