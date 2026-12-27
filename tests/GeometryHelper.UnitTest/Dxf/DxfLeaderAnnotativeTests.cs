using System;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    // A LEADER made annotative, as AutoCAD 2021's setpropertyvalue and -OBJECTSCALE wrote the same leaders.
    public class DxfLeaderAnnotativeTests
    {
        private static (DxfDatabase Database, DxfLeader Leader) Made(string cannoscale)
        {
            var database = new DxfDatabase("AC1032");
            var scales = database.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");

            foreach (double units in new[] { 2.0, 50.0 })
            {
                string name = "1:" + units.ToString(System.Globalization.CultureInfo.InvariantCulture);

                if (!scales.HasContext(name))
                {
                    scales.AddContext(
                        new DxfAnnotationScale
                        {
                            Name = name,
                            PaperUnits = 1.0,
                            DrawingUnits = units,
                        }
                    );
                }
            }

            database.Cannoscale = cannoscale;
            var leader = new DxfLeader();
            leader.AppendVertex(new GeoPoint3(0, 0, 0));
            leader.AppendVertex(new GeoPoint3(20, 30, 0));
            leader.AppendVertex(new GeoPoint3(40, 30, 0));
            database.ModelSpace.AppendEntity(leader);
            return (database, leader);
        }

        private static DxfAnnotationScale Scale(DxfDatabase database, string name) =>
            (DxfAnnotationScale)
                database.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").GetContext(name);

        // The contexts as "scale default: groups after the scale", in the order of their dictionary.
        private static string[] Contexts(DxfDatabase database, string handle)
        {
            using (var stream = new MemoryStream())
            {
                database.Save(stream);
                string[] lines = System.Text.Encoding.UTF8.GetString(stream.ToArray()).Split('\n');
                var objects = Enumerable
                    .Range(0, lines.Length / 2)
                    .Select(i => (Code: lines[2 * i].Trim(), Value: lines[2 * i + 1].TrimEnd('\r')))
                    .ToList();
                var found = new System.Collections.Generic.List<string>();

                for (int i = 0; i < objects.Count; i++)
                {
                    if (objects[i].Code != "0" || objects[i].Value != "ACDB_LEADEROBJECTCONTEXTDATA_CLASS")
                    {
                        continue;
                    }

                    int end = i + 1;

                    while (end < objects.Count && objects[end].Code != "0")
                    {
                        end++;
                    }

                    var groups = objects.GetRange(i, end - i);
                    int at = groups.FindIndex(g => g.Code == "340");
                    var values = groups
                        .Skip(at + 1)
                        .Select(g =>
                            g.Code.Trim()
                            + "="
                            + Math.Round(double.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture), 3)
                                .ToString(System.Globalization.CultureInfo.InvariantCulture)
                        );
                    found.Add(groups.First(g => g.Code == "290").Value.Trim() + ": " + string.Join(" ", values));
                }

                return found.ToArray();
            }
        }

        private const string Points =
            "70=3 10=0 20=0 30=0 10=20 20=30 30=0 10=40 20=30 30=0 11=1 21=0 31=0 290=1 12=0 22=0 32=0 13=0 23=0 33=0";

        [Fact]
        public void MadeAnnotativeItHoldsAContextOfItsVerticesAndSizesOfTheSheet()
        {
            var (database, leader) = Made("1:50");
            leader.Dimscale = 3;
            leader.Dimasz = 0.5;
            leader.Dimtxt = 0.25;

            leader.Annotative = DxfAnnotativeStates.True;

            Assert.Equal(DxfAnnotativeStates.True, leader.Annotative);
            Assert.Equal((0.0, 0.03, 0.015), (leader.Dimscale, leader.Dimasz, Math.Round(leader.Dimtxt, 9)));
            Assert.Equal(new[] { "1: " + Points }, Contexts(database, leader.Handle));
        }

        [Fact]
        public void AScaleAddedIsGivenTheSamePointsAndTheDefaultTakenAwayLeavesIt()
        {
            var (database, leader) = Made("1:2");
            leader.Annotative = DxfAnnotativeStates.True;

            leader.AddContext(Scale(database, "1:50"));

            Assert.Equal(new[] { "1: " + Points, "0: " + Points }, Contexts(database, leader.Handle));
            leader.RemoveContext(Scale(database, "1:2"));
            Assert.Equal(new[] { "1: " + Points }, Contexts(database, leader.Handle));
            leader.Annotative = DxfAnnotativeStates.False;
            Assert.Equal((50.0, 0.09), (leader.Dimscale, leader.Dimasz));
            Assert.Empty(Contexts(database, leader.Handle));
        }

        [Fact]
        public void AMoveTurnsAndCarriesEveryContext()
        {
            var (database, leader) = Made("1:2");
            leader.Annotative = DxfAnnotativeStates.True;
            leader.AddContext(Scale(database, "1:50"));

            leader.TransformBy(GeoTransform3.Translation(new GeoVector3(0, 200, 0)));
            leader.TransformBy(
                GeoTransform3.RotationAxis(new GeoPoint3(0, 0, 0), new GeoVector3(0, 0, 1), Math.PI / 2)
            );
            leader.TransformBy(GeoTransform3.Scaling(new GeoPoint3(0, 0, 0), 2.0));

            const string Moved =
                "70=3 10=-400 20=0 30=0 10=-460 20=40 30=0 10=-460 20=80 30=0 11=0 21=1 31=0 290=1 12=0 22=0 32=0 13=0 23=0 33=0";
            Assert.Equal(new[] { "1: " + Moved, "0: " + Moved }, Contexts(database, leader.Handle));
        }

        [Fact]
        public void AVertexMovedIsMovedInTheDefaultContextAlone()
        {
            var (database, leader) = Made("1:2");
            leader.Annotative = DxfAnnotativeStates.True;
            leader.AddContext(Scale(database, "1:50"));

            leader.SetVertexAt(2, new GeoPoint3(60, 30, 0));

            string[] contexts = Contexts(database, leader.Handle);
            Assert.Contains("10=60 20=30", contexts[0]);
            Assert.Equal("0: " + Points, contexts[1]);
        }

        // A copy of an INSERT into another drawing brings the block's definition, and the contexts of the LEADER in it with
        // it: without them the LEADER keeps its flag and shows at no scale.
        [Fact]
        public void ALeaderInABlockCopiedToAnotherDrawingKeepsItsScales()
        {
            var (database, leader) = Made("1:2");
            var block = new DxfBlockTableRecord { Name = "HOLD" };
            database.BlockTable.Add(block);
            var held = new DxfLeader();
            held.AppendVertex(new GeoPoint3(0, 0, 0));
            held.AppendVertex(new GeoPoint3(20, 30, 0));
            block.AppendEntity(held);
            held.Annotative = DxfAnnotativeStates.True;
            held.AddContext(Scale(database, "1:50"));
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            database.ModelSpace.AppendEntity(insert);
            var other = new DxfDatabase("AC1032");

            database.WblockCloneObjects(new DxfEntity[] { insert }, other.ModelSpace);

            DxfLeader copied = other.BlockTable["HOLD"].OfType<DxfLeader>().Single();
            Assert.Equal(new[] { "1:2", "1:50" }, copied.GetContexts().Select(c => c.Name).OrderBy(n => n.Length));
        }

        [Theory]
        [InlineData("AC1018")]
        [InlineData("AC1015")]
        public void ADrawingOlderThanR2007TakesNoAnnotativeLeader(string version)
        {
            var database = new DxfDatabase(version);
            var leader = new DxfLeader();
            leader.AppendVertex(new GeoPoint3(0, 0, 0));
            leader.AppendVertex(new GeoPoint3(20, 30, 0));
            database.ModelSpace.AppendEntity(leader);

            Assert.Throws<InvalidOperationException>(() => leader.Annotative = DxfAnnotativeStates.True);
        }
    }
}
