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

            // Later moves + saves (warm cache). The best of three counts: a collection or a busy machine in one of them is
            // not the cost of the save.
            byte[] secondSaved = null;
            long secondMilliseconds = long.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                var secondWatch = Stopwatch.StartNew();
                insert.TransformBy(GeoTransform3.Translation(new GeoVector3(100, 50, 0)));
                secondSaved = Saved(db);
                secondWatch.Stop();
                secondMilliseconds = Math.Min(secondMilliseconds, secondWatch.ElapsedMilliseconds);
            }

            _output.WriteLine(
                $"100,000-line block: plainSave={plainWatch.ElapsedMilliseconds} ms, "
                    + $"firstMoveSave={firstWatch.ElapsedMilliseconds} ms (~{(afterFirstBytes - beforeFirstBytes) / (1024.0 * 1024.0):F1} MB delta), "
                    + $"secondMoveSave={secondMilliseconds} ms"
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
                secondMilliseconds < 120,
                $"Second move+save of 100,000-line block took {secondMilliseconds} ms (bound: < 120 ms)."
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

            // Settle garbage from the 100 000-line placing above so a Gen2 GC does not land inside the timed save.
            GC.Collect();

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

        [Fact]
        public void AnInsertWithExtrusionNearPlusZ_GrowsZExtentsExactlyAsToday()
        {
            // Note 1: raw group 210 within 1E-12 of +Z is NOT treated as world by DxfReader's Ocs, so placed shapes
            // have non-zero Z = U.Z * x and must grow $EXTMIN.Z / $EXTMAX.Z instead of being skipped.
            AssertTiltedInsertGrowsZ(1000.0, 5000.0, expectMinZGrows: true);
            AssertTiltedInsertGrowsZ(-1000.0, 5000.0, expectMinZGrows: false);
            AssertTiltedInsertGrowsZ(1E6, 5E6, expectMinZGrows: true);
        }

        private static void AssertTiltedInsertGrowsZ(double lineEndX, double headerExtentX, bool expectMinZGrows)
        {
            DxfDatabase seed = NewDrawingWithExtents(
                new GeoPoint3(-headerExtentX, -10, 0),
                new GeoPoint3(headerExtentX, 5000, 0)
            );
            var block = new DxfBlockTableRecord { Name = "B" };
            seed.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(lineEndX, 0, 0)));
            seed.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            seed.Extmin = new GeoPoint3(-headerExtentX, -10, 0);
            seed.Extmax = new GeoPoint3(headerExtentX, 5000, 0);

            string text = seed.ToText();
            int ent = text.IndexOf("\nENTITIES\n", StringComparison.Ordinal);
            int ins = text.IndexOf("\nINSERT\n", ent, StringComparison.Ordinal);
            int next = text.IndexOf("\n  0\n", ins + 1, StringComparison.Ordinal);
            text = text.Substring(0, next) + "\n210\n1E-13\n220\n0.0\n230\n1.0" + text.Substring(next);

            DxfDatabase db = DxfDatabase.Parse(text);
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(0, 10, 0)));
            byte[] saved = Saved(db);

            DxfDatabase after = Opened(saved);
            GeoAabb3 exact = after.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;

            if (expectMinZGrows)
            {
                Assert.True(exact.Min.Z < 0.0, exact.Min.Z.ToString("R", CultureInfo.InvariantCulture));
                Assert.Equal(Bits(exact.Min.Z), Bits(after.Extmin.Z));
            }
            else
            {
                Assert.True(exact.Max.Z > 0.0, exact.Max.Z.ToString("R", CultureInfo.InvariantCulture));
                Assert.Equal(Bits(exact.Max.Z), Bits(after.Extmax.Z));
            }
        }

        [Fact]
        public void AnArcInABlockWithExtrusionNearZAxis_GrowsZExtentsExactlyAsToday()
        {
            // Note 2: an ARC whose normal is within ~1E-8 of +Z has 1 - n.Z^2 == 0 in double precision, while its plane
            // axes reach r * 1E-9 in Z; GrowNow must not underestimate its Z box and skip growing $EXTMAX.Z.
            DxfDatabase seed = NewDrawingWithExtents(new GeoPoint3(-1000, -1000, -1), new GeoPoint3(1000, 1000, 5E-8));
            var block = new DxfBlockTableRecord { Name = "B" };
            seed.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)));
            seed.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            seed.Extmin = new GeoPoint3(-1000, -1000, -1);
            seed.Extmax = new GeoPoint3(1000, 1000, 5E-8);

            string text = seed.ToText();
            int blocks = text.IndexOf("\nBLOCKS\n", StringComparison.Ordinal);
            int b = text.IndexOf("\nB\n", blocks, StringComparison.Ordinal);
            int endblk = text.IndexOf("\n  0\nENDBLK\n", b, StringComparison.Ordinal);
            string arc =
                "\n  0\nARC\n  5\nAAA\n100\nAcDbEntity\n  8\n0\n100\nAcDbCircle\n 10\n10\n 20\n0\n 30\n0\n 40\n100\n210\n1E-9\n220\n0\n230\n1\n100\nAcDbArc\n 50\n90\n 51\n270";
            text = text.Substring(0, endblk) + arc + text.Substring(endblk);

            DxfDatabase db = DxfDatabase.Parse(text);
            DxfBlockReference insert = db.ModelSpace.OfType<DxfBlockReference>().Single();
            insert.TransformBy(GeoTransform3.Translation(new GeoVector3(5, 5, 0)));
            byte[] saved = Saved(db);

            DxfDatabase after = Opened(saved);
            GeoAabb3 exact = after.ModelSpace.OfType<DxfBlockReference>().Single().GeometricExtents;
            Assert.True(exact.Max.Z > 5E-8, exact.Max.Z.ToString("R", CultureInfo.InvariantCulture));
            Assert.Equal(Bits(exact.Max.Z), Bits(after.Extmax.Z));
        }

        [Fact]
        public void DifferentialCheck_HeaderOneUlpInwards_AlwaysGrowsToExactPlacedExtents()
        {
            // Fixed cases: Notes 1 & 2 (raw group 210), rotated, mirrored, non-uniform, tilted-normal, MINSERT, nested.
            AssertDifferentialBothPaths(
                "note1-insert-near-plus-z",
                BuildNote1Dxf(1000.0),
                new GeoVector3(0, 10, 0),
                new GeoVector3(25, -5, 0)
            );
            AssertDifferentialBothPaths(
                "note2-arc-near-plus-z",
                BuildNote2Dxf(),
                new GeoVector3(5, 5, 0),
                new GeoVector3(-12, 8, 0)
            );
            AssertDifferentialBothPaths(
                "rotated-non-zero-origin",
                BuildMixedInsertDxf(
                    origin: new GeoPoint3(12, -7, 3),
                    rotation: 0.6457718232379019, // 37 deg
                    scale: new GeoVector3(1.0, 1.0, 1.0),
                    normal: GeoVector3.ZAxis,
                    columns: 1,
                    rows: 1,
                    colSpacing: 0.0,
                    rowSpacing: 0.0
                ),
                new GeoVector3(15, -20, 0),
                new GeoVector3(-30, 45, 0)
            );
            AssertDifferentialBothPaths(
                "mirrored",
                BuildMixedInsertDxf(
                    origin: new GeoPoint3(5, 5, 0),
                    rotation: Math.PI / 3.0,
                    scale: new GeoVector3(-2.0, 1.5, -1.0),
                    normal: GeoVector3.ZAxis,
                    columns: 1,
                    rows: 1,
                    colSpacing: 0.0,
                    rowSpacing: 0.0
                ),
                new GeoVector3(20, 10, 0),
                new GeoVector3(-15, -25, 4)
            );
            AssertDifferentialBothPaths(
                "non-uniform-scale",
                BuildMixedInsertDxf(
                    origin: new GeoPoint3(0, 0, 0),
                    rotation: 0.4,
                    scale: new GeoVector3(3.5, 0.4, 2.0),
                    normal: GeoVector3.ZAxis,
                    columns: 1,
                    rows: 1,
                    colSpacing: 0.0,
                    rowSpacing: 0.0
                ),
                new GeoVector3(10, -15, 5),
                new GeoVector3(30, 20, -2)
            );
            AssertDifferentialBothPaths(
                "tilted-normal",
                BuildMixedInsertDxf(
                    origin: new GeoPoint3(3, -4, 2),
                    rotation: 1.1,
                    scale: new GeoVector3(1.5, -2.0, 0.75),
                    normal: new GeoVector3(0.3, -0.5, 0.8).Normalize(),
                    columns: 1,
                    rows: 1,
                    colSpacing: 0.0,
                    rowSpacing: 0.0
                ),
                new GeoVector3(40, -10, 15),
                new GeoVector3(-20, 35, -10)
            );
            AssertDifferentialBothPaths(
                "minsert-tilted",
                BuildMixedInsertDxf(
                    origin: new GeoPoint3(2, 3, -1),
                    rotation: 0.5,
                    scale: new GeoVector3(1.2, 0.8, 1.0),
                    normal: new GeoVector3(-0.2, 0.4, 0.9).Normalize(),
                    columns: 3,
                    rows: 2,
                    colSpacing: 45.0,
                    rowSpacing: -30.0
                ),
                new GeoVector3(25, 15, 0),
                new GeoVector3(-10, 20, 5)
            );
            AssertDifferentialBothPaths(
                "nested-three-levels",
                BuildNestedInsertDxf(),
                new GeoVector3(18, -22, 7),
                new GeoVector3(-40, 15, -3)
            );

            // Deterministic randomized cases covering diverse shapes, rotations, mirrors, scales, normals and MINSERTs.
            var rng = new Random(20261204);

            for (int c = 0; c < 100; c++)
            {
                string dxf = BuildRandomCaseDxf(rng, c);
                var move1 = new GeoVector3(
                    (rng.NextDouble() - 0.5) * 200.0,
                    (rng.NextDouble() - 0.5) * 200.0,
                    rng.Next(3) == 0 ? 0.0 : (rng.NextDouble() - 0.5) * 50.0
                );
                var move2 = new GeoVector3(
                    (rng.NextDouble() - 0.5) * 200.0,
                    (rng.NextDouble() - 0.5) * 200.0,
                    rng.Next(3) == 0 ? 0.0 : (rng.NextDouble() - 0.5) * 50.0
                );
                AssertDifferentialBothPaths("random-" + c.ToString(CultureInfo.InvariantCulture), dxf, move1, move2);
            }
        }

        private static void AssertDifferentialBothPaths(
            string label,
            string dxfText,
            GeoVector3 move1,
            GeoVector3 move2
        )
        {
            // Path 1: block-bounds path (fresh open, one move).
            AssertDifferentialOneUlp(label + "/block-bounds", dxfText, move1, null);

            // Path 2: pure-translation path (place once at move1, then translate by move2).
            AssertDifferentialOneUlp(label + "/translation", dxfText, move1, move2);
        }

        private static void AssertDifferentialOneUlp(string label, string dxfText, GeoVector3 move1, GeoVector3? move2)
        {
            // Oracle: exact placed extents at the final position from an independent copy starting with empty extents.
            DxfDatabase oracle = DxfDatabase.Parse(dxfText);
            DxfBlockReference oracleIns = oracle.ModelSpace.OfType<DxfBlockReference>().Single();

            if (move2.HasValue)
            {
                oracleIns.TransformBy(GeoTransform3.Translation(move1));
            }

            oracle.Extmin = new GeoPoint3(1E20, 1E20, 1E20);
            oracle.Extmax = new GeoPoint3(-1E20, -1E20, -1E20);
            oracleIns.TransformBy(GeoTransform3.Translation(move2 ?? move1));
            DxfDatabase oracleAfter = Opened(Saved(oracle));
            GeoPoint3 targetMin = oracleAfter.Extmin;
            GeoPoint3 targetMax = oracleAfter.Extmax;

            double span = Math.Max(
                targetMax.X - targetMin.X,
                Math.Max(targetMax.Y - targetMin.Y, targetMax.Z - targetMin.Z)
            );
            double margin = Math.Max(1000.0, 2.0 * span);

            for (int axis = 0; axis < 3; axis++)
            {
                for (int side = 0; side < 2; side++)
                {
                    bool isMax = side == 1;
                    DxfDatabase db = DxfDatabase.Parse(dxfText);
                    DxfBlockReference ins = db.ModelSpace.OfType<DxfBlockReference>().Single();

                    if (move2.HasValue)
                    {
                        // Force an initial exact placing so _insertExtents is populated for the pure-translation path.
                        db.Extmin = new GeoPoint3(1E20, 1E20, 1E20);
                        db.Extmax = new GeoPoint3(-1E20, -1E20, -1E20);
                        ins.TransformBy(GeoTransform3.Translation(move1));
                        Saved(db);
                    }

                    // Loosen the five sides not under test by a wide margin so the conservative box fits on them and
                    // only the tested side (moved one ulp inwards) decides whether placing is skipped or performed.
                    double[] min = { targetMin.X - margin, targetMin.Y - margin, targetMin.Z - margin };
                    double[] max = { targetMax.X + margin, targetMax.Y + margin, targetMax.Z + margin };
                    double expected = isMax ? AxisCoord(targetMax, axis) : AxisCoord(targetMin, axis);

                    if (isMax)
                    {
                        max[axis] = BitDecrement(expected);
                    }
                    else
                    {
                        min[axis] = BitIncrement(expected);
                    }

                    db.Extmin = new GeoPoint3(min[0], min[1], min[2]);
                    db.Extmax = new GeoPoint3(max[0], max[1], max[2]);

                    ins.TransformBy(GeoTransform3.Translation(move2 ?? move1));
                    DxfDatabase after = Opened(Saved(db));
                    double actual = isMax ? AxisCoord(after.Extmax, axis) : AxisCoord(after.Extmin, axis);

                    Assert.True(
                        Bits(expected) == Bits(actual),
                        $"{label} axis={axis} {(isMax ? "max" : "min")}: expected {expected:R} ({Bits(expected)}), got {actual:R} ({Bits(actual)})"
                    );
                }
            }
        }

        private static double AxisCoord(GeoPoint3 point, int axis) =>
            axis == 0 ? point.X
            : axis == 1 ? point.Y
            : point.Z;

        private static string BuildNote1Dxf(double lineEndX)
        {
            DxfDatabase seed = NewDrawingWithExtents(new GeoPoint3(-5000, -5000, 0), new GeoPoint3(5000, 5000, 0));
            var block = new DxfBlockTableRecord { Name = "B" };
            seed.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(lineEndX, 0, 0)));
            seed.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            string text = seed.ToText();
            int ent = text.IndexOf("\nENTITIES\n", StringComparison.Ordinal);
            int ins = text.IndexOf("\nINSERT\n", ent, StringComparison.Ordinal);
            int next = text.IndexOf("\n  0\n", ins + 1, StringComparison.Ordinal);
            return text.Substring(0, next) + "\n210\n1E-13\n220\n0.0\n230\n1.0" + text.Substring(next);
        }

        private static string BuildNote2Dxf()
        {
            DxfDatabase seed = NewDrawingWithExtents(new GeoPoint3(-1000, -1000, -1), new GeoPoint3(1000, 1000, 5E-8));
            var block = new DxfBlockTableRecord { Name = "B" };
            seed.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)));
            seed.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            string text = seed.ToText();
            int blocks = text.IndexOf("\nBLOCKS\n", StringComparison.Ordinal);
            int b = text.IndexOf("\nB\n", blocks, StringComparison.Ordinal);
            int endblk = text.IndexOf("\n  0\nENDBLK\n", b, StringComparison.Ordinal);
            const string arc =
                "\n  0\nARC\n  5\nAAA\n100\nAcDbEntity\n  8\n0\n100\nAcDbCircle\n 10\n10\n 20\n0\n 30\n0\n 40\n100\n210\n1E-9\n220\n0\n230\n1\n100\nAcDbArc\n 50\n90\n 51\n270";
            return text.Substring(0, endblk) + arc + text.Substring(endblk);
        }

        private static string BuildMixedInsertDxf(
            GeoPoint3 origin,
            double rotation,
            GeoVector3 scale,
            GeoVector3 normal,
            int columns,
            int rows,
            double colSpacing,
            double rowSpacing
        )
        {
            DxfDatabase seed = NewDrawingWithExtents(
                new GeoPoint3(-1000, -1000, -1000),
                new GeoPoint3(1000, 1000, 1000)
            );
            var block = new DxfBlockTableRecord { Name = "MIX", Origin = origin };
            seed.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(-5, 2, 0), new GeoPoint3(23, -11, 4)));
            block.AppendEntity(new DxfCircle(new GeoPoint3(7, 9, 1), GeoVector3.ZAxis, 8.5));
            block.AppendEntity(new DxfArc(new GeoPoint3(-3, 4, -2), GeoVector3.ZAxis, 11.0, 0.3, 4.1));
            var poly = new DxfPolyline();
            poly.AddVertexAt(0, new GeoPoint2(-8, -6), 0.4, 0.0, 0.0);
            poly.AddVertexAt(1, new GeoPoint2(14, -4), 1.8, 0.0, 0.0);
            poly.AddVertexAt(2, new GeoPoint2(10, 12), 0.0, 0.0, 0.0);
            poly.Closed = true;
            block.AppendEntity(poly);
            block.AppendEntity(
                new DxfEllipse(new GeoPoint3(15, 6, 2), GeoVector3.ZAxis, new GeoVector3(9, 4, 0), 0.45, 0.2, 3.8)
            );
            block.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(-12, 15, 0),
                    Height = 2.0,
                    TextString = "T",
                }
            );
            block.AppendEntity(
                new DxfMText
                {
                    Location = new GeoPoint3(18, -14, 1),
                    TextHeight = 2.0,
                    Contents = "M",
                }
            );
            block.AppendEntity(new DxfDBPoint(new GeoPoint3(4, 21, -3)));

            DxfBlockReference insert =
                columns > 1 || rows > 1
                    ? (DxfBlockReference)
                        new DxfMInsertBlock(
                            new GeoPoint3(10, -5, 2),
                            block,
                            (short)columns,
                            (short)rows,
                            colSpacing,
                            rowSpacing
                        )
                    : new DxfBlockReference(new GeoPoint3(10, -5, 2), block);
            insert.Normal = normal;
            insert.Rotation = rotation;
            insert.ScaleFactors = scale;
            seed.ModelSpace.AppendEntity(insert);
            return seed.ToText();
        }

        private static string BuildNestedInsertDxf()
        {
            DxfDatabase seed = NewDrawingWithExtents(
                new GeoPoint3(-1000, -1000, -1000),
                new GeoPoint3(1000, 1000, 1000)
            );
            var inner = new DxfBlockTableRecord { Name = "INNER", Origin = new GeoPoint3(5, -3, 1) };
            seed.BlockTable.Add(inner);
            inner.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(18, 12, 3)));
            inner.AppendEntity(new DxfArc(new GeoPoint3(6, 4, 0), GeoVector3.ZAxis, 7.0, 0.5, 3.5));

            var mid = new DxfBlockTableRecord { Name = "MID", Origin = new GeoPoint3(-4, 8, 0) };
            seed.BlockTable.Add(mid);
            mid.AppendEntity(
                new DxfMInsertBlock(new GeoPoint3(10, 5, -2), inner, 2, 2, 25.0, 20.0)
                {
                    Normal = new GeoVector3(0.2, 0.3, 0.9327379053088815).Normalize(),
                    Rotation = 0.7,
                    ScaleFactors = new GeoVector3(-1.3, 0.9, 1.1),
                }
            );

            var outer = new DxfBlockTableRecord { Name = "OUTER" };
            seed.BlockTable.Add(outer);
            outer.AppendEntity(
                new DxfBlockReference(new GeoPoint3(-8, 12, 4), mid)
                {
                    Rotation = 1.25,
                    ScaleFactors = new GeoVector3(1.4, 1.4, 1.0),
                }
            );

            seed.ModelSpace.AppendEntity(
                new DxfBlockReference(new GeoPoint3(0, 0, 0), outer)
                {
                    Normal = new GeoVector3(-0.1, 0.25, 0.96).Normalize(),
                    Rotation = 0.35,
                    ScaleFactors = new GeoVector3(1.1, -0.8, 1.2),
                }
            );
            return seed.ToText();
        }

        private static string BuildRandomCaseDxf(Random rng, int index)
        {
            DxfDatabase seed = NewDrawingWithExtents(
                new GeoPoint3(-1000, -1000, -1000),
                new GeoPoint3(1000, 1000, 1000)
            );
            bool flat2D = index % 4 == 0;
            var block = new DxfBlockTableRecord
            {
                Name = "R" + index.ToString(CultureInfo.InvariantCulture),
                Origin = new GeoPoint3(
                    (rng.NextDouble() - 0.5) * 20.0,
                    (rng.NextDouble() - 0.5) * 20.0,
                    flat2D ? 0.0 : (rng.NextDouble() - 0.5) * 10.0
                ),
            };
            seed.BlockTable.Add(block);

            int entityCount = 2 + rng.Next(4);

            for (int e = 0; e < entityCount; e++)
            {
                double x0 = (rng.NextDouble() - 0.5) * 60.0;
                double y0 = (rng.NextDouble() - 0.5) * 60.0;
                double z0 = flat2D ? 0.0 : (rng.NextDouble() - 0.5) * 20.0;
                GeoVector3 entityNormal = flat2D ? GeoVector3.ZAxis : RandomNormal(rng);

                switch (rng.Next(8))
                {
                    case 0:
                        block.AppendEntity(
                            new DxfLine(
                                new GeoPoint3(x0, y0, z0),
                                new GeoPoint3(
                                    x0 + (rng.NextDouble() - 0.5) * 40.0 + 1.0,
                                    y0 + (rng.NextDouble() - 0.5) * 40.0 + 1.0,
                                    flat2D ? 0.0 : z0 + (rng.NextDouble() - 0.5) * 20.0
                                )
                            )
                        );
                        break;
                    case 1:
                        block.AppendEntity(
                            new DxfCircle(new GeoPoint3(x0, y0, z0), entityNormal, 1.0 + rng.NextDouble() * 15.0)
                        );
                        break;
                    case 2:
                        double startAngle = rng.NextDouble() * Math.PI * 2.0;
                        double endAngle = startAngle + 0.2 + rng.NextDouble() * (Math.PI * 1.8);
                        block.AppendEntity(
                            new DxfArc(
                                new GeoPoint3(x0, y0, z0),
                                entityNormal,
                                1.0 + rng.NextDouble() * 15.0,
                                startAngle,
                                endAngle
                            )
                        );
                        break;
                    case 3:
                        var poly = new DxfPolyline { Normal = entityNormal, Closed = rng.Next(2) == 0 };
                        int verts = 3 + rng.Next(3);

                        for (int v = 0; v < verts; v++)
                        {
                            double bulge =
                                rng.Next(2) == 0 ? 0.0 : (rng.NextDouble() - 0.5) * (rng.Next(2) == 0 ? 1.8 : 5.0);
                            poly.AddVertexAt(
                                v,
                                new GeoPoint2(
                                    x0 + (rng.NextDouble() - 0.5) * 30.0,
                                    y0 + (rng.NextDouble() - 0.5) * 30.0
                                ),
                                bulge,
                                0.0,
                                0.0
                            );
                        }

                        block.AppendEntity(poly);
                        break;
                    case 4:
                        block.AppendEntity(
                            new DxfDBText
                            {
                                Position = new GeoPoint3(x0, y0, z0),
                                Normal = entityNormal,
                                Height = 2.0,
                                TextString = "A",
                            }
                        );
                        break;
                    case 5:
                        block.AppendEntity(
                            new DxfMText
                            {
                                Location = new GeoPoint3(x0, y0, z0),
                                TextHeight = 2.0,
                                Contents = "B",
                            }
                        );
                        break;
                    case 6:
                        var axes = new GeoPlane3(new GeoPoint3(x0, y0, z0), entityNormal);
                        axes.GetAxes(out GeoVector3 eu, out GeoVector3 ev);
                        double a = rng.NextDouble() * Math.PI * 2.0;
                        double majorLen = 2.0 + rng.NextDouble() * 15.0;
                        GeoVector3 majorAxis = eu.Multiply(Math.Cos(a) * majorLen)
                            .Add(ev.Multiply(Math.Sin(a) * majorLen));
                        double p0 = rng.Next(2) == 0 ? 0.0 : rng.NextDouble() * Math.PI;
                        double p1 = p0 == 0.0 ? Math.PI * 2.0 : p0 + 0.5 + rng.NextDouble() * Math.PI;
                        block.AppendEntity(
                            new DxfEllipse(
                                new GeoPoint3(x0, y0, z0),
                                entityNormal,
                                majorAxis,
                                0.2 + rng.NextDouble() * 0.75,
                                p0,
                                p1
                            )
                        );
                        break;
                    default:
                        block.AppendEntity(new DxfDBPoint(new GeoPoint3(x0, y0, z0)));
                        break;
                }
            }

            bool isMinsert = rng.Next(4) == 0;
            int cols = isMinsert ? 1 + rng.Next(3) : 1;
            int rows = isMinsert ? 1 + rng.Next(3) : 1;
            double colSp = isMinsert ? (rng.NextDouble() - 0.5) * 40.0 : 0.0;
            double rowSp = isMinsert ? (rng.NextDouble() - 0.5) * 40.0 : 0.0;

            var pos = new GeoPoint3(
                (rng.NextDouble() - 0.5) * 50.0,
                (rng.NextDouble() - 0.5) * 50.0,
                flat2D ? 0.0 : (rng.NextDouble() - 0.5) * 20.0
            );
            DxfBlockReference insert = isMinsert
                ? (DxfBlockReference)new DxfMInsertBlock(pos, block, (short)cols, (short)rows, colSp, rowSp)
                : new DxfBlockReference(pos, block);
            insert.Normal = flat2D ? GeoVector3.ZAxis : RandomNormal(rng);
            insert.Rotation = rng.Next(4) == 0 ? rng.Next(4) * (Math.PI * 0.5) : rng.NextDouble() * Math.PI * 2.0;
            double sx = (rng.Next(2) == 0 ? 1.0 : -1.0) * (0.3 + rng.NextDouble() * 2.5);
            double sy = (rng.Next(2) == 0 ? 1.0 : -1.0) * (0.3 + rng.NextDouble() * 2.5);
            double sz = (rng.Next(2) == 0 ? 1.0 : -1.0) * (0.3 + rng.NextDouble() * 2.5);
            insert.ScaleFactors = new GeoVector3(sx, sy, sz);
            seed.ModelSpace.AppendEntity(insert);
            return seed.ToText();
        }

        private static GeoVector3 RandomNormal(Random rng)
        {
            switch (rng.Next(5))
            {
                case 0:
                    return GeoVector3.ZAxis;
                case 1:
                    return new GeoVector3(0, 0, -1);
                default:
                    double x = rng.NextDouble() * 2.0 - 1.0;
                    double y = rng.NextDouble() * 2.0 - 1.0;
                    double z = rng.NextDouble() * 2.0 - 1.0;
                    var v = new GeoVector3(x, y, z);
                    return v.Length > 1E-3 ? v.Normalize() : GeoVector3.ZAxis;
            }
        }

        private static double BitIncrement(double value)
        {
            if (double.IsNaN(value) || double.IsPositiveInfinity(value))
            {
                return value;
            }

            if (value == 0.0)
            {
                return double.Epsilon;
            }

            long bits = BitConverter.DoubleToInt64Bits(value);
            bits += value > 0.0 ? 1L : -1L;
            return BitConverter.Int64BitsToDouble(bits);
        }

        private static double BitDecrement(double value)
        {
            if (double.IsNaN(value) || double.IsNegativeInfinity(value))
            {
                return value;
            }

            if (value == 0.0)
            {
                return -double.Epsilon;
            }

            long bits = BitConverter.DoubleToInt64Bits(value);
            bits += value > 0.0 ? -1L : 1L;
            return BitConverter.Int64BitsToDouble(bits);
        }
    }
}
