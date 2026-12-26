using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GeometryHelper.Dwg
{
    /// <content>
    /// A damaged file of AutoCAD 2007. It writes its file header twice (at 0x80 and at its end), its page map and its
    /// section map twice each, and each of them as many times over as its page takes; every one of these is tried before a
    /// part is given up. A data page is looked for where the page map places it and where bytes put in or taken out would
    /// have moved it.
    /// </content>
    internal sealed partial class DwgContainer
    {
        /// <summary>The farthest from the end of the file the copy of the file header is looked for, past rubbish added to the file.</summary>
        private const int FarthestHeaderCopy = 8192;

        private static DwgContainer SalvageR21(byte[] file, string version, DwgSalvage log)
        {
            if (file.LongLength < PagesStart)
            {
                throw new FormatException("The DWG file is cut short: nothing of the drawing can be read.");
            }

            if ((U32(file, 0x18) & 1) != 0)
            {
                throw new NotSupportedException("The DWG file is protected by a password; such files are not read.");
            }

            byte[] meta = MetaAt(file, 0x80);

            if (meta == null)
            {
                for (long back = 0; back <= FarthestHeaderCopy && meta == null; back++)
                {
                    log.Stop.ThrowIfCancellationRequested();
                    meta = MetaAt(file, file.LongLength - 0x400 - back);
                }

                if (meta == null)
                {
                    throw new FormatException("The DWG file is broken: its file header and the copy of it are lost.");
                }

                log.Map("The file header is broken; its copy at the end of the file was read.");
            }

            ulong seed = (ulong)U64(meta, 0xF0);
            long budget = Math.Min(int.MaxValue, (file.LongLength * Expansion) + Allowance);
            long named = U64(meta, 0x08);
            long moved = file.LongLength - named;

            if (moved < 0)
            {
                log.CutShort("The file is shorter than its header says: it was cut short.");
            }

            byte[] pageMapData = null;

            foreach (long offset in new[] { U64(meta, 0x38), U64(meta, 0x28) })
            {
                foreach (long shift in new[] { 0, moved })
                {
                    pageMapData = pageMapData
                        ?? AnyCopy21(
                            file,
                            offset + shift,
                            U64(meta, 0x50),
                            U64(meta, 0x58),
                            U64(meta, 0x18),
                            (ulong)U64(meta, 0x10),
                            (ulong)U64(meta, 0x80),
                            seed,
                            ref budget
                        );
                }

                if (pageMapData != null)
                {
                    if (offset != U64(meta, 0x38))
                    {
                        log.Map("The page map is broken; its second copy was read.");
                    }

                    break;
                }
            }

            if (pageMapData == null)
            {
                throw new FormatException("The DWG file is broken: its page map and the copy of it are lost.");
            }

            Dictionary<long, long[]> pages;

            try
            {
                pages = ReadPageMap21(pageMapData, Math.Max(named, file.LongLength));
            }
            catch (FormatException)
            {
                throw new FormatException("The DWG file is broken: its page map does not hold together.");
            }

            Dictionary<string, Descriptor21> sections = null;

            foreach (long number in new[] { U64(meta, 0xC0), U64(meta, 0xB8) })
            {
                if (!pages.TryGetValue(number, out long[] place))
                {
                    continue;
                }

                foreach (long shift in new[] { 0, moved })
                {
                    if (sections != null)
                    {
                        break;
                    }

                    byte[] data = AnyCopy21(
                        file,
                        place[0] + shift,
                        U64(meta, 0xB0),
                        U64(meta, 0xC8),
                        U64(meta, 0xD8),
                        (ulong)U64(meta, 0xD0),
                        (ulong)U64(meta, 0xA8),
                        seed,
                        ref budget
                    );

                    try
                    {
                        sections = data == null ? null : ReadSectionMap21(data);
                    }
                    catch (FormatException) { }
                }

                if (sections != null)
                {
                    if (number != U64(meta, 0xC0))
                    {
                        log.Map("The section map is broken; its second copy was read.");
                    }

                    break;
                }
            }

            if (sections == null)
            {
                throw new FormatException("The DWG file is broken: its section map and the copy of it are lost.");
            }

            int codePage = file[0x13] | (file[0x14] << 8);
            var container = new DwgContainer
            {
                Version = version,
                MaintenanceVersion = file[0x0B],
                CodePage = codePage >= 0 && codePage < CodePageNames.Length ? CodePageNames[codePage] : "ANSI_1252",
                Measurement = -1,
            };

            Func<string, byte[]> section = name =>
                sections.TryGetValue(name, out Descriptor21 found)
                    ? SalvageSection21(file, pages, found, seed, moved, ref budget, log)
                    : null;

            byte[] header = section("AcDb:Header");
            container.Header =
                header == null
                    ? null
                    : SentinelSection(header, 0, HeaderStart, HeaderEnd, false, log, "header variables", false);
            byte[] classes = section("AcDb:Classes");
            container.Classes =
                classes == null ? null : SentinelSection(classes, 0, ClassesStart, ClassesEnd, false, log, "classes");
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
            container.Preview = section("AcDb:Preview");
            container.SummaryInfo = section("AcDb:SummaryInfo");
            byte[] template = section("AcDb:Template");

            if (template != null)
            {
                container.TakeTemplate(template);
            }

            return container;
        }

        private static byte[] MetaAt(byte[] file, long at)
        {
            if (at < 0 || at > file.LongLength - (3 * 255))
            {
                return null;
            }

            try
            {
                return FileHeader21(file, at);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        // A system page from whichever of the copies it repeats has its check sums right; null where none has.
        private static byte[] AnyCopy21(
            byte[] file,
            long offset,
            long compressed,
            long size,
            long repeat,
            ulong crcCompressed,
            ulong crc,
            ulong seed,
            ref long budget
        )
        {
            if (
                offset < 0
                || offset > file.LongLength
                || compressed <= 0
                || compressed > file.LongLength
                || size <= 0
                || size > budget
                || compressed > size
                || repeat <= 0
                || repeat > MaxRepeat
            )
            {
                return null;
            }

            long aligned = (compressed + 7) & ~7L;
            long blocks = ((aligned * repeat) + 238) / 239;
            long from = PagesStart + offset;

            if (from + (blocks * 255) > file.LongLength || aligned * repeat > (file.LongLength * Expansion) + Allowance)
            {
                return null;
            }

            byte[] all = Deinterleave(file, from, blocks, 239, aligned * repeat);

            for (long k = 0; k < repeat; k++)
            {
                var coded = new byte[compressed];
                Array.Copy(all, k * aligned, coded, 0, compressed);

                if (DwgCrc.Of64(coded, 0, compressed, DwgCrc.Seed1(seed, compressed), true) != crcCompressed)
                {
                    continue;
                }

                byte[] data = coded;

                if (compressed < size)
                {
                    data = new byte[size];

                    try
                    {
                        if (DwgLz21.Decompress(coded, 0, compressed, data) != size)
                        {
                            continue;
                        }
                    }
                    catch (FormatException)
                    {
                        continue;
                    }
                }

                if (DwgCrc.Of64(data, 0, size, DwgCrc.Seed1(seed, size), true) == crc)
                {
                    budget -= size;
                    return data;
                }
            }

            return null;
        }

        private static byte[] SalvageSection21(
            byte[] file,
            Dictionary<long, long[]> pages,
            Descriptor21 section,
            ulong seed,
            long moved,
            ref long budget,
            DwgSalvage log
        )
        {
            if (section.Encrypted == 1)
            {
                throw new NotSupportedException(
                    "The DWG section " + section.Name + " is encrypted; such files are not read."
                );
            }

            long total = Math.Max(0, section.Size);
            long work = 0;
            int pageLimit = PageLimit(section.Name);
            var sound = new List<Page21>();

            foreach (Page21 page in section.Pages)
            {
                if (
                    page.Offset >= 0
                    && page.Size > 0
                    && page.Size <= pageLimit
                    && page.Compressed > 0
                    && page.Compressed <= page.Size
                    && page.Offset <= budget
                )
                {
                    sound.Add(page);
                    total = Math.Max(total, page.Offset + page.Size);
                    work += page.Size;
                }
            }

            if (Math.Max(total, work) > budget || (section.Encoding != 1 && section.Encoding != 4))
            {
                log.Lost("The section " + section.Name + " is broken in the section map.");
                return null;
            }

            budget -= Math.Max(total, work);
            var data = new byte[total];
            int lost = section.Pages.Count - sound.Count;
            int doubtful = 0;
            int mended = 0;

            foreach (Page21 page in sound)
            {
                log.Stop.ThrowIfCancellationRequested();

                if (!pages.TryGetValue(page.Number, out long[] place))
                {
                    lost++;
                    continue;
                }

                byte[] coded = CodedPage(file, place[0], page, section.Encoding, seed, out bool whole)
                    ?? (moved == 0 ? null : CodedPage(file, place[0] + moved, page, section.Encoding, seed, out whole));

                if (!whole && moved != 0)
                {
                    byte[] there = CodedPage(file, place[0] + moved, page, section.Encoding, seed, out bool wholeThere);

                    if (wholeThere)
                    {
                        coded = there;
                        whole = true;
                    }
                }

                if (coded == null)
                {
                    lost++;
                    continue;
                }

                if (!whole)
                {
                    byte[] made = MendedPage(file, place[0], page, section.Encoding, seed)
                        ?? (moved == 0 ? null : MendedPage(file, place[0] + moved, page, section.Encoding, seed));

                    if (made != null)
                    {
                        coded = made;
                        whole = true;
                        mended++;
                    }
                }

                if (page.Compressed < page.Size)
                {
                    var plain = new byte[page.Size];

                    try
                    {
                        DwgLz21.Decompress(coded, 0, coded.LongLength, plain);
                    }
                    catch (FormatException)
                    {
                        // What was unpacked before the fault stays; the objects prove themselves by their own check sums.
                        whole = false;
                    }

                    coded = plain;
                }

                doubtful += whole ? 0 : 1;
                Array.Copy(coded, 0, data, page.Offset, Math.Min(coded.LongLength, total - page.Offset));
            }

            if (mended > 0)
            {
                log.WrongCheckSum(
                    mended.ToString(CultureInfo.InvariantCulture)
                        + " of "
                        + section.Pages.Count.ToString(CultureInfo.InvariantCulture)
                        + (section.Pages.Count == 1 ? " page" : " pages")
                        + " of the section "
                        + section.Name
                        + " had wrong bytes, mended by their parity."
                );
            }

            Tell(section.Name, lost, doubtful, section.Pages.Count, log);
            return data;
        }

        // The compressed bytes of a page at a place with each block of them mended by its parity; null where their CRC is
        // still not that of the section map.
        private static byte[] MendedPage(byte[] file, long offset, Page21 page, long encoding, ulong seed)
        {
            long aligned = (page.Compressed + 7) & ~7L;
            long blocks = (aligned + 250) / 251;
            long stored = encoding == 4 ? blocks * 255 : aligned + (4 * blocks);
            long from = PagesStart + offset;

            if (offset < 0 || from + stored > file.LongLength)
            {
                return null;
            }

            var coded = new byte[page.Compressed];
            var block = new byte[255];

            for (long j = 0; j * 251 < page.Compressed; j++)
            {
                if (encoding == 4)
                {
                    // Interleaved: a byte of each block after the other.
                    for (int i = 0; i < 255; i++)
                    {
                        block[i] = file[from + (i * blocks) + j];
                    }
                }
                else
                {
                    // The data blocks one after another, the last made up with zeros, the parity after them all.
                    Array.Clear(block, 0, block.Length);
                    Array.Copy(file, from + (j * 251), block, 0, Math.Min(251, aligned - (j * 251)));
                    Array.Copy(file, from + aligned + (j * 4), block, 251, 4);
                }

                DwgReedSolomon.Of251.Mend(block);
                Array.Copy(block, 0, coded, j * 251, Math.Min(251, page.Compressed - (j * 251)));
            }

            ulong sum = DwgCrc.Of64(coded, 0, coded.LongLength, DwgCrc.Seed1(seed, coded.LongLength), true);
            return sum == page.Crc ? coded : null;
        }

        // The compressed bytes of a page at a place, and whether their CRC is that of the section map; null where they end
        // past the end of the file.
        private static byte[] CodedPage(
            byte[] file,
            long offset,
            Page21 page,
            long encoding,
            ulong seed,
            out bool whole
        )
        {
            whole = false;
            long aligned = (page.Compressed + 7) & ~7L;
            long blocks = (aligned + 250) / 251;
            long stored = encoding == 4 ? blocks * 255 : aligned + (4 * blocks);
            long from = PagesStart + offset;

            if (offset < 0 || from + stored > file.LongLength)
            {
                return null;
            }

            byte[] coded;

            if (encoding == 4)
            {
                coded = Deinterleave(file, from, blocks, 251, page.Compressed);
            }
            else
            {
                coded = new byte[page.Compressed];
                Array.Copy(file, from, coded, 0, coded.LongLength);
            }

            whole = DwgCrc.Of64(coded, 0, coded.LongLength, DwgCrc.Seed1(seed, coded.LongLength), true) == page.Crc;
            return coded;
        }
    }
}
