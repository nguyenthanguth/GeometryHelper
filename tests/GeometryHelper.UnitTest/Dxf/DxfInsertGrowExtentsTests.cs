using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using Xunit.Abstractions;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Growing <c>$EXTMIN</c>/<c>$EXTMAX</c> (and <c>$PEXTMIN</c>/<c>$PEXTMAX</c>) when an INSERT is edited and saved:
    /// when a conservative bounding box of the INSERT already lies inside the header extents, placing the block is skipped
    /// and the header bytes stay unchanged; when it does not, the INSERT is placed and grown identically to before.
    /// </summary>
    public class DxfInsertGrowExtentsTests
    {
        private static readonly Tolerance Tol = new Tolerance(1E-9, 1E-9, 1E-9);
        private readonly ITestOutputHelper _output;

        public DxfInsertGrowExtentsTests(ITestOutputHelper output)
        {
            _output = output;
        }

        /// <summary>
        /// Builds a drawing with a block holding <paramref name="lineCount"/> lines spanning (0, 0, 0) to (1000, 1000, 0),
        /// an INSERT of that block at (2000, 2000, 0), and a border line from (-5000, -5000, 0) to (10000, 10000, 0) so the
        /// header extents hold (-5000, -5000, 0) to (10000, 10000, 0).
        /// </summary>
        private static byte[] HugeBlockDrawing(int lineCount)
        {
            DxfDatabase seed = DxfDatabase.Parse(new DxfWriter().ToString());
            var big = new DxfBlockTableRecord { Name = "BIG" };
            seed.BlockTable.Add(big);
            seed.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(2000, 2000, 0), big));
            seed.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(-5000, -5000, 0), new GeoPoint3(10000, 10000, 0)));
            seed.Extmin = new GeoPoint3(-5000, -5000, 0);
            seed.Extmax = new GeoPoint3(10000, 10000, 0);
            string template = seed.ToText();

            // Splice the 100 000 LINE records directly before BIG's ENDBLK in the BLOCKS section.
            int blocksSec = template.IndexOf("\nBLOCKS\n", StringComparison.Ordinal);
            Assert.True(blocksSec > 0);
            int blockAt = template.IndexOf("\nBIG\n", blocksSec, StringComparison.Ordinal);
            Assert.True(blockAt > 0);
            int endBlkAt = template.IndexOf("\n  0\nENDBLK\n", blockAt, StringComparison.Ordinal);
            Assert.True(endBlkAt > 0);

            // Read the BLOCK_RECORD handle from BIG's BLOCK record (group 330) so every LINE carries a valid owner.
            string blockHeader = template.Substring(blockAt - 40, endBlkAt - blockAt + 40);
            string owner = GroupValue(blockHeader, "330") ?? "0";
            ulong handle = 0x100000;

            var lines = new StringBuilder(lineCount * 110);

            for (int i = 0; i < lineCount; i++)
            {
                double x0 = (i % 1000);
                double y0 = (i / 1000) * 10.0;
                double x1 = x0 + 1.0;
                double y1 = y0 + 1.0;
                lines
                    .Append("\n  0\nLINE\n  5\n")
                    .Append(handle.ToString("X", CultureInfo.InvariantCulture))
                    .Append("\n330\n")
                    .Append(owner)
                    .Append("\n100\nAcDbEntity\n  8\n0\n100\nAcDbLine\n 10\n")
                    .Append(x0.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n 20\n")
                    .Append(y0.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n 30\n0\n 11\n")
                    .Append(x1.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n 21\n")
                    .Append(y1.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n 31\n0");
                handle++;
            }

            // Bump $HANDSEED past every spliced handle.
            string combined = template.Substring(0, endBlkAt) + lines + template.Substring(endBlkAt);
            DxfDatabase db = DxfDatabase.Parse(combined);
            Assert.Equal(lineCount, db.BlockTable["BIG"].Count());
            db.Extmin = new GeoPoint3(-5000, -5000, 0);
            db.Extmax = new GeoPoint3(10000, 10000, 0);
            return Saved(db);
        }

        private static string GroupValue(string text, string code)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');

            for (int i = 0; i + 1 < lines.Length; i++)
            {
                if (lines[i].Trim() == code)
                {
                    return lines[i + 1].Trim();
                }
            }

            return null;
        }

        /// <summary>Extracts the raw header bytes for a single variable (from its group 9 line to the next group 9 or ENDSEC).</summary>
        private static string HeaderVariableSection(byte[] saved, string variable)
        {
            string text = Encoding.UTF8.GetString(saved);
            string marker = "\n  9\n" + variable + "\n";
            int start = text.IndexOf(marker, StringComparison.Ordinal);

            if (start < 0)
            {
                marker = "\n9\n" + variable + "\n";
                start = text.IndexOf(marker, StringComparison.Ordinal);
            }

            Assert.True(start >= 0, "Header variable " + variable + " not found.");
            int nextVar = text.IndexOf("\n  9\n", start + marker.Length, StringComparison.Ordinal);
            int nextVarCompact = text.IndexOf("\n9\n", start + marker.Length, StringComparison.Ordinal);
            int endSec = text.IndexOf("\n  0\nENDSEC", start + marker.Length, StringComparison.Ordinal);
            int endSecCompact = text.IndexOf("\n0\nENDSEC", start + marker.Length, StringComparison.Ordinal);

            int end = text.Length;
            foreach (int candidate in new[] { nextVar, nextVarCompact, endSec, endSecCompact })
            {
                if (candidate >= 0 && candidate < end)
                {
                    end = candidate;
                }
            }

            return text.Substring(start, end - start);
        }

        private static DxfDatabase NewDrawingWithExtents(GeoPoint3 min, GeoPoint3 max)
        {
            DxfDatabase db = DxfDatabase.Parse(new DxfWriter().ToString());
            db.Extmin = min;
            db.Extmax = max;
            return db;
        }

        [Fact]
        public void MovingAnInsertOfAHundredThousandLineBlock_InsideHeaderExtents_WritesSameExtentsBytesAndRunsUnderBound()
        {
            byte[] initialBytes = HugeBlockDrawing(100_000);
            string initialExtMin = HeaderVariableSection(initialBytes, "$EXTMIN");
            string initialExtMax = HeaderVariableSection(initialBytes, "$EXTMAX");

            DxfDatabase db = Opened(initialBytes);
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            // Settle garbage from prior tests before timing so measurements reflect only this save.
            GC.Collect();

            // Measure a plain save of the unchanged drawing to separate I/O copy cost from GrowNow.
            var plainWatch = Stopwatch.StartNew();
            Saved(db);
            plainWatch.Stop();

            // First move + save (cold block bounds / cold placer, analogous to first MOVE after open).
            long beforeFirstBytes = GC.GetTotalMemory(false);
            var firstWatch = Stopwatch.StartNew();
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(100, 50, 0)));
            byte[] firstSaved = Saved(db);
            firstWatch.Stop();
            long afterFirstBytes = GC.GetTotalMemory(false);

            // Second move + save (warm cache).
            var secondWatch = Stopwatch.StartNew();
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(100, 50, 0)));
            byte[] secondSaved = Saved(db);
            secondWatch.Stop();

            _output.WriteLine(
                $"100,000-line block: plainSave={plainWatch.ElapsedMilliseconds} ms, "
                    + $"firstMoveSave={firstWatch.ElapsedMilliseconds} ms (~{(afterFirstBytes - beforeFirstBytes) / (1024.0 * 1024.0):F1} MB delta), "
                    + $"secondMoveSave={secondWatch.ElapsedMilliseconds} ms"
            );

            // Header extents bytes must be identical to before the move.
            Assert.Equal(initialExtMin, HeaderVariableSection(firstSaved, "$EXTMIN"));
            Assert.Equal(initialExtMax, HeaderVariableSection(firstSaved, "$EXTMAX"));
            Assert.Equal(initialExtMin, HeaderVariableSection(secondSaved, "$EXTMIN"));
            Assert.Equal(initialExtMax, HeaderVariableSection(secondSaved, "$EXTMAX"));

            // Strict timing bounds: both cold first save and warm second save must avoid placing all 100 000 lines.
            Assert.True(
                firstWatch.ElapsedMilliseconds < 250,
                $"First move+save of 100,000-line block took {firstWatch.ElapsedMilliseconds} ms (bound: < 250 ms)."
            );
            Assert.True(
                secondWatch.ElapsedMilliseconds < 120,
                $"Second move+save of 100,000-line block took {secondWatch.ElapsedMilliseconds} ms (bound: < 120 ms)."
            );
        }

        [Fact]
        public void MovingAnInsertOutsideHeaderExtents_GrowsExtentsExactlyAsToday()
        {
            DxfDatabase db = NewDrawingWithExtents(new GeoPoint3(0, 0, 0), new GeoPoint3(500, 500, 0));
            var block = new DxfBlockTableRecord { Name = "PARTS" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(40, 20, 0)));
            block.AppendEntity(new DxfCircle(new GeoPoint3(10, 10, 0), GeoVector3.ZAxis, 15));
            block.AppendEntity(new DxfArc(new GeoPoint3(30, 5, 0), GeoVector3.ZAxis, 12, 0.0, Math.PI));

            var insert = new DxfBlockReference(new GeoPoint3(100, 100, 0), block);
            db.ModelSpace.AppendEntity(insert);
            db = Opened(Saved(db));
            insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            // Move outside $EXTMAX.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(500, 450, 0)));
            byte[] savedOut = Saved(db);

            DxfDatabase reference = Opened(savedOut);
            GeoAabb3 exact = reference.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;
            Assert.Equal(Bits(new GeoPoint3(0, 0, 0)), Bits(reference.Extmin));
            Assert.Equal(Bits(new GeoPoint3(exact.Max.X, exact.Max.Y, 0)), Bits(reference.Extmax));

            // Move outside $EXTMIN.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(-800, -700, 0)));
            byte[] savedLow = Saved(db);

            DxfDatabase lowRef = Opened(savedLow);
            GeoAabb3 lowExact = lowRef.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;
            Assert.Equal(Bits(new GeoPoint3(lowExact.Min.X, lowExact.Min.Y, 0)), Bits(lowRef.Extmin));
            Assert.Equal(Bits(new GeoPoint3(exact.Max.X, exact.Max.Y, 0)), Bits(lowRef.Extmax));

            // Move back strictly inside the already-grown extents: header bytes stay bit-identical.
            string beforeMin = HeaderVariableSection(savedLow, "$EXTMIN");
            string beforeMax = HeaderVariableSection(savedLow, "$EXTMAX");
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(300, 250, 0)));
            byte[] savedBack = Saved(db);

            Assert.Equal(beforeMin, HeaderVariableSection(savedBack, "$EXTMIN"));
            Assert.Equal(beforeMax, HeaderVariableSection(savedBack, "$EXTMAX"));
        }

        [Fact]
        public void ARotatedInsert_NeverWritesLooserExtents_AndTranslatingItInsideHeaderStaysExact()
        {
            // Diagonal line (0,0,0) to (100,100,0): local AABB is 0..100 x 0..100.
            // Rotated +45 degrees around Z, the line becomes vertical: (0,0,0) to (0, 141.421356..., 0),
            // whereas transforming the 8 corners of the local AABB reaches X in [-70.71, +70.71].
            DxfDatabase db = NewDrawingWithExtents(new GeoPoint3(1E20, 1E20, 1E20), new GeoPoint3(-1E20, -1E20, -1E20));
            var diag = new DxfBlockTableRecord { Name = "DIAG" };
            db.BlockTable.Add(diag);
            diag.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 100, 0)));

            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), diag) { Rotation = Math.PI / 4.0 };
            db.ModelSpace.AppendEntity(insert);

            byte[] savedFromEmpty = Saved(db);
            DxfDatabase fromEmpty = Opened(savedFromEmpty);
            GeoAabb3 exactRotated = fromEmpty.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;

            // Extents must match the exact rotated line (X ~ 0), NOT the looser rotated block box (X ~ +/-70.71).
            Assert.Equal(Bits(exactRotated.Min), Bits(fromEmpty.Extmin));
            Assert.Equal(Bits(exactRotated.Max), Bits(fromEmpty.Extmax));
            Assert.True(Math.Abs(fromEmpty.Extmin.X) < 1E-9, fromEmpty.Extmin.ToString());
            Assert.True(Math.Abs(fromEmpty.Extmax.X) < 1E-9, fromEmpty.Extmax.ToString());

            // Now set header extents to (-20, -20, 0)..(20, 200, 0): the tight rotated line fits inside X in [-20, 20],
            // while the transformed local AABB pokes outside to [-70.71, +70.71].
            db.Extmin = new GeoPoint3(-20, -20, 0);
            db.Extmax = new GeoPoint3(20, 200, 0);
            byte[] baseline = Saved(db);
            string baseMin = HeaderVariableSection(baseline, "$EXTMIN");
            string baseMax = HeaderVariableSection(baseline, "$EXTMAX");

            // Pure translations inside [-20, 20] must not grow the header by the looser rotated AABB.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 5, 0)));
            byte[] move1 = Saved(db);
            Assert.Equal(baseMin, HeaderVariableSection(move1, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(move1, "$EXTMAX"));

            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 5, 0)));
            byte[] move2 = Saved(db);
            Assert.Equal(baseMin, HeaderVariableSection(move2, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(move2, "$EXTMAX"));

            // Translating outside X = 20 must grow $EXTMAX.X to the exact rotated line (X = 35), not 35 + 70.71.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(25, 0, 0)));
            byte[] moveOut = Saved(db);
            DxfDatabase afterOut = Opened(moveOut);
            GeoAabb3 outExact = afterOut.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;
            Assert.Equal(Bits(new GeoPoint3(-20, -20, 0)), Bits(afterOut.Extmin));
            Assert.Equal(Bits(new GeoPoint3(outExact.Max.X, 200, 0)), Bits(afterOut.Extmax));
            Assert.True(Math.Abs(afterOut.Extmax.X - 35.0) < 1E-9, afterOut.Extmax.ToString());
        }

        [Fact]
        public void AScaledInsert_UniformNonUniformMirroredAndTinyLineScaledUp_MatchesExactExtents()
        {
            DxfDatabase db = NewDrawingWithExtents(new GeoPoint3(-500, -500, 0), new GeoPoint3(500, 500, 0));
            var shapeBlock = new DxfBlockTableRecord { Name = "SCALED" };
            db.BlockTable.Add(shapeBlock);
            shapeBlock.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(20, 10, 0)));
            shapeBlock.AppendEntity(new DxfCircle(new GeoPoint3(10, 5, 0), GeoVector3.ZAxis, 8));
            shapeBlock.AppendEntity(new DxfArc(new GeoPoint3(0, 0, 0), GeoVector3.ZAxis, 5, 0.0, Math.PI * 0.5));

            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), shapeBlock);
            db.ModelSpace.AppendEntity(insert);
            db = Opened(Saved(db));
            insert = db.ModelSpace.OfType<DxfBlockReference>().Single();
            byte[] baseSaved = Saved(db);
            string baseMin = HeaderVariableSection(baseSaved, "$EXTMIN");
            string baseMax = HeaderVariableSection(baseSaved, "$EXTMAX");

            // Non-uniform scale and mirror that stay inside (-500, -500)..(500, 500).
            insert.ScaleFactors = new GeoVector3(-2.0, 3.0, 1.0);
            byte[] scaledInside = Saved(db);
            Assert.Equal(baseMin, HeaderVariableSection(scaledInside, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(scaledInside, "$EXTMAX"));

            // Scale up so it grows outside (-500, -500)..(500, 500).
            insert.ScaleFactors = new GeoVector3(40.0, 30.0, 1.0);
            byte[] scaledOutside = Saved(db);
            DxfDatabase outDb = Opened(scaledOutside);
            GeoAabb3 exact = outDb.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;
            Assert.Equal(Bits(new GeoPoint3(-500, -500, 0)), Bits(outDb.Extmin));
            Assert.Equal(Bits(new GeoPoint3(exact.Max.X, Math.Max(500.0, exact.Max.Y), 0)), Bits(outDb.Extmax));

            // Tiny line below Tolerance.Default (length 5E-4) at X=100: skipped at scale 1, read when scaled by 100.
            DxfDatabase tinyDb = NewDrawingWithExtents(new GeoPoint3(-100, -100, 0), new GeoPoint3(2000, 2000, 0));
            var tinyBlock = new DxfBlockTableRecord { Name = "TINY" };
            tinyDb.BlockTable.Add(tinyBlock);
            tinyBlock.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            tinyBlock.AppendEntity(new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100.0005, 0, 0)));
            var tinyInsert = new DxfBlockReference(new GeoPoint3(0, 0, 0), tinyBlock);
            tinyDb.ModelSpace.AppendEntity(tinyInsert);
            tinyDb = Opened(Saved(tinyDb));
            tinyInsert = tinyDb.ModelSpace.OfType<DxfBlockReference>().Single();

            tinyInsert.ScaleFactors = new GeoVector3(100.0, 100.0, 1.0);
            byte[] tinySaved = Saved(tinyDb);
            DxfDatabase tinyAfter = Opened(tinySaved);
            Assert.True(tinyAfter.Extmax.IsEqualTo(new GeoPoint3(10000.05, 2000, 0), Tol), tinyAfter.Extmax.ToString());
        }

        [Fact]
        public void NestedBlocks_InsideOutsideAndAfterInnerBlockEdit_MatchExactExtents()
        {
            DxfDatabase db = NewDrawingWithExtents(new GeoPoint3(-500, -500, 0), new GeoPoint3(500, 500, 0));
            var inner = new DxfBlockTableRecord { Name = "INNER", Origin = new GeoPoint3(10, 20, 0) };
            db.BlockTable.Add(inner);
            inner.AppendEntity(new DxfLine(new GeoPoint3(10, 20, 0), new GeoPoint3(40, 50, 0)));

            var outer = new DxfBlockTableRecord { Name = "OUTER" };
            db.BlockTable.Add(outer);
            outer.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            outer.AppendEntity(
                new DxfBlockReference(new GeoPoint3(50, 25, 0), inner)
                {
                    Rotation = Math.PI / 2.0,
                    ScaleFactors = new GeoVector3(2.0, 2.0, 1.0),
                }
            );

            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), outer);
            db.ModelSpace.AppendEntity(insert);
            db = Opened(Saved(db));
            insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            byte[] baseSaved = Saved(db);
            string baseMin = HeaderVariableSection(baseSaved, "$EXTMIN");
            string baseMax = HeaderVariableSection(baseSaved, "$EXTMAX");

            // Move inside header extents: unchanged bytes.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(50, 50, 0)));
            byte[] insideSaved = Saved(db);
            Assert.Equal(baseMin, HeaderVariableSection(insideSaved, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(insideSaved, "$EXTMAX"));

            // Move outside header extents: exact growth.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(600, 0, 0)));
            byte[] outsideSaved = Saved(db);
            DxfDatabase outDb = Opened(outsideSaved);
            GeoAabb3 exact = outDb.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;
            Assert.Equal(Bits(new GeoPoint3(exact.Max.X, 500, 0)), Bits(outDb.Extmax));

            // Edit INNER block to reach far outside, then move OUTER insert slightly: cache must invalidate and grow.
            db.BlockTable["INNER"].AppendEntity(new DxfLine(new GeoPoint3(10, 20, 0), new GeoPoint3(5000, 20, 0)));
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(1, 0, 0)));
            byte[] editedSaved = Saved(db);
            DxfDatabase editedDb = Opened(editedSaved);
            GeoAabb3 editedExact = editedDb.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;
            Assert.Equal(Bits(new GeoPoint3(editedExact.Max.X, editedExact.Max.Y, 0)), Bits(editedDb.Extmax));
        }

        [Fact]
        public void AnInsertWithAttributes_MovedAndAttributeEdited_MatchesExactExtents()
        {
            DxfDatabase db = NewDrawingWithExtents(new GeoPoint3(-200, -200, 0), new GeoPoint3(200, 200, 0));
            var block = new DxfBlockTableRecord { Name = "TAGGED" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(30, 15, 0)));
            block.AppendEntity(new DxfAttributeDefinition(new GeoPoint3(5, 5, 0), "A1", "MARK", "Mark", null));

            var insert = new DxfBlockReference(new GeoPoint3(10, 10, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var attrib = new DxfAttributeReference(new GeoPoint3(15, 15, 0), "B-12", "MARK", null);
            insert.AttributeCollection.AppendAttribute(attrib);
            db = Opened(Saved(db));
            insert = db.ModelSpace.OfType<DxfBlockReference>().Single();
            attrib = insert.AttributeCollection.Single();

            byte[] baseSaved = Saved(db);
            string baseMin = HeaderVariableSection(baseSaved, "$EXTMIN");
            string baseMax = HeaderVariableSection(baseSaved, "$EXTMAX");

            // Move INSERT (with ATTRIB carried) inside header extents.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(20, 30, 0)));
            byte[] movedInside = Saved(db);
            Assert.Equal(baseMin, HeaderVariableSection(movedInside, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(movedInside, "$EXTMAX"));
            Assert.True(
                Opened(movedInside)
                    .ModelSpace.OfType<DxfBlockReference>()
                    .Single()
                    .AttributeCollection.Single()
                    .Position.IsEqualTo(new GeoPoint3(35, 45, 0), Tol)
            );

            // Edit ATTRIB directly (queues GrowLater(parent)): still inside header extents.
            attrib.TextString = "B-99";
            attrib.Position = new GeoPoint3(40, 50, 0);
            byte[] attribEdited = Saved(db);
            Assert.Equal(baseMin, HeaderVariableSection(attribEdited, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(attribEdited, "$EXTMAX"));

            // Move INSERT outside header extents: grows identically to today and carries ATTRIB.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(500, 400, 0)));
            byte[] movedOut = Saved(db);
            DxfDatabase outDb = Opened(movedOut);
            GeoAabb3 exact = outDb.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;
            Assert.Equal(Bits(new GeoPoint3(exact.Max.X, exact.Max.Y, 0)), Bits(outDb.Extmax));
            Assert.Equal(
                "B-99",
                outDb.ModelSpace.OfType<DxfBlockReference>().Single().AttributeCollection.Single().TextString
            );
        }

        [Fact]
        public void AnArrayInsertAndPaperSpaceInsert_InsideAndOutsideExtents_MatchExactExtents()
        {
            DxfDatabase db = NewDrawingWithExtents(new GeoPoint3(-100, -100, 0), new GeoPoint3(500, 500, 0));
            var block = new DxfBlockTableRecord { Name = "CELL" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 10, 0)));

            var minsert = new DxfMInsertBlock(new GeoPoint3(0, 0, 0), block, 3, 2, 50.0, 40.0);
            db.ModelSpace.AppendEntity(minsert);
            db = Opened(Saved(db));
            minsert = db.ModelSpace.OfType<DxfMInsertBlock>().Single();

            byte[] baseSaved = Saved(db);
            string baseMin = HeaderVariableSection(baseSaved, "$EXTMIN");
            string baseMax = HeaderVariableSection(baseSaved, "$EXTMAX");

            // Move MINSERT inside extents: (100, 100) to (210, 150) fits in (-100,-100)..(500,500).
            minsert.Position = new GeoPoint3(100, 100, 0);
            byte[] inside = Saved(db);
            Assert.Equal(baseMin, HeaderVariableSection(inside, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(inside, "$EXTMAX"));

            // Move MINSERT so last cell reaches X = 510 > 500.
            minsert.Position = new GeoPoint3(400, 100, 0);
            byte[] outside = Saved(db);
            DxfDatabase after = Opened(outside);
            Assert.Equal(Bits(new GeoPoint3(510, 500, 0)), Bits(after.Extmax));

            // Paper space INSERT: $PEXTMIN/$PEXTMAX unchanged inside, grows outside, $EXTMIN/$EXTMAX untouched.
            DxfDatabase paperDb = DxfDatabase.Parse(DxfHatchLeaderDrawings.R2018);
            paperDb.Pextmin = new GeoPoint3(0, 0, 0);
            paperDb.Pextmax = new GeoPoint3(300, 300, 0);
            var pBlock = new DxfBlockTableRecord { Name = "TITLE" };
            paperDb.BlockTable.Add(pBlock);
            pBlock.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(20, 10, 0)));
            var pInsert = new DxfBlockReference(new GeoPoint3(10, 10, 0), pBlock);
            paperDb.PaperSpace.AppendEntity(pInsert);
            paperDb = Opened(Saved(paperDb));
            pInsert = paperDb.PaperSpace.OfType<DxfBlockReference>().Single();

            byte[] paperBase = Saved(paperDb);
            string pMin = HeaderVariableSection(paperBase, "$PEXTMIN");
            string pMax = HeaderVariableSection(paperBase, "$PEXTMAX");

            pInsert.Position = new GeoPoint3(100, 100, 0);
            byte[] paperInside = Saved(paperDb);
            Assert.Equal(pMin, HeaderVariableSection(paperInside, "$PEXTMIN"));
            Assert.Equal(pMax, HeaderVariableSection(paperInside, "$PEXTMAX"));

            pInsert.Position = new GeoPoint3(400, 100, 0);
            byte[] paperOutside = Saved(paperDb);
            DxfDatabase paperAfter = Opened(paperOutside);
            Assert.Equal(Bits(new GeoPoint3(420, 300, 0)), Bits(paperAfter.Pextmax));
        }

        [Fact]
        public void TranslatingARotatedHundredThousandLineBlock_WhoseLocalBoxPokesOutside_UsesPreviousExactBoxAndRunsFast()
        {
            // Diagonal lines along y = x from (0, 0) to (1000, 1000): local AABB is 0..1000 x 0..1000.
            // Rotated +45 deg around Z, placed geometry is vertical along X = 0 (Y in 0..1414.21), while the transformed
            // local AABB reaches X in [-707.1, +707.1], poking outside header X in [-50, 50].
            DxfDatabase seed = DxfDatabase.Parse(new DxfWriter().ToString());
            var diag = new DxfBlockTableRecord { Name = "BIGDIAG" };
            seed.BlockTable.Add(diag);
            seed.ModelSpace.AppendEntity(
                new DxfBlockReference(new GeoPoint3(0, 0, 0), diag) { Rotation = Math.PI / 4.0 }
            );
            seed.Extmin = new GeoPoint3(-50, -50, 0);
            seed.Extmax = new GeoPoint3(50, 1600, 0);
            string template = seed.ToText();

            int blocksSec = template.IndexOf("\nBLOCKS\n", StringComparison.Ordinal);
            int blockAt = template.IndexOf("\nBIGDIAG\n", blocksSec, StringComparison.Ordinal);
            int endBlkAt = template.IndexOf("\n  0\nENDBLK\n", blockAt, StringComparison.Ordinal);
            string owner = GroupValue(template.Substring(blockAt - 40, endBlkAt - blockAt + 40), "330") ?? "0";
            ulong handle = 0x200000;
            var lines = new StringBuilder(100_000 * 110);

            for (int i = 0; i < 100_000; i++)
            {
                double t0 = (i % 999);
                double t1 = t0 + 1.0;
                lines
                    .Append("\n  0\nLINE\n  5\n")
                    .Append(handle.ToString("X", CultureInfo.InvariantCulture))
                    .Append("\n330\n")
                    .Append(owner)
                    .Append("\n100\nAcDbEntity\n  8\n0\n100\nAcDbLine\n 10\n")
                    .Append(t0.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n 20\n")
                    .Append(t0.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n 30\n0\n 11\n")
                    .Append(t1.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n 21\n")
                    .Append(t1.ToString("R", CultureInfo.InvariantCulture))
                    .Append("\n 31\n0");
                handle++;
            }

            DxfDatabase db = DxfDatabase.Parse(template.Substring(0, endBlkAt) + lines + template.Substring(endBlkAt));
            db.Extmin = new GeoPoint3(-50, -50, 0);
            db.Extmax = new GeoPoint3(50, 1600, 0);
            byte[] initial = Saved(db);
            string baseMin = HeaderVariableSection(initial, "$EXTMIN");
            string baseMax = HeaderVariableSection(initial, "$EXTMAX");

            db = Opened(initial);
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            // First move: rotated local AABB pokes outside [-50, 50], so GrowNow places once and caches exact box.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 5, 0)));
            byte[] afterFirst = Saved(db);
            Assert.Equal(baseMin, HeaderVariableSection(afterFirst, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(afterFirst, "$EXTMAX"));

            // Second pure translation: previous exact box + (5, 5, 0) lies inside [-50, 50], so placing is skipped.
            var secondWatch = Stopwatch.StartNew();
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 5, 0)));
            byte[] afterSecond = Saved(db);
            secondWatch.Stop();

            _output.WriteLine(
                $"Rotated 100,000-line block pure-translation save: {secondWatch.ElapsedMilliseconds} ms"
            );
            Assert.Equal(baseMin, HeaderVariableSection(afterSecond, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(afterSecond, "$EXTMAX"));
            Assert.True(
                secondWatch.ElapsedMilliseconds < 80,
                $"Pure-translation save of rotated 100,000-line block took {secondWatch.ElapsedMilliseconds} ms (bound: < 80 ms)."
            );
        }

        [Fact]
        public void DiverseEntityTypesInBlock_InsideAndOutsideExtents_MatchExactExtents()
        {
            DxfDatabase db = NewDrawingWithExtents(new GeoPoint3(-500, -500, -50), new GeoPoint3(500, 500, 50));
            var mix = new DxfBlockTableRecord { Name = "MIX" };
            db.BlockTable.Add(mix);
            mix.AppendEntity(new DxfDBPoint(new GeoPoint3(1, 2, 3)));
            mix.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(20, 10, 0)));
            mix.AppendEntity(new DxfCircle(new GeoPoint3(15, 15, 0), GeoVector3.ZAxis, 10));
            mix.AppendEntity(new DxfArc(new GeoPoint3(25, 0, 0), GeoVector3.ZAxis, 8, 0.0, Math.PI * 1.5));

            var poly = new DxfPolyline();
            poly.AddVertexAt(0, new GeoPoint2(0, 0), 0.5, 0.0, 0.0);
            poly.AddVertexAt(1, new GeoPoint2(20, 0), 2.0, 0.0, 0.0);
            poly.AddVertexAt(2, new GeoPoint2(20, 20), 0.0, 0.0, 0.0);
            poly.Closed = true;
            mix.AppendEntity(poly);

            mix.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(5, 30, 0),
                    Height = 2.5,
                    TextString = "HI",
                }
            );
            mix.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(-10, 25, 0),
                    TextHeight = 2.5,
                    Contents = "M",
                }
            );
            mix.AppendEntity(
                new DxfSolid(
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(5, 0, 0),
                    new GeoPoint3(0, 5, 0),
                    new GeoPoint3(5, 5, 0)
                )
            );
            mix.AppendEntity(
                new DxfFace(
                    new GeoPoint3(0, 0, 0),
                    new GeoPoint3(10, 0, 0),
                    new GeoPoint3(10, 10, 5),
                    new GeoPoint3(0, 10, 5),
                    true,
                    true,
                    true,
                    true
                )
            );
            mix.AppendEntity(
                new DxfEllipse(
                    new GeoPoint3(30, 30, 0),
                    GeoVector3.ZAxis,
                    new GeoVector3(12, 0, 0),
                    0.5,
                    0.0,
                    Math.PI * 2.0
                )
            );
            mix.AppendEntity(
                new DxfSpline(
                    2,
                    false,
                    false,
                    false,
                    new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 25, 0), new GeoPoint3(35, 10, 0) },
                    new[] { 0.0, 0.0, 0.0, 1.0, 1.0, 1.0 },
                    null,
                    1E-10,
                    1E-10
                )
            );

            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), mix);
            db.ModelSpace.AppendEntity(insert);
            db = Opened(Saved(db));
            insert = db.ModelSpace.OfType<DxfBlockReference>().Single();

            byte[] baseSaved = Saved(db);
            string baseMin = HeaderVariableSection(baseSaved, "$EXTMIN");
            string baseMax = HeaderVariableSection(baseSaved, "$EXTMAX");

            // Inside extents: unchanged bytes.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(50, 50, 0)));
            byte[] inside = Saved(db);
            Assert.Equal(baseMin, HeaderVariableSection(inside, "$EXTMIN"));
            Assert.Equal(baseMax, HeaderVariableSection(inside, "$EXTMAX"));

            // Outside extents: exact growth matches GeometricExtents.
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(600, 550, 0)));
            byte[] outside = Saved(db);
            DxfDatabase outDb = Opened(outside);
            GeoAabb3 exact = outDb.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;
            Assert.Equal(Bits(new GeoPoint3(-500, -500, -50)), Bits(outDb.Extmin));
            Assert.Equal(Bits(new GeoPoint3(exact.Max.X, exact.Max.Y, 50)), Bits(outDb.Extmax));
        }
    }
}
