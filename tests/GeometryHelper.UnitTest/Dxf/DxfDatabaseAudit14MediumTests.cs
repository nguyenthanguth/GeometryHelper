using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Regression tests for audit14 MEDIUM findings whose primary file is under <c>Database/</c>:
    /// rows #59 to #71.
    /// </summary>
    public class DxfDatabaseAudit14MediumTests
    {
        [Fact]
        public void Row59_UnresidentPlotSettingsToString_DoesNotThrowNullReference()
        {
            var setup = new DxfPlotSettings();
            string text = setup.ToString();
            Assert.Contains("PLOTSETTINGS", text, StringComparison.Ordinal);

            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_PLOTSETTINGS", new DxfDBDictionary());
            Assert.Throws<KeyNotFoundException>(() => db.PlotSettingsDictionary.NameAt(setup));
        }

        [Fact]
        public void Row60_TryGetObjectAndApproxNumObjects_IncludeUcsViewAndViewportTables()
        {
            var db = new DxfDatabase("AC1032");
            var ucs = new DxfUcsTableRecord { Name = "GH_UCS" };
            db.UcsTable.Add(ucs);
            var view = new DxfViewTableRecord { Name = "GH_VIEW" };
            db.ViewTable.Add(view);
            DxfViewportTableRecord active = db.ViewportTable["*Active"];

            Assert.True(db.TryGetObject(db.UcsTable.Handle, out DxfDBObject gotUcsTable));
            Assert.Same(db.UcsTable, gotUcsTable);
            Assert.True(db.TryGetObject(ucs.Handle, out DxfDBObject gotUcs));
            Assert.Same(ucs, gotUcs);

            Assert.True(db.TryGetObject(db.ViewTable.Handle, out DxfDBObject gotViewTable));
            Assert.Same(db.ViewTable, gotViewTable);
            Assert.True(db.TryGetObject(view.Handle, out DxfDBObject gotView));
            Assert.Same(view, gotView);

            Assert.True(db.TryGetObject(db.ViewportTable.Handle, out DxfDBObject gotVpTable));
            Assert.Same(db.ViewportTable, gotVpTable);
            Assert.True(db.TryGetObject(active.Handle, out DxfDBObject gotVp));
            Assert.Same(active, gotVp);
        }

        [Fact]
        public void Row61_DimStyleRename_LeavesTheStylesOfKindsOfDimension()
        {
            var db = new DxfDatabase("AC1032");
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "A" });
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "A$0" });
            db.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "B$0" });

            // As AutoCAD 2021's RENAME: A$0 stays A$0, so B$0 is in no one's way.
            db.DimStyleTable["A"].Name = "B";
            Assert.True(db.DimStyleTable.Has("B"));
            Assert.True(db.DimStyleTable.Has("A$0"));
            Assert.True(db.DimStyleTable.Has("B$0"));
        }

        [Fact]
        public void Row62_BlockEraseAndRename_HandleArcDimensionAndLargeRadialDimension()
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "GH_ARCDIM_BLK" };
            db.BlockTable.Add(block);
            string dxf = db.ToText().Replace("\r\n", "\n");
            // Insert an ARC_DIMENSION referencing GH_ARCDIM_BLK in model space.
            string arcDim =
                "  0\nARC_DIMENSION\n  5\n9901\n330\n1F\n100\nAcDbEntity\n  8\n0\n100\nAcDbDimension\n  2\nGH_ARCDIM_BLK\n 10\n0\n 20\n0\n 30\n0\n 11\n5\n 21\n5\n 31\n0\n 70\n37\n  3\nStandard\n100\nAcDbArcDimension\n 13\n1\n 23\n0\n 33\n0\n 14\n0\n 24\n1\n 34\n0\n 15\n0\n 25\n0\n 35\n0\n";
            DxfDatabase loaded = DxfDatabase.Parse(
                dxf.Replace("  0\nSECTION\n  2\nENTITIES\n", "  0\nSECTION\n  2\nENTITIES\n" + arcDim)
            );

            Assert.Throws<InvalidOperationException>(() => loaded.BlockTable["GH_ARCDIM_BLK"].Erase());

            loaded.BlockTable["GH_ARCDIM_BLK"].Name = "GH_ARCDIM_RENAMED";
            string arcRec = Records(loaded.ToText()).Single(r => HandleOf(r) == "9901");
            Assert.Contains("\n  2\nGH_ARCDIM_RENAMED\n", arcRec, StringComparison.Ordinal);
        }

        [Fact]
        public void Row63_ErasedBlockRefusesAppendAndAssumeOwnership_AndAssumeOwnershipMarksAttdefFlag()
        {
            var db = new DxfDatabase("AC1032");
            var erased = new DxfBlockTableRecord { Name = "GH_GONE" };
            db.BlockTable.Add(erased);
            erased.Erase();

            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 0, 0));
            Assert.Throws<InvalidOperationException>(() => erased.AppendEntity(line));

            db.ModelSpace.AppendEntity(line);
            Assert.Throws<InvalidOperationException>(() => erased.AssumeOwnershipOf(new[] { line }));

            // AssumeOwnershipOf moving an ATTDEF into a block must set bit 2 (HasAttributeDefinitions).
            var target = new DxfBlockTableRecord { Name = "GH_TARGET" };
            db.BlockTable.Add(target);
            var attdef = new DxfAttributeDefinition(
                new GeoPoint3(0, 0, 0),
                "v",
                "TAG",
                "Prompt",
                db.TextStyleTable["Standard"]
            );
            db.ModelSpace.AppendEntity(attdef);
            Assert.False(target.HasAttributeDefinitions);

            target.AssumeOwnershipOf(new DxfEntity[] { attdef });
            Assert.True(target.HasAttributeDefinitions);
        }

        [Fact]
        public void Row64_ViewLayoutAndDrawOrderTable_RejectForeignDatabaseObjectsWithMatchingHandle()
        {
            var db1 = new DxfDatabase("AC1032");
            var db2 = new DxfDatabase("AC1032");

            // Same template -> layouts and appended lines have identical handles across db1 and db2.
            var view = new DxfViewTableRecord { Name = "V1" };
            db1.ViewTable.Add(view);
            db2.ViewTable.Add(new DxfViewTableRecord { Name = "V1" });
            DxfLayout foreignLayout = db2.Layouts.First(l => !l.ModelType);
            Assert.Equal(db1.Layouts.First(l => !l.ModelType).Handle, foreignLayout.Handle);
            Assert.Throws<ArgumentException>(() => view.Layout = foreignLayout);

            var line1a = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            var line1b = new DxfLine(new GeoPoint3(0, 1, 0), new GeoPoint3(1, 1, 0));
            db1.ModelSpace.AppendEntity(line1a);
            db1.ModelSpace.AppendEntity(line1b);

            var line2a = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0));
            var line2b = new DxfLine(new GeoPoint3(0, 1, 0), new GeoPoint3(1, 1, 0));
            db2.ModelSpace.AppendEntity(line2a);
            db2.ModelSpace.AppendEntity(line2b);
            Assert.Equal(line1a.Handle, line2a.Handle);
            Assert.Equal(line1b.Handle, line2b.Handle);

            DxfDrawOrderTable order = db1.ModelSpace.CreateDrawOrderTable();
            Assert.Throws<ArgumentException>(() => order.MoveToTop(new DxfEntity[] { line2a }));
            Assert.Throws<ArgumentException>(() => order.MoveAbove(new DxfEntity[] { line1a }, line2b));
        }

        [Fact]
        public void Row65_MLeaderStyleRejectsErasedAndLayoutBlock_AndMlineStyleApplyRejectsErased()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            var style = new DxfMLeaderStyle();
            db.MLeaderStyleDictionary.SetAt("MLS1", style);

            var tempTextStyle = new DxfTextStyleTableRecord { Name = "GH_ML_TS" };
            db.TextStyleTable.Add(tempTextStyle);
            tempTextStyle.Erase();

            Assert.Throws<ArgumentException>(() => style.TextStyle = tempTextStyle);
            Assert.Throws<ArgumentException>(() => style.Block = db.ModelSpace);

            db.NamedObjectsDictionary.SetAt("ACAD_MLINESTYLE", new DxfDBDictionary());
            DxfMlineStyle ml = db.AddMlineStyle("ML1", new DxfMlineStyleSettings { Description = "test" });
            db.MLStyleDictionary.Remove("ML1");
            Assert.Throws<InvalidOperationException>(() =>
                ml.Apply(new DxfMlineStyleSettings { Description = "after" })
            );
        }

        [Fact]
        public void Row66_LayerColorSetter_PreservesColorBookName430()
        {
            var db = new DxfDatabase("AC1032");
            var a = new DxfLayerTableRecord { Name = "LayerA" };
            var b = new DxfLayerTableRecord { Name = "LayerB" };
            db.LayerTable.Add(a);
            db.LayerTable.Add(b);
            a.TrueColor = 0x112233;

            string withBook = db.ToText()
                .Replace("\r\n", "\n")
                .Replace("420\n1122867\n", "420\n1122867\n430\nPANTONE+ Solid Coated$PANTONE 100 C\n");
            DxfDatabase loaded = DxfDatabase.Parse(withBook);
            DxfLayerTableRecord la = loaded.LayerTable["LayerA"];
            DxfLayerTableRecord lb = loaded.LayerTable["LayerB"];

            Assert.Equal("PANTONE+ Solid Coated$PANTONE 100 C", la.Color.ColorName);
            lb.Color = la.Color;
            Assert.Equal("PANTONE+ Solid Coated$PANTONE 100 C", lb.Color.ColorName);
            Assert.Equal(
                "PANTONE+ Solid Coated$PANTONE 100 C",
                DxfDatabase.Parse(loaded.ToText()).LayerTable["LayerB"].Color.ColorName
            );
        }

        [Fact]
        public void Row67_CyclicExtensionDictionary_DoesNotStackOverflowOnKeepExtensionOf()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.CreateExtensionDictionary();
            DxfDBDictionary ext = line.ExtensionDictionary;
            var sub = new DxfDBDictionary();
            ext.SetAt("SUB", sub);

            // Create a cycle: SUB points back to ext (handle of ext).
            string dxf = db.ToText().Replace("\r\n", "\n");
            string subRec = Records(dxf).Single(r => HandleOf(r) == sub.Handle);
            string cyclicSub = subRec + "  3\nLOOP\n350\n" + ext.Handle + "\n";
            DxfDatabase cyclic = DxfDatabase.Parse(dxf.Replace(subRec, cyclicSub));

            DxfLine src = cyclic.ModelSpace.OfType<DxfLine>().Single();
            var copy = (DxfLine)src.Clone();
            cyclic.ModelSpace.AppendEntity(copy);
            copy.KeepExtensionOf(src);
            Assert.True(copy.IsResident);
            Assert.Null(copy.ExtensionDictionary);
        }

        [Fact]
        public void Row68_NonFiniteChecks_PreventInfinityAndNaNInXDataSpatialFilterAndOsnapPointRef()
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.XData = new[] { new DxfTypedValue(1001, "GHAPP"), new DxfTypedValue(1041, "1e308") };

            line.XDataTransformBy(GeoTransform3.Scaling(2.0));
            Assert.DoesNotContain("Infinity", db.ToText(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("NaN", db.ToText(), StringComparison.OrdinalIgnoreCase);

            var block = new DxfBlockTableRecord { Name = "CLIPBLK" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            var ins = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(ins);
            ins.ClipTo(
                new[] { new GeoPoint2(0, 0), new GeoPoint2(10, 0), new GeoPoint2(10, 10), new GeoPoint2(0, 10) },
                GeoTransform3.Identity
            );
            DxfSpatialFilter filter = ins.SpatialFilter;
            Assert.Throws<ArgumentOutOfRangeException>(() => filter.FrontClip = double.NaN);
            Assert.Throws<ArgumentOutOfRangeException>(() => filter.BackClip = double.PositiveInfinity);

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DxfOsnapPointRef(0, DxfOsnapType.Endpoint, line.Handle, 0, double.NaN, new GeoPoint3(0, 0, 0), null)
            );
            Assert.Throws<ArgumentException>(() =>
                new DxfOsnapPointRef(
                    0,
                    DxfOsnapType.Endpoint,
                    line.Handle,
                    0,
                    0.0,
                    new GeoPoint3(double.PositiveInfinity, 0, 0),
                    null
                )
            );
        }

        [Fact]
        public void Row69_MapDataHandles_RemapsCustom1005HandlesEvenWhenAnotherAppLengthChanged()
        {
            var src = new DxfDatabase("AC1032");
            var target = new DxfDatabase("AC1015");
            for (int i = 0; i < 5; i++)
            {
                target.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(0, i, 0), new GeoPoint3(1, i, 0)));
            }

            var a = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 0, 0));
            src.ModelSpace.AppendEntity(a);

            // Dimension with an ACAD DSTYLE override (340 pointing to a non-existent handle FFFF -> stripped on cross-db clone)
            // plus a custom MYAPP referencing 'a' via 1005.
            var dimBlock = new DxfBlockTableRecord { Name = "*D" };
            src.BlockTable.Add(dimBlock);
            var dim = new DxfAlignedDimension(
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(5, 5, 0),
                string.Empty,
                src.DimStyleTable["Standard"]
            )
            {
                DimBlock = dimBlock,
            };
            src.ModelSpace.AppendEntity(dim);
            dim.XData = new[]
            {
                new DxfTypedValue(1001, "ACAD"),
                new DxfTypedValue(1000, "DSTYLE"),
                new DxfTypedValue(1002, "{"),
                new DxfTypedValue(1070, "345"),
                new DxfTypedValue(1005, src.LinetypeTable["Continuous"].Handle),
                new DxfTypedValue(1002, "}"),
                new DxfTypedValue(1001, "MYAPP"),
                new DxfTypedValue(1005, a.Handle),
            };

            IReadOnlyList<DxfEntity> copies = src.WblockCloneObjects(new DxfEntity[] { a, dim }, target.ModelSpace);
            var copiedA = (DxfLine)copies[0];
            var copiedDim = (DxfAlignedDimension)copies[1];
            Assert.NotEqual(a.Handle, copiedA.Handle);
            Assert.NotEqual(dim.XData.Count, copiedDim.XData.Count);
            IReadOnlyList<DxfTypedValue> myApp = copiedDim.GetXDataForApplication("MYAPP");
            Assert.NotNull(myApp);
            Assert.Equal(copiedA.Handle, myApp[1].Value);
        }

        [Fact]
        public void Row70_TableStyleCellStyleMutations_ValidateBeforeMutatingDatabase()
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_TABLESTYLE", new DxfDBDictionary());
            var ts = new DxfTableStyle();
            db.TableStyleDictionary.SetAt("TS1", ts);

            string before = db.ToText();
            Assert.Throws<ArgumentException>(() => ts.RemoveCellStyle("NoSuchStyle"));
            Assert.Equal(before, db.ToText());

            Assert.Throws<ArgumentException>(() => ts.RenameCellStyle("NoSuchStyle", "NewName"));
            Assert.Equal(before, db.ToText());

            Assert.Throws<ArgumentException>(() => ts.AddCellStyle("User1", "NoSuchBasis"));
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void Row71_PreR2007DateField_HandlesUtcMinValueAndPre1970WithoutCorruptionOrThrow()
        {
            var r2004 = new DxfDatabase("AC1018");
            var fields = new DxfDBDictionary();
            r2004.NamedObjectsDictionary.SetAt("GH_DATE_TEST", fields);

            DxfFieldDraft DraftOf(DateTime date) =>
                new DxfFieldDraft
                {
                    Evaluator = "AcVar",
                    Code = @"\AcVar Date",
                    Value = new DxfFieldValue
                    {
                        Flags = 4,
                        Type = 8,
                        Date = date,
                        Shown = "2020-06-15",
                    },
                    Shown = "2020-06-15",
                };

            var utcDate = new DateTime(2020, 6, 15, 12, 0, 0, DateTimeKind.Utc);
            DxfField fUtc = DxfField.Write(fields, "UTC", DraftOf(utcDate));

            // Extract raw 310 hex bytes for the Unix timestamp and verify exact UTC epoch seconds!
            string fUtcRec = Records(r2004.ToText()).Single(r => HandleOf(r) == fUtc.Handle);
            uint expectedSec = (uint)(utcDate - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            string expectedHex = BitConverter.ToString(BitConverter.GetBytes(expectedSec)).Replace("-", string.Empty);
            Assert.Contains("310\n" + expectedHex, fUtcRec, StringComparison.OrdinalIgnoreCase);

            // DateTime.MinValue and pre-1970 must not throw ArgumentOutOfRangeException or wrap to huge uint.
            DxfField fMin = DxfField.Write(fields, "MIN", DraftOf(DateTime.MinValue));
            string fMinRec = Records(r2004.ToText()).Single(r => HandleOf(r) == fMin.Handle);
            Assert.Contains("310\n0000000000000000\n", fMinRec, StringComparison.Ordinal);

            DxfField f1969 = DxfField.Write(
                fields,
                "PRE70",
                DraftOf(new DateTime(1969, 12, 31, 0, 0, 0, DateTimeKind.Utc))
            );
            string f1969Rec = Records(r2004.ToText()).Single(r => HandleOf(r) == f1969.Handle);
            Assert.Contains("310\n0000000000000000\n", f1969Rec, StringComparison.Ordinal);
        }
    }
}
