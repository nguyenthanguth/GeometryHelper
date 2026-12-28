using System;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The vertices of an annotative LEADER and its hook line. AutoCAD 2021's SetVertexAt, AppendVertex and RemoveLastVertex
    /// changed the context of the scale CANNOSCALE names alone; its DWG of a hooked leader holds no vertex for the hook,
    /// which its DXF lists before the last.
    /// </summary>
    public class DxfLeaderScaleVertexTests
    {
        private static GeoPoint3 P(double x, double y) => new GeoPoint3(x, y, 0);

        [Fact]
        public void AVertexMoved_ChangesTheContextOfTheCurrentScaleAlone()
        {
            var (database, leader) = Made("1:50");
            leader.Annotative = DxfAnnotativeStates.True;
            leader.AddContext(Scale(database, "1:100"));
            database.Cannoscale = "1:100";

            leader.SetVertexAt(1, P(20, 90));

            Assert.Equal(new[] { "0,0 20,30 40,30", "0,0 20,90 40,30" }, Points(database, leader));
        }

        [Fact]
        public void AVertexAdded_AndTakenOut_ChangeTheContextOfTheCurrentScaleAlone()
        {
            var (database, leader) = Made("1:50");
            leader.Annotative = DxfAnnotativeStates.True;
            leader.AddContext(Scale(database, "1:100"));
            database.Cannoscale = "1:100";

            leader.AppendVertex(P(60, 90));
            Assert.Equal(new[] { "0,0 20,30 40,30", "0,0 20,30 40,30 60,90" }, Points(database, leader));

            leader.RemoveLastVertex();
            Assert.Equal(new[] { "0,0 20,30 40,30", "0,0 20,30 40,30" }, Points(database, leader));
        }

        [Fact]
        public void APlaneSet_LaysEveryContextInIt()
        {
            var (database, leader) = Made("1:50");
            leader.Annotative = DxfAnnotativeStates.True;
            leader.AddContext(Scale(database, "1:100"));
            database.Cannoscale = "1:100";
            leader.SetVertexAt(1, P(20, 90));
            database.Cannoscale = "1:50";

            leader.SetPlane(new GeoPlane3(new GeoPoint3(0, 0, 5), GeoVector3.ZAxis));

            Assert.Equal(new[] { "0,0,5 20,30,5 40,30,5", "0,0,5 20,90,5 40,30,5" }, Points(database, leader, true));
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void ADwgOfAHookedDxfLeader_HoldsNoVertexForTheHook(string version)
        {
            DxfDatabase database = Hooked(out string handle);
            var dwg = new MemoryStream();

            DwgWriter.Write(database, dwg, version);
            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg.ToArray()));

            DxfLeader leader = read.ModelSpace.OfType<DxfLeader>().Single();
            Assert.True(leader.HasHookLine);
            Assert.Equal(2, leader.NumVertices);
            Assert.Equal((P(0, 0), P(769.375, 800)), (leader.FirstVertex, leader.LastVertex));
        }

        [Fact]
        public void AVertexOfAHookedLeader_ChangesTheContext_NotTheHookLine()
        {
            DxfDatabase database = Hooked(out string handle);
            DxfLeader leader = database.ModelSpace.OfType<DxfLeader>().Single();
            leader.Annotative = DxfAnnotativeStates.True;

            leader.SetVertexAt(2, P(900, 900));

            Assert.Equal(new[] { "0,0 900,900" }, Points(database, leader));
        }

        // A leader of three vertices read from a DWG has no hook vertex: none is left out of a context it is given.
        [Fact]
        public void ADwgLeaderMadeAnnotative_KeepsEveryVertex()
        {
            DxfDatabase database = Hooked(out _);
            DxfLeader leader = database.ModelSpace.OfType<DxfLeader>().Single();
            leader.SetVertexAt(1, P(300, 500));
            var dwg = new MemoryStream();
            DwgWriter.Write(database, dwg, "AC1032");
            DxfDatabase read = DwgReader.Open(new MemoryStream(dwg.ToArray()));
            DxfLeader again = read.ModelSpace.OfType<DxfLeader>().Single();
            Assert.Equal(3, again.NumVertices);
            Assert.True(again.HasHookLine);

            again.Annotative = DxfAnnotativeStates.True;

            Assert.Equal(new[] { "0,0 300,500 769.375,800" }, Points(read, again));
        }

        // AutoCAD 2021 answered HasHookLine false once AppendVertex or SetVertexAt made the last segment of a hooked leader
        // lie along its horizontal direction: kept, the vertex before would be taken for the hook's and left out of a DWG.
        [Theory]
        [InlineData("append", "0,0 769.375,800 900,800")]
        [InlineData("set", "0,0 300,800 900,800")]
        [InlineData("remove", "0,0 300,500 500,500")]
        public void ADwgLeaderWhoseLastSegmentIsMadeLevel_KeepsEveryVertexInItsDwg(string edit, string expected)
        {
            DxfDatabase database = Hooked(out _);
            DxfDatabase read = ThroughDwg(database);
            DxfLeader leader = read.ModelSpace.OfType<DxfLeader>().Single();
            Assert.True(leader.HasHookLine);

            if (edit == "append")
            {
                leader.AppendVertex(P(900, 800));
            }
            else if (edit == "set")
            {
                leader.AppendVertex(P(900, 1000));
                leader.SetVertexAt(1, P(300, 800));
                leader.SetVertexAt(2, P(900, 800));
            }
            else
            {
                leader.AppendVertex(P(900, 1000));
                leader.SetVertexAt(1, P(300, 500));
                leader.SetVertexAt(2, P(500, 500));
                leader.AppendVertex(P(600, 900));
                leader.RemoveLastVertex();
            }

            Assert.False(leader.HasHookLine);
            DxfLeader again = ThroughDwg(read).ModelSpace.OfType<DxfLeader>().Single();
            string vertices = string.Join(
                " ",
                Enumerable
                    .Range(0, again.NumVertices)
                    .Select(i => again.VertexAt(i))
                    .Select(v => string.Format(CultureInfo.InvariantCulture, "{0},{1}", v.X, v.Y))
            );
            Assert.Equal(expected, vertices);
        }

        // AutoCAD 2021 writes no 75 in its DXF of a leader without a hook line, and reads one without it as a leader without:
        // LIST said "Hook Line: Off" of a hooked leader whose 75 was taken out too (check C47).
        [Fact]
        public void ALeaderOfNoGroup75_HasNoHookLine()
        {
            string text = Hooked(out _).ToText().Replace("\r", string.Empty);
            int flag = text.IndexOf(
                "\n 75\n1\n",
                text.IndexOf("\nAcDbLeader\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            Assert.True(flag > 0);

            DxfDatabase read = DxfDatabase.Parse(text.Remove(flag, "\n 75\n1".Length));

            Assert.False(read.ModelSpace.OfType<DxfLeader>().Single().HasHookLine);
        }

        [Fact]
        public void ADwgLeaderWithoutAHook_HasNoHookLine()
        {
            var database = new DxfDatabase("AC1032");
            var leader = new DxfLeader();
            leader.AppendVertex(P(0, 0));
            leader.AppendVertex(P(8, 20));
            leader.AppendVertex(P(20, 20));
            database.ModelSpace.AppendEntity(leader);

            DxfDatabase read = ThroughDwg(database);

            Assert.False(read.ModelSpace.OfType<DxfLeader>().Single().HasHookLine);
        }

        private static DxfDatabase ThroughDwg(DxfDatabase database)
        {
            var dwg = new MemoryStream();
            DwgWriter.Write(database, dwg, "AC1032");
            return DwgReader.Open(new MemoryStream(dwg.ToArray()));
        }

        private static (DxfDatabase Database, DxfLeader Leader) Made(string cannoscale)
        {
            var database = new DxfDatabase("AC1032");
            AddScales(database);
            database.Cannoscale = cannoscale;
            var leader = new DxfLeader();
            leader.AppendVertex(P(0, 0));
            leader.AppendVertex(P(20, 30));
            leader.AppendVertex(P(40, 30));
            database.ModelSpace.AppendEntity(leader);
            return (database, leader);
        }

        // A leader as AutoCAD 2021's DXF holds one of a hook: its words' MTEXT, and the hook's start listed before the end.
        private static DxfDatabase Hooked(out string handle)
        {
            var database = new DxfDatabase("AC1032");
            AddScales(database);
            database.Cannoscale = "1:50";
            var words = new DxfMText
            {
                Location = P(770, 800),
                Contents = "words",
                TextHeight = 125,
            };
            database.ModelSpace.AppendEntity(words);
            var leader = new DxfLeader();
            leader.AppendVertex(P(0, 0));
            leader.AppendVertex(P(644.375, 800));
            leader.AppendVertex(P(769.375, 800));
            database.ModelSpace.AppendEntity(leader);
            leader.Annotation = words;
            handle = leader.Handle;
            string text = database.ToText().Replace("\r", "");
            int at = text.IndexOf("\nAcDbLeader\n", StringComparison.Ordinal);
            int flag = text.IndexOf("\n 75\n0\n", at, StringComparison.Ordinal);
            text = text.Substring(0, flag) + "\n 75\n1\n" + text.Substring(flag + "\n 75\n0\n".Length);
            return DxfDatabase.Parse(text);
        }

        private static void AddScales(DxfDatabase database)
        {
            var scales = database.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");

            foreach (double units in new[] { 50.0, 100.0 })
            {
                string name = "1:" + units.ToString(CultureInfo.InvariantCulture);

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
        }

        private static DxfAnnotationScale Scale(DxfDatabase database, string name) =>
            (DxfAnnotationScale)
                database.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES").GetContext(name);

        // The points of each context of the database's one leader, in the order of the file.
        private static string[] Points(DxfDatabase database, DxfLeader leader, bool heights = false)
        {
            string[] lines = database.ToText().Replace("\r", "").Split('\n');
            var found = new System.Collections.Generic.List<string>();
            bool context = false;
            bool inside = false;
            var points = new System.Collections.Generic.List<string>();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();
                string value = lines[i + 1].Trim();

                if (code == "0")
                {
                    if (context)
                    {
                        found.Add(string.Join(" ", points));
                    }

                    context = value == "ACDB_LEADEROBJECTCONTEXTDATA_CLASS";
                    inside = false;
                    points.Clear();
                }
                else if (context && code == "340")
                {
                    inside = true;
                }
                else if (inside && code == "10")
                {
                    points.Add(Round(value));
                }
                else if (inside && code == "20")
                {
                    points[points.Count - 1] += "," + Round(value);
                }
                else if (inside && code == "30" && heights)
                {
                    points[points.Count - 1] += "," + Round(value);
                }
            }

            return found.ToArray();

            static string Round(string value) =>
                Math.Round(double.Parse(value, CultureInfo.InvariantCulture), 3).ToString(CultureInfo.InvariantCulture);
        }
    }
}
