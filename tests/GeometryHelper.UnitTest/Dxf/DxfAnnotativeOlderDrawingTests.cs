using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// Annotative objects in drawings older than R2007: AutoCAD 2021 saves their scales in R2000 and R2004 and shows them
    /// when the drawing is opened again, and its DXF of R12 says of a text that it is not annotative.
    /// </summary>
    public class DxfAnnotativeOlderDrawingTests
    {
        private static DxfDatabase Source(out DxfDBText text)
        {
            var db = new DxfDatabase("AC1032");
            db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:1",
                        PaperUnits = 1.0,
                        DrawingUnits = 1.0,
                    }
                );
            db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES")
                .AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:50",
                        PaperUnits = 1.0,
                        DrawingUnits = 50.0,
                    }
                );
            text = new DxfDBText
            {
                TextString = "A",
                Position = new GeoPoint3(10.0, 20.0, 0.0),
                Height = 125.0,
            };
            db.ModelSpace.AppendEntity(text);
            text.Annotative = DxfAnnotativeStates.True;
            text.AddContext(
                (DxfObjectContext)
                    db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").GetContext("1:50")
            );
            return db;
        }

        private static string[] Scales(DxfDatabase db) =>
            db.ModelSpace.OfType<DxfDBText>().Single().GetContexts().Select(c => c.Name).ToArray();

        private static DxfDatabase Read(DxfDatabase db, bool dwg)
        {
            using (var stream = new MemoryStream())
            {
                if (dwg)
                {
                    DwgWriter.Write(db, stream, db.Version);
                }
                else
                {
                    db.Save(stream, db.Version);
                }

                stream.Position = 0;
                return dwg ? DwgReader.Open(stream) : DxfDatabase.Open(stream);
            }
        }

        private static void Copy(string way, DxfDatabase source, DxfDBText text, DxfDatabase target)
        {
            if (way == "insert")
            {
                target.Insert(GeoTransform3.Identity, source, false);
            }
            else if (way == "append")
            {
                target.ModelSpace.AppendEntity(text.Clone());
            }
            else
            {
                source.WblockCloneObjects(new DxfEntity[] { text }, target.ModelSpace);
            }
        }

        [Theory]
        [InlineData("AC1015", "wblock")]
        [InlineData("AC1015", "insert")]
        [InlineData("AC1015", "append")]
        [InlineData("AC1018", "wblock")]
        [InlineData("AC1018", "insert")]
        [InlineData("AC1018", "append")]
        public void ACopyIntoADrawingOfR2000OrR2004_KeepsItsScales(string version, string way)
        {
            DxfDatabase source = Source(out DxfDBText text);
            var target = new DxfDatabase(version);

            Copy(way, source, text, target);

            foreach (DxfDatabase db in new[] { target, Read(target, false), Read(target, true) })
            {
                Assert.Equal(DxfAnnotativeStates.True, db.ModelSpace.OfType<DxfDBText>().Single().Annotative);
                Assert.Equal(new[] { "1:1", "1:50" }, Scales(db));
            }
        }

        // Insert brought the block without its mark before R2007, so that the INSERT was annotative no longer and its
        // attribute lost its scales.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void AnAnnotativeBlockInsertedIntoADrawingOfR2000OrR2004_StaysOne(string version)
        {
            DxfDatabase source = Source(out _);
            var block = new DxfBlockTableRecord { Name = "TAG" };
            source.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, 5, 0)));
            block.Annotative = DxfAnnotativeStates.True;
            source.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(100, 100, 0), block));
            var target = new DxfDatabase(version);

            target.Insert(GeoTransform3.Identity, source, false);

            foreach (DxfDatabase db in new[] { target, Read(target, false), Read(target, true) })
            {
                Assert.Equal(DxfAnnotativeStates.True, db.BlockTable["TAG"].Annotative);
            }
        }

        [Theory]
        [InlineData("wblock")]
        [InlineData("insert")]
        [InlineData("append")]
        public void ACopyIntoADrawingOfR12_HasNoMark(string way)
        {
            DxfDatabase source = Source(out DxfDBText text);
            DxfDatabase target;
            using (var stream = new MemoryStream())
            {
                new DxfDatabase("AC1032").Save(stream, "AC1009");
                stream.Position = 0;
                target = DxfDatabase.Open(stream);
            }

            Copy(way, source, text, target);

            // No object holds the mark, the extended data 1001 AcadAnnotative.
            Assert.DoesNotContain(
                "1001\nAcadAnnotative",
                target.ToText().Replace("\r\n", "\n"),
                StringComparison.OrdinalIgnoreCase
            );
        }

        // AutoCAD 2021's DXF of R12 keeps the mark on a TEXT and an ATTRIB, saying it is not annotative (1070 1 and 1070 0),
        // and on an ATTDEF as it was (1070 1 and 1070 1); an MTEXT, made texts, has none.
        [Fact]
        public void ADxfOfR12Saved_HoldsTheMarkAsAutoCADs()
        {
            DxfDatabase source = Source(out _);
            var block = new DxfBlockTableRecord { Name = "TAG" };
            source.BlockTable.Add(block);
            var definition = new DxfAttributeDefinition
            {
                Tag = "T",
                TextString = "d",
                Height = 2.5,
            };
            block.AppendEntity(definition);
            definition.Annotative = DxfAnnotativeStates.True;
            var insert = new DxfBlockReference(new GeoPoint3(50, 0, 0), block);
            source.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference
            {
                Tag = "T",
                TextString = "a",
                Height = 2.5,
            };
            insert.AttributeCollection.AppendAttribute(attribute);
            // The mark as AutoCAD writes it on an attribute, which the library does not make annotative itself.
            attribute.XData = definition.GetXDataForApplication("AcadAnnotative");
            var paragraph = new DxfMText { Contents = "m", TextHeight = 2.5 };
            source.ModelSpace.AppendEntity(paragraph);
            paragraph.Annotative = DxfAnnotativeStates.True;

            var stream = new MemoryStream();
            source.Save(stream, "AC1009");
            string saved = System.Text.Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");

            string[] marks = saved
                .Split(new[] { "\n  0\n" }, StringSplitOptions.None)
                .Where(r => r.Contains("\n1001\nACADANNOTATIVE\n"))
                .Select(r =>
                {
                    string data = r.Substring(r.IndexOf("\n1001\nACADANNOTATIVE\n", StringComparison.Ordinal));
                    string flags = string.Join(
                        " ",
                        System
                            .Text.RegularExpressions.Regex.Matches(data, @"\n1070\n *(\d+)")
                            .Cast<System.Text.RegularExpressions.Match>()
                            .Select(m => m.Groups[1].Value)
                    );
                    return r.Substring(0, r.IndexOf('\n')) + " " + flags;
                })
                .OrderBy(m => m, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(new[] { "ATTDEF 1 1", "ATTRIB 1 0", "TEXT 1 0" }, marks);
            Assert.Contains("\n  0\nAPPID\n  2\nACADANNOTATIVE\n", saved);

            DxfDatabase read = DxfDatabase.Open(new MemoryStream(stream.ToArray()));
            Assert.Equal(
                DxfAnnotativeStates.False,
                read.ModelSpace.OfType<DxfDBText>().First(t => t.TextString == "A").Annotative
            );

            // The drawing saved is left as it was.
            Assert.Equal(
                DxfAnnotativeStates.True,
                source.ModelSpace.OfType<DxfDBText>().First(t => t.TextString == "A").Annotative
            );
        }
    }
}
