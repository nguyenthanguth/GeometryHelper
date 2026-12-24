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
    /// The point AutoCAD 2021 writes after the 72 of an attribute of several lines (11, 21, 31, in the world, before the 101):
    /// its MTEXT's location, which AutoCAD reads the attribute at, moved with it.
    /// </summary>
    public class DxfMultilineAttributeMoveTests
    {
        public static IEnumerable<object[]> Moves() =>
            new[] { "move", "turn", "tilt", "scale", "mirror" }.Select(m => new object[] { m });

        private static GeoTransform3 Transform(string name)
        {
            switch (name)
            {
                case "move":
                    return GeoTransform3.Translation(new GeoVector3(100, -200, 5));
                case "turn":
                    return GeoTransform3.RotationZ(Math.PI / 6);
                case "tilt":
                    return GeoTransform3.RotationX(Math.PI / 2);
                case "scale":
                    return GeoTransform3.Scaling(2);
                default:
                    return GeoTransform3.Scaling(-1, 1, 1);
            }
        }

        [Theory]
        [MemberData(nameof(Moves))]
        public void AnInsertTransformed_MovesThePointOfItsAttribute_WithItsMText(string move)
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing);
            Bolt(db).TransformBy(Transform(move));

            AssertAt(db, Bolt(db).AttributeCollection.Single().Handle, Transform(move).Transform(Stood));
        }

        [Theory]
        [MemberData(nameof(Moves))]
        public void ACopyTransformed_MovesThePointOfItsAttribute_AndLeavesTheOriginal(string move)
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing);
            var copy = (DxfBlockReference)Bolt(db).GetTransformedCopy(Transform(move));
            db.ModelSpace.AppendEntity(copy);

            AssertAt(db, copy.AttributeCollection.Single().Handle, Transform(move).Transform(Stood));
            AssertAt(
                db,
                Bolt(db, b => b.Handle != copy.Handle).AttributeCollection.Single().Handle,
                new GeoPoint3(50, 59, 0)
            );
        }

        [Fact]
        public void AnAttributeScaled_KeepsTheDirectionOfItsMText_OfUnitLength()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing);
            Bolt(db).TransformBy(GeoTransform3.Scaling(2));

            // The direction as the record holds it, which the property would give of unit length whatever it were.
            string record = Records(db.ToText())
                .Single(r => HandleOf(r) == Bolt(db).AttributeCollection.Single().Handle);
            string embedded = record.Substring(record.IndexOf("101\nEmbedded Object\n", StringComparison.Ordinal));
            Assert.Contains(" 11\n1\n 21\n0\n 31\n0\n", embedded, StringComparison.Ordinal);
        }

        [Fact]
        public void UpdateMTextAttribute_PlacesThePointWithTheMText()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing);
            DxfAttributeReference mark = Bolt(db).AttributeCollection.Single();
            mark.Position = new GeoPoint3(70, 80, 0);

            mark.UpdateMTextAttribute();

            AssertAt(db, mark.Handle, new GeoPoint3(70, 80, 0));
        }

        [Fact]
        public void AnMTextGiven_PlacesThePointAtItsLocation()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing);
            DxfAttributeReference mark = Bolt(db).AttributeCollection.Single();

            mark.MTextAttribute = new DxfMText { Contents = "a\\Pb", Location = new GeoPoint3(60, 70, 0) };

            AssertAt(db, mark.Handle, new GeoPoint3(60, 70, 0));
        }

        [Fact]
        public void OnAPlaneFacingAnotherWay_ADwgGivesThePointInTheWorld()
        {
            (DxfDatabase db, string handle, GeoPoint3 stands) = Tilted();

            using (var stream = new MemoryStream(DwgWriter.ToDwg(db.ToText(), "AC1032")))
            {
                AssertAt(DwgReader.Open(stream), handle, stands);
            }
        }

        [Theory]
        [InlineData(1015)]
        [InlineData(1024)]
        public void OnAPlaneFacingAnotherWay_AnOlderTextConverted_HasThePointInTheWorld(int version)
        {
            (DxfDatabase db, string handle, GeoPoint3 stands) = Tilted();
            string old = DxfVersionConverter.Convert(db.ToText(), version, null);

            AssertAt(DxfDatabase.Parse(DxfVersionConverter.Convert(old, 1032, null)), handle, stands);
        }

        [Fact]
        public void APointLeftBehindInTheFile_IsPutRight_WhenTheMTextIsSet()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing.Replace(" 11\n50.0\n 21\n59.0\n", " 11\n-50.0\n 21\n59.0\n"));
            DxfAttributeReference mark = Bolt(db).AttributeCollection.Single();
            DxfMText lines = mark.MTextAttribute;
            lines.Contents = "a\\Pb";

            mark.MTextAttribute = lines;

            AssertAt(db, mark.Handle, Stood);
        }

        // The drawing with the INSERT mirrored, then turned about X: its attribute's plane faces another way than up.
        private static (DxfDatabase Database, string Handle, GeoPoint3 Stands) Tilted()
        {
            DxfDatabase db = DxfDatabase.Parse(Drawing);
            GeoTransform3 moved = GeoTransform3.RotationX(0.5).Multiply(GeoTransform3.Scaling(-1, 1, 1));
            Bolt(db).TransformBy(moved);
            return (db, Bolt(db).AttributeCollection.Single().Handle, moved.Transform(Stood));
        }

        private static GeoPoint3 Stood => new GeoPoint3(50, 59, 0);

        // The point after the 72 and the location of the embedded MTEXT, both at the place expected.
        private static void AssertAt(DxfDatabase db, string handle, GeoPoint3 expected)
        {
            string[] lines = Records(db.ToText()).Single(r => HandleOf(r) == handle).Split('\n');
            var groups = new List<KeyValuePair<int, string>>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                groups.Add(new KeyValuePair<int, string>(int.Parse(lines[i].Trim()), lines[i + 1].Trim()));
            }

            int embedded = groups.FindIndex(g => g.Key == 101);
            int second = groups.FindLastIndex(embedded, g => g.Key == 11);
            Assert.True(second > groups.FindLastIndex(embedded, g => g.Key == 72), "no point after the 72");

            foreach (int at in new[] { second, groups.FindIndex(embedded, g => g.Key == 10) })
            {
                Assert.Equal(
                    expected.X,
                    double.Parse(groups[at].Value, System.Globalization.CultureInfo.InvariantCulture),
                    9
                );
                Assert.Equal(
                    expected.Y,
                    double.Parse(groups[at + 1].Value, System.Globalization.CultureInfo.InvariantCulture),
                    9
                );
                Assert.Equal(
                    expected.Z,
                    double.Parse(groups[at + 2].Value, System.Globalization.CultureInfo.InvariantCulture),
                    9
                );
            }
        }

        /// <summary>The drawing of R2018 with its ATTRIB MARK an MTEXT of two lines, with its point after the 72 as AutoCAD 2021 writes it.</summary>
        private static string Drawing =>
            DxfFileEzdxfDrawings.R2018.Replace(
                "AcDbAttribute\n  2\nMARK\n 70\n0\n 71\n1\n 72\n0\n  0\nSEQEND\n",
                "AcDbAttribute\n  2\nMARK\n 70\n0\n 71\n2\n 72\n0\n 11\n50.0\n 21\n59.0\n 31\n0.0\n101\nEmbedded Object\n"
                    + " 10\n50.0\n 20\n59.0\n 30\n0.0\n 40\n2.5\n 41\n5.0\n 46\n0.0\n 71\n1\n 72\n5\n  1\nB-12\\Pmore\n  0\nSEQEND\n"
            );

        private static DxfBlockReference Bolt(DxfDatabase db, Func<DxfBlockReference, bool> which = null) =>
            Everything(db)
                .OfType<DxfBlockReference>()
                .First(b => b.Owner == db.ModelSpace && b.Name == "BOLT" && (which == null || which(b)));
    }
}
