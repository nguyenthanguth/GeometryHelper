using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The records of the text styles and dimension styles of an external reference made in a drawing (x|XS, flags 48), as
    /// AutoCAD 2021 makes them on attaching one: written to a file only where something uses them, and kept by the steps of
    /// an undo list; and the look-up of a name with a |, which remembers the record it found and asks it anew each time.
    /// </summary>
    public class DxfXrefStyleRecordTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private static DxfDatabase Referenced(double height = 3.0)
        {
            var x = new DxfDatabase("AC1032");
            var xs = new DxfTextStyleTableRecord { Name = "XS", TextSize = height };
            x.TextStyleTable.Add(xs);
            x.TextStyleTable.Add(new DxfTextStyleTableRecord { Name = "XSUN" });
            var dimensionText = new DxfTextStyleTableRecord { Name = "XSDT" };
            x.TextStyleTable.Add(dimensionText);
            x.DimStyleTable.Add(
                new DxfDimStyleTableRecord
                {
                    Name = "XSD",
                    Dimtxt = 4.0,
                    Dimtxsty = dimensionText,
                }
            );
            return x;
        }

        private static DxfDatabase Host()
        {
            var host = new DxfDatabase("AC1032");
            host.AttachXref("x.dwg", "x");
            Assert.True(host.BringReferenceStyles(Referenced(), "x", true));
            return host;
        }

        private static string[] Barred(DxfSymbolTable table) =>
            table
                .Cast<DxfSymbolTableRecord>()
                .Select(r => r.Name)
                .Where(n => n.Contains("|"))
                .OrderBy(n => n)
                .ToArray();

        private static DxfDBText Text(DxfDatabase db)
        {
            var text = new DxfDBText
            {
                Position = P(0, 0),
                TextString = "a",
                Height = 2.5,
            };
            db.ModelSpace.AppendEntity(text);
            return text;
        }

        private static DxfDatabase Read(DxfDatabase db, bool dwg)
        {
            var stream = new MemoryStream();

            if (dwg)
            {
                DwgWriter.Write(db, stream);
                stream.Position = 0;
                return DwgReader.Open(stream);
            }

            db.Save(stream);
            stream.Position = 0;
            return DxfDatabase.Open(stream);
        }

        [Fact]
        public void TheRecordsAreDependentAndResolved_AndASecondBringChangesNothing()
        {
            DxfDatabase host = Host();

            Assert.Contains("x|XS", Barred(host.TextStyleTable));
            Assert.Contains("x|XSD", Barred(host.DimStyleTable));
            Assert.True(host.TextStyleTable["x|XS"].IsDependent && host.TextStyleTable["x|XS"].IsResolved);
            Assert.Equal("x|XSDT", host.DimStyleTable["x|XSD"].Dimtxsty.Name);
            Assert.False(host.BringReferenceStyles(Referenced(), "x", false));
            Assert.True(host.BringReferenceStyles(Referenced(7.0), "x", false));
            Assert.Equal(3.0, host.TextStyleTable["x|XS"].TextSize);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void UnusedRecords_AreInNoFile_AndTheDrawingKeepsThem(bool dwg)
        {
            DxfDatabase host = Host();

            DxfDatabase back = Read(host, dwg);

            Assert.Empty(Barred(back.TextStyleTable));
            Assert.Empty(Barred(back.DimStyleTable));
            Assert.Empty(Barred(DxfDatabase.Parse(host.ToText()).TextStyleTable));
            Assert.Contains("x|XSUN", Barred(host.TextStyleTable));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATextSetInOne_HasItWritten(bool dwg)
        {
            DxfDatabase host = Host();
            Text(host).TextStyleName = "x|XS";

            DxfDatabase back = Read(host, dwg);

            Assert.Equal(new[] { "x|XS" }, Barred(back.TextStyleTable));
            Assert.Equal("x|XS", back.ModelSpace.OfType<DxfDBText>().Single().TextStyleName);
        }

        [Fact]
        public void TheStateOfAnUndoList_KeepsThemAll_AndTheDrawingReadFromItWritesNoUnusedOne()
        {
            DxfDatabase host = Host();
            var state = new MemoryStream();
            host.SaveState(state);
            object unread = host.UnreadState;
            state.Position = 0;

            DxfDatabase back = DxfDatabase.Open(state);
            back.CarryUnread(host);
            back.UnreadState = unread;

            Assert.Contains("x|XSUN", Barred(back.TextStyleTable));
            Assert.Empty(Barred(Read(back, false).TextStyleTable));
            Assert.Contains("x|XSUN", Barred(back.TextStyleTable));
        }

        [Fact]
        public void Dropping_KeepsTheUsedOneUnresolved()
        {
            DxfDatabase host = Host();
            Text(host).TextStyleName = "x|XS";

            Assert.True(host.DropReferenceStyles("x", true));

            Assert.Equal(new[] { "x|XS" }, Barred(host.TextStyleTable));
            Assert.False(host.TextStyleTable["x|XS"].IsResolved);
            Assert.Empty(Barred(host.DimStyleTable));
        }

        [Fact]
        public void Detaching_PutsTheTextInStandard()
        {
            DxfDatabase host = Host();
            DxfDBText text = Text(host);
            text.TextStyleName = "x|XS";

            host.DetachXref(host.BlockTable["x"]);

            Assert.Equal("Standard", text.TextStyleName);
            Assert.Empty(Barred(host.TextStyleTable));
        }

        [Fact]
        public void Detaching_LeavesNoPointerAtAStyleItTook()
        {
            DxfDatabase host = Host();
            DxfTextStyleTableRecord xs = host.TextStyleTable["x|XS"];
            var own = new DxfDimStyleTableRecord { Name = "OWN" };
            host.DimStyleTable.Add(own);
            own.Dimtxsty = xs;

            host.DetachXref(host.BlockTable["x"]);

            Assert.Equal("Standard", own.Dimtxsty?.Name);
        }

        [Fact]
        public void ATextStyleWithABar_TheResolverAdds_IsTaken()
        {
            var db = new DxfDatabase("AC1032");
            DxfDBText text = Text(db);
            db.MissingNameResolver = (table, name) =>
            {
                var style = new DxfTextStyleTableRecord { Name = "x_zs" };
                table.Add(style);
                style.Name = name;
                return true;
            };

            text.TextStyleName = "x|zs";

            Assert.Equal("x|zs", text.TextStyleName);
        }

        [Fact]
        public void NamesLookedForByManyThreadsAtOnce_AreAllFound()
        {
            var db = new DxfDatabase("AC1032");
            var names = new List<string>();

            for (int i = 0; i < 400; i++)
            {
                var layer = new DxfLayerTableRecord { Name = "x_z" + i };
                db.LayerTable.Add(layer);
                layer.Name = "x|z" + i;
                names.Add(layer.Name);
            }

            // Each round on a copy, whose memory of the names found is empty; a copy is read by several threads at once as the
            // drawing of a reference is when entities are copied out of it.
            for (int round = 0; round < 20; round++)
            {
                var stream = new MemoryStream();
                db.SaveState(stream);
                stream.Position = 0;
                DxfDatabase read = DxfDatabase.Open(stream);
                Assert.True(read.File.HasRecordNamed("LAYER", names[0], false));
                int missed = 0;

                System.Threading.Tasks.Parallel.For(
                    0,
                    8,
                    new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 8 },
                    worker =>
                    {
                        for (int i = 0; i < names.Count; i++)
                        {
                            if (!read.File.HasRecordNamed("LAYER", names[(i + worker * 7) % names.Count], false))
                            {
                                System.Threading.Interlocked.Increment(ref missed);
                            }
                        }
                    }
                );

                Assert.Equal(0, missed);
            }
        }

        [Fact]
        public void ARememberedName_IsAskedAnew_AfterARenameAnEraseAndAFlag()
        {
            var db = new DxfDatabase("AC1032");
            var layer = new DxfLayerTableRecord { Name = "x_z" };
            db.LayerTable.Add(layer);
            layer.Name = "x|z";
            var line = new DxfLine(P(0, 0), P(10, 0));
            db.ModelSpace.AppendEntity(line);

            void Refused()
            {
                line.Layer = "0";
                Assert.Throws<ArgumentException>(() => line.Layer = "x|z");
            }

            line.Layer = "x|z";
            layer.Name = "x|y";
            Refused();
            layer.Name = "x|z";
            line.Layer = "x|z";
            line.Layer = "0";
            layer.Erase();
            Assert.Throws<ArgumentException>(() => line.Layer = "x|z");

            var other = new DxfLayerTableRecord { Name = "x_z" };
            db.LayerTable.Add(other);
            other.Name = "x|z";
            line.Layer = "x|z";
            other.SetDependent(true, true);
            Refused();
        }
    }
}
