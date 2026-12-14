using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfDatabase.UneraseObjects"/> as AutoCAD's OOPS brings objects back: the same handle and owner, the GROUPs
    /// that listed the entity listing it again, the objects that went with it written again, the drawing saved in between
    /// or not. AutoCAD 2021 (accoreconsole): a LINE of handle 155 in a group of two, erased and brought back by OOPS, is the
    /// LINE 155 in that group of two, and the same after BLOCK took it out.
    /// </summary>
    public class DxfUneraseTests
    {
        private static DxfLine Line(double x) => new DxfLine(new GeoPoint3(x, 0, 0), new GeoPoint3(x + 10, 0, 0));

        // A drawing of three lines, two of them in the group BEAMS, the first of those with an extension dictionary holding an
        // XRECORD.
        private static DxfDatabase Drawing(out DxfLine first, out DxfLine second, out DxfLine third, out DxfGroup beams)
        {
            var db = new DxfDatabase("AC1027");
            first = Line(0);
            second = Line(20);
            third = Line(40);
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            db.ModelSpace.AppendEntity(third);
            beams = new DxfGroup("Beams", true);
            db.GroupDictionary.SetAt("BEAMS", beams);
            beams.Append(first);
            beams.Append(second);
            first.CreateExtensionDictionary();
            first.ExtensionDictionary.SetAt("GH_DATA", new DxfXrecord());
            return db;
        }

        private static List<string> Handles(DxfGroup group) => group.GetAllEntityIds().Select(e => e.Handle).ToList();

        private static void AssertNoDuplicateHandles(string text)
        {
            List<string> handles = Records(text).Select(HandleOf).Where(h => h != null).ToList();
            Assert.Equal(handles.Count, handles.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        [Fact]
        public void ALineErased_ComesBackWithItsHandle_AndIsTheSameObject()
        {
            DxfDatabase db = Drawing(out DxfLine first, out DxfLine second, out _, out _);
            string handle = second.Handle;

            second.Erase();
            Assert.True(second.IsErased);
            db.UneraseObjects(new DxfEntity[] { second });

            Assert.False(second.IsErased);
            Assert.Equal(handle, second.Handle);
            Assert.Same(second, db.ModelSpace.Single(e => e.Handle == handle));
            Assert.Equal(3, db.ModelSpace.Count());
            Assert.Equal(20.0, second.StartPoint.X, 9);
            Assert.Equal(handle, ByHandle<DxfLine>(db, handle).Handle);
            Assert.False(first.IsErased);
        }

        [Fact]
        public void AMemberOfAGroupErasedAndSaved_ComesBackListedByTheGroupAtItsPlace()
        {
            DxfDatabase db = Drawing(out DxfLine first, out DxfLine second, out _, out DxfGroup beams);
            string firstHandle = first.Handle;
            string secondHandle = second.Handle;

            first.Erase();
            string saved = db.ToText();
            Assert.Equal(new[] { secondHandle }, Handles(beams));

            db.UneraseObjects(new DxfEntity[] { first });

            Assert.Equal(new[] { firstHandle, secondHandle }, Handles(beams));
            Assert.Equal(2, beams.NumEntities);
            Assert.Contains(beams.Handle, first.GetPersistentReactorIds());
            Assert.NotEqual(saved, db.ToText());

            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            var beamsAgain = (DxfGroup)again.GroupDictionary["BEAMS"];
            Assert.Equal(new[] { firstHandle, secondHandle }, Handles(beamsAgain));
        }

        [Fact]
        public void AnEntityErasedAndBack_LeavesEveryRecordOfTheDrawingItHad_SavedInBetweenOrNot()
        {
            foreach (bool savedInBetween in new[] { true, false })
            {
                DxfDatabase db = Drawing(out DxfLine first, out _, out _, out _);
                string before = db.ToText();

                first.Erase();

                if (savedInBetween)
                {
                    Assert.NotEqual(before, db.ToText());
                }

                db.UneraseObjects(new DxfEntity[] { first });

                Differ(before, db.ToText(), out List<string> gone, out List<string> come);
                Assert.Empty(gone);
                Assert.Empty(come);
                AssertNoDuplicateHandles(db.ToText());
            }
        }

        [Fact]
        public void TheExtensionDictionaryOfAnErasedEntity_ComesBackWithItsXrecord()
        {
            DxfDatabase db = Drawing(out DxfLine first, out _, out _, out _);
            string dictionary = first.ExtensionDictionary.Handle;
            string xrecord = first.ExtensionDictionary.GetAt("GH_DATA").Handle;

            first.Erase();
            string erased = db.ToText();
            Assert.DoesNotContain(Records(erased), r => HandleOf(r) == dictionary || HandleOf(r) == xrecord);

            db.UneraseObjects(new DxfEntity[] { first });

            string saved = db.ToText();
            Assert.Contains(Records(saved), r => HandleOf(r) == dictionary);
            Assert.Contains(Records(saved), r => HandleOf(r) == xrecord);
            Assert.Equal(dictionary, first.ExtensionDictionary.Handle);
            Assert.Equal(xrecord, first.ExtensionDictionary.GetAt("GH_DATA").Handle);
        }

        [Fact]
        public void APolylineErased_ComesBackWithTheHandlesOfItsVerticesAndEnd()
        {
            var db = new DxfDatabase("AC1027");
            var polyline = new DxfPolyline2d(
                DxfPoly2dType.SimplePoly,
                new[] { new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0), new GeoPoint3(10, 10, 0) },
                0.0,
                false,
                0.0,
                0.0,
                null
            );
            db.ModelSpace.AppendEntity(polyline);
            string before = db.ToText();
            List<string> vertices = polyline.OfType<DxfVertex2d>().Select(v => v.Handle).ToList();
            Assert.Equal(3, vertices.Count);

            polyline.Erase();
            db.ToText();
            db.UneraseObjects(new DxfEntity[] { polyline });

            Assert.Equal(vertices, polyline.OfType<DxfVertex2d>().Select(v => v.Handle).ToList());
            Differ(before, db.ToText(), out List<string> gone, out List<string> come);
            Assert.Empty(gone);
            Assert.Empty(come);
        }

        [Fact]
        public void AnEntityOfABlockErased_ComesBackToThatBlockWithItsHandle_AsAfterBlock()
        {
            var db = new DxfDatabase("AC1027");
            var block = new DxfBlockTableRecord { Name = "GH_B" };
            db.BlockTable.Add(block);
            DxfLine inside = Line(0);
            block.AppendEntity(inside);
            block.AppendEntity(Line(30));
            string handle = inside.Handle;
            string before = db.ToText();

            inside.Erase();
            Assert.Single(block);
            db.UneraseObjects(new DxfEntity[] { inside });

            Assert.Equal(2, block.Count());
            Assert.Equal(handle, inside.Handle);
            Assert.Same(block, inside.Owner);
            Assert.Equal(
                block.Select(e => e.Handle),
                DxfDatabase.Parse(db.ToText()).BlockTable["GH_B"].Select(e => e.Handle)
            );
            Differ(before, db.ToText(), out List<string> gone, out List<string> come);
            Assert.Empty(gone);
            Assert.Empty(come);
        }

        [Fact]
        public void HandSeedStaysAsItWas_AndANewEntityIsGivenAHandleNotYetUsed()
        {
            DxfDatabase db = Drawing(out DxfLine first, out DxfLine second, out DxfLine third, out _);
            string handseed = HeaderHandSeed(db.ToText());

            third.Erase();
            db.ToText();
            db.UneraseObjects(new DxfEntity[] { third });

            Assert.Equal(handseed, HeaderHandSeed(db.ToText()));
            DxfLine made = Line(60);
            db.ModelSpace.AppendEntity(made);
            Assert.DoesNotContain(made.Handle, new[] { first.Handle, second.Handle, third.Handle });
            AssertNoDuplicateHandles(db.ToText());
        }

        private static string HeaderHandSeed(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');

            for (int i = 0; i + 3 < lines.Length; i++)
            {
                if (lines[i].Trim() == "9" && lines[i + 1].Trim() == "$HANDSEED")
                {
                    return lines[i + 3].Trim();
                }
            }

            return null;
        }

        [Fact]
        public void ADrawingWithAnEntityBackAfterBeingErased_IsWrittenAsDwgAndReadBackWithNoHandleTwice()
        {
            DxfDatabase db = Drawing(out DxfLine first, out DxfLine second, out _, out _);
            string firstHandle = first.Handle;
            string secondHandle = second.Handle;

            first.Erase();
            db.ToText();
            db.UneraseObjects(new DxfEntity[] { first });

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(db, stream, "AC1032");
                stream.Position = 0;
                DxfDatabase read = DwgReader.Open(stream);
                AssertNoDuplicateHandles(read.ToText());
                var beams = (DxfGroup)read.GroupDictionary["BEAMS"];
                Assert.Equal(2, beams.NumEntities);
                Assert.Equal(2, read.ModelSpace.Count(e => e.Handle == firstHandle || e.Handle == secondHandle));
            }
        }

        [Fact]
        public void ManyEntitiesErasedAndBackTwice_AreTheDrawingTheyWere()
        {
            DxfDatabase db = Drawing(out DxfLine first, out DxfLine second, out DxfLine third, out DxfGroup beams);
            string before = db.ToText();
            var all = new DxfEntity[] { first, second, third };

            for (int round = 0; round < 2; round++)
            {
                foreach (DxfEntity entity in all)
                {
                    entity.Erase();
                }

                db.ToText();
                db.UneraseObjects(all);
            }

            Differ(before, db.ToText(), out List<string> gone, out List<string> come);
            Assert.Empty(gone);
            Assert.Empty(come);
            Assert.Equal(new[] { first.Handle, second.Handle }, Handles(beams));
        }

        [Fact]
        public void AnAssociativeHatchErased_ComesBackInTheReactorsOfItsBoundary_AndTheDrawingIsAsItWas()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfHatchLeaderDrawings.R2018);
            var hatch = ByHandle<DxfHatch>(db, "AC");
            var boundary = ByHandle<DxfPolyline>(db, "AB");
            string before = db.ToText();
            Assert.Contains("AC", boundary.GetPersistentReactorIds());

            hatch.Erase();
            db.ToText();
            Assert.DoesNotContain("AC", boundary.GetPersistentReactorIds());
            db.UneraseObjects(new DxfEntity[] { hatch });

            Assert.Contains("AC", boundary.GetPersistentReactorIds());
            Assert.True(hatch.Associative);
            Assert.Same(boundary, Assert.Single(hatch.GetAssociatedObjects()));
            Differ(before, db.ToText(), out List<string> gone, out List<string> come);
            Assert.Empty(gone);
            Assert.Empty(come);
        }

        [Fact]
        public void AnEntityNotErasedGivenTwiceOrOfAnotherDrawing_IsRefused_AndNothingIsBrought()
        {
            DxfDatabase db = Drawing(out DxfLine first, out DxfLine second, out _, out _);
            DxfDatabase other = Drawing(out DxfLine foreign, out _, out _, out _);
            foreign.Erase();
            second.Erase();

            Assert.Throws<ArgumentNullException>(() => db.UneraseObjects(null));
            Assert.Throws<ArgumentException>(() => db.UneraseObjects(new DxfEntity[] { second, first }));
            Assert.Throws<ArgumentException>(() => db.UneraseObjects(new DxfEntity[] { second, second }));
            Assert.Throws<ArgumentException>(() => db.UneraseObjects(new DxfEntity[] { foreign }));
            Assert.True(second.IsErased);
            Assert.Equal(2, db.ModelSpace.Count());
        }
    }
}
