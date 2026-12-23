using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A drawing with regions saved in another version (<see cref="DxfDatabase.Save(Stream, string)"/>): each region's ACIS data
    /// is read and written again as the version writes it, SAT text up to R2010 and SAB in the data store from R2013, so the
    /// regions go from one form to the other and keep their shape, where a body of the data store was left out going below R2013.
    /// </summary>
    public class DxfRegionVersionTests
    {
        private static readonly Tolerance Tol = Tolerance.Default;

        private static readonly string[] Versions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        public static IEnumerable<object[]> Pairs() =>
            Versions.SelectMany(from => Versions.Where(to => to != from).Select(to => new object[] { from, to }));

        // The schema of the sheet previews as AutoCAD 2021 writes it in a drawing with no body: it is number 0, and its
        // four properties have the schemas 1 to 4.
        private static string Previews()
        {
            string section =
                "0|SECTION|2|ACDSDATA|70|2|71|8|0|ACDSSCHEMA|90|0|1|AcDb_Thumbnail_Schema|2|AcDbDs::ID|280|10|91|8"
                + "|2|Thumbnail_Data|280|15|91|0";
            string[] names = { "TreatedAsObjectData", "Legacy", "IndexedProperty", "HandleAttribute" };

            for (int i = 0; i < names.Length; i++)
            {
                section += "|0|ACDSSCHEMA|90|" + (i + 1) + "|1|AcDbDs::" + names[i] + "Schema|2|AcDbDs::" + names[i];
            }

            using (var stream = new MemoryStream())
            {
                new DxfDatabase("AC1032").Save(stream);
                string text = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
                // A record of a preview stands in the section, as AutoCAD writes one.
                section += "|0|ACDSRECORD|90|0|2|AcDbDs::ID|280|10|320|0|2|Thumbnail_Data|280|15|94|0";
                int end = text.LastIndexOf("0\nEOF", StringComparison.Ordinal);
                end = text.LastIndexOf('\n', end) + 1;
                return text.Insert(end, (section + "|0|ENDSEC").Replace('|', '\n') + "\n");
            }
        }

        // The numbers in group 90 of the data records of ACIS data, against the number of its schema.
        private static void NamesItsSchema(byte[] dxf, int records)
        {
            string[] lines = Encoding.UTF8.GetString(dxf).Replace("\r\n", "\n").Split('\n');
            var held = new List<List<KeyValuePair<string, string>>>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "0")
                {
                    held.Add(new List<KeyValuePair<string, string>>());
                }

                held.LastOrDefault()?.Add(new KeyValuePair<string, string>(lines[i].Trim(), lines[i + 1].Trim()));
            }

            List<KeyValuePair<string, string>> schema = Assert.Single(held, r =>
                r[0].Value == "ACDSSCHEMA" && r.Any(g => g.Key == "1" && g.Value == "AcDb3DSolid_ASM_Data")
            );
            string number = schema.First(g => g.Key == "90").Value;

            // No schema follows a record of data.
            Assert.True(
                held.FindLastIndex(r => r[0].Value == "ACDSSCHEMA") < held.FindIndex(r => r[0].Value == "ACDSRECORD")
            );
            Assert.NotEqual("0", number);
            Assert.All(schema.Where(g => g.Key == "95"), g => Assert.Equal(number, g.Value));

            var data = held.Where(r => r[0].Value == "ACDSRECORD" && r.Any(g => g.Value == "ASM_Data")).ToList();
            Assert.Equal(records, data.Count);
            Assert.All(data, r => Assert.Equal(number, r.First(g => g.Key == "90").Value));
        }

        [Theory]
        [InlineData("AC1032")]
        [InlineData("AC1027")]
        public void ARegionInADrawingOfSheetPreviews_NamesTheSchemaOfItsData(string version)
        {
            DxfDatabase db = DxfDatabase.Parse(Previews());
            DxfRegionShape disc = DxfRegionShape.Create(
                new DxfCurve[] { new DxfCircle(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), 10) },
                null,
                Tol
            );
            db.ModelSpace.AppendEntity(DxfUnknownEntity.CreateRegion(disc, db));

            byte[] first;

            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                first = stream.ToArray();
            }

            NamesItsSchema(first, 1);

            db = DxfDatabase.Open(new MemoryStream(first));
            db.ModelSpace.OfType<DxfUnknownEntity>().Single().TransformBy(GeoTransform3.Scaling(2.0));

            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                NamesItsSchema(stream.ToArray(), 1);
            }
        }

        private static DxfDatabase Drawing(string version)
        {
            var database = new DxfDatabase(version);
            DxfRegionShape box = DxfRegionShape.Create(
                new DxfCurve[]
                {
                    new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(40, 0, 0)),
                    new DxfLine(new GeoPoint3(40, 0, 0), new GeoPoint3(40, 30, 0)),
                    new DxfLine(new GeoPoint3(40, 30, 0), new GeoPoint3(0, 30, 0)),
                    new DxfLine(new GeoPoint3(0, 30, 0), new GeoPoint3(0, 0, 0)),
                },
                null,
                Tol
            );
            DxfRegionShape disc(double x, double radius) =>
                DxfRegionShape.Create(
                    new DxfCurve[] { new DxfCircle(new GeoPoint3(x, 15, 0), new GeoVector3(0, 0, 1), radius) },
                    null,
                    Tol
                );

            // A notch of an arc, a face with a hole, and two faces far apart.
            foreach (
                DxfRegionShape shape in new[]
                {
                    DxfRegionShape.Subtract(new[] { box }, new[] { disc(40, 10) }, Tol),
                    DxfRegionShape.Subtract(new[] { box }, new[] { disc(20, 5) }, Tol),
                    DxfRegionShape.Unite(new[] { box, disc(100, 10) }, Tol),
                }
            )
            {
                database.ModelSpace.AppendEntity(DxfUnknownEntity.CreateRegion(shape, database));
            }

            return database;
        }

        private static DxfDatabase Reopened(DxfDatabase database, string version, out IReadOnlyList<string> said)
        {
            using (var stream = new MemoryStream())
            {
                said = database.Save(stream, version);
                return DxfDatabase.Parse(Encoding.UTF8.GetString(stream.ToArray()));
            }
        }

        private static double[] Areas(DxfDatabase database) =>
            database
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Select(r => Math.Round(r.GetRegionShape().Area, 6))
                .ToArray();

        [Theory]
        [MemberData(nameof(Pairs))]
        public void RegionsSavedInAnotherVersion_KeepTheirShapes_AndSayNothingOfThem(string from, string to)
        {
            DxfDatabase database = Drawing(from);

            DxfDatabase saved = Reopened(database, to, out IReadOnlyList<string> said);

            Assert.Equal(to, saved.Version);
            Assert.Equal(Areas(database), Areas(saved));
            Assert.DoesNotContain(said, s => s.Contains("REGION"));
            DxfUnknownEntity[] regions = saved.ModelSpace.OfType<DxfUnknownEntity>().ToArray();
            Assert.Equal(new[] { 1, 2, 2 }, regions.Select(r => r.GetRegionShape().Loops.Count).ToArray());
            Assert.Equal(AcisFormat.For(to).Binary, regions.All(r => r.Groups.Any(g => g.TypeCode == 2)));
        }

        [Theory]
        [InlineData("AC1032", "AC1015")]
        [InlineData("AC1027", "AC1024")]
        public void RegionsOfTheDataStore_GoingBelowR2013_AreSatInTheEntity_AndTheStoreIsGone(string from, string to)
        {
            DxfDatabase saved = Reopened(Drawing(from), to, out _);

            Assert.DoesNotContain("ACDSDATA", saved.ToText());
            Assert.All(saved.ModelSpace.OfType<DxfUnknownEntity>(), r =>
                Assert.Contains(r.Groups, g => g.TypeCode == 1)
            );
        }

        [Theory]
        [InlineData("AC1015", "AC1027")]
        [InlineData("AC1024", "AC1032")]
        public void RegionsOfSat_GoingToR2013AndLater_AreRecordsOfTheDataStore_ByTheirHandles(string from, string to)
        {
            DxfDatabase saved = Reopened(Drawing(from), to, out _);

            string text = saved.ToText();
            Assert.Contains("ACDSDATA", text);
            Assert.Equal(3, DataRecords(text));
            Assert.All(saved.ModelSpace.OfType<DxfUnknownEntity>(), r => Assert.NotNull(r.GetRegionShape()));
        }

        /// <summary>How many records of the data store hold the data of an entity (name its handle, group 320).</summary>
        private static int DataRecords(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            int count = 0;

            for (int i = 0; i + 1 < lines.Length; i++)
            {
                if (lines[i].Trim() == "0" && lines[i + 1].Trim() == "ACDSRECORD")
                {
                    for (int j = i + 2; j + 1 < lines.Length && lines[j].Trim() != "0"; j += 2)
                    {
                        if (lines[j].Trim() == "320")
                        {
                            count++;
                            break;
                        }
                    }
                }
            }

            return count;
        }
    }
}
