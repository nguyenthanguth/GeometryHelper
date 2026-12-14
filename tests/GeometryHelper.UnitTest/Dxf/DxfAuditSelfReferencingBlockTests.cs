using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A block that inserts itself, directly or through other blocks, as a damaged file can hold one (ghm7). AutoCAD 2021 opens
    /// such a file and tells of it in AUDIT, "Blocks are self referencing", walking each block in the order of the table along
    /// its INSERTs: with No it lists the path from each block that reaches a loop, and stops there; with Yes it replaces the INSERT
    /// that closes the loop by a text <c>Circular block ref "A"</c> at the origin (handle, layer and look kept) and goes on,
    /// each loop one error. The cases here were measured in AutoCAD 2021's accoreconsole.
    /// </summary>
    public class DxfAuditSelfReferencingBlockTests
    {
        private static string Line(int y) =>
            "0\nLINE\n5\nL" + y + "\n8\n0\n10\n0.0\n20\n" + y + ".0\n11\n10.0\n21\n" + y + ".0\n";

        // An INSERT of a block named, with the handle given, on layer WALLS in red where asked.
        private static string Insert(string block, string handle, bool styled = false) =>
            "0\nINSERT\n5\n"
            + handle
            + "\n8\n"
            + (styled ? "WALLS" : "0")
            + "\n"
            + (styled ? "62\n1\n6\nDASHED\n48\n3.0\n370\n50\n" : string.Empty)
            + "2\n"
            + block
            + "\n10\n20.0\n20\n5.0\n30\n3.0\n";

        private static string Block(string name, params string[] entities) =>
            "0\nBLOCK\n5\nB"
            + name.TrimStart('*')
            + "\n8\n0\n2\n"
            + name
            + "\n70\n"
            + (name.StartsWith("*", StringComparison.Ordinal) ? "1" : "0")
            + "\n10\n0.0\n20\n0.0\n30\n0.0\n3\n"
            + name
            + "\n1\n\n"
            + string.Concat(entities)
            + "0\nENDBLK\n5\nE"
            + name.TrimStart('*')
            + "\n8\n0\n";

        // A drawing of R2000 with the blocks given and one INSERT of the first in model space.
        private static DxfDatabase Drawing(params string[] blocks)
        {
            string model = Insert("A", "FF1");
            string text =
                "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\nAC1015\n9\n$HANDSEED\n5\nFFFF\n0\nENDSEC\n"
                + "0\nSECTION\n2\nTABLES\n"
                + "0\nTABLE\n2\nLAYER\n5\n2\n70\n2\n"
                + "0\nLAYER\n5\n10\n2\n0\n70\n0\n62\n7\n6\nContinuous\n"
                + "0\nLAYER\n5\n11\n2\nWALLS\n70\n0\n62\n7\n6\nContinuous\n"
                + "0\nENDTAB\n"
                + "0\nTABLE\n2\nLTYPE\n5\n3\n70\n2\n"
                + "0\nLTYPE\n5\n12\n2\nContinuous\n70\n0\n3\nSolid line\n72\n65\n73\n0\n40\n0.0\n"
                + "0\nLTYPE\n5\n13\n2\nDASHED\n70\n0\n3\nDashed\n72\n65\n73\n2\n40\n15.0\n49\n10.0\n49\n-5.0\n"
                + "0\nENDTAB\n"
                + "0\nENDSEC\n"
                + "0\nSECTION\n2\nBLOCKS\n"
                + string.Concat(blocks)
                + "0\nENDSEC\n"
                + "0\nSECTION\n2\nENTITIES\n"
                + model
                + "0\nENDSEC\n0\nEOF\n";
            return DxfDatabase.Parse(text);
        }

        private static List<DxfBlockReference> InsertsIn(DxfDatabase db, string block) =>
            db.BlockTable[block].OfType<DxfBlockReference>().ToList();

        private static List<DxfDBText> TextsIn(DxfDatabase db, string block) =>
            db.BlockTable[block].OfType<DxfDBText>().ToList();

        private static List<DxfRepair> Loops(DxfRepairReport report) =>
            report.Repairs.Where(r => r.Kind == DxfRepairKind.SelfReferencingBlock).ToList();

        private static string PathOf(DxfRepair repair) => string.Join(">", repair.BlockPath);

        // ----- A block that inserts itself ----------------------------------------------------------------------------

        [Fact]
        public void ABlockThatInsertsItself_IsReportedNotFixed_WhereTheAuditDoesNotFix()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("A", "A1")));

            DxfRepairReport report = db.Audit(false);

            DxfRepair loop = Assert.Single(Loops(report));
            Assert.Equal("A>A", PathOf(loop));
            Assert.False(loop.IsFixed);
            Assert.True(loop.IsFixable);
            Assert.Equal(DxfRepairAction.Reported, loop.Action);
            Assert.Equal("A1", loop.Handle);
            Assert.Equal("INSERT", loop.ObjectType);
            Assert.Equal(1, report.CountOf(DxfRepairKind.SelfReferencingBlock));
            Assert.Single(InsertsIn(db, "A"));
            Assert.Empty(TextsIn(db, "A"));
        }

        [Fact]
        public void ABlockThatInsertsItself_HasTheInsertReplacedByAText_WhereTheAuditFixes()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("A", "A1", true)));

            DxfRepairReport report = db.Audit(true);

            DxfRepair loop = Assert.Single(Loops(report));
            Assert.Equal("A>A", PathOf(loop));
            Assert.True(loop.IsFixed);
            Assert.Equal(DxfRepairAction.Fixed, loop.Action);
            Assert.Empty(InsertsIn(db, "A"));
            DxfDBText text = Assert.Single(TextsIn(db, "A"));
            Assert.Equal("Circular block ref \"A\"", text.TextString);
            Assert.Equal("A1", text.Handle);
            Assert.Equal("WALLS", text.Layer);
            Assert.Equal(1, text.ColorIndex);
            Assert.Equal("DASHED", text.Linetype);
            Assert.Equal(3.0, text.LinetypeScale, 6);
            Assert.Equal(DxfLineWeight.LineWeight050, text.LineWeight);
            Assert.Equal(0.0, text.Position.X, 6);
            Assert.Equal(0.0, text.Position.Y, 6);
            Assert.Equal(0.0, text.Position.Z, 6);
            Assert.Equal(2.5, text.Height, 6);
        }

        [Fact]
        public void ABlockThatInsertsItself_LeavesItsLineAndTheInsertOfModelSpace_WhereTheAuditFixes()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("A", "A1")));

            db.Audit(true);

            Assert.Single(db.BlockTable["A"].OfType<DxfLine>());
            DxfBlockReference placed = Assert.Single(db.ModelSpace.OfType<DxfBlockReference>());
            Assert.Equal("A", placed.Name);
            Assert.Equal("FF1", placed.Handle);
        }

        [Fact]
        public void ABlockThatInsertsItself_IsAuditedAgainToNoError_AfterTheAuditFixed()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("A", "A1")));
            db.Audit(true);

            DxfRepairReport again = db.Audit(false);

            Assert.Equal(0, again.CountOf(DxfRepairKind.SelfReferencingBlock));
        }

        [Fact]
        public void ABlockThatInsertsItself_StaysFixed_WhenTheDrawingIsSavedAndOpenedAgain()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("A", "A1")));
            db.Audit(true);

            using (var stream = new MemoryStream())
            {
                db.Save(stream);
                DxfDatabase again = DxfDatabase.Parse(Encoding.UTF8.GetString(stream.ToArray()));

                Assert.Empty(InsertsIn(again, "A"));
                Assert.Equal("Circular block ref \"A\"", Assert.Single(TextsIn(again, "A")).TextString);
                Assert.Equal(0, again.Audit(false).CountOf(DxfRepairKind.SelfReferencingBlock));
            }
        }

        [Fact]
        public void ABlockThatInsertsItselfTwice_GivesOneFindingNotFixed_AndTwoFixed()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("A", "A1"), Insert("A", "A2")));

            Assert.Single(Loops(db.Audit(false)));

            List<DxfRepair> fixedLoops = Loops(db.Audit(true));

            Assert.Equal(2, fixedLoops.Count);
            Assert.Equal(new[] { "A1", "A2" }, fixedLoops.Select(l => l.Handle).ToArray());
            Assert.Empty(InsertsIn(db, "A"));
            Assert.Equal(2, TextsIn(db, "A").Count);
        }

        [Fact]
        public void ABlockThatInsertsItselfByAnotherCase_IsFound()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("a", "A1")));

            DxfRepair loop = Assert.Single(Loops(db.Audit(true)));

            Assert.Equal("A>A", PathOf(loop));
            Assert.Equal("Circular block ref \"A\"", Assert.Single(TextsIn(db, "A")).TextString);
        }

        [Fact]
        public void AnInsertOfABlockTheDrawingDoesNotDefine_IsNoLoop()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("NOWHERE", "A1")));

            DxfRepairReport report = db.Audit(true);

            Assert.Equal(0, report.CountOf(DxfRepairKind.SelfReferencingBlock));
            Assert.Equal(1, report.CountOf(DxfRepairKind.MissingBlock));
            Assert.Single(InsertsIn(db, "A"));
        }

        [Fact]
        public void ABlockThatInsertsItself_WithNoInsertOfItIn_IsFoundToo()
        {
            DxfDatabase db = Drawing(Block("A", Line(0)), Block("U", Line(0), Insert("U", "U1")));

            DxfRepair loop = Assert.Single(Loops(db.Audit(false)));

            Assert.Equal("U>U", PathOf(loop));
        }

        // ----- A loop of blocks ---------------------------------------------------------------------------------------

        [Fact]
        public void TwoBlocksThatInsertEachOther_AreListedFromEachBlock_WhereTheAuditDoesNotFix()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("B", "A1")), Block("B", Line(0), Insert("A", "B1")));

            List<DxfRepair> loops = Loops(db.Audit(false));

            Assert.Equal(new[] { "A>B>A", "B>A>B" }, loops.Select(PathOf).ToArray());
            Assert.Equal(new[] { "B1", "A1" }, loops.Select(l => l.Handle).ToArray());
            Assert.All(loops, l => Assert.False(l.IsFixed));
            Assert.Single(InsertsIn(db, "A"));
            Assert.Single(InsertsIn(db, "B"));
        }

        [Fact]
        public void TwoBlocksThatInsertEachOther_HaveOneInsertReplaced_WhereTheAuditFixes()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("B", "A1")), Block("B", Line(0), Insert("A", "B1")));

            DxfRepair loop = Assert.Single(Loops(db.Audit(true)));

            Assert.Equal("A>B>A", PathOf(loop));
            Assert.Equal("B1", loop.Handle);
            Assert.Single(InsertsIn(db, "A"));
            Assert.Empty(InsertsIn(db, "B"));
            DxfDBText text = Assert.Single(TextsIn(db, "B"));
            Assert.Equal("Circular block ref \"A\"", text.TextString);
            Assert.Equal("B1", text.Handle);
            Assert.Equal(0, db.Audit(false).CountOf(DxfRepairKind.SelfReferencingBlock));
        }

        [Fact]
        public void ThreeBlocksInALoop_AreListedFromEachBlock_AndHaveTheLastInsertReplaced_WhereTheAuditFixes()
        {
            string[] blocks =
            {
                Block("A", Line(0), Insert("B", "A1")),
                Block("B", Line(0), Insert("C", "B1")),
                Block("C", Line(0), Insert("A", "C1")),
            };

            Assert.Equal(
                new[] { "A>B>C>A", "B>C>A>B", "C>A>B>C" },
                Loops(Drawing(blocks).Audit(false)).Select(PathOf).ToArray()
            );

            DxfDatabase db = Drawing(blocks);
            DxfRepair loop = Assert.Single(Loops(db.Audit(true)));

            Assert.Equal("A>B>C>A", PathOf(loop));
            Assert.Equal("C1", loop.Handle);
            Assert.Single(InsertsIn(db, "A"));
            Assert.Single(InsertsIn(db, "B"));
            Assert.Empty(InsertsIn(db, "C"));
            Assert.Equal("Circular block ref \"A\"", Assert.Single(TextsIn(db, "C")).TextString);
        }

        [Fact]
        public void ABlockThatOnlyReachesALoop_IsListedWhereTheAuditDoesNotFix_AndNotWhereItFixes()
        {
            string[] blocks = { Block("A", Line(0), Insert("A", "A1")), Block("D", Line(0), Insert("A", "D1")) };

            List<DxfRepair> notFixed = Loops(Drawing(blocks).Audit(false));

            Assert.Equal(new[] { "A>A", "D>A>A" }, notFixed.Select(PathOf).ToArray());

            DxfDatabase db = Drawing(blocks);
            DxfRepair fixedLoop = Assert.Single(Loops(db.Audit(true)));

            Assert.Equal("A>A", PathOf(fixedLoop));
            Assert.Single(InsertsIn(db, "D"));
        }

        [Fact]
        public void ABlockWithTwoLoopsThroughIt_ListsTheFirstWhereTheAuditDoesNotFix_AndFixesBoth()
        {
            string[] blocks =
            {
                Block("A", Line(0), Insert("B", "A1"), Insert("C", "A2")),
                Block("B", Line(0), Insert("A", "B1")),
                Block("C", Line(0), Insert("A", "C1")),
            };

            Assert.Equal(
                new[] { "A>B>A", "B>A>B", "C>A>B>A" },
                Loops(Drawing(blocks).Audit(false)).Select(PathOf).ToArray()
            );

            DxfDatabase db = Drawing(blocks);
            List<DxfRepair> fixedLoops = Loops(db.Audit(true));

            Assert.Equal(new[] { "A>B>A", "A>C>A" }, fixedLoops.Select(PathOf).ToArray());
            Assert.Equal(new[] { "B1", "C1" }, fixedLoops.Select(l => l.Handle).ToArray());
            Assert.Equal(2, InsertsIn(db, "A").Count);
        }

        [Fact]
        public void ABlockThatInsertsAnotherTwiceWhichInsertsItBack_IsFoundOnce_WhereTheAuditFixes()
        {
            DxfDatabase db = Drawing(
                Block("A", Line(0), Insert("B", "A1"), Insert("B", "A2")),
                Block("B", Line(0), Insert("A", "B1"))
            );

            List<DxfRepair> loops = Loops(db.Audit(true));

            Assert.Equal(new[] { "A>B>A" }, loops.Select(PathOf).ToArray());
            Assert.Equal(2, InsertsIn(db, "A").Count);
        }

        [Fact]
        public void BlocksThatInsertOneAnotherWithoutALoop_AreLeftAlone()
        {
            string[] blocks =
            {
                Block("A", Line(0), Insert("B", "A1"), Insert("C", "A2")),
                Block("B", Line(0), Insert("C", "B1")),
                Block("C", Line(0)),
            };
            DxfDatabase db = Drawing(blocks);
            string before = db.ToText();

            DxfRepairReport report = db.Audit(true);

            Assert.Equal(0, report.CountOf(DxfRepairKind.SelfReferencingBlock));
            Assert.Equal(2, InsertsIn(db, "A").Count);
            Assert.Single(InsertsIn(db, "B"));
            Assert.Empty(TextsIn(db, "A"));
            Assert.Equal(before, db.ToText());
        }

        // ----- Anonymous blocks, attributes, arrays ------------------------------------------------------------------

        [Fact]
        public void AnAnonymousBlockThatInsertsItself_IsNamedAsItIsAndSaidWithoutItsNumber()
        {
            DxfDatabase db = Drawing(Block("A", Line(0)), Block("*U12", Line(0), Insert("*U12", "U1")));

            DxfRepair loop = Assert.Single(Loops(db.Audit(true)));

            Assert.Equal("*U12>*U12", PathOf(loop));
            DxfBlockTableRecord anonymous = db.BlockTable["*U12"];
            Assert.Equal("Circular block ref \"*U\"", Assert.Single(anonymous.OfType<DxfDBText>()).TextString);
        }

        [Fact]
        public void ABlockThatInsertsItselfThroughAnAnonymousBlock_ListsBothByTheirNames()
        {
            DxfDatabase db = Drawing(
                Block("A", Line(0), Insert("*U3", "A1")),
                Block("*U3", Line(0), Insert("A", "U1"))
            );

            DxfRepair loop = Assert.Single(Loops(db.Audit(true)));

            Assert.Equal("A>*U3>A", PathOf(loop));
            Assert.Equal(
                "Circular block ref \"A\"",
                Assert.Single(db.BlockTable["*U3"].OfType<DxfDBText>()).TextString
            );
        }

        [Fact]
        public void ABlockNamedWithDigits_IsSaidWithThem()
        {
            DxfDatabase db = Drawing(Block("A", Line(0)), Block("BLK12", Line(0), Insert("BLK12", "U1")));

            db.Audit(true);

            Assert.Equal("Circular block ref \"BLK12\"", Assert.Single(TextsIn(db, "BLK12")).TextString);
        }

        [Fact]
        public void AnInsertWithAttributes_IsReplacedWithItsAttributesAndEnd_WhereTheAuditFixes()
        {
            string withAttributes =
                "0\nINSERT\n5\nA1\n8\n0\n66\n1\n2\nA\n10\n20.0\n20\n5.0\n30\n0.0\n"
                + "0\nATTRIB\n5\nA2\n8\n0\n10\n1.0\n20\n1.0\n30\n0.0\n40\n2.5\n1\nvalue\n2\nTAG1\n70\n0\n"
                + "0\nSEQEND\n5\nA3\n8\n0\n";
            DxfDatabase db = Drawing(Block("A", Line(0), withAttributes));

            DxfRepair loop = Assert.Single(Loops(db.Audit(true)));

            Assert.Equal("A1", loop.Handle);
            Assert.Empty(InsertsIn(db, "A"));
            Assert.Empty(db.BlockTable["A"].OfType<DxfAttributeReference>());
            Assert.Equal(2, db.BlockTable["A"].Count());
            Assert.Equal("Circular block ref \"A\"", Assert.Single(TextsIn(db, "A")).TextString);
            Assert.Equal(0, db.Audit(false).CountOf(DxfRepairKind.SelfReferencingBlock));
        }

        [Fact]
        public void AnArrayOfInserts_ThatInsertsItsOwnBlock_IsReplacedByOneText_WhereTheAuditFixes()
        {
            string array =
                "0\nINSERT\n5\nA1\n8\n0\n2\nA\n10\n20.0\n20\n5.0\n30\n0.0\n70\n3\n71\n2\n44\n15.0\n45\n15.0\n";
            DxfDatabase db = Drawing(Block("A", Line(0), array));

            DxfRepair loop = Assert.Single(Loops(db.Audit(true)));

            Assert.Equal("A>A", PathOf(loop));
            Assert.Empty(db.BlockTable["A"].OfType<DxfBlockReference>());
            Assert.Equal("Circular block ref \"A\"", Assert.Single(TextsIn(db, "A")).TextString);
        }

        // ----- The report and RECOVER ---------------------------------------------------------------------------------

        [Fact]
        public void TheReport_CountsEachLoopAsOneError_AndSaysWhatItDid()
        {
            DxfDatabase db = Drawing(Block("A", Line(0), Insert("B", "A1")), Block("B", Line(0), Insert("A", "B1")));

            DxfRepairReport notFixed = db.Audit(false);
            DxfRepairReport fixedAll = db.Audit(true);

            Assert.Equal(2, notFixed.CountOf(DxfRepairKind.SelfReferencingBlock));
            Assert.Equal(0, notFixed.FixedCount);
            Assert.Equal(1, fixedAll.CountOf(DxfRepairKind.SelfReferencingBlock));
            Assert.Equal(1, fixedAll.FixedCount);
            Assert.Equal(0, fixedAll.ErasedCount);
            DxfRepair loop = Loops(fixedAll).Single();
            Assert.Contains("Blocks are self referencing", loop.Message, StringComparison.Ordinal);
            Assert.Contains("the block A inserts the block B", loop.Message, StringComparison.Ordinal);
            Assert.Contains("the block B inserts the block A", loop.Message, StringComparison.Ordinal);
            Assert.Contains("replaced by the text", loop.Message, StringComparison.Ordinal);
        }

        [Fact]
        public void Recover_FixesABlockThatInsertsItself_AsItsAuditFixes()
        {
            DxfDatabase source = Drawing(Block("A", Line(0), Insert("A", "A1")));
            DxfDatabase recovered;
            DxfRepairReport report;

            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(source.ToText())))
            {
                recovered = DxfDatabase.Recover(stream, out report);
            }

            DxfRepair loop = Assert.Single(Loops(report));
            Assert.True(loop.IsFixed);
            Assert.Empty(InsertsIn(recovered, "A"));
            Assert.Equal("Circular block ref \"A\"", Assert.Single(TextsIn(recovered, "A")).TextString);
        }

        [Fact]
        public void ADrawingWithNoBlockThatInsertsItself_GivesNoFinding_AndTheAuditStaysSound()
        {
            var db = new DxfDatabase("AC1027");
            var block = new DxfBlockTableRecord { Name = "A" };
            db.BlockTable.Add(block);
            block.AppendEntity(
                new DxfLine(
                    new GeometryHelper.Geometry.GeoPoint3(0, 0, 0),
                    new GeometryHelper.Geometry.GeoPoint3(1, 0, 0)
                )
            );
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeometryHelper.Geometry.GeoPoint3(0, 0, 0), block));

            Assert.Equal(0, db.Audit(true).Count);
        }

        [Fact]
        public void AFindingGivenAsItStands_KeepsItsBlockPath()
        {
            var fixedLoop = new DxfRepair(
                DxfRepairKind.SelfReferencingBlock,
                "Blocks are self referencing.",
                0,
                "B1",
                true,
                DxfRepairAction.Fixed,
                true,
                "INSERT",
                null,
                null,
                null,
                new[] { "A", "B", "A" }
            );

            DxfRepair asFound = fixedLoop.NotFixed();

            Assert.False(asFound.IsFixed);
            Assert.Equal(DxfRepairAction.Reported, asFound.Action);
            Assert.Equal(new[] { "A", "B", "A" }, asFound.BlockPath.ToArray());
        }
    }
}
