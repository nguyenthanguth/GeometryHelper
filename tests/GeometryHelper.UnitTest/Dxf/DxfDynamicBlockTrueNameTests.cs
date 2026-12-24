using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// AutoCAD 2021 saves a dynamic block into a drawing of R2000, R2004 or R2007 under an anonymous name (<c>*U1</c>, flags 1),
    /// its true name in the extended data <c>AcDbDynamicBlockTrueName</c> or <c>AcDbDynamicBlockTrueName2</c> of the
    /// BLOCK_RECORD, and gives the name back on opening. A drawing of R2000 read as holding no dynamic
    /// block at all before. What AutoCAD did with a name it could not give as it stood was measured with drawings edited
    /// by hand.
    /// </summary>
    public class DxfDynamicBlockTrueNameTests
    {
        private const string Panel = "GH_PANEL";

        /// <summary>A panel 100 by 50 whose width is a linear parameter with a stretch, one INSERT of it as it is and one set to 200.</summary>
        private static DxfDatabase Panels(out string placed, out string stretched)
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var block = new DxfBlockTableRecord { Name = Panel, Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var lines = new[]
            {
                new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0)),
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0)),
                new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(0, 0, 0)),
            };

            foreach (DxfLine line in lines)
            {
                block.AppendEntity(line);
            }

            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                "Overall width",
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                null
            );
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 60), lines.Take(3));

            var plain = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(plain);
            var set = new DxfBlockReference(new GeoPoint3(0, 100, 0), block);
            db.ModelSpace.AppendEntity(set);
            Property(set).Value = 200.0;
            placed = plain.Handle;
            stretched = set.Handle;
            return db;
        }

        private static DxfDynamicBlockReferenceProperty Property(DxfBlockReference reference) =>
            reference.DynamicBlockReferencePropertyCollection.First(p => p.PropertyName == "Width");

        /// <summary>
        /// The text of a drawing as AutoCAD saves it into an old version: each block of <paramref name="names"/> under the
        /// anonymous name given for it in its BLOCK_RECORD, its BLOCK (flags 1) and the INSERTs of it, its true name the
        /// one given in the extended data.
        /// </summary>
        private static string AsSavedOld(string text, params (string Name, string Anonymous, string True)[] names)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            string kind = null;
            string block = null;
            string application = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    kind = lines[i + 1];
                    block = null;
                    application = null;
                }

                if (code == "1001")
                {
                    application = lines[i + 1];
                }

                foreach ((string name, string anonymous, string trueName) in names)
                {
                    if (
                        (code == "2" || code == "3")
                        && (kind == "BLOCK" || kind == "BLOCK_RECORD" || kind == "INSERT")
                        && lines[i + 1] == name
                    )
                    {
                        lines[i + 1] = anonymous;
                        block = name;
                    }
                    else if (
                        code == "1000"
                        && application != null
                        && application.StartsWith("AcDbDynamicBlockTrueName", StringComparison.Ordinal)
                        && lines[i + 1] == name
                    )
                    {
                        lines[i + 1] = trueName;
                    }
                }

                if (code == "70" && kind == "BLOCK" && block != null)
                {
                    lines[i + 1] = "     1";
                }
            }

            return string.Join("\r\n", lines);
        }

        private static string AsSavedOld(string text) => AsSavedOld(text, (Panel, "*U7", Panel));

        private static void AssertNamed(DxfDatabase db, string placed, string stretched, string name = Panel)
        {
            Assert.True(db.BlockTable.Has(name), "no block " + name);
            DxfBlockTableRecord block = db.BlockTable[name];
            Assert.False(block.IsAnonymous);
            Assert.True(block.IsDynamicBlock);
            Assert.False(db.BlockTable.Has("*U7"));
            var plain = (DxfBlockReference)db.GetObject(placed);
            Assert.Equal(name, plain.Name);
            Assert.True(plain.IsDynamicBlock);
            Assert.Equal(100.0, (double)Property(plain).Value, 9);
            var set = (DxfBlockReference)db.GetObject(stretched);
            Assert.Equal(name, set.DynamicBlockTableRecord.Name);
            Assert.True(set.IsDynamicBlock);
            Assert.Equal(200.0, (double)Property(set).Value, 9);
        }

        private static string Saved(DxfDatabase db, string version = null)
        {
            using (var stream = new MemoryStream())
            {
                if (version == null)
                {
                    db.Save(stream);
                }
                else
                {
                    db.Save(stream, version);
                }

                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }

        /// <summary>The names of the BLOCK_RECORDs of a DXF that carry a true name, and the flags of their BLOCKs.</summary>
        private static List<string> Records(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            var found = new List<(string Name, string True)>();
            var flags = new Dictionary<string, string>(StringComparer.Ordinal);
            string kind = null;
            string name = null;
            string application = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    kind = lines[i + 1];
                    name = null;
                    application = null;
                }

                if (code == "2" && name == null)
                {
                    name = lines[i + 1];
                }

                if (code == "70" && kind == "BLOCK" && name != null)
                {
                    flags[name] = lines[i + 1].Trim();
                }

                if (code == "1001")
                {
                    application = lines[i + 1];
                }

                if (
                    code == "1000"
                    && kind == "BLOCK_RECORD"
                    && application != null
                    && application.StartsWith("AcDbDynamicBlockTrueName", StringComparison.Ordinal)
                )
                {
                    found.Add((name, lines[i + 1]));
                }
            }

            return found.Select(r => r.Name + " = " + r.True + " (" + flags[r.Name] + ")").ToList();
        }

        [Fact]
        public void ADynamicBlockSavedUnderAnAnonymousName_TakesItsTrueNameBack()
        {
            string text = AsSavedOld(Panels(out string placed, out string stretched).ToText());

            AssertNamed(DxfDatabase.Parse(text), placed, stretched);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        public void ADwgOfAnOldVersion_TakesTheTrueNameBack(string version)
        {
            string text = AsSavedOld(Panels(out string placed, out string stretched).ToText());
            byte[] dwg = DwgWriter.ToDwg(Saved(DxfDatabase.Parse(text), version), version);

            using (var stream = new MemoryStream(dwg))
            {
                AssertNamed(DwgReader.Open(stream), placed, stretched);
            }
        }

        // AutoCAD 2021: a block of the name in the drawing keeps it, and the dynamic block is given the name with $0$, $1$
        // and on, letters of either case the same, and that name is written in its extended data.
        [Theory]
        [InlineData("TAKEN", "TAKEN$0$")]
        [InlineData("taken", "taken$0$")]
        public void ATrueNameTaken_IsGivenANumberAfterIt(string trueName, string given)
        {
            DxfDatabase db = Panels(out string placed, out string stretched);
            db.BlockTable.Add(new DxfBlockTableRecord { Name = "TAKEN" });
            DxfDatabase read = DxfDatabase.Parse(AsSavedOld(db.ToText(), (Panel, "*U7", trueName)));

            AssertNamed(read, placed, stretched, given);
            Assert.False(read.BlockTable["TAKEN"].IsDynamicBlock);
            Assert.Equal(
                given,
                read.BlockTable[given]
                    .GetXDataForApplication("AcDbDynamicBlockTrueName")
                    .Single(g => g.TypeCode == 1000)
                    .Value
            );
        }

        [Fact]
        public void TwoBlocksOfOneTrueName_ShareItInTheOrderOfTheTable()
        {
            DxfDatabase db = Panels(out _, out _);
            var second = new DxfBlockTableRecord { Name = "GH_SECOND" };
            db.BlockTable.Add(second);
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            second.AppendEntity(line);
            second.AddLinearParameter("Length", null, new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0), -5, null);
            string text = AsSavedOld(db.ToText(), (Panel, "*U7", "ONE"), ("GH_SECOND", "*U9", "ONE"));
            DxfDatabase read = DxfDatabase.Parse(text);

            Assert.Equal(
                new[] { "ONE", "ONE$0$" },
                read.BlockTable.Where(b => b.IsDynamicBlock).Select(b => b.Name).ToArray()
            );
        }

        // A name is met twice in drawings other programs wrote: the drawing is saved, and both keep it.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1021")]
        public void TwoDynamicBlocksOfOneName_AreSavedToAnOldVersion(string version)
        {
            DxfDatabase db = Panels(out string placed, out _);
            var second = new DxfBlockTableRecord { Name = "GH_SECOND" };
            db.BlockTable.Add(second);
            second.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0)));
            second.AddLinearParameter("Length", null, new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0), -5, null);
            DxfDatabase read = DxfDatabase.Parse(db.ToText().Replace("GH_SECOND", Panel));

            string text = Saved(read, version);

            DxfDatabase again = DxfDatabase.Parse(text);
            Assert.Equal(2, again.BlockTable.Count(b => b.Name == Panel && b.IsDynamicBlock));
            var insert = (DxfBlockReference)again.GetObject(placed);
            Assert.True(insert.IsDynamicBlock);
            Assert.Equal(100.0, (double)Property(insert).Value, 9);
        }

        // AutoCAD 2021 gives no name back to a block with no evaluation graph, and none that is empty or begins with *.
        [Theory]
        [InlineData("")]
        [InlineData("*U99")]
        public void ATrueNameThatIsNoName_IsLeft(string trueName)
        {
            DxfDatabase db = Panels(out _, out _);
            DxfDatabase read = DxfDatabase.Parse(AsSavedOld(db.ToText(), (Panel, "*U7", trueName)));

            Assert.True(read.BlockTable["*U7"].IsAnonymous);
        }

        [Fact]
        public void ABlockWithoutItsEvaluationGraph_KeepsItsAnonymousName()
        {
            string text = AsSavedOld(Panels(out _, out _).ToText())
                .Replace("\r\nACAD_ENHANCEDBLOCK\r\n", "\r\nGH_SOMETHING\r\n");
            DxfDatabase read = DxfDatabase.Parse(text);

            Assert.True(read.BlockTable["*U7"].IsAnonymous);
            Assert.False(read.BlockTable.Has(Panel));
        }

        // As AutoCAD 2021 saves R2000, R2004 and R2007: anonymous, flags 1, the true name in the extended data. *U1 is the
        // block of the INSERT set to 200.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        public void SavedToAnOldVersion_TheBlockIsWrittenAnonymous(string version)
        {
            DxfDatabase db = Panels(out string placed, out string stretched);
            string text = Saved(db, version);

            Assert.Equal(new[] { "*U2 = GH_PANEL (1)" }, Records(text));
            Assert.Equal(Panel, db.BlockTable[Panel].Name);
            DxfDatabase read = DxfDatabase.Parse(text);
            AssertNamed(read, placed, stretched);
            string again = Saved(read);
            Assert.Equal(new[] { "*U2 = GH_PANEL (1)" }, Records(again));
            AssertNamed(DxfDatabase.Parse(again), placed, stretched);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void SavedToANewerVersion_TheBlockKeepsItsName(string version)
        {
            string old = Saved(Panels(out _, out _), "AC1015");

            Assert.Equal(new[] { "GH_PANEL = GH_PANEL (0)" }, Records(Saved(DxfDatabase.Parse(old), version)));
        }

        [Fact]
        public void ADrawingReadAndSavedInItsOwnVersion_KeepsItsBytes()
        {
            byte[] bytes;

            using (var stream = new MemoryStream())
            {
                Panels(out _, out _).Save(stream, "AC1015");
                bytes = stream.ToArray();
            }

            using (var stream = new MemoryStream(bytes))
            using (var again = new MemoryStream())
            {
                DxfDatabase read = DxfDatabase.Open(stream);
                Assert.True(read.BlockTable.Has(Panel));
                read.Save(again);
                Assert.Equal(bytes, again.ToArray());
            }
        }

        [Fact]
        public void ADwgSavedToAnOldVersion_HoldsTheBlockAnonymous()
        {
            DxfDatabase db = Panels(out string placed, out string stretched);
            byte[] dwg = DwgWriter.ToDwg(db.ToText(), "AC1032");
            DxfDatabase source;

            using (var stream = new MemoryStream(dwg))
            {
                source = DwgReader.Open(stream);
            }

            byte[] old = DwgWriter.ToDwg(source, "AC1015");
            string written = Encoding.UTF8.GetString(DwgReader.ToDxf(old));

            Assert.Equal(new[] { "*U2 = GH_PANEL (1)" }, Records(written));

            using (var stream = new MemoryStream(old))
            {
                AssertNamed(DwgReader.Open(stream), placed, stretched);
            }
        }

        // A DWG of R2000 or R2004 holds a block's constraints and parameters: the block is written under an anonymous name, as
        // AutoCAD 2021 writes it, and read under its own.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void ABlockWithAConstraintParameter_IsWrittenUnderAnAnonymousNameInADwg(string version)
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var block = new DxfBlockTableRecord { Name = "GH_TIED" };
            db.BlockTable.Add(block);
            var side = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            block.AppendEntity(side);
            block.AddHorizontalConstraintParameter(
                "Width",
                null,
                DxfConstraintReference.StartOf(side),
                DxfConstraintReference.EndOf(side),
                -20
            );
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));
            byte[] dwg = DwgWriter.ToDwg(db.ToText(), version);

            using (var stream = new MemoryStream(dwg))
            {
                DxfDatabase read = DwgReader.Open(stream);

                Assert.True(read.BlockTable["GH_TIED"].IsDynamicBlock);
                Assert.Single(read.BlockTable["GH_TIED"].ConstraintParameters);
                Assert.False(read.BlockTable["GH_TIED"].IsAnonymous);
            }

            dwg = DwgWriter.ToDwg(db, version);
            Assert.Equal(new[] { "*U2 = GH_TIED (1)" }, Records(Encoding.UTF8.GetString(DwgReader.ToDxf(dwg))));

            using (var stream = new MemoryStream(dwg))
            {
                Assert.True(DwgReader.Open(stream).BlockTable["GH_TIED"].IsDynamicBlock);
            }
        }

        // AutoCAD 2021 lists a property by its label as it is written, a label that ends in a space with it.
        [Fact]
        public void APropertyWhoseLabelEndsInASpace_IsListedWithIt()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var block = new DxfBlockTableRecord { Name = "GH_SPACED" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0)));
            block.AddLinearParameter("KIND OF VIEW", null, new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0), -20, null);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            db.ModelSpace.AppendEntity(insert);

            // The library's own parameters are given their name trimmed: the space is put into the text written.
            string text = Regex.Replace(db.ToText(), "(?<=\n)KIND OF VIEW(?=\r?\n)", "KIND OF VIEW ");
            DxfDatabase read = DxfDatabase.Parse(text);
            var again = (DxfBlockReference)read.GetObject(insert.Handle);

            Assert.Equal(
                new[] { "KIND OF VIEW " },
                again
                    .DynamicBlockReferencePropertyCollection.Where(p => p.PropertyName != "Origin")
                    .Select(p => p.PropertyName)
            );
        }

        [Fact]
        public void ADrawingOfAnOldVersionInsertedIntoAnother_BringsTheDynamicBlockByItsName()
        {
            string text = Saved(Panels(out _, out _), "AC1015");
            DxfDatabase host = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            host.Insert("WALL", DxfDatabase.Parse(text), true);

            Assert.True(host.BlockTable[Panel].IsDynamicBlock);
            var nested = host.BlockTable["WALL"].OfType<DxfBlockReference>().Where(r => r.IsDynamicBlock).ToList();
            Assert.All(nested, r => Assert.Equal(Panel, r.DynamicBlockTableRecord.Name));
            Assert.Equal(new[] { 100.0, 200.0 }, nested.Select(r => (double)Property(r).Value).OrderBy(v => v));
        }
    }
}
