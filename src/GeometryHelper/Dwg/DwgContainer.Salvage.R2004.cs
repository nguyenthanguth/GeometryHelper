using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// The pages of a damaged file of AutoCAD 2004 and later (not 2007). A data page says its own section, its place in that
    /// section and where it was written, under a check sum, so every page is found by a walk over the file, also one that
    /// bytes put in or taken out have moved; the page map then only chooses between two pages of the same place. The section
    /// map is read from its page, and where that is lost each section is known by what it holds.
    /// </content>
    internal sealed partial class DwgContainer
    {
        /// <summary>A data page found by the walk.</summary>
        private sealed class FoundPage
        {
            public long At;
            public long Origin;
            public int Section;
            public long Size;
            public long Start;
            public bool Whole;
        }

        /// <summary>The farthest a page is looked for from the place it was written to.</summary>
        private const long FarthestMove = 1 << 20;

        private sealed class Walked
        {
            public List<FoundPage> Data = new List<FoundPage>();
            public List<long> PageMaps = new List<long>();
            public List<long> SectionMaps = new List<long>();
        }

        private static byte[] DataPageHead(byte[] file, long at, long origin)
        {
            var head = new byte[32];
            uint mask = 0x4164536B ^ (uint)origin;

            for (int i = 0; i < 32; i += 4)
            {
                uint value = U32(file, at + i) ^ mask;
                head[i] = (byte)value;
                head[i + 1] = (byte)(value >> 8);
                head[i + 2] = (byte)(value >> 16);
                head[i + 3] = (byte)(value >> 24);
            }

            return head;
        }

        private static Walked WalkPages(byte[] file, DwgSalvage log)
        {
            var found = new Walked();

            for (long at = 0x100; at <= file.LongLength - 32; at++)
            {
                if ((at & 0xFFFF) == 0)
                {
                    log.Stop.ThrowIfCancellationRequested();
                }

                uint first = U32(file, at);

                if (first == PageMapType)
                {
                    found.PageMaps.Add(at);
                }
                else if (first == SectionMapType)
                {
                    found.SectionMaps.Add(at);
                }

                // The type of a data page under the mask of the place it was written to, which the mask gives back.
                long origin = first ^ DataPageType ^ 0x4164536Bu;

                if ((origin & 31) != 0 || origin < 0x100 || Math.Abs(origin - at) > FarthestMove)
                {
                    continue;
                }

                byte[] head = DataPageHead(file, at, origin);
                long size = U32(head, 8);
                uint headSum = U32(head, 24);
                uint dataSum = U32(head, 28);
                head[24] = head[25] = head[26] = head[27] = 0;

                if (DwgCrc.OfPage(head, 0, 32, dataSum) != headSum || size > MaxPreviewPageSize)
                {
                    continue;
                }

                long held = Math.Min(size, file.LongLength - at - 32);
                found.Data.Add(
                    new FoundPage
                    {
                        At = at,
                        Origin = origin,
                        Section = (int)U32(head, 4),
                        Size = held,
                        Start = U64(head, 16),
                        Whole = held == size && DwgCrc.OfPage(file, at + 32, size, 0) == dataSum,
                    }
                );
                at += 31;
            }

            return found;
        }

        // The masked part of the file header at a place, where it is one with its check sum right; null else.
        private static byte[] HeaderAt(byte[] file, long at)
        {
            if (at < 0 || at > file.LongLength - 0x6C)
            {
                return null;
            }

            var head = new byte[0x6C];

            for (int i = 0; i < head.Length; i++)
            {
                head[i] = (byte)(file[at + i] ^ HeaderMask[i]);
            }

            if (Encoding.ASCII.GetString(head, 0, 11) != "AcFssFcAJMB" || head[11] != 0)
            {
                return null;
            }

            var summed = (byte[])head.Clone();
            summed[0x68] = summed[0x69] = summed[0x6A] = summed[0x6B] = 0;
            return DwgCrc.Of32(summed, 0, summed.Length, 0) == U32(head, 0x68) ? head : null;
        }

        private static DwgContainer SalvageR18(byte[] file, string version, DwgSalvage log)
        {
            if (file.LongLength < 0x100)
            {
                throw new FormatException("The DWG file is cut short: nothing of the drawing can be read.");
            }

            int maintenance = file[0x0B];
            int codePage = file[0x13] | (file[0x14] << 8);
            byte[] head = HeaderAt(file, 0x80);

            if (head != null && (U32(file, 0x18) & 1) != 0)
            {
                throw new NotSupportedException("The DWG file is protected by a password; such files are not read.");
            }

            if (head == null)
            {
                // AutoCAD writes the header again at the end of the file.
                byte first = (byte)('A' ^ HeaderMask[0]);

                for (long at = file.LongLength - 0x6C; at >= 0x100 && head == null; at--)
                {
                    if (file[at] == first)
                    {
                        head = HeaderAt(file, at);
                    }
                }

                log.Map(
                    head != null
                        ? "The file header is broken; its copy at the end of the file was read."
                        : "The file header and its copy are broken; the pages were found by walking over the file."
                );
            }

            Walked walk = WalkPages(file, log);
            long budget = Math.Min(int.MaxValue, (file.LongLength * Expansion) + Allowance);
            Dictionary<int, long[]> pages = null;
            Dictionary<string, Descriptor> sections = null;

            if (head != null)
            {
                long second = U64(head, 0x34);

                if (second < 0 || second > file.LongLength - 0x6C)
                {
                    log.CutShort("The file ends before the place its header names last: it was cut short.");
                }

                long pageMapAt = U64(head, 0x54) + 0x100;
                pages = PageMapAt(file, pageMapAt, budget);

                if (pages != null && pages.TryGetValue((int)U32(head, 0x5C), out long[] place))
                {
                    sections = SectionMapAt(file, place[0], budget);
                }
            }

            for (int i = walk.PageMaps.Count - 1; i >= 0 && pages == null; i--)
            {
                pages = PageMapAt(file, walk.PageMaps[i], budget);
            }

            if (pages == null)
            {
                log.Map("The page map is broken; the pages were found by walking over the file.");
                pages = new Dictionary<int, long[]>();
            }

            for (int i = walk.SectionMaps.Count - 1; i >= 0 && sections == null; i--)
            {
                sections = SectionMapAt(file, walk.SectionMaps[i], budget);

                if (sections != null)
                {
                    log.Map(
                        "The section map was not where the file header places it; it was found by walking over the file."
                    );
                }
            }

            var container = new DwgContainer
            {
                Version = version,
                MaintenanceVersion = maintenance,
                CodePage = codePage >= 0 && codePage < CodePageNames.Length ? CodePageNames[codePage] : "ANSI_1252",
                Measurement = -1,
            };

            bool hasUnknown = (version != "AC1018" && maintenance > 3) || string.CompareOrdinal(version, "AC1027") > 0;
            Func<string, byte[]> section;
            var bySection = new SortedDictionary<int, SortedDictionary<long, FoundPage>>();
            var listed = new HashSet<long>();

            foreach (long[] place in pages.Values)
            {
                listed.Add(place[0]);
            }

            foreach (FoundPage page in walk.Data)
            {
                if (!bySection.TryGetValue(page.Section, out SortedDictionary<long, FoundPage> ofSection))
                {
                    bySection[page.Section] = ofSection = new SortedDictionary<long, FoundPage>();
                }

                if (!ofSection.TryGetValue(page.Start, out FoundPage held) || Better(page, held, listed))
                {
                    ofSection[page.Start] = page;
                }
            }

            if (sections != null)
            {
                section = name =>
                {
                    if (!sections.TryGetValue(name, out Descriptor found))
                    {
                        return null;
                    }

                    if (found.Encrypted == 1)
                    {
                        throw new NotSupportedException(
                            "The DWG section " + name + " is encrypted; such files are not read."
                        );
                    }

                    bySection.TryGetValue(found.Id, out SortedDictionary<long, FoundPage> ofSection);
                    return SalvageSection(file, found, ofSection, pages, ref budget, log);
                };
            }
            else
            {
                log.Map("The section map is broken; each section was known by what it holds.");
                Dictionary<string, byte[]> known = SectionsByContent(file, bySection, ref budget, log);
                section = name => known.TryGetValue(name, out byte[] data) ? data : null;
            }

            byte[] header = section("AcDb:Header");
            container.Header =
                header == null
                    ? null
                    : SentinelSection(header, 0, HeaderStart, HeaderEnd, hasUnknown, log, "header variables", false);
            byte[] classes = section("AcDb:Classes");
            container.Classes =
                classes == null
                    ? null
                    : SentinelSection(classes, 0, ClassesStart, ClassesEnd, hasUnknown, log, "classes");
            byte[] handles = section("AcDb:Handles");
            container.Objects = section("AcDb:AcDbObjects");

            if (container.Objects == null)
            {
                throw new FormatException("The DWG file is broken: its objects are lost.");
            }

            List<KeyValuePair<ulong, long>> map = null;
            bool whole = false;

            if (handles != null)
            {
                map = SalvageObjectMap(handles, 0, handles.LongLength, out whole);
            }

            container.TakeClasses(log);
            container.TakeObjects(map, whole, log);
            container.DataStore = section("AcDb:AcDsPrototype_1b");
            container.Preview = section("AcDb:Preview");
            container.SummaryInfo = section("AcDb:SummaryInfo");
            byte[] template = section("AcDb:Template");

            if (template != null)
            {
                container.TakeTemplate(template);
            }

            return container;
        }

        // Of two pages of one place in a section: the whole one, then the one where it was written, then the one the page map lists.
        private static bool Better(FoundPage page, FoundPage held, HashSet<long> listed)
        {
            if (page.Whole != held.Whole)
            {
                return page.Whole;
            }

            if (listed.Contains(page.Origin) != listed.Contains(held.Origin))
            {
                return listed.Contains(page.Origin);
            }

            return (page.At == page.Origin) && (held.At != held.Origin);
        }

        private static Dictionary<int, long[]> PageMapAt(byte[] file, long at, long budget)
        {
            try
            {
                return ReadPageMap(SystemPage(file, at, PageMapType, "page map", ref budget), file.LongLength);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private static Dictionary<string, Descriptor> SectionMapAt(byte[] file, long at, long budget)
        {
            try
            {
                Dictionary<string, Descriptor> sections = ReadSectionMap(
                    SystemPage(file, at, SectionMapType, "section map", ref budget)
                );
                return sections.ContainsKey("AcDb:AcDbObjects") ? sections : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        private static byte[] SalvageSection(
            byte[] file,
            Descriptor section,
            SortedDictionary<long, FoundPage> found,
            Dictionary<int, long[]> pages,
            ref long budget,
            DwgSalvage log
        )
        {
            long charge = Math.Max(section.Size, (long)section.Pages.Count * section.PageSize);

            if (charge > budget)
            {
                log.Lost("The section " + section.Name + " names a size beyond what the file can hold.");
                return null;
            }

            budget -= charge;
            var data = new byte[section.Size];
            var page = new byte[section.PageSize];
            int lost = 0;
            int doubtful = 0;

            foreach (long[] entry in section.Pages)
            {
                log.Stop.ThrowIfCancellationRequested();
                long start = entry[1];

                if (start < 0 || start >= section.Size)
                {
                    lost++;
                    continue;
                }

                long at = -1;
                long size = 0;
                bool whole = false;

                if (found != null && found.TryGetValue(start, out FoundPage one))
                {
                    at = one.At;
                    size = one.Size;
                    whole = one.Whole;
                }
                else if (pages.TryGetValue((int)entry[0], out long[] place) && place[0] <= file.LongLength - 32)
                {
                    // Its head is broken; what its place holds after the head may still be read.
                    at = place[0];
                    size = Math.Max(0, Math.Min(place[1], file.LongLength - at) - 32);
                }

                if (at < 0)
                {
                    lost++;
                    continue;
                }

                Array.Clear(page, 0, page.Length);
                int length = page.Length;

                if (section.Compressed)
                {
                    try
                    {
                        length = DwgLz77.Decompress(file, at + 32, size, page);
                    }
                    catch (FormatException)
                    {
                        // What was unpacked before the fault stays; the objects prove themselves by their own check sums.
                        whole = false;
                    }
                }
                else
                {
                    length = (int)Math.Min(size, page.Length);
                    Array.Copy(file, at + 32, page, 0, length);
                }

                doubtful += whole ? 0 : 1;
                Array.Copy(page, 0, data, start, Math.Min(Math.Max(length, 0), section.Size - start));
            }

            Tell(section.Name, lost, doubtful, section.Pages.Count, log);
            return data;
        }

        private static void Tell(string section, int lost, int doubtful, int count, DwgSalvage log)
        {
            string of =
                " of "
                + count.ToString(CultureInfo.InvariantCulture)
                + (count == 1 ? " page" : " pages")
                + " of the section "
                + section;

            if (doubtful > 0)
            {
                log.WrongCheckSum(
                    doubtful.ToString(CultureInfo.InvariantCulture)
                        + of
                        + (doubtful == 1 ? " has" : " have")
                        + " a wrong check sum or a broken head."
                );
            }

            if (lost > 0)
            {
                log.Lost(lost.ToString(CultureInfo.InvariantCulture) + of + " could not be found.");
            }
        }

        // Each section whose pages were found, known by what it begins with: the header variables and the classes by their
        // sentinels, the object map by the check sum of its first page, the objects by their first object.
        private static Dictionary<string, byte[]> SectionsByContent(
            byte[] file,
            SortedDictionary<int, SortedDictionary<long, FoundPage>> bySection,
            ref long budget,
            DwgSalvage log
        )
        {
            var known = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var buffer = new byte[MaxPageSize];

            foreach (KeyValuePair<int, SortedDictionary<long, FoundPage>> one in bySection)
            {
                foreach (bool compressed in new[] { true, false })
                {
                    var parts = new List<KeyValuePair<long, byte[]>>();
                    long size = 0;

                    foreach (FoundPage page in one.Value.Values)
                    {
                        log.Stop.ThrowIfCancellationRequested();

                        if (page.Start < 0 || page.Start > budget)
                        {
                            continue;
                        }

                        int length;

                        if (compressed)
                        {
                            try
                            {
                                length = DwgLz77.Decompress(file, page.At + 32, page.Size, buffer);
                            }
                            catch (FormatException)
                            {
                                continue;
                            }
                        }
                        else
                        {
                            length = (int)Math.Min(page.Size, buffer.Length);
                            Array.Copy(file, page.At + 32, buffer, 0, length);
                        }

                        var part = new byte[length];
                        Array.Copy(buffer, part, length);
                        parts.Add(new KeyValuePair<long, byte[]>(page.Start, part));
                        size = Math.Max(size, page.Start + length);
                    }

                    if (parts.Count == 0 || size > budget)
                    {
                        continue;
                    }

                    var data = new byte[size];

                    foreach (KeyValuePair<long, byte[]> part in parts)
                    {
                        Array.Copy(part.Value, 0, data, part.Key, part.Value.Length);
                    }

                    string name = NameByContent(data);

                    if (name != null && !known.ContainsKey(name))
                    {
                        known.Add(name, data);
                        budget -= size;
                        break;
                    }
                }
            }

            return known;
        }

        private static string NameByContent(byte[] data)
        {
            if (Matches(data, 0, HeaderStart))
            {
                return "AcDb:Header";
            }

            if (Matches(data, 0, ClassesStart))
            {
                return "AcDb:Classes";
            }

            if (data.Length >= 8 && data[0] == 0xCA && data[1] == 0x0D && data[2] == 0 && data[3] == 0)
            {
                return "AcDb:AcDbObjects";
            }

            if (data.Length >= 8)
            {
                int pageSize = (data[0] << 8) | data[1];

                if (
                    pageSize > 2
                    && pageSize <= 2040
                    && pageSize + 2 <= data.Length
                    && ((data[pageSize] << 8) | data[pageSize + 1]) == DwgCrc.Of(data, 0, pageSize, DwgCrc.Seed)
                )
                {
                    return "AcDb:Handles";
                }
            }

            return null;
        }

        // The classes of a damaged file, or none where what was read of them does not hold together.
        private void TakeClasses(DwgSalvage log)
        {
            if (Classes != null)
            {
                try
                {
                    SalvagedClasses = DwgClass.ReadAll(Classes, Version);
                    return;
                }
                catch (FormatException) { }
            }

            SalvagedClasses = new List<DwgClass>();
            log.Lost("The classes of the drawing could not be read; the objects of those classes are not in it.");
        }

        private void TakeTemplate(byte[] data)
        {
            if (data.Length < 2)
            {
                return;
            }

            // The description before the value: a count of bytes in R2004, of UTF-16 characters from R2007 on.
            bool wide = Version != "AC1018";
            int length = (wide ? 2 : 1) * (data[0] | (data[1] << 8));

            if (2 + length + 2 > data.Length || (data[2 + length] | (data[3 + length] << 8)) > 1)
            {
                return;
            }

            TemplateDescription = (
                wide
                    ? Encoding.Unicode.GetString(data, 2, length)
                    : Dxf.DxfReader.TextDecoding.OfPage(CodePage).GetString(data, 2, length)
            ).TrimEnd('\0');
            Measurement = data[2 + length] | (data[3 + length] << 8);
        }
    }
}
