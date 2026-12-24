using System;
using System.Globalization;
using System.IO;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Streaming allocation bounds for <see cref="DxfDatabase.Save(Stream)"/> on large pre-R2018 drawings, both unedited
    /// and edited, so that checking for inline multiline attributes never copies every section record into a list.
    /// </summary>
    public class DxfSaveStreamTests
    {
        private const int EntityCount = 50_000;

        private sealed class CountingSinkStream : Stream
        {
            public long BytesWritten { get; private set; }

            public override bool CanRead => false;

            public override bool CanSeek => false;

            public override bool CanWrite => true;

            public override long Length => BytesWritten;

            public override long Position
            {
                get => BytesWritten;
                set => throw new NotSupportedException();
            }

            public override void Flush() { }

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => BytesWritten += count;
        }

        private static string LargeDrawingText(string version, int count) =>
            DxfSaveLackingFileTests.Whole(LargeDrawingRecords(version, count));

        private static string LargeDrawingRecords(string version, int count)
        {
            var text = new StringBuilder(count * 80);
            text.Append("0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\n")
                .Append(version)
                .Append("\n9\n$HANDSEED\n5\nFFFFFF\n0\nENDSEC\n");
            text.Append(
                "0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLAYER\n70\n1\n0\nLAYER\n2\n0\n70\n0\n62\n7\n6\nCONTINUOUS\n0\nENDTAB\n0\nENDSEC\n"
            );
            text.Append("0\nSECTION\n2\nBLOCKS\n0\nENDSEC\n");
            text.Append("0\nSECTION\n2\nENTITIES\n");

            for (int i = 0; i < count; i++)
            {
                string handle = (0x100 + i).ToString("X", CultureInfo.InvariantCulture);
                double x = (i % 250) * 10.0;
                double y = (i / 250) * 10.0;
                text.Append("0\nLINE\n5\n")
                    .Append(handle)
                    .Append("\n8\n0\n10\n")
                    .Append(x.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n20\n")
                    .Append(y.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n30\n0\n11\n")
                    .Append((x + 5.0).ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n21\n")
                    .Append((y + 5.0).ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n31\n0\n");
            }

            text.Append("0\nENDSEC\n0\nEOF\n");
            return text.ToString();
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1027")]
        public void SavingALargePreR2018DrawingToAStream_AllocatesConstantMemory_UneditedAndEdited(string version)
        {
            // Warm up JIT on a small drawing of the same version so measured allocations exclude first-time static init.
            DxfDatabase small = DxfDatabase.Parse(LargeDrawingText(version, 10));
            small.Save(Stream.Null);
            small.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            small.Save(Stream.Null);

            DxfDatabase db = DxfDatabase.Parse(LargeDrawingText(version, EntityCount));

            // Cold unedited save: scans BLOCKS/ENTITIES without materializing List<Rec>.
            var sink = new CountingSinkStream();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            db.Save(sink);
            long allocatedColdUnedited = GC.GetAllocatedBytesForCurrentThread() - before;
            long writtenUnedited = sink.BytesWritten;

            // Warm unedited save: hits the Completed() cache too.
            sink = new CountingSinkStream();
            GC.Collect();
            before = GC.GetAllocatedBytesForCurrentThread();
            db.Save(sink);
            long allocatedWarmUnedited = GC.GetAllocatedBytesForCurrentThread() - before;

            // Edit once so DxfFile takes its edited-slot path and invalidates Completed().
            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, -10, 0), new GeoPoint3(50, -10, 0)));

            // Cold edited save: scans edited slots without materializing or growing List<Rec>.
            sink = new CountingSinkStream();
            GC.Collect();
            before = GC.GetAllocatedBytesForCurrentThread();
            db.Save(sink);
            long allocatedColdEdited = GC.GetAllocatedBytesForCurrentThread() - before;
            long writtenEdited = sink.BytesWritten;

            // Warm edited save.
            sink = new CountingSinkStream();
            GC.Collect();
            before = GC.GetAllocatedBytesForCurrentThread();
            db.Save(sink);
            long allocatedWarmEdited = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.True(writtenUnedited > 2_000_000L, "expected a multi-megabyte drawing, got " + writtenUnedited);
            Assert.True(writtenEdited > writtenUnedited, "expected edited drawing to be larger");

            // At 50 000 entities, copying ENTITIES into List<Rec> allocates ~1.2 MB unedited and ~3.6 MB edited.
            // Streaming allocates the same for 10 entities as for 200 000: 66 056 bytes at most (2026-12-25), nearly all of it
            // buffers.
            const long limit = 81_920L;
            Assert.True(
                allocatedColdUnedited < limit,
                version + " cold unedited Save allocated " + allocatedColdUnedited + " B for " + writtenUnedited + " B"
            );
            Assert.True(
                allocatedWarmUnedited < limit,
                version + " warm unedited Save allocated " + allocatedWarmUnedited + " B for " + writtenUnedited + " B"
            );
            Assert.True(
                allocatedColdEdited < limit,
                version + " cold edited Save allocated " + allocatedColdEdited + " B for " + writtenEdited + " B"
            );
            Assert.True(
                allocatedWarmEdited < limit,
                version + " warm edited Save allocated " + allocatedWarmEdited + " B for " + writtenEdited + " B"
            );
        }

        [Fact]
        public void AddingAndErasingAMultilineAttributeAfterAnEarlierSave_UpdatesAcadMlattOnSave()
        {
            DxfDatabase db = new DxfDatabase("AC1015");

            // First save caches that no multiline attribute is present.
            byte[] initial = DxfSpeed12Scenarios.Saved(db);
            Assert.DoesNotContain("ACAD_MLATT", Encoding.ASCII.GetString(initial), StringComparison.Ordinal);

            // Adding a multiline ATTDEF after that save invalidates the cache and writes ACAD_MLATT.
            var attdef = new DxfAttributeDefinition(new GeoPoint3(0, 0, 0), "Line 1", "ML_TAG", "Prompt", null)
            {
                IsMTextAttributeDefinition = true,
            };
            db.ModelSpace.AppendEntity(attdef);

            byte[] withMlatt = DxfSpeed12Scenarios.Saved(db);
            Assert.Contains("ACAD_MLATT", Encoding.ASCII.GetString(withMlatt), StringComparison.Ordinal);

            // Toggling IsMTextAttributeDefinition off and back on an existing ATTDEF also updates ACAD_MLATT on save.
            attdef.IsMTextAttributeDefinition = false;
            byte[] afterToggleOff = DxfSpeed12Scenarios.Saved(db);
            Assert.DoesNotContain("ACAD_MLATT", Encoding.ASCII.GetString(afterToggleOff), StringComparison.Ordinal);

            attdef.IsMTextAttributeDefinition = true;
            byte[] afterToggleOn = DxfSpeed12Scenarios.Saved(db);
            Assert.Contains("ACAD_MLATT", Encoding.ASCII.GetString(afterToggleOn), StringComparison.Ordinal);

            // Erasing it again returns to a direct save with no ACAD_MLATT.
            attdef.Erase();
            byte[] afterErase = DxfSpeed12Scenarios.Saved(db);
            Assert.DoesNotContain("ACAD_MLATT", Encoding.ASCII.GetString(afterErase), StringComparison.Ordinal);
        }

        [Fact]
        public void SavingALargeDrawingWithSkippedHandlesToAStream_AllocatesConstantMemory_UneditedAndEdited()
        {
            string BuildLargeWithSkipped(int count)
            {
                string baseText = LargeDrawingRecords("AC1021", count);
                string objects =
                    "0\nSECTION\n2\nOBJECTS\n"
                    + "0\nDICTIONARY\n5\nC\n330\n0\n100\nAcDbDictionary\n281\n1\n3\nSKIPPED_ONE\n350\nE0001\n"
                    + "0\nENDSEC\n";
                return DxfSaveLackingFileTests.Whole(baseText.Replace("0\nEOF\n", objects + "0\nEOF\n"));
            }

            var skipped = new System.Collections.Generic.HashSet<ulong> { 0xE0001UL };

            // Warm up JIT on a small drawing with skipped handles.
            DxfDatabase small = DxfDatabase.Parse(BuildLargeWithSkipped(10));
            small.File.SetSkippedHandles(skipped);
            small.Save(Stream.Null);
            small.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            small.Save(Stream.Null);

            DxfDatabase db = DxfDatabase.Parse(BuildLargeWithSkipped(EntityCount));
            db.File.SetSkippedHandles(skipped);

            var sink = new CountingSinkStream();
            GC.Collect();
            long before = GC.GetAllocatedBytesForCurrentThread();
            db.Save(sink);
            long allocatedUnedited = GC.GetAllocatedBytesForCurrentThread() - before;
            long writtenUnedited = sink.BytesWritten;

            db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, -10, 0), new GeoPoint3(50, -10, 0)));

            sink = new CountingSinkStream();
            GC.Collect();
            before = GC.GetAllocatedBytesForCurrentThread();
            db.Save(sink);
            long allocatedEdited = GC.GetAllocatedBytesForCurrentThread() - before;
            long writtenEdited = sink.BytesWritten;

            Assert.True(writtenUnedited > 2_000_000L, "expected a multi-megabyte drawing, got " + writtenUnedited);
            Assert.True(writtenEdited > writtenUnedited, "expected edited drawing to be larger");

            // Streaming omits skipped entries while writing instead of copying and reparsing the whole file.
            const long limit = 65_536L;
            Assert.True(
                allocatedUnedited < limit,
                "unedited Save with skipped handles allocated " + allocatedUnedited + " B for " + writtenUnedited + " B"
            );
            Assert.True(
                allocatedEdited < limit,
                "edited Save with skipped handles allocated " + allocatedEdited + " B for " + writtenEdited + " B"
            );
        }
    }
}
