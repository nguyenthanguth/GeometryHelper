using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Export;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Solids and surfaces carried between the versions of a DXF and a DWG. The drawings were made by AutoCAD 2021 from
    /// shapes drawn by a script.
    /// </summary>
    public class DwgBodiesBetweenVersionsTests
    {
        private static DxfDatabase Key(string name) =>
            DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key(name), false));

        private static int Solids(DxfDatabase database) =>
            database.ModelSpace.Count(entity => entity.DxfName == "3DSOLID");

        private static DxfDatabase ThroughDwg(DxfDatabase database, string version)
        {
            var written = new MemoryStream();
            DwgWriter.Write(database, written, version);
            return DwgReader.Open(new MemoryStream(written.ToArray(), false));
        }

        // A box with a circle imprinted on its top and a cylinder with a line imprinted on its side.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void ImprintedSolids_AreInADwgOfEveryVersion(string version)
        {
            Assert.Equal(2, Solids(ThroughDwg(Key("imprint_AC1021"), version)));
        }

        private static readonly string[] Modelled = { "3DSOLID", "REVOLVEDSURFACE", "LOFTEDSURFACE", "SWEPTSURFACE" };

        private static string[] Bodies(DxfDatabase database) =>
            database
                .ModelSpace.Where(entity => Modelled.Contains(entity.DxfName))
                .Select(entity => entity.DxfName)
                .ToArray();

        // turned: splines, a rational one, an elliptical arc and a spline ending on the axis turned about it, and two
        // crossed cylinders. lofted: a loft of two circles and a circle swept along an arc and along a spline.
        [Theory]
        [InlineData("turned_AC1015", "AC1021")]
        [InlineData("turned_AC1015", "AC1024")]
        [InlineData("turned_AC1015", "AC1032")]
        [InlineData("turned_AC1021", "AC1015")]
        [InlineData("turned_AC1032", "AC1015")]
        [InlineData("turned_AC1032", "AC1021")]
        [InlineData("lofted_AC1015", "AC1021")]
        [InlineData("lofted_AC1015", "AC1032")]
        [InlineData("lofted_AC1032", "AC1015")]
        [InlineData("lofted_AC1032", "AC1018")]
        [InlineData("lofted_AC1032", "AC1021")]
        public void EverySolidAndSurface_IsInADwgOfAnotherVersion(string drawing, string version)
        {
            DxfDatabase database = Key(drawing);

            Assert.Equal(Bodies(database), Bodies(ThroughDwg(database, version)));
        }

        // The exact spline surfaces of the turned splines, worked out from ACIS 4.00, are those AutoCAD writes in R2007.
        [Fact]
        public void TheSurfaceOfATurnedSpline_IsTheOneAutoCadMakesOfIt()
        {
            double[][] made = Surfaces(ThroughDwg(Key("turned_AC1015"), "AC1021"));
            double[][] key = Surfaces(Key("turned_AC1021"));

            Assert.Equal(4, key.Length);
            Assert.Equal(key.Length, made.Length);

            for (int i = 0; i < key.Length; i++)
            {
                Assert.Equal(key[i].Length, made[i].Length);

                for (int j = 0; j < key[i].Length; j++)
                {
                    Assert.Equal(key[i][j], made[i][j], 6);
                }
            }
        }

        // The numbers of each nurbs surface of a body, from "full nurbs" to the end of its record: the points, the fit
        // tolerance and the lists.
        private static double[][] Surfaces(DxfDatabase database)
        {
            var surfaces = new List<double[]>();
            string[] lines = database.ToText().Replace("\r", string.Empty).Split('\n');
            var sat = new StringBuilder();

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                if (lines[i].Trim() == "1" || lines[i].Trim() == "3")
                {
                    foreach (char c in lines[i + 1])
                    {
                        sat.Append(c > 32 && c < 127 ? (char)(159 - c) : c);
                    }

                    sat.Append('\n');
                }
            }

            string[] records = sat.ToString().Split('#');

            foreach (string record in records.Where(record => record.Contains("rot_spl_sur")))
            {
                string surface = record.Substring(record.LastIndexOf("full nurbs", StringComparison.Ordinal));
                var numbers = new List<double>();

                foreach (string word in surface.Split(new[] { ' ', '\n', '^' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (Numbers.TryRead(word, out double number))
                    {
                        numbers.Add(number);
                    }
                }

                surfaces.Add(numbers.ToArray());
            }

            return surfaces.ToArray();
        }

        // The history of a solid holds its spline as the entity in the bits of its version: AutoCAD 2021 reads one of R2018
        // in a drawing of R2007 without end, so it is left out and named there.
        [Theory]
        [InlineData("AC1021", false)]
        [InlineData("AC1024", false)]
        [InlineData("AC1032", true)]
        public void AHistoryWithASpline_IsNotCarriedBackFromR2018(string version, bool kept)
        {
            var written = new MemoryStream();
            Key("history_AC1032").Save(written, version);
            string text = Encoding.UTF8.GetString(written.ToArray()).Replace("\r", string.Empty);

            Assert.Equal(kept, text.Contains("\nACSH_HISTORY_CLASS\n  5\n"));
        }

        // An empty drawing AutoCAD saved with ISOLINES 12 and DISPSILH 1, which are in the header of a DWG.
        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1021")]
        [InlineData("AC1032")]
        public void IsolinesAndDispsilh_OfADwgHeader_AreReadAndWritten(string version)
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("isolines_AC1032"), false));

            DxfDatabase again = ThroughDwg(database, version);

            Assert.Equal(12, database.Isolines);
            Assert.Equal(12, again.Isolines);
            Assert.Equal("1", again.Variable("DISPSILH").Trim());
        }

        // ISOLINES is in no DXF AutoCAD writes: set in such a drawing it is a variable of the objects, and the header of the
        // DWG takes it from there.
        [Fact]
        public void IsolinesSetInADrawingWithoutItInItsHeader_GoIntoTheHeaderOfADwg()
        {
            DxfDatabase database = Key("imprint_AC1021");
            database.Isolines = 12;

            Assert.Equal(12, ThroughDwg(database, "AC1032").File.DwgIsolines);
        }

        // Two lines and a solid of the material Global, a line of ByBlock and one of ByLayer.
        [Fact]
        public void TheMaterialsGlobalAndByBlockOfADwg_AreRead()
        {
            DxfDatabase database = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg("materials_AC1032"), false));
            string text = database.ToText().Replace("\r", string.Empty);
            string entities = text.Substring(text.IndexOf("\nENTITIES\n", StringComparison.Ordinal));
            entities = entities.Substring(0, entities.IndexOf("\nENDSEC\n", StringComparison.Ordinal));

            Assert.Equal(3, entities.Split(new[] { "\n347\n" }, StringSplitOptions.None).Length - 1);
        }
    }
}
