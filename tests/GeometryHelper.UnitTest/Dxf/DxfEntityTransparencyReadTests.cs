using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;
using static GeometryHelper.UnitTest.Dxf.DxfLines;
using static GeometryHelper.UnitTest.Dxf.DxfModel;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfEntity.Transparency"/> answers ByLayer from what the walk that reads the look found, and reads the record
    /// only where the part all entities have holds a group 440: the same answer as the record read for every entity, over
    /// generated records and over entities edited, copied, erased, brought back and written to a DWG.
    /// </summary>
    public class DxfEntityTransparencyReadTests
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The transparency as the record says it, read the long way: the first group 440 of the common part.</summary>
        private static DxfTransparency Plain(DxfEntity entity) =>
            int.TryParse(
                entity.Item.File.CommonValueOf(entity.Item, 440)?.Trim(),
                NumberStyles.Integer,
                Inv,
                out int value
            )
                ? DxfTransparency.OfValue(value)
                : DxfTransparency.ByLayer;

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void LinesAndPolylinesWithNoTransparency_AreAskedIt_WithNothingReadAnew(bool lookReadFirst)
        {
            var text = new StringBuilder();

            for (int i = 0; i < 5000; i++)
            {
                text.Append(G(0, "LINE", 5, (i + 256).ToString("X", Inv), 100, "AcDbEntity", 8, "0", 100, "AcDbLine"));
                text.Append(G(10, (double)i, 20, 0.0, 30, 0.0, 11, i + 5.0, 21, 0.0, 31, 0.0));
            }

            DxfDatabase db = DxfDatabase.Parse(R2000(text.ToString()));
            List<DxfEntity> entities = db.ModelSpace.ToList();

            if (lookReadFirst)
            {
                Assert.All(entities, e => Assert.Equal("0", e.Layer));
            }
            else
            {
                Assert.All(entities, e => Assert.NotNull(e.Handle));
            }

            int asked = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();

            foreach (DxfEntity entity in entities)
            {
                if (entity.Transparency.IsByLayer)
                {
                    asked++;
                }
            }

            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(5000, asked);

            // The record read for its groups took some 600 bytes of a line: 3 MB of the 5 000.
            Assert.True(allocated < 200_000, "allocated " + allocated);
        }

        [Fact]
        public void GeneratedRecords_GiveTheTransparencyTheirCommonPartSays()
        {
            var wrong = new List<string>();
            int alphas = 0;
            int byLayer = 0;

            for (int batch = 0; batch < 8; batch++)
            {
                var rnd = new Random(3401 + batch);
                bool r12 = batch % 4 == 3;
                var entities = new StringBuilder();

                for (int i = 0; i < 300; i++)
                {
                    entities.Append(Record(rnd, i + 1, r12));
                }

                DxfDatabase db = DxfDatabase.Parse(r12 ? R12(entities.ToString()) : R2000(entities.ToString()));

                foreach (DxfEntity entity in db.ModelSpace)
                {
                    DxfTransparency wanted = Plain(entity);
                    DxfTransparency first = entity.Transparency;
                    DxfTransparency second = entity.Transparency;

                    if (first != wanted || second != wanted)
                    {
                        wrong.Add("batch " + batch + " " + entity.Handle + ": " + first + " against " + wanted);
                    }

                    alphas += wanted.IsByAlpha ? 1 : 0;
                    byLayer += wanted.IsByLayer ? 1 : 0;
                }
            }

            Assert.Empty(wrong);
            Assert.True(alphas > 200 && byLayer > 800, alphas + " by alpha, " + byLayer + " by layer");
        }

        // A record with a group 440 where an entity has one, where it is not the entity's (an application's group, the type's
        // own part, the extended data), twice, misread or not at all.
        private static string Record(Random rnd, int handle, bool r12)
        {
            string[] values =
            {
                "33554559",
                "33554432",
                "16777216",
                "0",
                " 33554559 ",
                "x",
                "",
                "99999999999",
                "83886080",
            };
            string Value() => values[rnd.Next(values.Length)];
            string Line(int code, string value) => G(code, value);
            string type = new[] { "LINE", "CIRCLE", "ACAD_TABLE" }[rnd.Next(r12 ? 2 : 3)];
            var text = new StringBuilder(G(0, type, 5, handle.ToString("X", Inv)));

            if (rnd.Next(6) == 0)
            {
                text.Append(Line(102, "{ACAD_REACTORS")).Append(Line(440, Value())).Append(Line(102, "}"));
            }

            if (rnd.Next(6) == 0)
            {
                text.Append(Line(440, Value()));
            }

            if (!r12)
            {
                text.Append(Line(100, "AcDbEntity"));
            }

            text.Append(Line(8, "0"));

            if (rnd.Next(4) == 0)
            {
                text.Append(Line(440, Value()));
            }

            if (rnd.Next(10) == 0)
            {
                text.Append(Line(999, "a comment")).Append(Line(440, Value()));
            }

            if (!r12)
            {
                text.Append(
                    Line(
                        100,
                        type == "CIRCLE" ? "AcDbCircle"
                            : type == "LINE" ? "AcDbLine"
                            : "AcDbTable"
                    )
                );
            }

            text.Append(G(10, 1.0, 20, 2.0, 30, 0.0, 11, 4.0, 21, 2.0, 31, 0.0, 40, 3.0));

            if (rnd.Next(5) == 0)
            {
                text.Append(Line(440, Value()));
            }

            if (rnd.Next(5) == 0)
            {
                text.Append(Line(1001, "APP")).Append(Line(440, Value()));
            }

            return text.ToString();
        }

        [Fact]
        public void EntitiesEditedCopiedErasedAndBroughtBack_AndWrittenToADwg_GiveWhatTheirRecordsSay()
        {
            var rnd = new Random(3402);
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(block);
            var definition = new DxfAttributeDefinition
            {
                Tag = "NO",
                Position = new GeoPoint3(1, 1, 0),
                TextString = "1",
                Height = 2.5,
            };
            block.AppendEntity(definition);
            var attributes = new List<DxfEntity>();

            for (int i = 0; i < 12; i++)
            {
                db.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i + 1, 5, 0)));
                var insert = new DxfBlockReference(new GeoPoint3(10 * i, 20, 0), block);
                db.ModelSpace.AppendEntity(insert);
                var attribute = new DxfAttributeReference();
                attribute.SetAttributeFromBlock(definition, insert.BlockTransform);
                insert.AttributeCollection.AppendAttribute(attribute);
                attributes.Add(attribute);
            }

            var erased = new List<DxfEntity>();

            for (int step = 0; step < 600; step++)
            {
                List<DxfEntity> all = db.ModelSpace.Concat(attributes.Where(a => !a.IsErased)).ToList();
                DxfEntity one = all[rnd.Next(all.Count)];
                bool nested = one is DxfAttributeReference;

                switch (rnd.Next(10))
                {
                    case 0:
                        one.Transparency = new DxfTransparency((byte)rnd.Next(256));
                        break;
                    case 1:
                        one.Transparency = DxfTransparency.ByBlock;
                        break;
                    case 2:
                        one.Transparency = DxfTransparency.ByLayer;
                        break;
                    case 3:
                        one.ColorIndex = rnd.Next(1, 7);
                        break;
                    case 4 when !nested:
                        db.ModelSpace.AppendEntity(one.Clone());
                        break;
                    case 5 when !nested && db.ModelSpace.Count() > 8:
                        one.Erase();
                        erased.Add(one);
                        break;
                    case 6 when erased.Count > 0:
                        DxfEntity back = erased[rnd.Next(erased.Count)];
                        db.UneraseObjects(new[] { back });
                        erased.Remove(back);
                        break;
                    case 7:
                        one.LinetypeScale = 1 + rnd.Next(3);
                        break;
                    case 8:
                        one.Visible = rnd.Next(2) == 0;
                        break;
                }

                // Every entity after every step, the erased too, so that whatever was kept is kept from before the change.
                foreach (DxfEntity entity in db.ModelSpace.Concat(attributes).Concat(erased))
                {
                    Assert.True(
                        entity.Transparency == Plain(entity),
                        "step " + step + " " + entity.GetType().Name + " " + entity.Handle
                    );
                }
            }

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, "AC1032");

            foreach (
                DxfDatabase again in new[]
                {
                    DxfDatabase.Parse(db.ToText()),
                    DwgReader.Open(new MemoryStream(stream.ToArray())),
                }
            )
            {
                List<DxfEntity> read = Everything(again).ToList();
                read.AddRange(read.OfType<DxfBlockReference>().SelectMany(r => r.AttributeCollection).ToList());
                Assert.All(read, e => Assert.Equal(Plain(e), e.Transparency));
                Assert.Contains(read, e => e.Transparency.IsByAlpha);
            }
        }
    }
}
