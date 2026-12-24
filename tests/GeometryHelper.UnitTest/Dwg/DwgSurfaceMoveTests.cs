using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// The extruded, revolved, lofted and swept surfaces are moved, turned, mirrored and scaled with their matrices, their
    /// vectors and the curves they were made from, as AutoCAD 2021 moves them.
    /// </summary>
    /// <remarks>
    /// AutoCAD 2021 made the drawings and then, on copies, its own TransformBy of every entity. surfmove_curves holds them
    /// made from ellipses, an elliptic arc, polylines, a helix, a loft along a path and one to a point; surfmove_arcs from
    /// arcs, with arcs and ellipses as sweep paths; surfkinds from splines through fit points with their three choices of
    /// knots, lofts to a point and between guides, a loft with a region among its sections, revolves that touch their axis
    /// and a sweep along a whole ellipse.
    /// </remarks>
    public class DwgSurfaceMoveTests
    {
        [Theory]
        [InlineData("surfmove_curves", "AC1032", "turn3")]
        [InlineData("surfmove_curves", "AC1024", "mirror")]
        [InlineData("surfmove_curves", "AC1024", "scale")]
        [InlineData("surfmove_arcs", "AC1024", "mirror")]
        [InlineData("surfmove_arcs", "AC1024", "mirx")]
        public void AMovedSurface_KeepsWhatAutoCadKeeps(string name, string release, string turn)
        {
            DxfDatabase db = Open(name, release);
            List<DxfUnknownEntity> surfaces = Built(db);
            Assert.NotEmpty(surfaces);

            foreach (DxfUnknownEntity surface in surfaces)
            {
                surface.TransformBy(Turn(turn));
            }

            AssertAsIn(Key(name, turn, release), Text(db), surfaces.Select(s => s.Handle), 1e-6);
        }

        [Theory]
        [InlineData("mirror")]
        [InlineData("scale")]
        public void ASurfaceOfAFitSpline_OfGuides_OrAlongAWholeEllipse_KeepsWhatAutoCadKeeps(string turn)
        {
            // The tangents of a spline fitted with chord knots keep their length under a scale, those with the root of the
            // chord take its root and those with uniform knots the whole of it; the guides of a loft mirror as its sections
            // do and not as the path of a sweep. Scaled along, the tangents made AutoCAD's body after a change of Height
            // 17 312 mm2 for the 15 732 mm2 of its own.
            DxfDatabase db = Open("surfkinds", "AC1032");
            List<DxfUnknownEntity> surfaces = Built(db);
            var moved = new List<string>();
            var refused = new List<string>();

            foreach (DxfUnknownEntity surface in surfaces)
            {
                try
                {
                    surface.TransformBy(Turn(turn));
                    moved.Add(surface.Handle);
                }
                catch (NotSupportedException)
                {
                    refused.Add(surface.Handle);
                }
            }

            Assert.Equal("158", string.Join(",", refused)); // the loft that keeps a region as ACIS text
            Assert.Equal(11, moved.Count);
            AssertAsIn(Key("surfkinds", turn, "AC1032"), Text(db), moved, 1e-6);
        }

        [Fact]
        public void AMovedSurfaceWrittenAsADwg_ReadsBackAsAutoCadHasIt()
        {
            DxfDatabase db = Open("surfmove_curves", "AC1032");
            List<DxfUnknownEntity> surfaces = Built(db);

            foreach (DxfUnknownEntity surface in surfaces)
            {
                surface.TransformBy(Turn("turn3"));
            }

            byte[] dwg = DwgWriter.ToDwg(db, "AC1032", out IDictionary<string, int> leftOut);

            Assert.DoesNotContain(leftOut.Keys, k => k.EndsWith("SURFACE", StringComparison.Ordinal));
            AssertAsIn(
                Key("surfmove_curves", "turn3", "AC1032"),
                DwgReader.ToDxf(dwg),
                surfaces.Select(s => s.Handle),
                1e-6
            );
        }

        [Theory]
        [InlineData("surfmove_curves", "AC1032")]
        [InlineData("surfmove_arcs", "AC1024")]
        public void AThousandMovesThereAndBack_PileUpNoError(string name, string release)
        {
            DxfDatabase db = Open(name, release);
            List<DxfUnknownEntity> surfaces = Built(db);
            byte[] before = Text(db);
            var there = GeoTransform3.Translation(new GeoVector3(1.0, 1.0, 1.0));
            var back = GeoTransform3.Translation(new GeoVector3(-1.0, -1.0, -1.0));

            foreach (DxfUnknownEntity surface in surfaces)
            {
                for (int i = 0; i < 1000; i++)
                {
                    surface.TransformBy(there);
                    surface.TransformBy(back);
                }
            }

            AssertAsIn(before, Text(db), surfaces.Select(s => s.Handle), 1e-9);
        }

        [Fact]
        public void ASurfaceMovedByNothing_IsAsItWas()
        {
            DxfDatabase db = Open("surfmove_curves", "AC1032");
            string before = db.ToText();

            foreach (DxfUnknownEntity surface in Built(db))
            {
                surface.TransformBy(GeoTransform3.Identity);
            }

            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void ASurfaceScaledMoreOneWayThanAnother_IsRefused_AndNothingIsWritten()
        {
            DxfDatabase db = Open("surfmove_curves", "AC1032");
            string before = db.ToText();

            foreach (DxfUnknownEntity surface in Built(db))
            {
                NotSupportedException refused = Assert.Throws<NotSupportedException>(() =>
                    surface.TransformBy(GeoTransform3.Scaling(2.0, 1.0, 1.0))
                );
                Assert.Contains("eCannotScaleNonUniformly", refused.Message);
            }

            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void ASurfaceThatKeepsACurveOfAKindNotRead_IsRefused_AndNothingIsWritten()
        {
            // The type of the line an extrusion was made from (19) is changed to one the library knows nothing of.
            string text = System
                .Text.Encoding.UTF8.GetString(DwgAnswerKey.Key("surfmove_arcs_none_AC1024"))
                .Replace("\r\n", "\n");
            int at = text.IndexOf("\n100\nAcDbExtrudedSurface\n", StringComparison.Ordinal);
            int type = text.IndexOf("\n 90\n", at, StringComparison.Ordinal) + 5;
            int end = text.IndexOf('\n', type);
            DxfDatabase db = DxfDatabase.Parse(text.Substring(0, type) + "       99" + text.Substring(end));
            DxfUnknownEntity surface = Built(db).First(s => s.DxfName == "EXTRUDEDSURFACE");
            string before = db.ToText();

            NotSupportedException refused = Assert.Throws<NotSupportedException>(() =>
                surface.TransformBy(Turn("turn3"))
            );

            Assert.Contains("EXTRUDEDSURFACE", refused.Message);
            Assert.Equal(before, db.ToText());
        }

        [Fact]
        public void AnInsertOfABlockOfSurfaces_ExplodesIntoThemWhereItPutsThem()
        {
            DxfDatabase db = Open("surfmove_curves", "AC1032");
            List<DxfUnknownEntity> surfaces = Built(db);
            var block = new DxfBlockTableRecord { Name = "SURFACES" };
            db.BlockTable.Add(block);
            db.WblockCloneObjects(surfaces.Cast<DxfEntity>().ToList(), block);
            var insert = new DxfBlockReference(new GeoPoint3(100, 0, 0), block)
            {
                ScaleFactors = new GeoVector3(2, 2, 2),
                Rotation = 0.5,
            };
            db.ModelSpace.AppendEntity(insert);
            GeoTransform3 placing =
                GeoTransform3.Translation(new GeoVector3(100, 0, 0))
                * GeoTransform3.RotationZ(0.5)
                * GeoTransform3.Scaling(2, 2, 2);

            // The solid the drawing holds too comes out of the INSERT with them and is left aside.
            List<DxfUnknownEntity> parts = insert
                .Explode()
                .Cast<DxfUnknownEntity>()
                .Where(p => p.DxfName != "3DSOLID")
                .ToList();

            Assert.Equal(surfaces.Count, parts.Count);

            foreach (DxfUnknownEntity part in parts)
            {
                db.ModelSpace.AppendEntity(part);
            }

            foreach (DxfUnknownEntity surface in surfaces)
            {
                surface.TransformBy(placing);
            }

            byte[] text = Text(db);
            Dictionary<string, DwgAnswerKey.Record> records = Records(text);

            for (int i = 0; i < parts.Count; i++)
            {
                AssertSame(records[surfaces[i].Handle], records[parts[i].Handle], 1e-9, true);
            }

            // Scaled unlike along its axes, the surfaces are left out, as AutoCAD's EXPLODE leaves them.
            insert.ScaleFactors = new GeoVector3(2, 3, 1);
            Assert.Empty(insert.Explode());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SurfacesBoundFromAReference_ExplodeWhereItsBasePointAndItsInsertPutThem(bool insertBind)
        {
            DxfDatabase source = Open("surfmove_curves", "AC1032");
            source.Insbase = new GeoPoint3(10, 20, 30);
            var target = new DxfDatabase("AC1032");
            DxfBlockTableRecord block = target.AttachXref("surfaces.dxf", "surfaces");
            target.BindXref(block, source, insertBind);

            AssertExplodedWhereMoved(
                source,
                target,
                new DxfBlockReference(new GeoPoint3(100, 0, 0), block)
                {
                    ScaleFactors = new GeoVector3(2, 2, 2),
                    Rotation = 0.5,
                },
                GeoTransform3.Translation(new GeoVector3(100, 0, 0))
                    * GeoTransform3.RotationZ(0.5)
                    * GeoTransform3.Scaling(2, 2, 2)
                    * GeoTransform3.Translation(new GeoVector3(-10, -20, -30))
            );
        }

        [Fact]
        public void SurfacesOfADrawingInInches_ExplodeScaledByTheUnitsOfTheirBlock()
        {
            DxfDatabase source = Open("surfmove_curves", "AC1032");
            source.Insunits = DxfUnits.Inches;
            var target = new DxfDatabase("AC1032") { Insunits = DxfUnits.Millimeters };
            DxfBlockTableRecord block = target.Insert("B", source, true);
            var insert = new DxfBlockReference(new GeoPoint3(0, 0, 0), block);
            target.ModelSpace.AppendEntity(insert);
            Assert.Equal(25.4, insert.UnitFactor, 12);
            insert.ScaleFactors = new GeoVector3(25.4, 25.4, 25.4);

            AssertExplodedWhereMoved(source, target, insert, GeoTransform3.Scaling(25.4, 25.4, 25.4));
        }

        [Fact]
        public void SurfacesClonedIntoAnotherDrawing_AreMovedThereAsInTheirOwn()
        {
            DxfDatabase source = Open("surfmove_curves", "AC1032");
            var target = new DxfDatabase("AC1032");
            List<DxfUnknownEntity> surfaces = Built(source);
            List<DxfUnknownEntity> copies = source
                .WblockCloneObjects(surfaces.Cast<DxfEntity>().ToList(), target.ModelSpace)
                .Cast<DxfUnknownEntity>()
                .ToList();

            for (int i = 0; i < copies.Count; i++)
            {
                surfaces[i].TransformBy(Turn("turn3"));
                copies[i].TransformBy(Turn("turn3"));
            }

            AssertSameSurfaces(source, surfaces, target, copies);
        }

        private static void AssertExplodedWhereMoved(
            DxfDatabase source,
            DxfDatabase target,
            DxfBlockReference insert,
            GeoTransform3 placing
        )
        {
            if (insert.BlockTableRecord != null && !target.ModelSpace.Contains(insert))
            {
                target.ModelSpace.AppendEntity(insert);
            }

            // The solid the drawing holds too comes out of the INSERT with them and is left aside.
            List<DxfUnknownEntity> parts = insert
                .Explode()
                .Cast<DxfUnknownEntity>()
                .Where(p => p.DxfName != "3DSOLID")
                .ToList();
            List<DxfUnknownEntity> surfaces = Built(source);
            Assert.Equal(surfaces.Count, parts.Count);

            for (int i = 0; i < parts.Count; i++)
            {
                target.ModelSpace.AppendEntity(parts[i]);
                surfaces[i].TransformBy(placing);
            }

            AssertSameSurfaces(source, surfaces, target, parts);
        }

        private static void AssertSameSurfaces(
            DxfDatabase source,
            List<DxfUnknownEntity> surfaces,
            DxfDatabase target,
            List<DxfUnknownEntity> others
        )
        {
            Dictionary<string, DwgAnswerKey.Record> expected = Records(Text(source));
            Dictionary<string, DwgAnswerKey.Record> actual = Records(Text(target));
            Assert.NotEmpty(others);

            for (int i = 0; i < others.Count; i++)
            {
                AssertSame(expected[surfaces[i].Handle], actual[others[i].Handle], 1e-9, true);
            }
        }

        [Fact]
        public void ADrawingOfSurfacesInsertedAtAPlace_PutsThemThere()
        {
            DxfDatabase source = Open("surfmove_curves", "AC1032");
            var target = new DxfDatabase("AC1032");
            GeoTransform3 placing = Turn("scale");

            target.Insert(placing, source, true);

            List<DxfUnknownEntity> put = Built(target);
            List<DxfUnknownEntity> surfaces = Built(source);
            Assert.Equal(surfaces.Count, put.Count);

            foreach (DxfUnknownEntity surface in surfaces)
            {
                surface.TransformBy(placing);
            }

            Dictionary<string, DwgAnswerKey.Record> wanted = Records(Text(source));
            Dictionary<string, DwgAnswerKey.Record> made = Records(Text(target));

            for (int i = 0; i < put.Count; i++)
            {
                AssertSame(wanted[surfaces[i].Handle], made[put[i].Handle], 1e-9, true);
            }
        }

        [Theory]
        [InlineData("AC1032", "AC1024")]
        [InlineData("AC1024", "AC1032")]
        public void ASurfaceInsertedIntoADrawingOfAnotherVersion_IsAsAutoCadSavesItThere(string from, string to)
        {
            // The splines the surfaces were made from have flags and a choice of knots from R2013: the curves are written
            // as AutoCAD 2021 writes them in the version they go to.
            var source = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("surfspline_" + from)));
            var target = new DxfDatabase(to);

            target.Insert(Turn("turn3"), source, true);

            Assert.Empty(target.CopyWarnings);
            var wanted = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("surfspline_" + to)));

            foreach (DxfUnknownEntity surface in Built(wanted))
            {
                surface.TransformBy(Turn("turn3"));
            }

            AssertInOrder(Text(wanted), Text(target), 1e-6);
        }

        [Theory]
        [InlineData("AC1032", "AC1024")]
        [InlineData("AC1024", "AC1032")]
        public void ASurfaceSavedInAnotherVersion_HasTheCurvesOfThatVersion(string from, string to)
        {
            var db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key("surfspline_" + from)));
            var saved = new MemoryStream();

            db.Save(saved, to);

            AssertInOrder(DwgAnswerKey.Key("surfspline_" + to), saved.ToArray(), 1e-6);

            byte[] dwg = DwgWriter.ToDwg(db, to, out IDictionary<string, int> leftOut);
            Assert.DoesNotContain(leftOut.Keys, k => k.EndsWith("SURFACE", StringComparison.Ordinal));
            AssertInOrder(DwgAnswerKey.Key("surfspline_" + to), DwgReader.ToDxf(dwg), 1e-6);
        }

        [Fact]
        public void ATransformedCopyOfASurface_IsMoved_AndItsOriginalIsNot()
        {
            DxfDatabase db = Open("surfmove_arcs", "AC1024");
            byte[] before = Text(db);

            foreach (DxfUnknownEntity surface in Built(db))
            {
                var copy = (DxfUnknownEntity)surface.GetTransformedCopy(Turn("mirx"));
                db.ModelSpace.AppendEntity(copy);
                byte[] made = Text(db);

                AssertSame(
                    Records(Key("surfmove_arcs", "mirx", "AC1024"))[surface.Handle],
                    Records(made)[copy.Handle],
                    1e-6,
                    false
                );
                AssertSame(Records(before)[surface.Handle], Records(made)[surface.Handle], 1e-9, false);
            }
        }

        [Theory]
        [InlineData("surfaces_AC1018")]
        [InlineData("surfaces_AC1024")]
        [InlineData("surfaces_AC1032")]
        public void AnAssociativeSurfaceScaled_ScalesTheLengthsOfItsAction(string name)
        {
            // An extrusion of 20 and an offset of 15, both associative. With its action still at 20, the extrusion scaled by
            // 2.5 went back to it at the next change of its curve, where AutoCAD 2021's own had 50.
            DxfDatabase db = DxfDatabase.Open(new MemoryStream(DwgAnswerKey.Key(name)));
            Assert.Equal(new[] { 15.0, 20.0 }, Lengths(db));

            foreach (DxfUnknownEntity surface in Surfaces(db))
            {
                surface.TransformBy(Turn("turn3"));
            }

            Assert.Equal(new[] { 15.0, 20.0 }, Lengths(db));

            foreach (DxfUnknownEntity surface in Surfaces(db))
            {
                surface.TransformBy(Turn("scale"));
            }

            Assert.Equal(new[] { 37.5, 50.0 }, Lengths(db));
        }

        [Theory]
        [InlineData("surfaces_AC1018", "AC1018")]
        [InlineData("surfaces_AC1024", "AC1024")]
        [InlineData("surfaces_AC1032", "AC1032")]
        public void AnAssociativeSurfaceOfADwgScaled_ScalesTheLengthsOfTheActionKeptUnread(string name, string version)
        {
            // A DWG keeps the actions of its surfaces as their bits.
            DxfDatabase db = DwgReader.Open(new MemoryStream(DwgAnswerKey.Dwg(name)));
            object before = db.UnreadState;
            Assert.Equal(new[] { 1, 1, 0, 0 }, Kept(db, 15.0, 20.0, 37.5, 50.0));

            foreach (DxfUnknownEntity surface in Surfaces(db))
            {
                surface.TransformBy(Turn("scale"));
            }

            DxfDatabase read = DwgReader.Open(new MemoryStream(DwgWriter.ToDwg(db, version, out _)));
            Assert.Equal(new[] { 0, 0, 1, 1 }, Kept(read, 15.0, 20.0, 37.5, 50.0));

            // An undo gives back what was kept before, which is not changed in place.
            db.UnreadState = before;
            Assert.Equal(new[] { 1, 1, 0, 0 }, Kept(db, 15.0, 20.0, 37.5, 50.0));
        }

        private static List<DxfUnknownEntity> Surfaces(DxfDatabase db) =>
            db
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Where(u => u.DxfName.EndsWith("SURFACE", StringComparison.Ordinal))
                .ToList();

        // The distance of an offset and the height of an extrusion that the actions of a drawing hold.
        private static double[] Lengths(DxfDatabase db)
        {
            var found = new List<double>();

            foreach (DwgAnswerKey.Record record in DwgAnswerKey.Parse(Text(db)))
            {
                for (int i = 0; i + 3 < record.Groups.Count; i++)
                {
                    if (record.Groups[i].Value == "OffsetDistance" || record.Groups[i].Value == "ExtrusionHeight")
                    {
                        found.Add(double.Parse(record.Groups[i + 3].Value, CultureInfo.InvariantCulture));
                    }
                }
            }

            return found.OrderBy(x => x).ToArray();
        }

        // A real of DWG: 00 and its 64 bits.
        private static bool IsReal(DwgBitReader data, double number) => data.Bits2() == 0 && data.RawDouble() == number;

        // How many of the actions and bodies kept unread hold each number among their data.
        private static int[] Kept(DxfDatabase db, params double[] numbers) =>
            numbers
                .Select(number =>
                    db.File.RawObjects.Count(raw =>
                        (raw.Name == "ACDBASSOCACTION" || raw.Name.EndsWith("ACTIONBODY", StringComparison.Ordinal))
                        && Enumerable
                            .Range(raw.DataAt, Math.Max(0, raw.DataBits - 65))
                            .Any(at => IsReal(new DwgBitReader(raw.Bytes, at, raw.DataAt + raw.DataBits), number))
                    )
                )
                .ToArray();

        // The surfaces of two drawings one for one in their order, whatever their handles.
        private static void AssertInOrder(byte[] expected, byte[] actual, double tolerance)
        {
            List<DwgAnswerKey.Record> wanted = Records(expected).Values.ToList();
            List<DwgAnswerKey.Record> made = Records(actual).Values.ToList();
            bool r2013 = System.Text.Encoding.UTF8.GetString(expected).Contains("AC1032");

            Assert.Equal(wanted.Count, made.Count);

            for (int i = 0; i < wanted.Count; i++)
            {
                AssertSame(wanted[i], made[i], tolerance, r2013);
            }
        }

        private static DxfDatabase Open(string name, string release) =>
            DxfDatabase.Open(new MemoryStream(Key(name, "none", release)));

        private static byte[] Key(string name, string turn, string release) =>
            DwgAnswerKey.Key(name + "_" + turn + "_" + release);

        private static byte[] Text(DxfDatabase db) => System.Text.Encoding.UTF8.GetBytes(db.ToText());

        private static List<DxfUnknownEntity> Built(DxfDatabase db) =>
            db
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Where(u =>
                    u.DxfName == "EXTRUDEDSURFACE"
                    || u.DxfName == "REVOLVEDSURFACE"
                    || u.DxfName == "LOFTEDSURFACE"
                    || u.DxfName == "SWEPTSURFACE"
                )
                .ToList();

        // The transformations AutoCAD was given: a turn about a slanting axis, a mirror in a slanting plane and in the
        // plane x = 0, and a scale of 2.5 about a point.
        private static GeoTransform3 Turn(string turn)
        {
            switch (turn)
            {
                case "turn3":
                    return GeoTransform3.RotationAxis(
                        new GeoPoint3(10, 20, 30),
                        new GeoVector3(30, 40, 60),
                        50.0 * Math.PI / 180.0
                    );
                case "mirror":
                    return GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(10, 20, 30), new GeoVector3(1, 2, 3)));
                case "mirx":
                    return GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(0, 0, 0), new GeoVector3(1, 0, 0)));
                default:
                    return GeoTransform3.Scaling(new GeoPoint3(10, 20, 5), 2.5);
            }
        }

        private static Dictionary<string, DwgAnswerKey.Record> Records(byte[] dxf) =>
            DwgAnswerKey
                .Parse(dxf)
                .Where(r => r.Type.EndsWith("SURFACE", StringComparison.Ordinal))
                .ToDictionary(r => r.Groups.First(g => g.Key == 5).Value.Trim());

        private static void AssertAsIn(byte[] expected, byte[] actual, IEnumerable<string> handles, double tolerance)
        {
            Dictionary<string, DwgAnswerKey.Record> wanted = Records(expected);
            Dictionary<string, DwgAnswerKey.Record> made = Records(actual);
            bool r2013 = System.Text.Encoding.UTF8.GetString(expected).Contains("AC1032");

            foreach (string handle in handles)
            {
                AssertSame(wanted[handle], made[handle], tolerance, r2013);
            }
        }

        private static void AssertSame(
            DwgAnswerKey.Record expected,
            DwgAnswerKey.Record actual,
            double tolerance,
            bool r2013
        )
        {
            List<(string What, string Text, double Number, bool Sign)> wanted = Rows(expected, r2013);
            List<(string What, string Text, double Number, bool Sign)> made = Rows(actual, r2013);
            string name = expected.Type + " " + expected.Groups.First(g => g.Key == 5).Value;

            Assert.Equal(
                name + " " + string.Join(",", wanted.Select(r => r.What)),
                name + " " + string.Join(",", made.Select(r => r.What))
            );

            for (int i = 0; i < wanted.Count; i++)
            {
                if (wanted[i].Text != null)
                {
                    Assert.Equal(wanted[i].Text, made[i].Text);
                    continue;
                }

                double value = made[i].Number;

                if (wanted[i].Sign && Math.Sign(value) != Math.Sign(wanted[i].Number))
                {
                    value = -value;
                }

                Assert.True(
                    Math.Abs(value - wanted[i].Number) <= tolerance * Math.Max(1.0, Math.Abs(wanted[i].Number)),
                    name + " " + wanted[i].What + " #" + i + ": " + wanted[i].Number + " but " + made[i].Number
                );
            }
        }

        // The groups from AcDbSurface on, the data of the curves a surface was made from read into their values. The ACIS
        // text, the handles and the name AutoCAD gives anew at each save are not compared.
        private static List<(string What, string Text, double Number, bool Sign)> Rows(
            DwgAnswerKey.Record record,
            bool r2013
        )
        {
            var rows = new List<(string What, string Text, double Number, bool Sign)>();
            List<KeyValuePair<int, string>> groups = record.Groups;
            int i = groups.FindIndex(g => g.Key == 100 && g.Value.Trim() == "AcDbSurface");

            for (; i < groups.Count; i++)
            {
                int code = groups[i].Key;
                string value = groups[i].Value.Trim();

                if (code == 1 || code == 2 || code == 3 || code == 5 || code == 310 || code == 330 || code >= 1000)
                {
                    continue;
                }

                if (code >= 90 && code <= 92 && i + 2 < groups.Count && groups[i + 2].Key == 310)
                {
                    int type = int.Parse(value, CultureInfo.InvariantCulture);
                    int bits = int.Parse(groups[i + 1].Value.Trim(), CultureInfo.InvariantCulture);
                    var data = new List<byte>();

                    for (i += 2; i < groups.Count && groups[i].Key == 310; i++)
                    {
                        string hex = groups[i].Value.Trim();

                        for (int k = 0; k + 1 < hex.Length; k += 2)
                        {
                            data.Add(byte.Parse(hex.Substring(k, 2), NumberStyles.HexNumber));
                        }
                    }

                    i--;
                    Curve(rows, type, data.ToArray(), bits, record.Groups, r2013);
                    continue;
                }

                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                {
                    rows.Add((code.ToString(CultureInfo.InvariantCulture), null, number, false));
                }
                else
                {
                    rows.Add((code.ToString(CultureInfo.InvariantCulture), value, 0.0, false));
                }
            }

            return rows;
        }

        private static void Curve(
            List<(string What, string Text, double Number, bool Sign)> rows,
            int type,
            byte[] data,
            int bits,
            List<KeyValuePair<int, string>> groups,
            bool r2013
        )
        {
            var from = new DwgBitReader(data, 0, bits);
            string what = "curve" + type;
            void Add(double number, bool sign = false) => rows.Add((what, null, number, sign));
            void Point(bool sign = false)
            {
                foreach (double number in from.Point3())
                {
                    Add(number, sign);
                }
            }

            void Double() => Add(from.BitDouble());

            switch (type)
            {
                case 19: // a line: two points and its normal
                    Point();
                    Point();
                    Point();
                    break;
                case 18: // a circle: AutoCAD turns the normal of a section of a loft to a point over, which shows nowhere
                    Point();
                    Double();
                    Point(groups.Any(g => g.Value.Trim() == "AcDbLoftedSurface"));
                    break;
                case 17: // an arc
                    Point();
                    Double();
                    Point();
                    Double();
                    Double();
                    break;
                case 27: // a point
                    Point();
                    Double();
                    // The normal and the angle of its marker show nowhere, and AutoCAD turns them for some points and not
                    // for others.
                    from.Point3();
                    from.BitDouble();
                    break;
                case 35: // an ellipse
                    Point();
                    Point();
                    Point();
                    Double();
                    Double();
                    Double();
                    break;
                case 36:
                    Spline(rows, what, from, r2013);
                    break;
                case 77:
                    Polyline(rows, what, from);
                    break;
                default: // a helix
                    Add(from.BitLong());
                    Add(from.BitLong());
                    Point();
                    Point();
                    Point();
                    Double();
                    Double();
                    Double();
                    Add(from.Bit() ? 1 : 0);
                    Add(from.RawChar());
                    break;
            }
        }

        private static void Spline(
            List<(string What, string Text, double Number, bool Sign)> rows,
            string what,
            DwgBitReader from,
            bool r2013
        )
        {
            void Add(double number) => rows.Add((what, null, number, false));
            void Point()
            {
                foreach (double number in from.Point3())
                {
                    Add(number);
                }
            }

            // The data of R2013 on have flags and the choice of knots after the scenario; those before, the scenario alone.
            int scenario = from.BitLong();

            if (r2013)
            {
                int flags = from.BitLong();
                int knots = from.BitLong();
                scenario = (flags & 1) != 0 && knots != 15 ? 2 : 1;
                Add(flags);
                Add(knots);
            }

            Add(from.BitLong());

            if (scenario == 2)
            {
                Add(from.BitDouble());
                Point();
                Point();
                int fits = from.BitLong();

                for (int i = 0; i < fits; i++)
                {
                    Point();
                }

                return;
            }

            bool rational = from.Bit();
            from.Bit();
            from.Bit();
            Add(from.BitDouble());
            Add(from.BitDouble());
            int knotCount = from.BitLong();
            int count = from.BitLong();
            bool weighted = from.Bit();
            Add(rational ? 1 : 0);

            for (int i = 0; i < knotCount; i++)
            {
                Add(from.BitDouble());
            }

            for (int i = 0; i < count; i++)
            {
                Point();

                if (weighted)
                {
                    Add(from.BitDouble());
                }
            }
        }

        private static void Polyline(
            List<(string What, string Text, double Number, bool Sign)> rows,
            string what,
            DwgBitReader from
        )
        {
            void Add(double number) => rows.Add((what, null, number, false));
            int flags = from.BitShort();
            Add((flags & 4) != 0 ? from.BitDouble() : 0.0);
            Add((flags & 8) != 0 ? from.BitDouble() : 0.0);
            Add((flags & 2) != 0 ? from.BitDouble() : 0.0);

            foreach (double number in (flags & 1) != 0 ? from.Point3() : new[] { 0.0, 0.0, 1.0 })
            {
                Add(number);
            }

            int count = from.BitLong();
            int bulges = (flags & 0x10) != 0 ? from.BitLong() : 0;
            int ids = (flags & 0x400) != 0 ? from.BitLong() : 0;
            int widths = (flags & 0x20) != 0 ? from.BitLong() : 0;

            for (int i = 0; i < count; i++)
            {
                foreach (double number in from.RawPoint2())
                {
                    Add(number);
                }
            }

            for (int i = 0; i < bulges + ids + (2 * widths); i++)
            {
                Add(i >= bulges && i < bulges + ids ? from.BitLong() : from.BitDouble());
            }
        }
    }
}
