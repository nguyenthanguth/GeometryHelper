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
    /// UCS properties on <see cref="DxfViewTableRecord"/>: <c>IsUcsAssociated</c> (72), <c>UcsOrigin</c> (110),
    /// <c>UcsXAxis</c> (111), <c>UcsYAxis</c> (112), <c>UcsOrthographicType</c> (79), <c>Elevation</c> (146),
    /// <c>UcsHandle</c> (345) and <c>UcsName</c>, written as AutoCAD 2021 writes them on R2000+ (DXF and DWG), with
    /// views without a UCS left byte-for-byte identical.
    /// </summary>
    public class DxfViewTableRecordUcsTests
    {
        private static readonly string[] Versions = { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" };

        private static DxfDatabase RoundTripDxf(DxfDatabase db, string version)
        {
            using (var stream = new MemoryStream())
            {
                db.Save(stream, version);
                stream.Position = 0;
                return DxfDatabase.Open(stream);
            }
        }

        private static DxfDatabase RoundTripDwg(DxfDatabase db, string version)
        {
            DxfDatabase sized = RoundTripDxf(db, version);

            using (var stream = new MemoryStream())
            {
                DwgWriter.Write(sized, stream);
                stream.Position = 0;
                return DwgReader.Open(stream);
            }
        }

        [Fact]
        public void AViewWithoutUcs_HasDefaults_AndWritesByteForByteIdenticalDxf()
        {
            DxfDatabase db = DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);
            var view = new DxfViewTableRecord
            {
                Name = "V_NOUCS",
                CenterPoint = new GeoPoint2(50.0, 40.0),
                Height = 80.0,
                Width = 100.0,
            };
            Assert.False(view.IsUcsAssociated);
            Assert.Equal(GeoPoint3.Origin, view.UcsOrigin);
            Assert.Equal(GeoVector3.XAxis, view.UcsXAxis);
            Assert.Equal(GeoVector3.YAxis, view.UcsYAxis);
            Assert.Equal(DxfOrthographicView.NonOrthoView, view.UcsOrthographicType);
            Assert.Equal(0.0, view.Elevation);
            Assert.Null(view.UcsHandle);
            Assert.Null(view.UcsName);

            db.ViewTable.Add(view);
            string saved = db.ToText();

            Assert.Contains(
                "100\nAcDbSymbolTableRecord\n100\nAcDbViewTableRecord\n"
                    + "  2\nV_NOUCS\n 70\n0\n 40\n80\n 10\n50\n 20\n40\n 41\n100\n 11\n0.0\n 21\n0.0\n 31\n1.0\n"
                    + " 12\n0.0\n 22\n0.0\n 32\n0.0\n 42\n50.0\n 43\n0.0\n 44\n0.0\n 50\n0.0\n 71\n0\n281\n0\n 72\n0\n 73\n0\n",
                saved,
                StringComparison.Ordinal
            );

            // Setting IsUcsAssociated = false on a view that already has no UCS changes no byte.
            view.IsUcsAssociated = false;
            Assert.Equal(saved, db.ToText());
        }

        [Fact]
        public void AViewWithUnnamedAndOrthographicUcs_WritesAutoCadOrder_AndRoundTripsDxfAndDwg()
        {
            double c = Math.Cos(Math.PI / 6.0);
            double s = Math.Sin(Math.PI / 6.0);

            foreach (string version in Versions)
            {
                var db = new DxfDatabase(version);
                db.ViewTable.Add(
                    new DxfViewTableRecord
                    {
                        Name = "V_UNNAMED",
                        CenterPoint = new GeoPoint2(10.0, 20.0),
                        Height = 50.0,
                        Width = 80.0,
                        IsUcsAssociated = true,
                        UcsOrigin = new GeoPoint3(10.0, 20.0, 30.0),
                        UcsXAxis = new GeoVector3(c, s, 0.0),
                        UcsYAxis = new GeoVector3(-s, c, 0.0),
                        UcsOrthographicType = DxfOrthographicView.NonOrthoView,
                        Elevation = 5.0,
                    }
                );
                db.ViewTable.Add(
                    new DxfViewTableRecord
                    {
                        Name = "V_ORTHO",
                        CenterPoint = new GeoPoint2(0.0, 0.0),
                        Height = 40.0,
                        Width = 60.0,
                        IsUcsAssociated = true,
                        UcsOrigin = GeoPoint3.Origin,
                        UcsXAxis = GeoVector3.XAxis,
                        UcsYAxis = GeoVector3.ZAxis,
                        UcsOrthographicType = DxfOrthographicView.FrontView,
                        Elevation = 2.5,
                    }
                );

                // Verify exact group order in DXF: 72, 110-130, 111-131, 112-132, 79, 146
                DxfViewTableRecord unnamed = db.ViewTable["V_UNNAMED"];
                int[] ucsCodes = db
                    .File.GroupsOf(unnamed.Item)
                    .Select(g => (int)g.TypeCode)
                    .Where(code =>
                        code == 72 || (code >= 110 && code <= 132) || code == 79 || code == 146 || code == 345
                    )
                    .ToArray();
                Assert.Equal(new[] { 72, 110, 120, 130, 111, 121, 131, 112, 122, 132, 79, 146 }, ucsCodes);

                foreach (DxfDatabase back in new[] { RoundTripDxf(db, version), RoundTripDwg(db, version) })
                {
                    DxfViewTableRecord u = back.ViewTable["V_UNNAMED"];
                    Assert.True(u.IsUcsAssociated);
                    Assert.Equal(10.0, u.UcsOrigin.X, 9);
                    Assert.Equal(20.0, u.UcsOrigin.Y, 9);
                    Assert.Equal(30.0, u.UcsOrigin.Z, 9);
                    Assert.Equal(c, u.UcsXAxis.X, 9);
                    Assert.Equal(s, u.UcsXAxis.Y, 9);
                    Assert.Equal(0.0, u.UcsXAxis.Z, 9);
                    Assert.Equal(-s, u.UcsYAxis.X, 9);
                    Assert.Equal(c, u.UcsYAxis.Y, 9);
                    Assert.Equal(0.0, u.UcsYAxis.Z, 9);
                    Assert.Equal(DxfOrthographicView.NonOrthoView, u.UcsOrthographicType);
                    Assert.Equal(5.0, u.Elevation, 9);
                    Assert.Null(u.UcsHandle);
                    Assert.Null(u.UcsName);

                    DxfViewTableRecord o = back.ViewTable["V_ORTHO"];
                    Assert.True(o.IsUcsAssociated);
                    Assert.Equal(DxfOrthographicView.FrontView, o.UcsOrthographicType);
                    Assert.Equal(2.5, o.Elevation, 9);
                    Assert.Equal(1.0, o.UcsYAxis.Z, 9);
                }
            }
        }

        [Fact]
        public void AViewWithNamedUcs_WritesGroup345_AndRoundTripsDxfAndDwgAtEveryVersion()
        {
            double c = Math.Cos(Math.PI / 6.0);
            double s = Math.Sin(Math.PI / 6.0);

            foreach (string version in Versions)
            {
                var db = new DxfDatabase(version);
                var u1 = new DxfUcsTableRecord
                {
                    Name = "U1",
                    Origin = new GeoPoint3(10.0, 20.0, 30.0),
                    XAxis = new GeoVector3(c, s, 0.0),
                    YAxis = new GeoVector3(-s, c, 0.0),
                };
                db.UcsTable.Add(u1);

                db.ViewTable.Add(
                    new DxfViewTableRecord
                    {
                        Name = "V_NAMED",
                        CenterPoint = new GeoPoint2(0.0, 0.0),
                        Height = 40.0,
                        Width = 60.0,
                        IsUcsAssociated = true,
                        UcsOrigin = u1.Origin,
                        UcsXAxis = u1.XAxis,
                        UcsYAxis = u1.YAxis,
                        Elevation = 7.5,
                        UcsName = "U1",
                    }
                );

                // AutoCAD 2021 writes 72, 110-132, 345, 79, 146 on R2000-R2018.
                DxfViewTableRecord named = db.ViewTable["V_NAMED"];
                Assert.Equal(u1.Handle, named.UcsHandle);
                Assert.Equal("U1", named.UcsName);
                int[] ucsCodes = db
                    .File.GroupsOf(named.Item)
                    .Select(g => (int)g.TypeCode)
                    .Where(code =>
                        code == 72 || (code >= 110 && code <= 132) || code == 79 || code == 146 || code == 345
                    )
                    .ToArray();
                Assert.Equal(new[] { 72, 110, 120, 130, 111, 121, 131, 112, 122, 132, 345, 79, 146 }, ucsCodes);

                foreach (DxfDatabase back in new[] { RoundTripDxf(db, version), RoundTripDwg(db, version) })
                {
                    DxfUcsTableRecord u1Back = back.UcsTable["U1"];
                    DxfViewTableRecord v = back.ViewTable["V_NAMED"];
                    Assert.True(v.IsUcsAssociated);
                    Assert.Equal(u1Back.Handle, v.UcsHandle);
                    Assert.Equal("U1", v.UcsName);
                    Assert.Equal(7.5, v.Elevation, 9);
                    Assert.Equal(10.0, v.UcsOrigin.X, 9);
                    Assert.Equal(c, v.UcsXAxis.X, 9);
                    Assert.Equal(c, v.UcsYAxis.Y, 9);
                }
            }
        }

        [Fact]
        public void ResidentViewUcsProperties_CanBeSetModifiedClearedAndValidated()
        {
            var db = new DxfDatabase("AC1032");
            var u1 = new DxfUcsTableRecord
            {
                Name = "PLAN1",
                Origin = new GeoPoint3(5.0, 6.0, 7.0),
                XAxis = GeoVector3.YAxis,
                YAxis = new GeoVector3(-1.0, 0.0, 0.0),
            };
            db.UcsTable.Add(u1);
            var view = new DxfViewTableRecord
            {
                Name = "V1",
                CenterPoint = new GeoPoint2(0.0, 0.0),
                Height = 20.0,
                Width = 30.0,
            };
            db.ViewTable.Add(view);
            Assert.False(view.IsUcsAssociated);

            // Setting UcsOrigin associates UCS and writes the full UCS group block.
            view.UcsOrigin = new GeoPoint3(5.0, 6.0, 7.0);
            Assert.True(view.IsUcsAssociated);
            view.UcsXAxis = GeoVector3.YAxis;
            view.UcsYAxis = new GeoVector3(-1.0, 0.0, 0.0);
            view.UcsOrthographicType = DxfOrthographicView.TopView;
            view.Elevation = 12.25;
            view.UcsName = "PLAN1";

            string withUcs = db.ToText();
            // No-op setters change no bytes.
            view.IsUcsAssociated = true;
            view.UcsOrigin = new GeoPoint3(5.0, 6.0, 7.0);
            view.UcsXAxis = GeoVector3.YAxis;
            view.UcsYAxis = new GeoVector3(-1.0, 0.0, 0.0);
            view.UcsOrthographicType = DxfOrthographicView.TopView;
            view.Elevation = 12.25;
            view.UcsHandle = u1.Handle;
            Assert.Equal(withUcs, db.ToText());

            // Validation checks.
            Assert.Throws<ArgumentException>(() => view.UcsOrigin = new GeoPoint3(double.NaN, 0, 0));
            Assert.Throws<ArgumentException>(() => view.UcsXAxis = new GeoVector3(0, 0, 0));
            Assert.Throws<ArgumentException>(() => view.UcsYAxis = new GeoVector3(double.PositiveInfinity, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => view.UcsOrthographicType = (DxfOrthographicView)99);
            Assert.Throws<ArgumentOutOfRangeException>(() => view.Elevation = double.NaN);
            Assert.Throws<ArgumentException>(() => view.UcsName = "NO_SUCH_UCS");
            Assert.Throws<ArgumentException>(() => view.UcsHandle = "NOT_HEX!");

            // Disassociating clears 110-132, 79, 146, 345 and writes 72 = 0.
            view.IsUcsAssociated = false;
            Assert.False(view.IsUcsAssociated);
            Assert.Null(view.UcsHandle);
            Assert.Null(view.UcsName);
            Assert.Equal(0.0, view.Elevation);
            Assert.DoesNotContain(db.File.GroupsOf(view.Item), g =>
                (g.TypeCode >= 110 && g.TypeCode <= 132) || g.TypeCode == 79 || g.TypeCode == 146 || g.TypeCode == 345
            );
        }

        [Fact]
        public void SavingViewWithUcsToR12_DropsR2000UcsGroups_AndRefusesSettingUcsOnR12()
        {
            var db = new DxfDatabase("AC1032");
            db.ViewTable.Add(
                new DxfViewTableRecord
                {
                    Name = "VR12",
                    CenterPoint = new GeoPoint2(1.0, 2.0),
                    Height = 10.0,
                    Width = 20.0,
                    IsUcsAssociated = true,
                    UcsOrigin = new GeoPoint3(10.0, 20.0, 30.0),
                    Elevation = 4.0,
                }
            );

            DxfDatabase r12 = RoundTripDxf(db, "AC1009");
            DxfViewTableRecord view = r12.ViewTable["VR12"];
            Assert.False(view.IsUcsAssociated);
            Assert.Equal(0.0, view.Elevation);
            Assert.Throws<InvalidOperationException>(() => view.IsUcsAssociated = true);
            Assert.Throws<InvalidOperationException>(() => view.UcsOrigin = new GeoPoint3(1, 2, 3));
        }
    }
}
