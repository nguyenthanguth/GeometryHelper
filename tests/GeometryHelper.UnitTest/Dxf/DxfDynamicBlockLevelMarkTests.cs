using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A level mark: a stem, a line at its top, a tick, a locked attribute definition that the stem moves and a flip mirrors,
    /// visibility states. The numbers are those AutoCAD 2021 gave the same block in its console (G8). The words are measured
    /// in txt.shx, so the fonts of AutoCAD must be found.
    /// </summary>
    public class DxfDynamicBlockLevelMarkTests
    {
        private const string Fonts = @"D:\Autodesk\AutoCAD\AutoCAD 2021\Fonts";

        public static bool HasFonts => File.Exists(Path.Combine(Fonts, "txt.shx"));

        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        private static (DxfBlockTableRecord, DxfBlockReference) Level(
            bool flipFirst,
            bool across = false,
            bool stretched = false
        )
        {
            var db = new DxfDatabase("AC1032") { FontSearchPath = Fonts };
            var block = new DxfBlockTableRecord { Name = "LEVEL" };
            db.BlockTable.Add(block);
            DxfLine Line(double x, double y, double u, double v)
            {
                var line = new DxfLine(P(x, y), P(u, v));
                block.AppendEntity(line);
                return line;
            }

            DxfLine stem = Line(0, 0, 0, 10),
                top = Line(0, 10, 30, 10),
                t1 = Line(0, 0, -3, 3),
                t2 = Line(0, 0, 3, 3),
                t3 = Line(-3, 3, 3, 3);
            var text = new DxfAttributeDefinition(P(4, 11), "+3.400", "LEVEL", "Level", null)
            {
                Height = 2.5,
                LockPositionInBlock = true,
            };
            block.AppendEntity(text);
            var all = new List<DxfEntity> { stem, top, t1, t2, t3, text };
            Action flip = () =>
                block.AddFlipAction(block.AddFlipParameter("Side", null, P(0, 0), across ? P(5, 0) : P(0, 5)), all);

            if (flipFirst)
            {
                flip();
            }

            DxfBlockLinearParameter length = block.AddLinearParameter(
                "Line length",
                null,
                P(0, 10),
                P(30, 10),
                5,
                null
            );
            block.AddStretchAction(length, new GeoPoint2(29, 9), new GeoPoint2(31, 11), new DxfEntity[] { top });
            DxfBlockLinearParameter height = block.AddLinearParameter("Stem length", null, P(0, 0), P(0, 10), -8, null);

            if (stretched)
            {
                block.AddStretchAction(
                    height,
                    new GeoPoint2(-10, 9),
                    new GeoPoint2(40, 30),
                    new DxfEntity[] { top, stem, text },
                    new IDxfBlockParameter[] { length }
                );
            }
            else
            {
                block.AddMoveAction(height, new DxfEntity[] { top, text }, new IDxfBlockParameter[] { length });
                block.AddStretchAction(height, new GeoPoint2(-1, 9), new GeoPoint2(1, 11), new DxfEntity[] { stem });
            }

            block.AddVisibilityParameter(
                "Shape",
                null,
                P(0, -5),
                new[]
                {
                    new DxfBlockVisibilityState("Open", new DxfEntity[] { t1, t2 }),
                    new DxfBlockVisibilityState("Closed", new DxfEntity[] { t1, t2, t3 }),
                }
            );

            if (!flipFirst)
            {
                flip();
            }

            var insert = new DxfBlockReference(P(1400, 0), block);
            db.ModelSpace.AppendEntity(insert);
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(text, insert.BlockTransform);
            insert.AttributeCollection.AppendAttribute(attribute);
            return (block, insert);
        }

        private static void Set(DxfBlockReference insert, string name, object value) =>
            insert.DynamicBlockReferencePropertyCollection.Single(p => p.PropertyName == name).Value = value;

        private static void HasLine(DxfBlockReference insert, double x1, double y1, double x2, double y2) =>
            Assert.Contains(insert.BlockTableRecord.OfType<DxfLine>(), l =>
                l.StartPoint.DistanceTo(P(x1, y1)) < 1E-6 && l.EndPoint.DistanceTo(P(x2, y2)) < 1E-6
            );

        private static void Words(DxfBlockReference insert, double x, double y)
        {
            DxfAttributeDefinition definition = insert.BlockTableRecord.OfType<DxfAttributeDefinition>().Single();
            Assert.Equal(x, definition.Position.X, 4);
            Assert.Equal(y, definition.Position.Y, 4);
            DxfAttributeReference attribute = insert.AttributeCollection.Single();
            Assert.Equal(1400 + x, attribute.Position.X, 4);
            Assert.Equal(y, attribute.Position.Y, 4);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void ALevelMarkFlippedAndRaised_IsDrawnAsAutoCadDraws(bool flipFirst, bool stretched)
        {
            if (!HasFonts)
            {
                return;
            }

            (_, DxfBlockReference insert) = Level(flipFirst, stretched: stretched);
            Set(insert, "Side", 1);
            Set(insert, "Line length", 50.0);
            Set(insert, "Stem length", 30.0);
            Set(insert, "Shape", "Closed");

            HasLine(insert, 0, 0, 0, 30);
            HasLine(insert, 0, 30, -50, 30);
            HasLine(insert, 3, 3, -3, 3);
            Words(insert, -15.66667, 31);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALevelMarkOfAnInsertMirroredAlongY_HasItsAttributeFlippedByItsOwnWords(bool raised)
        {
            if (!HasFonts)
            {
                return;
            }

            // The ATTRIB of an INSERT scaled by (1, -1) reads against the block's words: AutoCAD 2021 flipped it about its own,
            // from x = 4 to 7.67 where the definition went to -15.67.
            (_, DxfBlockReference insert) = Level(false);
            insert.ScaleFactors = new GeoVector3(1, -1, 1);
            insert.AttributeCollection.Single().Erase();
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(
                insert.BlockTableRecord.OfType<DxfAttributeDefinition>().Single(),
                insert.BlockTransform
            );
            insert.AttributeCollection.AppendAttribute(attribute);

            // AutoCAD's -ATTSYNC and INSERT give +Z; an ATTRIB of normal -Z comes from a .NET TransformBy or an older file.
            attribute.Normal = new GeoVector3(0, 0, -1);
            attribute.Position = new GeoPoint3(1404, attribute.Position.Y, 0);

            if (raised)
            {
                Set(insert, "Stem length", 25.0);
            }

            Set(insert, "Side", 1);

            Assert.Equal(1407.66667, attribute.Position.X, 4);
            Assert.Equal(raised ? -26.0 : -11.0, attribute.Position.Y, 4);
            Set(insert, "Side", 0);
            Assert.Equal(1404.0, attribute.Position.X, 4);
        }

        // The same with the ATTRIB as it is filled today, of normal +Z: AutoCAD 2021 moved it from x = 1404 to 1384.33333.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALevelMarkOfAnInsertMirroredAlongY_HasANewAttributeFlippedToTheOtherSide(bool raised)
        {
            if (!HasFonts)
            {
                return;
            }

            (_, DxfBlockReference insert) = Level(false);
            insert.ScaleFactors = new GeoVector3(1, -1, 1);
            insert.AttributeCollection.Single().Erase();
            var attribute = new DxfAttributeReference();
            attribute.SetAttributeFromBlock(
                insert.BlockTableRecord.OfType<DxfAttributeDefinition>().Single(),
                insert.BlockTransform
            );
            insert.AttributeCollection.AppendAttribute(attribute);
            Assert.Equal(1.0, attribute.Normal.Z, 9);

            if (raised)
            {
                Set(insert, "Stem length", 25.0);
            }

            Set(insert, "Side", 1);

            Assert.Equal(1384.33333, attribute.Position.X, 4);
            Assert.Equal(raised ? -26.0 : -11.0, attribute.Position.Y, 4);
            Set(insert, "Side", 0);
            Assert.Equal(1404.0, attribute.Position.X, 4);
        }

        [Fact]
        public void ALevelMarkFlippedBack_HasItsWordsWhereTheStemPutThem()
        {
            if (!HasFonts)
            {
                return;
            }

            (_, DxfBlockReference insert) = Level(false);
            Set(insert, "Stem length", 25.0);
            Set(insert, "Side", 1);
            Words(insert, -15.66667, 26);
            Set(insert, "Side", 0);

            HasLine(insert, 0, 25, 30, 25);
            Words(insert, 4, 26);
        }

        [Fact]
        public void ALineCarriedByTheStem_HasItsParameterAtItsTop()
        {
            if (!HasFonts)
            {
                return;
            }

            (DxfBlockTableRecord block, DxfBlockReference insert) = Level(false);
            Set(insert, "Stem length", 25.0);

            var representation = (DxfDBDictionary)insert.ExtensionDictionary.GetAt("AcDbBlockRepresentation");
            var data = (DxfDBDictionary)
                ((DxfDBDictionary)representation.GetAt("AppDataCache")).GetAt("ACAD_ENHANCEDBLOCKDATA");

            // The record of Line length, the only one whose two points stand 30 apart along x: its base and end at y = 25,
            // where AutoCAD 2021 wrote them.
            List<double[]> records = data.Select(e => ((DxfXrecord)e.Value).Data.ToList())
                .Select(groups =>
                    groups
                        .Where(g => g.TypeCode == 10 || g.TypeCode == 20)
                        .Select(g => double.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture))
                        .ToArray()
                )
                .ToList();
            Assert.Contains(records, r => r.Length >= 4 && r[0] == 0 && r[1] == 25 && r[2] == 30 && r[3] == 25);
        }

        [Fact]
        public void AFlipThatLeavesAnEntityOfTheMove_IsRefusedForTheWords()
        {
            var db = new DxfDatabase("AC1032") { FontSearchPath = Fonts };
            var block = new DxfBlockTableRecord { Name = "LEVEL" };
            db.BlockTable.Add(block);
            var top = new DxfLine(P(0, 10), P(30, 10));
            var text = new DxfAttributeDefinition(P(4, 11), "+3.400", "LEVEL", "Level", null)
            {
                Height = 2.5,
                LockPositionInBlock = true,
            };
            block.AppendEntity(top);
            block.AppendEntity(text);

            if (!HasFonts)
            {
                return;
            }

            DxfBlockLinearParameter height = block.AddLinearParameter("Stem length", null, P(0, 0), P(0, 10), -8, null);
            block.AddMoveAction(height, new DxfEntity[] { top, text });
            DxfBlockFlipParameter side = block.AddFlipParameter("Side", null, P(0, 0), P(0, 5));

            var refused = Assert.Throws<NotSupportedException>(() =>
                block.AddFlipAction(side, new DxfEntity[] { text })
            );
            Assert.Contains("LEVEL", refused.Message);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlipOfWordsThatAreNotMeasured_SaysWhy(bool severalLines)
        {
            // Of several lines the fonts are there and the words still not measured; of one line, no fonts are.
            var db = new DxfDatabase("AC1032");

            if (severalLines)
            {
                db.FontSearchPath = Fonts;
            }

            var block = new DxfBlockTableRecord { Name = "LEVEL" };
            db.BlockTable.Add(block);
            var text = new DxfAttributeDefinition(P(4, 11), "+3.400", "HEIGHT", "Level", null)
            {
                Height = 2.5,
                LockPositionInBlock = true,
            };
            block.AppendEntity(text);

            if (severalLines)
            {
                text.MTextAttributeDefinition = new DxfMText
                {
                    Contents = "+3.400\\Pfloor",
                    Location = P(4, 11),
                    TextHeight = 2.5,
                };
            }

            DxfBlockFlipParameter side = block.AddFlipParameter("Side", null, P(0, 0), P(0, 5));

            var refused = Assert.Throws<ArgumentException>(() => block.AddFlipAction(side, new DxfEntity[] { text }));
            Assert.Contains("HEIGHT", refused.Message);
            Assert.Contains(severalLines ? "several lines" : "FontSearchPath", refused.Message);
        }
    }
}
