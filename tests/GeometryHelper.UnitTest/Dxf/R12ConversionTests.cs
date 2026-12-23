using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing of R12 is brought to a later version as AutoCAD 2021 brings one on opening it: every entity kept with its
    /// handle, look, extended data and place, 2D polylines made lightweight, and what a later version needs added.
    /// </summary>
    public sealed class R12ConversionTests
    {
        private static string Pairs(string text)
        {
            var made = new StringBuilder();

            foreach (string item in text.Split('|'))
            {
                made.Append(item).Append('\n');
            }

            return made.ToString();
        }

        private static string Section(string name, string body) =>
            Pairs("0|SECTION|2|" + name) + body + Pairs("0|ENDSEC");

        private static string Table(string name, params string[] records) =>
            Pairs("0|TABLE|2|" + name + "|70|" + records.Length)
            + string.Concat(records.Select(r => Pairs("0|" + name + "|" + r)))
            + Pairs("0|ENDTAB");

        private static string File(string header, string tables, string blocks, string entities) =>
            Section("HEADER", Pairs("9|$ACADVER|1|AC1009") + header)
            + (tables.Length == 0 ? string.Empty : Section("TABLES", tables))
            + Section("BLOCKS", blocks)
            + Section("ENTITIES", entities)
            + Pairs("0|EOF");

        private static DxfDatabase Read(string text) =>
            DxfDatabase.Open(new MemoryStream(new UTF8Encoding(false).GetBytes(text)));

        private static DxfDatabase Converted(string text, string version = "AC1032")
        {
            DxfDatabase made = Read(text).ConvertR12(version, out _);
            var saved = new MemoryStream();
            made.Save(saved);
            return Read(Encoding.UTF8.GetString(saved.ToArray()));
        }

        private static string Saved(DxfDatabase database)
        {
            var saved = new MemoryStream();
            database.Save(saved);
            return Encoding.UTF8.GetString(saved.ToArray());
        }

        // Each entity with its handle; an entity of the model the converted drawing keeps with the same handle.
        private const string Kinds =
            "0|LINE|5|A0|8|Walls|62|3|10|0|20|0|11|100|21|0"
            + "|0|CIRCLE|5|A1|8|0|39|2|10|20|20|20|40|5"
            + "|0|ARC|5|A2|8|0|10|40|20|20|40|5|50|0|51|90"
            + "|0|POINT|5|A3|8|0|10|50|20|20"
            + "|0|TEXT|5|A4|8|0|10|0|20|60|40|2.5|1|plain|72|1|11|5|21|60|73|2"
            + "|0|SOLID|5|A5|8|0|10|0|20|50|11|10|21|50|12|0|22|55|13|10|23|55"
            + "|0|TRACE|5|A6|8|0|10|20|20|50|11|30|21|50|12|20|22|51|13|30|23|51"
            + "|0|3DFACE|5|A7|8|0|10|40|20|50|11|50|21|50|12|50|22|60|32|3|13|40|23|60|70|1"
            + "|0|INSERT|5|A8|8|Ins|66|1|2|B1|10|30|20|80|30|0|41|2|42|2|50|30"
            + "|0|ATTRIB|5|A9|8|Ins|10|32|20|82|40|2|1|value|2|TAG1|70|0"
            + "|0|SEQEND|5|AA|8|Ins";

        private const string Block =
            "0|BLOCK|8|0|2|B1|70|2|10|2|20|1|30|0|3|B1"
            + "|0|LINE|5|B0|8|0|10|2|20|1|11|12|21|1"
            + "|0|ATTDEF|5|B1|8|0|10|2|20|3|40|2|1|dflt|3|Prompt|2|TAG1|70|0"
            + "|0|ENDBLK|5|B2|8|0";

        private static string All() => File(string.Empty, string.Empty, Pairs(Block), Pairs(Kinds));

        // AutoCAD 2021 sets bit 32 of group 70 where the picture block is one dimension's own, so that the block moves with
        // it, and writes -1 as the measurement of a dimension of R12 that gives none.
        // A dimension style of a later version copied into a drawing of R12 with its dimension has every value R12 asks of one:
        // AutoCAD 2021 refuses the file where one is missing ("Omitted group 40").
        // A LINE of R12 with the extended data given.
        private static string PointsLine(string data) =>
            File(
                string.Empty,
                string.Empty,
                string.Empty,
                Pairs("0|LINE|5|A0|8|0|10|0|20|0|11|1|21|0|1001|ACAD" + data)
            );

        // The points of the extended data of the one entity, each group as its code and its number.
        private static string Points(DxfDatabase db) =>
            string.Join(
                " ",
                db.ModelSpace.Single()
                    .GetXDataForApplication("ACAD")
                    .ToArray()
                    .Where(v => v.TypeCode >= 1010 && v.TypeCode <= 1033)
                    .Select(v =>
                        v.TypeCode
                        + "="
                        + Convert
                            .ToDouble(v.Value, System.Globalization.CultureInfo.InvariantCulture)
                            .ToString(System.Globalization.CultureInfo.InvariantCulture)
                    )
            );

        // What AutoCAD 2021 writes to R12: a world point as its x, a y and a z that count for nothing, then its y and z.
        // It reads each later y or z of a point over the one before, whatever the last digit of the code, and crashes on
        // one with no point before it. It writes NAN for some.
        [Theory]
        [InlineData("|1011|1|1021|2|1031|3|1021|4|1031|5|1021|6|1031|7", "1011=1 1021=6 1031=7")]
        [InlineData("|1010|4|1020|5|1030|6|1020|7", "1010=4 1020=7 1030=6")]
        [InlineData("|1011|1|1031|3", "1011=1 1021=0 1031=3")]
        [InlineData("|1011|1|1021|2|1031|3|1022|8|1032|9", "1011=1 1021=8 1031=9")]
        // A LINE with 1011 (7,8,9), 1012 (10,11,12) and 1013 (0,0,1), as AutoCAD saves it as R12.
        [InlineData(
            "|1011|7.0|1021|0.0|1031|0.0|1021|8.0|1031|9.0|1012|10.0|1022|0.0|1032|0.0|1022|11.0|1032|12.0"
                + "|1013|0.0|1023|0.0|1033|0.0|1023|0.0|1033|1.0",
            "1011=7 1021=8 1031=9 1012=10 1022=11 1032=12 1013=0 1023=0 1033=1"
        )]
        // The seed point of a hatch, and the matrix of R14_HATCH_DATA with its NAN.
        [InlineData(
            "|1000|ASC_SEEDPOINT|1011|10.0|1021|0.0|1031|0.0|1021|10.0|1031|0.0|1000|R14_HATCH_DATA|1000|181"
                + "|1011|1.0|1021|0.0|1031|NAN|1021|0.0|1031|0.0|1011|0.0|1021|0.0|1031|NAN|1021|1.0|1031|0.0",
            "1011=10 1021=10 1031=0 1011=1 1021=0 1031=0 1011=0 1021=1 1031=0"
        )]
        [InlineData("|1000|a|1021|5|1031|6|1000|b", "")]
        // A NAN that no later number replaces is nought.
        [InlineData("|1011|1|1021|2|1031|NAN", "1011=1 1021=2 1031=0")]
        public void APointOfExtendedData_IsReadAsAutoCadReadsIt(string data, string expected)
        {
            Assert.Equal(expected, Points(Converted(PointsLine(data))));
        }

        [Fact]
        public void APointOfExtendedData_IsKeptThroughR12AndBack()
        {
            const string held =
                "|1010|1|1020|2|1030|3|1011|7|1021|8|1031|9|1012|10|1022|11|1032|12|1013|0|1023|0|1033|1";
            DxfDatabase db = Converted(PointsLine(held.Replace("|1010|1|1020|2|1030|3", string.Empty)));
            string before = Points(db);
            var r12 = new MemoryStream();
            db.Save(r12, "AC1009");

            Assert.Equal(before, Points(Converted(Encoding.UTF8.GetString(r12.ToArray()))));
        }

        [Fact]
        public void ADrawingOfR12MovedAndOneSavedAsDwg_KeepThePoints()
        {
            string text = PointsLine(
                "|1011|7.0|1021|0.0|1031|0.0|1021|8.0|1031|9.0|1012|10.0|1022|0.0|1032|0.0|1022|11.0|1032|12.0"
            );

            DxfDatabase moved = Read(text);
            moved.ModelSpace.Single().TransformBy(GeoTransform3.Translation(new GeoVector3(100, 0, 0)));
            var saved = new MemoryStream();
            moved.Save(saved);

            Assert.Equal(
                "1011=107 1021=8 1031=9 1012=10 1022=11 1032=12",
                Points(Converted(Encoding.UTF8.GetString(saved.ToArray())))
            );

            var dwg = new MemoryStream();
            DwgWriter.Write(Read(text), dwg, "AC1032");
            dwg.Position = 0;

            Assert.Equal("1011=7 1021=8 1031=9 1012=10 1022=11 1032=12", Points(DwgReader.Open(dwg)));
        }

        // AutoCAD 2021 writes NAN among the numbers of extended data, and discards a drawing of a later version that holds it.
        [Fact]
        public void ANumberOfExtendedDataThatIsNone_IsNought()
        {
            DxfTypedValue[] held = Converted(PointsLine("|1040|-Infinity|1000|NAN"))
                .ModelSpace.Single()
                .GetXDataForApplication("ACAD")
                .ToArray();

            Assert.Equal(
                0.0,
                Convert.ToDouble(
                    held.Single(v => v.TypeCode == 1040).Value,
                    System.Globalization.CultureInfo.InvariantCulture
                )
            );
            Assert.Equal((object)"NAN", held.Last().Value);
        }

        // AutoCAD 2021 writes a block that holds dimensions before the pictures they name, which it reads in R12 and not
        // in a drawing of a later version ("Invalid Block Name:*D2").
        [Fact]
        public void ThePictureOfADimensionInABlock_IsDefinedBeforeThatBlock()
        {
            string Block(string name, int flags, string held) =>
                "0|BLOCK|8|0|2|" + name + "|70|" + flags + "|10|0|20|0|3|" + name + held + "|0|ENDBLK|8|0";
            string dimension = "|0|DIMENSION|8|0|2|*D2|10|0|20|5|11|5|21|5|70|0|13|0|23|0|14|10|24|0";
            string text = File(
                string.Empty,
                string.Empty,
                Pairs(Block("B", 0, dimension) + "|" + Block("*D2", 1, string.Empty)),
                Pairs("0|INSERT|5|A0|8|0|2|B|10|0|20|0")
            );

            byte[] saved;

            using (var stream = new MemoryStream())
            {
                Converted(text).Save(stream);
                saved = stream.ToArray();
            }

            List<string> names = UnitTest
                .Dwg.DwgAnswerKey.Parse(saved)
                .Where(r => r.Section == "BLOCKS" && r.Type == "BLOCK")
                .Select(r => r.Groups.First(g => g.Key == 2).Value)
                .ToList();

            Assert.InRange(names.IndexOf("*D2"), 0, names.IndexOf("B") - 1);
        }

        // AutoCAD 2021 gives the vertices of a 3D polyline that name no colour the polyline's as it reads R12, and its
        // AUDIT of a drawing of a later version counts each that has another.
        [Fact]
        public void AVertexOfA3dPolyline_TakesThePolylinesColour()
        {
            string text = File(
                string.Empty,
                string.Empty,
                string.Empty,
                Pairs(
                    "0|POLYLINE|5|A0|8|0|62|179|66|1|10|0|20|0|30|0|70|8"
                        + "|0|VERTEX|5|A1|8|0|10|0|20|0|30|0|70|32|0|VERTEX|5|A2|8|0|62|3|10|1|20|1|30|1|70|32"
                        + "|0|SEQEND|5|A3|8|0"
                )
            );

            byte[] saved;

            using (var stream = new MemoryStream())
            {
                Converted(text).Save(stream);
                saved = stream.ToArray();
            }

            Assert.Equal(
                new[] { "179", "3" },
                UnitTest
                    .Dwg.DwgAnswerKey.Parse(saved)
                    .Where(r => r.Type == "VERTEX")
                    .Select(r => r.Groups.Single(g => g.Key == 62).Value.Trim())
            );
        }

        [Fact]
        public void ADimensionStyleCopiedIntoR12HasEveryValue()
        {
            var source = new DxfDatabase("AC1032");
            var style = new DxfDimStyleTableRecord { Name = "SPARSE", Dimtxt = 2.5 };
            source.DimStyleTable.Add(style);
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(10, 0, 0),
                new GeoPoint3(5, 5, 0),
                "",
                null
            );
            var picture = new DxfBlockTableRecord { Name = "*D" };
            source.BlockTable.Add(picture);
            picture.AppendEntity(new DxfLine(new GeoPoint3(0, 5, 0), new GeoPoint3(10, 5, 0)));
            dimension.DimBlock = picture;
            source.ModelSpace.AppendEntity(dimension);
            dimension.DimensionStyle = style;
            // A style as a metric template writes it, without the values that are a new drawing's.
            string[] lines = source.ToText().Replace("\r", string.Empty).Split('\n');
            var sparse = new StringBuilder();
            bool within = false;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                within = lines[i].Trim() != "0" && (within || lines[i + 1] == "SPARSE");

                if (!within || !new[] { "40", "71", "143", "178" }.Contains(lines[i].Trim()))
                {
                    sparse.Append(lines[i]).Append('\n').Append(lines[i + 1]).Append('\n');
                }
            }

            source = DxfDatabase.Parse(sparse.ToString());
            DxfDatabase target = Read(
                File(string.Empty, Table("DIMSTYLE"), string.Empty, Pairs("0|LINE|8|0|10|0|20|0|11|1|21|0"))
            );

            source.WblockCloneObjects(source.ModelSpace.ToArray(), target.ModelSpace);

            DxfDimStyleTableRecord made = target.DimStyleTable["SPARSE"];
            int[] codes = made.Item.Groups.Select(g => (int)g.TypeCode).ToArray();
            Assert.All(new[] { 3, 4, 5, 6, 7, 40, 41, 71, 143, 178 }, code => Assert.Contains(code, codes));
        }

        [Fact]
        public void ADimensionThatAloneDrawsItsBlockSaysSo_AndOneWithNoMeasurementGivesMinusOne()
        {
            string Picture(string name) =>
                "0|BLOCK|8|0|2|"
                + name
                + "|70|1|10|0|20|0|30|0|3|"
                + name
                + "|0|LINE|8|0|10|0|20|0|11|9|21|0|0|ENDBLK|8|0|";
            string Dimension(string handle, string name, string rest) =>
                "0|DIMENSION|5|"
                + handle
                + "|8|0|2|"
                + name
                + "|10|0|20|5|11|4|21|5|70|0|"
                + rest
                + "13|0|23|0|14|9|24|0|";
            string text = File(
                string.Empty,
                string.Empty,
                Pairs((Picture("*D1") + Picture("*D2")).TrimEnd('|')),
                Pairs(
                    (
                        Dimension("A0", "*D1", string.Empty)
                        + Dimension("A1", "*D2", "42|9|")
                        + Dimension("A2", "*D2", "42|9|")
                    ).TrimEnd('|')
                )
            );

            DxfDimension[] made = Converted(text).ModelSpace.OfType<DxfDimension>().ToArray();

            string[] flags = made.Select(d => d.Item.Groups.Single(g => g.TypeCode == 70).Value.Trim()).ToArray();
            string[] measured = made.Select(d => d.Item.Groups.Single(g => g.TypeCode == 42).Value.Trim()).ToArray();
            Assert.Equal(new[] { "32", "0", "0" }, flags);
            Assert.Equal(
                new[] { -1.0, 9.0, 9.0 },
                measured.Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture))
            );
        }

        [Fact]
        public void EveryKindKeepsItsHandleLayerColorAndExtents()
        {
            DxfDatabase before = Read(All());
            DxfDatabase after = Converted(All());

            Assert.Equal("AC1032", after.Version);
            DxfEntity[] was = before.ModelSpace.ToArray();
            DxfEntity[] now = after.ModelSpace.ToArray();
            Assert.Equal(was.Select(e => e.GetType().Name), now.Select(e => e.GetType().Name));

            for (int i = 0; i < was.Length; i++)
            {
                Assert.Equal(was[i].Handle, now[i].Handle);
                Assert.Equal(was[i].Layer, now[i].Layer);
                Assert.Equal(was[i].ColorIndex, now[i].ColorIndex);
                Assert.Equal(was[i].GeometricExtents, now[i].GeometricExtents);
            }
        }

        [Fact]
        public void TheAttributeAndTheBlockAreKept()
        {
            DxfDatabase after = Converted(All());

            DxfBlockReference insert = after.ModelSpace.OfType<DxfBlockReference>().Single();
            Assert.Equal("value", insert.AttributeCollection.Single().TextString);
            Assert.Equal("A9", insert.AttributeCollection.Single().Handle);
            DxfBlockTableRecord block = after.BlockTable["B1"];
            Assert.Equal(new[] { "B0", "B1" }, block.Select(e => e.Handle));
            Assert.Equal(new GeoPoint3(2, 1, 0), block.Origin);
            Assert.Equal("*Model_Space", after.ModelSpace.Name);
            Assert.Equal("*Paper_Space", after.PaperSpace.Name);
        }

        [Fact]
        public void TheDrawingHasTheHandlesOwnersTablesAndLayoutsAVersionNeeds()
        {
            string text = Saved(Read(All()).ConvertR12("AC1032", out IReadOnlyList<string> said));
            DxfDatabase after = Read(text);

            Assert.Empty(said);
            Assert.Equal(new[] { "Model", "Layout1" }, after.Layouts.Select(l => l.LayoutName));
            Assert.True(after.LayerTable.Has("Walls"));
            Assert.True(after.LayerTable.Has("Ins"));
            Assert.True(after.DimStyleTable.Has("Standard"));
            Assert.Contains("AcDbBlockTableRecord", text);
            Assert.Contains("$HANDSEED", text);

            var handles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            string section = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "2" && i >= 2 && lines[i - 1] == "SECTION")
                {
                    section = lines[i + 1];
                }

                string code = lines[i].Trim();

                if (section != "HEADER" && (code == "5" || code == "105"))
                {
                    Assert.True(handles.Add(lines[i + 1].Trim()), "Two records of the handle " + lines[i + 1]);
                }
            }
        }

        [Fact]
        public void TheVersionAskedForIsNamed()
        {
            foreach (string version in new[] { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" })
            {
                DxfDatabase after = Converted(All(), version);
                Assert.Equal(version, after.Version);
                Assert.Equal(9, after.ModelSpace.Count());
            }
        }

        [Fact]
        public void ADrawingOfR12WithNoHandlesIsGivenThem()
        {
            string text = File(
                string.Empty,
                string.Empty,
                string.Empty,
                Pairs("0|LINE|8|0|10|0|20|0|11|1|21|1|0|POINT|8|0|10|2|20|2")
            );

            DxfDatabase after = Converted(text);

            Assert.All(after.ModelSpace, e => Assert.False(string.IsNullOrEmpty(e.Handle)));
            Assert.Equal(2, after.ModelSpace.Select(e => e.Handle).Distinct().Count());
        }

        private static string Poly(string handle, string head, params string[] vertices) =>
            "0|POLYLINE|5|"
            + handle
            + "|8|0|66|1|10|0|20|0|"
            + head
            + string.Concat(vertices.Select(v => "|0|VERTEX|8|0|" + v))
            + "|0|SEQEND|8|0";

        [Fact]
        public void TwoDimensionalPolylinesAreMadeLightweightWithTheirHandles()
        {
            string entities = string.Join(
                "|",
                Poly("C0", "30|7|39|2|70|1|40|1|41|1", "10|0|20|0|30|7|42|0.5", "10|10|20|0|30|7", "10|10|20|10|30|7"),
                Poly("C1", "30|0|70|0", "10|0|20|20|40|1|41|2", "10|10|20|20"),
                Poly("C2", "30|0|70|0|1001|MYAPP|1000|kept", "10|20|20|0", "10|30|20|0")
            );
            string text = File(string.Empty, Table("APPID", "2|MYAPP|70|0"), string.Empty, Pairs(entities));
            DxfDatabase before = Read(text);

            DxfDatabase after = Converted(text);

            DxfPolyline[] made = after.ModelSpace.OfType<DxfPolyline>().ToArray();
            Assert.Equal(new[] { "C0", "C1", "C2" }, made.Select(p => p.Handle));
            Assert.Equal(before.ModelSpace.Select(e => e.GeometricExtents), made.Select(e => e.GeometricExtents));
            Assert.True(made[0].Closed);
            Assert.Equal(7.0, made[0].Elevation, 6);
            Assert.Equal(2.0, made[0].Thickness, 6);
            Assert.Equal(0.5, made[0].GetBulgeAt(0), 6);
            Assert.Equal(1.0, made[0].GetStartWidthAt(1), 6);
            Assert.Equal(1.0, made[1].GetStartWidthAt(0), 6);
            Assert.Equal(2.0, made[1].GetEndWidthAt(0), 6);
            Assert.Equal("kept", made[2].GetXDataForApplication("MYAPP").Skip(1).Single().Value);
        }

        [Fact]
        public void FittedMeshAndThreeDimensionalPolylinesStayHeavy()
        {
            string entities = string.Join(
                "|",
                Poly("D0", "30|0|70|2", "10|0|20|0", "10|5|20|5|70|1", "10|10|20|0"),
                Poly(
                    "D1",
                    "30|0|70|4",
                    "10|0|20|10|70|16",
                    "10|5|20|18|70|16",
                    "10|10|20|10|70|16",
                    "10|0|20|10|70|8",
                    "10|10|20|10|70|8"
                ),
                Poly("D2", "30|0|70|8", "10|0|20|20|30|0|70|32", "10|5|20|25|30|5|70|32"),
                Poly(
                    "D3",
                    "30|0|70|16|71|2|72|2",
                    "10|0|20|30|70|64",
                    "10|5|20|30|70|64",
                    "10|0|20|35|70|64",
                    "10|5|20|35|70|64"
                ),
                Poly(
                    "D4",
                    "30|0|70|64|71|3|72|1",
                    "10|0|20|40|70|192",
                    "10|5|20|40|70|192",
                    "10|5|20|45|70|192",
                    "10|0|20|0|70|128|71|1|72|2|73|3"
                ),
                Poly("D5", "30|0|70|0", "10|20|20|0|1001|MYAPP|1000|vertex", "10|30|20|0")
            );
            string text = File(string.Empty, Table("APPID", "2|MYAPP|70|0"), string.Empty, Pairs(entities));
            DxfDatabase before = Read(text);

            DxfDatabase after = Converted(text);

            Assert.Equal(
                before.ModelSpace.Select(e => e.GetType().Name),
                after.ModelSpace.Select(e => e.GetType().Name)
            );
            Assert.DoesNotContain(after.ModelSpace, e => e is DxfPolyline);
            Assert.Equal(before.ModelSpace.Select(e => e.Handle), after.ModelSpace.Select(e => e.Handle));
            Assert.Equal(
                before.ModelSpace.Select(e => e.GeometricExtents),
                after.ModelSpace.Select(e => e.GeometricExtents)
            );
        }

        private static readonly string[] Dimensions =
        {
            "0|DIMENSION|5|E0|8|0|2|*D1|10|100|20|-10|11|50|21|-10|70|0|14|100|24|0",
            "0|DIMENSION|5|E1|8|0|2|*D1|10|2.5|20|47.5|11|-2.5|21|42.5|70|1|13|0|23|30|14|10|24|40",
            "0|DIMENSION|5|E2|8|0|2|*D1|10|10|20|100|11|12|21|106|70|2|13|0|23|100|14|10|24|100|15|0|25|100|16|7|26|107",
            "0|DIMENSION|5|E3|8|0|2|*D1|10|23.5|20|16.5|11|11.2|21|28|70|131|15|16.5|25|23.5|40|0",
            "0|DIMENSION|5|E4|8|0|2|*D1|10|20|20|20|11|30.75|21|28|70|132|15|23.9|25|23.1|40|0|1001|ACAD|1000|DSTYLE|1002|{|1070|288|1070|1|1070|5|1000|_DOT|1002|}",
            "0|DIMENSION|5|E5|8|0|2|*D1|10|12.9|20|103|11|12.4|21|105|70|5|13|10|23|100|14|7|24|107|15|0|25|100",
            "0|DIMENSION|5|E6|8|0|2|*D1|10|0|20|0|11|100|21|110.6|70|70|13|100|23|100|14|100|24|110",
        };

        private static string Dimensioned() =>
            File(
                string.Empty,
                Table("APPID", "2|ACAD|70|0")
                    + Table("DIMSTYLE", "2|Standard|70|0|40|1|41|0.5|5|_DOT", "2|Own|70|0|140|5|3|<> mm"),
                Pairs(
                    "0|BLOCK|8|0|2|*D1|70|1|10|0|20|0|30|0|3|*D1|0|LINE|8|0|10|0|20|0|11|100|21|0|0|ENDBLK|8|0"
                        + "|0|BLOCK|8|0|2|_DOT|70|0|10|0|20|0|30|0|3|_DOT|0|CIRCLE|8|0|10|0|20|0|40|0.5|0|ENDBLK|8|0"
                ),
                Pairs(string.Join("|", Dimensions))
            );

        [Fact]
        public void EveryDimensionKindKeepsItsPointsStyleAndOverrides()
        {
            DxfDatabase before = Read(Dimensioned());

            DxfDatabase after = Converted(Dimensioned());

            DxfDimension[] was = before.ModelSpace.OfType<DxfDimension>().ToArray();
            DxfDimension[] now = after.ModelSpace.OfType<DxfDimension>().ToArray();
            Assert.Equal(7, now.Length);
            Assert.Equal(was.Select(d => d.GetType().Name), now.Select(d => d.GetType().Name));
            Assert.Equal(was.Select(d => d.Handle), now.Select(d => d.Handle));
            Assert.Equal(was.Select(d => d.DimBlock?.Name), now.Select(d => d.DimBlock?.Name));
            Assert.Equal(was.Select(d => d.TextPosition), now.Select(d => d.TextPosition));
            Assert.Equal(
                was.Select(d => d.Measurement).Select(m => Math.Round(m, 6)),
                now.Select(d => Math.Round(d.Measurement, 6))
            );
            Assert.Equal(was[4].Dimblk?.Name, now[4].Dimblk?.Name);
            Assert.Equal("_DOT", now[4].Dimblk.Name);
            Assert.Equal(0.5, after.DimStyleTable["Standard"].Dimasz, 6);
            Assert.Equal(5.0, after.DimStyleTable["Own"].Dimtxt, 6);
            Assert.Equal("<> mm", after.DimStyleTable["Own"].Dimpost);
            Assert.Equal("_DOT", after.DimStyleTable["Standard"].Dimblk?.Name);
        }

        [Fact]
        public void ADimensionOfAConvertedDrawingIsCopiedIntoADrawingOfR2018()
        {
            DxfDatabase source = Converted(Dimensioned());
            var target = new DxfDatabase("AC1032");

            source.WblockCloneObjects(source.ModelSpace.ToArray(), target.ModelSpace);

            Assert.Equal(7, target.ModelSpace.OfType<DxfDimension>().Count());
        }

        [Fact]
        public void APaperSpaceViewportKeepsItsView()
        {
            string viewport =
                "0|VIEWPORT|5|F0|67|1|8|0|10|100|20|50|30|0|40|200|41|100|68|1|69|1|1001|ACAD|1000|MVIEW|1002|{|1070|16"
                + "|1010|0|1020|0|1030|0|1010|0|1020|0|1030|1|1040|0|1040|100|1040|59|1040|43|1040|50|1040|0|1040|0"
                + "|1070|0|1070|100|1070|1|1070|3|1070|0|1070|0|1070|0|1070|0|1040|0|1040|0|1040|0|1040|10|1040|10"
                + "|1040|10|1040|10|1070|0|1002|{|1003|Hidden|1002|}|1002|}"
                + "|0|LINE|5|F1|67|1|8|0|10|0|20|0|11|200|21|0";
            string text = File(
                string.Empty,
                Table("APPID", "2|ACAD|70|0") + Table("LAYER", "2|Hidden|70|0|62|7|6|Continuous"),
                string.Empty,
                Pairs(viewport)
            );
            DxfDatabase before = Read(text);

            DxfDatabase after = Converted(text);

            DxfViewport was = before.PaperSpace.OfType<DxfViewport>().Single();
            DxfViewport now = after.PaperSpace.OfType<DxfViewport>().Single();
            Assert.Equal("F0", now.Handle);
            Assert.Equal(was.ViewCenter, now.ViewCenter);
            Assert.Equal(was.ViewHeight, now.ViewHeight, 6);
            Assert.Equal(was.Width, now.Width, 6);
            Assert.Equal(was.Height, now.Height, 6);
            Assert.Contains("\n331\n", Saved(after).Replace("\r", string.Empty).Replace("  ", string.Empty));
            Assert.Single(after.PaperSpace.OfType<DxfLine>());
        }

        [Fact]
        public void TheValuesTheHeaderLeavesOutAreAutoCadsOwn()
        {
            DxfDatabase after = Converted(All());

            Assert.Equal(0.2, after.Textsize, 6);
            Assert.Equal(DxfMeasurementValue.English, after.Measurement);
            Assert.Equal(0, (int)after.Insunits);
        }

        [Fact]
        public void TheValuesTheHeaderGivesAreKept()
        {
            string header = Pairs("9|$TEXTSIZE|40|4|9|$LTSCALE|40|10|9|$CLAYER|8|Walls|9|$EXTMIN|10|1|20|2|30|0");

            DxfDatabase after = Converted(File(header, string.Empty, Pairs(Block), Pairs(Kinds)));

            Assert.Equal(4.0, after.Textsize, 6);
            Assert.Equal(10.0, after.Ltscale, 6);
            Assert.Equal("Walls", after.Clayer);
        }

        [Fact]
        public void TextOfACodePageIsKept()
        {
            string text = File(
                Pairs("9|$DWGCODEPAGE|3|ANSI_1258"),
                string.Empty,
                string.Empty,
                Pairs("0|TEXT|5|A1|8|L\u00f4p|10|0|20|0|40|3|1|caf\u00e9")
            );
            var cp = Encoding.GetEncoding(1258);
            DxfDatabase database = DxfDatabase.Open(new MemoryStream(cp.GetBytes(text)));

            DxfDatabase after = database.ConvertR12("AC1032", out _);

            DxfDBText made = after.ModelSpace.OfType<DxfDBText>().Single();
            Assert.Equal("caf\u00e9", made.TextString);
            Assert.Equal("L\u00f4p", made.Layer);
        }

        [Fact]
        public void AStyleTheDrawingHasNotIsReadAsStandard()
        {
            string text = File(
                string.Empty,
                string.Empty,
                string.Empty,
                Pairs("0|TEXT|5|A1|8|0|10|0|20|0|40|3|1|a|7|NoSuch")
            );

            DxfDatabase after = Read(text).ConvertR12("AC1032", out IReadOnlyList<string> said);

            Assert.Equal("Standard", after.ModelSpace.OfType<DxfDBText>().Single().TextStyleName);
            Assert.Single(said);
        }

        [Fact]
        public void EveryShapeFileStyleIsKeptThoughNoneHasAName()
        {
            string tables = Table(
                "STYLE",
                "2||70|1|40|0|41|1|50|0|71|0|42|2.5|3|one.shx|4|",
                "2||70|1|40|0|41|1|50|0|71|0|42|2.5|3|two.shx|4|"
            );
            string text = Saved(
                Read(File(string.Empty, tables, string.Empty, string.Empty)).ConvertR12("AC1032", out _)
            );

            Assert.Contains("one.shx", text);
            Assert.Contains("two.shx", text);
        }

        [Fact]
        public void AnOverrideNamingAHandleTheDrawingHasNotIsLeftOut()
        {
            // AutoCAD writes DIMTXSTY of an override by a handle, and no table record of R12 has one: its AUDIT then
            // reports "XData Handle Unknown".
            string dimension =
                "0|DIMENSION|5|E0|8|0|2|*D1|10|20|20|0|11|10|21|20|70|1|13|0|23|0|14|20|24|0"
                + "|1001|ACAD|1000|DSTYLE|1002|{|1070|340|1005|21|1070|40|1040|3|1002|}";
            string text = File(string.Empty, string.Empty, string.Empty, Pairs(dimension));

            DxfDatabase made = Read(text).ConvertR12("AC1032", out IReadOnlyList<string> said);
            string saved = Saved(made).Replace("\r\n", "\n");

            Assert.DoesNotContain("1005\n21\n", saved);
            Assert.DoesNotContain("1070\n340\n", saved);
            Assert.Contains("1040\n3", saved);
            Assert.Single(said);
        }

        [Fact]
        public void TheDimensionVariablesLeftOutAreAutoCadsOwnAndNoStyleIsBrought()
        {
            // AutoCAD 2021 converts a file of LINEs alone with its imperial dimension variables and the style Standard.
            DxfDatabase after = Converted(All());

            Assert.Equal(0.18, after.Dimtxt, 9);
            Assert.Equal(0.18, after.Dimasz, 9);
            Assert.Equal(0.09, after.Dimgap, 9);
            Assert.Equal(4, after.Dimdec);
            Assert.False(after.DimStyleTable.Has("ISO-25"));
        }

        [Fact]
        public void WhatIsChangedBeforeTheConversionIsInTheConvertedDrawing()
        {
            DxfDatabase database = Read(All());
            database.ModelSpace.OfType<DxfLine>().Single().ColorIndex = 5;

            DxfDatabase after = database.ConvertR12("AC1032", out _);

            Assert.Equal(5, after.ModelSpace.OfType<DxfLine>().Single().ColorIndex);
        }

        private static string Named(string name, int radius, bool closed = true) =>
            Pairs("0|BLOCK|8|0|2|" + name + "|70|0|10|0|20|0|3|" + name + "|0|CIRCLE|8|0|10|0|20|0|40|" + radius)
            + (closed ? Pairs("0|ENDBLK|8|0") : string.Empty);

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABlockWithoutItsEndIsClosedAndKept(bool last)
        {
            string blocks = last ? Named("C", 20) + Named("B", 10, false) : Named("B", 10, false) + Named("C", 20);
            string text = File(string.Empty, string.Empty, blocks, string.Empty);

            DxfDatabase made = Read(text).ConvertR12("AC1032", out IReadOnlyList<string> said);

            Assert.Equal(10, Assert.IsType<DxfCircle>(Assert.Single(made.BlockTable["B"])).Radius, 9);
            Assert.Equal(20, Assert.IsType<DxfCircle>(Assert.Single(made.BlockTable["C"])).Radius, 9);
            Assert.Contains(said, s => s.Contains("ENDBLK"));
        }

        [Fact]
        public void OfTwoBlocksOfOneNameOneIsKeptAndItIsSaid()
        {
            string text = File(string.Empty, string.Empty, Named("B", 10) + Named("B", 20), string.Empty);

            DxfDatabase made = Read(text).ConvertR12("AC1032", out IReadOnlyList<string> said);
            string saved = Saved(made).Replace("\r\n", "\n");

            Assert.Equal(1, made.BlockTable.Count(b => b.Name == "B"));
            Assert.Equal(
                Read(text).BlockTable["B"].OfType<DxfCircle>().Select(c => c.Radius),
                made.BlockTable["B"].OfType<DxfCircle>().Select(c => c.Radius)
            );
            Assert.Contains(said, s => s.Contains("B") && s.Contains("block"));
            Assert.Equal(1, saved.Split(new[] { "\nCIRCLE\n" }, StringSplitOptions.None).Length - 1);
        }

        [Theory]
        [InlineData("FFFFFFFFFFFFFFFF")]
        [InlineData("FFFFFFFFFFFFFF00")]
        public void AHandleSeedNoDrawingCanHaveIsPassedOver(string seed)
        {
            string text = File(
                Pairs("9|$HANDLING|70|1|9|$HANDSEED|5|" + seed),
                string.Empty,
                string.Empty,
                Pairs("0|LINE|5|1|8|0|10|0|20|0|11|1|21|0|0|LINE|5|2|8|0|10|0|20|1|11|1|21|1")
            );

            DxfDatabase made = Converted(text);

            Assert.Equal(new[] { "1", "2" }, made.ModelSpace.Select(e => e.Handle));
            Assert.Empty(made.Audit(false).Repairs);
        }

        [Theory]
        [InlineData("8000000000000000")]
        [InlineData("FFFFFFFF00000000")]
        public void AHandleTheDwgWriterHasRoomForIsKept(string handle)
        {
            string text = File(
                string.Empty,
                string.Empty,
                string.Empty,
                Pairs("0|LINE|5|" + handle + "|8|0|10|0|20|0|11|1|21|0")
            );
            var dwg = new MemoryStream();

            DwgWriter.Write(Read(text).ConvertR12("AC1032", out _), dwg, "AC1032");

            dwg.Position = 0;
            Assert.Equal(handle, Assert.Single(DwgReader.Open(dwg).ModelSpace).Handle);
        }

        [Theory]
        [InlineData("FFFFFFFF00000001")]
        [InlineData("FFFFFFFFFFFFFFFF")]
        public void RecoverGivesAHandleBeyondTheLimitANewOne(string handle)
        {
            string text = File(
                Pairs("9|$HANDLING|70|1|9|$HANDSEED|5|FFFFFFFFFFFFFFFF"),
                string.Empty,
                string.Empty,
                Pairs("0|LINE|5|A0|8|0|10|0|20|0|11|1|21|0|0|LINE|5|" + handle + "|8|0|10|0|20|1|11|1|21|1")
            );

            DxfDatabase made = DxfDatabase.Recover(
                new MemoryStream(new UTF8Encoding(false).GetBytes(text)),
                out DxfRepairReport report
            );

            Assert.Equal(new[] { "A0", "A1" }, made.ModelSpace.Select(e => e.Handle));
            Assert.Contains(report.Repairs, r => r.Message.Contains(handle) && r.Message.Contains("no room"));
            DwgWriter.Write(made.ConvertR12("AC1032", out _), new MemoryStream(), "AC1032");
        }

        [Fact]
        public void AHandleThatLeavesNoRoomStopsTheConversion()
        {
            string text = File(
                string.Empty,
                string.Empty,
                string.Empty,
                Pairs("0|LINE|5|FFFFFFFFFFFFFFFF|8|0|10|0|20|0|11|1|21|0")
            );

            Assert.Throws<OverflowException>(() => Read(text).ConvertR12("AC1032", out _));
        }

        [Fact]
        public void HandlesGivenTwiceAreRenumberedAndItIsSaidOnce()
        {
            string line = "0|LINE|5|A0|8|0|10|0|20|0|11|1|21|0|";
            string text = File(string.Empty, string.Empty, string.Empty, Pairs(line + line + line.TrimEnd('|')));

            DxfDatabase made = Read(text).ConvertR12("AC1032", out IReadOnlyList<string> said);

            Assert.Equal(3, made.ModelSpace.Select(e => e.Handle).Distinct().Count());
            Assert.Single(said, s => s.Contains("handle"));
        }

        [Fact]
        public void AnObjectsSectionTheFileHasIsSaidToBeLeftOut()
        {
            string text =
                File(string.Empty, string.Empty, string.Empty, string.Empty).Replace("0\nEOF\n", string.Empty)
                + Section("OBJECTS", Pairs("0|DICTIONARY|5|C|330|0|100|AcDbDictionary"))
                + Pairs("0|EOF");

            Read(text).ConvertR12("AC1032", out IReadOnlyList<string> said);

            Assert.Single(said, s => s.Contains("OBJECTS"));
        }

        [Fact]
        public void AFileWithoutAHeaderHasTheTextSizeAndDimensionAssociativityOfAutoCad()
        {
            string text = Section("ENTITIES", Pairs("0|LINE|8|0|10|0|20|0|11|1|21|0")) + Pairs("0|EOF");

            DxfDatabase made = Converted(text);

            Assert.Equal(0.2, made.Textsize, 9);
            Assert.Equal("1", made.GetHeader("$DIMASSOC").Single().Value.ToString().Trim());
        }

        [Fact]
        public void AViewportOfAnotherProgramIsGivenAViewDirection()
        {
            string viewport = "0|VIEWPORT|67|1|8|0|10|100|20|50|30|0|40|200|41|100|68|1|69|2";
            string text = Saved(
                Read(File(string.Empty, string.Empty, string.Empty, Pairs(viewport))).ConvertR12("AC1032", out _)
            );

            string unix = text.Replace("\r\n", "\n");
            int at = unix.IndexOf("\nVIEWPORT\n", StringComparison.Ordinal);
            string record = unix.Substring(at, unix.IndexOf("\n  0\n", at + 1, StringComparison.Ordinal) - at);
            Assert.Contains("\n 36\n1", record);
        }

        [Fact]
        public void AttributesAndTheirDefinitionsAreLockedInPlaceAsAutoCadHasThem()
        {
            string[] lines = Saved(Read(All()).ConvertR12("AC1032", out _))
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var locks = new List<string>();
            string type = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0")
                {
                    type = lines[i + 1];
                }
                else if (lines[i].Trim() == "280" && (type == "ATTRIB" || type == "ATTDEF"))
                {
                    locks.Add(type + " " + lines[i + 1].Trim());
                }
            }

            Assert.Contains("ATTRIB 1", locks);
            Assert.Contains("ATTDEF 1", locks);
        }

        [Fact]
        public void TheSourceDrawingIsLeftAsItWas()
        {
            DxfDatabase database = Read(All());
            string was = Saved(database);

            database.ConvertR12("AC1032", out _);

            Assert.Equal(was, Saved(database));
            Assert.Equal("AC1009", database.Version);
        }

        [Fact]
        public void ADrawingOfALaterVersionIsRefused()
        {
            var database = new DxfDatabase("AC1032");

            Assert.Throws<InvalidOperationException>(() => database.ConvertR12("AC1032", out _));
        }

        [Fact]
        public void ARecordR12HasNotStopsTheConversion()
        {
            string text = File(
                string.Empty,
                string.Empty,
                string.Empty,
                Pairs("0|LWPOLYLINE|8|0|90|2|70|0|10|0|20|0|10|1|20|1")
            );

            var error = Assert.Throws<NotSupportedException>(() => Read(text).ConvertR12("AC1032", out _));

            Assert.Contains("LWPOLYLINE", error.Message);
        }

        [Fact]
        public void TheCommandsOfALaterVersionAreTakenInTheConvertedDrawing()
        {
            DxfDatabase after = Converted(All());

            after.ModelSpace.AppendEntity(new DxfMText { Contents = "x" });
            var lwpolyline = new DxfPolyline();
            lwpolyline.AddVertexAt(0, new GeoPoint2(0, 0), 0, 0, 0);
            lwpolyline.AddVertexAt(1, new GeoPoint2(1, 1), 0, 0, 0);
            after.ModelSpace.AppendEntity(lwpolyline);

            Assert.Contains("LWPOLYLINE", Saved(after));
        }

        [Fact]
        public void ASaveAsR12SaysWhichNamesItWritesOtherwise()
        {
            var database = new DxfDatabase("AC1032");
            database.LayerTable.Add(new DxfLayerTableRecord { Name = "My layer (1)" });
            database.LayerTable.Add(new DxfLayerTableRecord { Name = "Plain" });

            IReadOnlyList<string> said = database.Save(new MemoryStream(), "AC1009");

            string names = Assert.Single(said, s => s.StartsWith("Names AC1009", StringComparison.Ordinal));
            Assert.Contains("My layer (1) as MY_LAYER__1_", names);
            Assert.DoesNotContain("Plain", names);
        }

        [Fact]
        public void ADwgIsNotWrittenOfAHandleThatLeavesNoRoom_AndASeedThatLeavesNoneIsPassedOver()
        {
            string Text(string seed, string handle) =>
                File(
                    Pairs("9|$HANDSEED|5|" + seed),
                    string.Empty,
                    string.Empty,
                    Pairs("0|LINE|5|" + handle + "|8|0|10|0|20|0|11|1|21|0")
                );

            var bytes = new MemoryStream();
            DwgWriter.Write(DxfDatabase.Parse(Text("FFFFFFFFFFFFFFFF", "A")), bytes, "AC1032");
            Assert.Single(DwgReader.Open(new MemoryStream(bytes.ToArray())).ModelSpace);

            DxfDatabase full = DxfDatabase.Parse(Text("5", "FFFFFFFFFFFFFFFF"));
            NotSupportedException refused = Assert.Throws<NotSupportedException>(() =>
                DwgWriter.Write(full, new MemoryStream(), "AC1032")
            );
            Assert.Contains("leaves no room", refused.Message);
        }

        // A linetype goes with what is copied into R12, the text of a complex one left out, as SAVEAS to R12 leaves it.
        [Fact]
        public void CloneIntoR12_TakesTheLinetype_AComplexOneAsItsDashes()
        {
            string gas = Pairs(
                "0|LTYPE|100|AcDbSymbolTableRecord|100|AcDbLinetypeTableRecord|2|GAS|70|0|3|Gas line|72|65|73|3|40|9.0|"
                    + "49|5.0|74|0|49|-2.0|74|2|75|0|340|0|46|1.0|50|0.0|44|0.0|45|0.0|9|GAS|49|-2.0|74|0"
            );
            DxfDatabase source = Converted(File(string.Empty, string.Empty, string.Empty, string.Empty));
            string end = Pairs("0|ENDTAB|0|TABLE|2|LAYER");
            string text = string.Join(
                "\n",
                Saved(source).Replace("\r", string.Empty).Split('\n').Select(l => l.TrimStart())
            );
            Assert.Contains(end, text);
            DxfDatabase later = Read(text.Replace(end, gas + end));
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            later.ModelSpace.AppendEntity(line);
            line.Linetype = "GAS";
            string solid = Table("LTYPE", "2|CONTINUOUS|70|0|3||72|65|73|0|40|0.0");
            DxfDatabase target = Read(File(string.Empty, solid, string.Empty, string.Empty));

            later.WblockCloneObjects(new DxfEntity[] { line }, target.ModelSpace);

            string written = Saved(target);
            Assert.Equal("GAS", Assert.Single(Read(written).ModelSpace).Linetype);
            Assert.Equal(3, Read(written).LinetypeTable["GAS"].NumDashes);
            Assert.DoesNotContain("\n340\n", written.Replace("\r", string.Empty));
        }
    }
}
