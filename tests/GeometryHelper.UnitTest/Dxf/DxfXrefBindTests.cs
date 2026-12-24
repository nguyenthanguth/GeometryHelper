using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// External references bound, as AutoCAD 2021's -XREF Bind binds them (probe xref-bind): Bind renames the records of the
    /// drawing referenced to <c>x$0$WALL</c>, the number raised past a name taken, the records the reference brought renamed
    /// in their places with what the drawing set on them; Insert merges them by name, the drawing's own kept; the block made
    /// an ordinary one about the base point of its drawing, its path kept.
    /// </summary>
    public class DxfXrefBindTests
    {
        /// <summary>
        /// The drawing x: its base point (100, 50, 0), a line on WALL (green, DASHED) from (0, 0) to (1 000, 0), a line on layer 0,
        /// the text "n" in the style NOTE on the layer NOTE, and an INSERT of the block BLK, a circle of radius 10 on WALL.
        /// </summary>
        private static DxfDatabase Referenced()
        {
            var x = new DxfDatabase("AC1032");
            x.Insbase = new GeoPoint3(100, 50, 0);
            var dashed = new DxfLinetypeTableRecord
            {
                Name = "DASHED",
                AsciiDescription = "Dashed __ __ __",
                NumDashes = 2,
            };
            dashed.SetDashLengthAt(0, 12.7);
            dashed.SetDashLengthAt(1, -6.35);
            x.LinetypeTable.Add(dashed);
            x.LayerTable.Add(
                new DxfLayerTableRecord
                {
                    Name = "WALL",
                    ColorIndex = 3,
                    LinetypeName = "DASHED",
                }
            );
            x.LayerTable.Add(new DxfLayerTableRecord { Name = "NOTE", ColorIndex = 1 });
            x.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "NOTE", FileName = "romans.shx" });
            var blk = new DxfBlockTableRecord { Name = "BLK" };
            x.BlockTable.Add(blk);
            blk.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 10) { Layer = "WALL" });
            x.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1000, 0, 0)) { Layer = "WALL" }
            );
            x.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(0, 200, 0)));
            x.ModelSpace.AppendEntity(
                new DxfDBText
                {
                    Position = new GeoPoint3(0, 100, 0),
                    TextString = "n",
                    Height = 10,
                    TextStyleName = "NOTE",
                    Layer = "NOTE",
                }
            );
            x.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(500, 500, 0), blk));
            return x;
        }

        /// <summary>
        /// A drawing that attaches x and places it at (1 000, 0), with the records AutoCAD 2021 writes for it: x|DASHED and
        /// x|WALL flagged 48, x|WALL made red here (its override data 1071 of 1); and the layers given.
        /// </summary>
        private static DxfDatabase Host(out DxfBlockTableRecord x, params string[] layers)
        {
            var db = new DxfDatabase("AC1032");
            x = db.AttachXref("x.dxf", "x");
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(1000, 0, 0), x));
            var dashed = new DxfLinetypeTableRecord
            {
                Name = "x|DASHED",
                AsciiDescription = "Dashed __ __ __",
                NumDashes = 2,
            };
            dashed.SetDashLengthAt(0, 12.7);
            dashed.SetDashLengthAt(1, -6.35);
            dashed.SetDependent(true, true);
            db.LinetypeTable.Add(dashed);
            var wall = new DxfLayerTableRecord
            {
                Name = "x|WALL",
                ColorIndex = 1,
                LinetypeName = "x|DASHED",
            };
            wall.SetDependent(true, true);
            db.LayerTable.Add(wall);
            wall.XData = new[] { new DxfTypedValue(1001, "AcXRefLayerPropertyOverride"), new DxfTypedValue(1071, "1") };

            foreach (string layer in layers)
            {
                db.LayerTable.Add(new DxfLayerTableRecord { Name = layer, ColorIndex = 6 });
            }

            return db;
        }

        [Fact]
        public void ABoundReference_RenamesItsRecordsAfterIt_KeepsWhatTheDrawingSetOnThem_AndBecomesAnOrdinaryBlock()
        {
            DxfDatabase referenced = Referenced();
            string before = referenced.ToText();
            DxfDatabase db = Host(out DxfBlockTableRecord x, "x$0$NOTE");

            db.BindXref(x, referenced, false);

            Assert.False(x.IsFromExternalReference);
            Assert.Equal(new GeoPoint3(100, 50, 0), x.Origin);
            Assert.Equal("x.dxf", x.PathName);
            Assert.Equal(4, x.Count);
            DxfEntity[] inside = x.Cast<DxfEntity>().ToArray();
            Assert.Equal("x$0$WALL", inside[0].Layer);
            Assert.Equal("0", inside[1].Layer);
            Assert.Equal("x$1$NOTE", inside[2].Layer);
            Assert.Equal("x$0$NOTE", ((DxfDBText)inside[2]).TextStyleName);
            Assert.Equal("x$0$BLK", ((DxfBlockReference)inside[3]).Name);
            Assert.Equal("x$0$WALL", db.BlockTable["x$0$BLK"].Cast<DxfEntity>().Single().Layer);

            // x|WALL renamed in its place, red as the drawing made it, on the linetype renamed with it, of no reference now.
            DxfLayerTableRecord wall = db.LayerTable["x$0$WALL"];
            Assert.Equal(1, wall.ColorIndex);
            Assert.Equal("x$0$DASHED", wall.LinetypeName);
            Assert.False(wall.IsDependent);
            Assert.False(wall.IsResolved);
            Assert.Null(wall.GetXDataForApplication("AcXRefLayerPropertyOverride"));
            Assert.Equal(6, db.LayerTable["x$0$NOTE"].ColorIndex);
            Assert.Equal(1, db.LayerTable["x$1$NOTE"].ColorIndex);
            Assert.False(db.LinetypeTable["x$0$DASHED"].IsDependent);
            Assert.True(db.TextStyleTable.Has("x$0$Standard"));
            Assert.True(db.DimStyleTable.Has("x$0$Standard"));
            Assert.False(db.LayerTable.Has("x$0$0"));
            Assert.False(db.LinetypeTable.Has("x$0$Continuous"));

            string saved = db.ToText();
            Assert.DoesNotContain("x|", saved, StringComparison.Ordinal);
            DxfDatabase read = DxfDatabase.Parse(saved);
            Assert.False(read.BlockTable["x"].IsFromExternalReference);
            Assert.Equal(4, read.BlockTable["x"].Count);
            Assert.Equal(before, referenced.ToText());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABoundReference_HasNoUnits_AsAutoCadLeavesIt(bool insert)
        {
            DxfDatabase db = Host(out DxfBlockTableRecord x);
            x.Units = DxfUnits.Inches;

            db.BindXref(x, Referenced(), insert);

            Assert.Equal(DxfUnits.Undefined, db.BlockTable["x"].Units);
        }

        [Fact]
        public void AnInsertedReference_MergesItsRecordsByName_TheDrawingsOwnKept()
        {
            DxfDatabase db = Host(out DxfBlockTableRecord x, "NOTE");
            var blk = new DxfBlockTableRecord { Name = "BLK" };
            db.BlockTable.Add(blk);
            blk.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 99));

            db.BindXref(x, Referenced(), true);

            DxfEntity[] inside = x.Cast<DxfEntity>().ToArray();
            Assert.Equal("WALL", inside[0].Layer);
            Assert.Equal("NOTE", inside[2].Layer);
            Assert.Equal("NOTE", ((DxfDBText)inside[2]).TextStyleName);
            Assert.Equal("BLK", ((DxfBlockReference)inside[3]).Name);
            Assert.Equal(99, ((DxfCircle)Assert.Single(db.BlockTable["BLK"].Cast<DxfEntity>())).Radius);
            Assert.Equal(1, db.LayerTable["WALL"].ColorIndex);
            Assert.Equal("DASHED", db.LayerTable["WALL"].LinetypeName);
            Assert.Equal(6, db.LayerTable["NOTE"].ColorIndex);
            Assert.False(db.LayerTable.Has("x|WALL"));
            Assert.False(db.LinetypeTable.Has("x|DASHED"));
            Assert.DoesNotContain("x$0$", db.ToText(), StringComparison.Ordinal);
        }

        [Fact]
        public void AnInsertedReference_WhoseLinetypeTheDrawingHas_DrawsItsLayerByTheDrawingsOwn()
        {
            DxfDatabase db = Host(out DxfBlockTableRecord x);
            var dashed = new DxfLinetypeTableRecord
            {
                Name = "DASHED",
                AsciiDescription = "Ours",
                NumDashes = 2,
            };
            dashed.SetDashLengthAt(0, 5);
            dashed.SetDashLengthAt(1, -5);
            db.LinetypeTable.Add(dashed);

            db.BindXref(x, Referenced(), true);

            Assert.Equal("DASHED", db.LayerTable["WALL"].LinetypeName);
            Assert.Equal("Ours", db.LinetypeTable["DASHED"].AsciiDescription);
            Assert.False(db.LinetypeTable.Has("x|DASHED"));
        }

        [Fact]
        public void TheReferencesOfTheDrawingBound_ComeAsReferences_ItsOverlaysNot()
        {
            DxfDatabase referenced = Referenced();
            DxfBlockTableRecord nested = referenced.AttachXref("n.dxf", "N");
            DxfBlockTableRecord over = referenced.OverlayXref("o.dxf", "O");
            referenced.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(300, 0, 0), nested));
            referenced.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(400, 0, 0), over));
            DxfDatabase db = Host(out DxfBlockTableRecord x);

            db.BindXref(x, referenced, false);

            Assert.Equal(5, x.Count);
            Assert.True(db.BlockTable["N"].IsFromExternalReference);
            Assert.Equal("n.dxf", db.BlockTable["N"].PathName);
            Assert.False(db.BlockTable.Has("O"));
        }

        [Fact]
        public void ABlockThatIsNoReference_OrTheDrawingItself_IsRefused_AndNothingIsWritten()
        {
            DxfDatabase db = Host(out DxfBlockTableRecord x);
            string before = db.ToText();

            Assert.Throws<ArgumentNullException>(() => db.BindXref(null, Referenced(), false));
            Assert.Throws<ArgumentNullException>(() => db.BindXref(x, null, false));
            Assert.Throws<ArgumentException>(() => db.BindXref(db.BlockTable["*Model_Space"], Referenced(), false));
            Assert.Throws<ArgumentException>(() => db.BindXref(x, db, false));
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AnInsertedReference_WhoseDrawingHasAnUnusedBlockOfTheSameName_IgnoresTheInnerBlockAndBindsModelSpace()
        {
            DxfDatabase referenced = Referenced();
            var inner = new DxfBlockTableRecord { Name = "x" };
            referenced.BlockTable.Add(inner);
            inner.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 7));
            string before = referenced.ToText();

            DxfDatabase db = Host(out DxfBlockTableRecord x);
            var dep = new DxfBlockTableRecord { Name = "x|x" };
            dep.SetDependent(true, true);
            db.BlockTable.Add(dep);

            db.BindXref(x, referenced, true);

            Assert.False(x.IsFromExternalReference);
            Assert.Equal(new GeoPoint3(100, 50, 0), x.Origin);
            Assert.Equal(4, x.Count);
            Assert.DoesNotContain(x.Cast<DxfEntity>(), e => e is DxfCircle);
            Assert.False(db.BlockTable.Has("x|x"));
            Assert.False(db.BlockTable.Has("x$0$"));
            Assert.Equal(10, ((DxfCircle)Assert.Single(db.BlockTable["BLK"].Cast<DxfEntity>())).Radius);
            Assert.Equal(before, referenced.ToText());

            DxfDatabase read = DxfDatabase.Parse(db.ToText());
            Assert.False(read.BlockTable["x"].IsFromExternalReference);
            Assert.Equal(4, read.BlockTable["x"].Count);

            // Case-insensitive match (X vs x) is ignored the same way.
            DxfDatabase upperRef = new DxfDatabase("AC1032");
            upperRef.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            var upperInner = new DxfBlockTableRecord { Name = "X" };
            upperRef.BlockTable.Add(upperInner);
            upperInner.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 7));
            DxfDatabase db2 = Host(out DxfBlockTableRecord x2);

            db2.BindXref(x2, upperRef, true);

            Assert.False(x2.IsFromExternalReference);
            Assert.IsType<DxfLine>(Assert.Single(x2.Cast<DxfEntity>()));
            Assert.False(db2.BlockTable.Has("X$0$"));
        }

        [Fact]
        public void AnInsertedReference_WhoseUnusedBlockInsertsASameNamedBlock_IgnoresTheInnerBlockAndPointsToTheBoundBlock()
        {
            var referenced = new DxfDatabase("AC1032");
            referenced.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            var inner = new DxfBlockTableRecord { Name = "x" };
            referenced.BlockTable.Add(inner);
            inner.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 7));
            var wrap = new DxfBlockTableRecord { Name = "B_WRAP" };
            referenced.BlockTable.Add(wrap);
            wrap.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(1, 0, 0)));
            wrap.AppendEntity(new DxfBlockReference(new GeoPoint3(2, 0, 0), inner));

            DxfDatabase db = Host(out DxfBlockTableRecord x);

            db.BindXref(x, referenced, true);

            Assert.False(x.IsFromExternalReference);
            Assert.IsType<DxfLine>(Assert.Single(x.Cast<DxfEntity>()));
            Assert.False(db.BlockTable.Has("x$0$"));
            DxfBlockReference wrapInsert = Assert.Single(db.BlockTable["B_WRAP"].OfType<DxfBlockReference>());
            Assert.Equal("x", wrapInsert.Name);
        }

        [Fact]
        public void AnInsertedReference_WhoseModelSpaceInsertsASameNamedBlock_RenamesTheInnerBlockToPreventSelfReference()
        {
            var referenced = new DxfDatabase("AC1032");
            referenced.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            var inner = new DxfBlockTableRecord { Name = "x_same" };
            referenced.BlockTable.Add(inner);
            inner.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 7));
            referenced.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(20, 0, 0), inner));
            string before = referenced.ToText();

            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord xref = db.AttachXref("x.dxf", "X_SAME");
            db.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, xref));

            db.BindXref(xref, referenced, true);

            Assert.False(xref.IsFromExternalReference);
            Assert.Equal(2, xref.Count);
            DxfBlockReference inserted = Assert.Single(xref.OfType<DxfBlockReference>());
            Assert.Equal("x_same$0$", inserted.Name);
            Assert.True(db.BlockTable.Has("x_same$0$"));
            Assert.Equal("x_same$0$", db.BlockTable["x_same$0$"].Name);
            Assert.Equal(7, ((DxfCircle)Assert.Single(db.BlockTable["x_same$0$"].Cast<DxfEntity>())).Radius);
            Assert.Equal(before, referenced.ToText());
        }

        [Fact]
        public void AnInsertedReference_WhoseNestedBlocksReachASameNamedBlock_RenamesTheInnerBlockAcrossAllReferences()
        {
            // Deep path: ModelSpace -> B_A -> B_B -> x, plus unused B_UNUSED -> x.
            var referenced = new DxfDatabase("AC1032");
            referenced.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            var inner = new DxfBlockTableRecord { Name = "x" };
            referenced.BlockTable.Add(inner);
            inner.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 7));
            var bB = new DxfBlockTableRecord { Name = "B_B" };
            referenced.BlockTable.Add(bB);
            bB.AppendEntity(new DxfBlockReference(new GeoPoint3(1, 0, 0), inner));
            var bA = new DxfBlockTableRecord { Name = "B_A" };
            referenced.BlockTable.Add(bA);
            bA.AppendEntity(new DxfBlockReference(new GeoPoint3(2, 0, 0), bB));
            var bUnused = new DxfBlockTableRecord { Name = "B_UNUSED" };
            referenced.BlockTable.Add(bUnused);
            bUnused.AppendEntity(new DxfBlockReference(new GeoPoint3(3, 0, 0), inner));
            referenced.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(30, 0, 0), bA));

            DxfDatabase db = Host(out DxfBlockTableRecord x);

            db.BindXref(x, referenced, true);

            Assert.True(db.BlockTable.Has("x$0$"));
            Assert.Equal(7, ((DxfCircle)Assert.Single(db.BlockTable["x$0$"].Cast<DxfEntity>())).Radius);
            Assert.Equal("B_A", Assert.Single(x.OfType<DxfBlockReference>()).Name);
            Assert.Equal("B_B", Assert.Single(db.BlockTable["B_A"].OfType<DxfBlockReference>()).Name);
            Assert.Equal("x$0$", Assert.Single(db.BlockTable["B_B"].OfType<DxfBlockReference>()).Name);
            Assert.Equal("x$0$", Assert.Single(db.BlockTable["B_UNUSED"].OfType<DxfBlockReference>()).Name);

            // When this drawing already defines B_A without referencing x, B_A is kept and inner x is not reached, so x is ignored.
            DxfDatabase db2 = Host(out DxfBlockTableRecord x2);
            var hostA = new DxfBlockTableRecord { Name = "B_A" };
            db2.BlockTable.Add(hostA);
            hostA.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 50));

            db2.BindXref(x2, referenced, true);

            Assert.False(db2.BlockTable.Has("x$0$"));
            Assert.Equal(50, ((DxfCircle)Assert.Single(db2.BlockTable["B_A"].Cast<DxfEntity>())).Radius);
            Assert.Equal("B_A", Assert.Single(x2.OfType<DxfBlockReference>()).Name);
        }

        [Fact]
        public void AnInsertedReference_WhoseSameNamedBlockRenamesPastSelfReferencingOrSourceCollisions()
        {
            var referenced = new DxfDatabase("AC1032");
            referenced.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            var inner = new DxfBlockTableRecord { Name = "x" };
            referenced.BlockTable.Add(inner);
            inner.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 7));
            referenced.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(20, 0, 0), inner));

            // Host already has x$0$ that does not reach x: AutoCAD keeps host's x$0$ and points the bound insert at it.
            DxfDatabase db1 = Host(out DxfBlockTableRecord x1);
            var hostSafe = new DxfBlockTableRecord { Name = "x$0$" };
            db1.BlockTable.Add(hostSafe);
            hostSafe.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 99));

            db1.BindXref(x1, referenced, true);

            Assert.Equal("x$0$", Assert.Single(x1.OfType<DxfBlockReference>()).Name);
            Assert.Equal(99, ((DxfCircle)Assert.Single(db1.BlockTable["x$0$"].Cast<DxfEntity>())).Radius);
            Assert.False(db1.BlockTable.Has("x$1$"));

            // Host already has x$0$ that inserts x (would self-reference): AutoCAD skips x$0$ and renames inner x to x$1$.
            DxfDatabase db2 = Host(out DxfBlockTableRecord x2);
            var hostCycle = new DxfBlockTableRecord { Name = "x$0$" };
            db2.BlockTable.Add(hostCycle);
            hostCycle.AppendEntity(new DxfBlockReference(new GeoPoint3(1, 0, 0), x2));

            db2.BindXref(x2, referenced, true);

            Assert.Equal("x$1$", Assert.Single(x2.OfType<DxfBlockReference>()).Name);
            Assert.Equal(7, ((DxfCircle)Assert.Single(db2.BlockTable["x$1$"].Cast<DxfEntity>())).Radius);
            Assert.Equal("x", Assert.Single(db2.BlockTable["x$0$"].OfType<DxfBlockReference>()).Name);

            // Source itself already has a sibling block named x$0$: skips x$0$ to x$1$ so both blocks survive cleanly.
            var srcBoth = new DxfDatabase("AC1032");
            var srcInner = new DxfBlockTableRecord { Name = "x" };
            srcBoth.BlockTable.Add(srcInner);
            srcInner.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 7));
            var srcSibling = new DxfBlockTableRecord { Name = "x$0$" };
            srcBoth.BlockTable.Add(srcSibling);
            srcSibling.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 5));
            srcBoth.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(20, 0, 0), srcInner));
            srcBoth.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(40, 0, 0), srcSibling));

            DxfDatabase db3 = Host(out DxfBlockTableRecord x3);

            db3.BindXref(x3, srcBoth, true);

            string[] names = x3.OfType<DxfBlockReference>().Select(r => r.Name).ToArray();
            Assert.Equal(new[] { "x$1$", "x$0$" }, names);
            Assert.Equal(7, ((DxfCircle)Assert.Single(db3.BlockTable["x$1$"].Cast<DxfEntity>())).Radius);
            Assert.Equal(5, ((DxfCircle)Assert.Single(db3.BlockTable["x$0$"].Cast<DxfEntity>())).Radius);
        }

        [Fact]
        public void ABoundReference_WhoseDrawingHasABlockOfTheSameName_RenamesItWithTheBindPrefix()
        {
            // Both inserted and wrapped references in Bind mode (BINDTYPE = 0) rename inner x to x$0$x.
            var referenced = new DxfDatabase("AC1032");
            referenced.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            var inner = new DxfBlockTableRecord { Name = "x" };
            referenced.BlockTable.Add(inner);
            inner.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 7));
            var wrap = new DxfBlockTableRecord { Name = "B_WRAP" };
            referenced.BlockTable.Add(wrap);
            wrap.AppendEntity(new DxfBlockReference(new GeoPoint3(2, 0, 0), inner));
            referenced.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(20, 0, 0), inner));
            referenced.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(30, 0, 0), wrap));

            DxfDatabase db1 = Host(out DxfBlockTableRecord x1);

            db1.BindXref(x1, referenced, false);

            Assert.False(x1.IsFromExternalReference);
            Assert.Equal(new[] { "x$0$x", "x$0$B_WRAP" }, x1.OfType<DxfBlockReference>().Select(r => r.Name).ToArray());
            Assert.Equal(7, ((DxfCircle)Assert.Single(db1.BlockTable["x$0$x"].Cast<DxfEntity>())).Radius);
            Assert.Equal("x$0$x", Assert.Single(db1.BlockTable["x$0$B_WRAP"].OfType<DxfBlockReference>()).Name);

            // When host already has x$0$x, Bind mode raises the counter to x$1$x.
            DxfDatabase db2 = Host(out DxfBlockTableRecord x2);
            var existing = new DxfBlockTableRecord { Name = "x$0$x" };
            db2.BlockTable.Add(existing);
            existing.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 99));

            db2.BindXref(x2, referenced, false);

            Assert.Equal(99, ((DxfCircle)Assert.Single(db2.BlockTable["x$0$x"].Cast<DxfEntity>())).Radius);
            Assert.Equal(7, ((DxfCircle)Assert.Single(db2.BlockTable["x$1$x"].Cast<DxfEntity>())).Radius);
            Assert.Equal(new[] { "x$1$x", "x$0$B_WRAP" }, x2.OfType<DxfBlockReference>().Select(r => r.Name).ToArray());

            // Unused inner x in Bind mode is still brought under x$0$x, as AutoCAD 2021 does.
            var unusedRef = new DxfDatabase("AC1032");
            unusedRef.ModelSpace.AppendEntity(new DxfLine(GeoPoint3.Origin, new GeoPoint3(10, 0, 0)));
            var unusedInner = new DxfBlockTableRecord { Name = "x" };
            unusedRef.BlockTable.Add(unusedInner);
            unusedInner.AppendEntity(new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 7));

            DxfDatabase db3 = Host(out DxfBlockTableRecord x3);

            db3.BindXref(x3, unusedRef, false);

            Assert.True(db3.BlockTable.Has("x$0$x"));
            Assert.Equal(7, ((DxfCircle)Assert.Single(db3.BlockTable["x$0$x"].Cast<DxfEntity>())).Radius);
        }
    }
}
