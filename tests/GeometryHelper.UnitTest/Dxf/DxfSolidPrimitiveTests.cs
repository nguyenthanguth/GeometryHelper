using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The primitives of solids AutoCAD 2021 drew with their histories (a DWG of its own: boxes, a wedge, cylinders, cones, a
    /// sphere, tori, pyramids and a union), read as its properties give them and made again.
    /// </summary>
    public class DxfSolidPrimitiveTests
    {
        private static DxfDatabase Open()
        {
            var assembly = typeof(DxfSolidPrimitiveTests).Assembly;
            string found = assembly
                .GetManifestResourceNames()
                .Single(n => n.EndsWith(".Dxf.Data.Solids.primitives.dwg.gz", StringComparison.Ordinal));

            using (var unpack = new GZipStream(assembly.GetManifestResourceStream(found), CompressionMode.Decompress))
            {
                var copy = new MemoryStream();
                unpack.CopyTo(copy);
                copy.Position = 0;
                return DwgReader.Open(copy);
            }
        }

        private static List<DxfUnknownEntity> Solids(DxfDatabase db) =>
            db
                .ModelSpace.OfType<DxfUnknownEntity>()
                .Where(u => u.DxfName == "3DSOLID")
                .OrderBy(u => Convert.ToInt64(u.Handle, 16))
                .ToList();

        // The volume of the triangles, within the chord of 0.001 of the true one.
        private static double Volume(DxfUnknownEntity solid) =>
            solid
                .GetTriangles(0.001, Tolerance.Default)
                .Sum(t =>
                    (
                        t.A.X * (t.B.Y * t.C.Z - t.B.Z * t.C.Y)
                        - t.A.Y * (t.B.X * t.C.Z - t.B.Z * t.C.X)
                        + t.A.Z * (t.B.X * t.C.Y - t.B.Y * t.C.X)
                    ) / 6.0
                );

        private static void Near(double expected, double actual) =>
            Assert.InRange(actual, expected - Math.Abs(expected) * 2E-3, expected + Math.Abs(expected) * 2E-3);

        private static void At(GeoPoint3 expected, GeoPoint3 actual) =>
            Assert.True(expected.DistanceTo(actual) < 1E-3, actual.ToString());

        [Fact]
        public void EachPrimitiveReadsAsAutoCadsPropertiesGiveIt()
        {
            List<DxfSolidPrimitive> read = Solids(Open()).ConvertAll(s => s.GetSolidPrimitive());

            Assert.Equal(
                new[]
                {
                    "Box",
                    "Box",
                    "Wedge",
                    "Cylinder",
                    "Cylinder",
                    "Cone",
                    "Cone",
                    "Sphere",
                    "Torus",
                    "Torus",
                    "Pyramid",
                    "Pyramid",
                },
                read.Take(12).Select(p => p.SolidType.ToString())
            );
            Assert.Null(read[12]);
            Assert.Equal(new[] { 10.0, 20.0, 30.0 }, new[] { read[0].Length, read[0].Width, read[0].Height });
            At(new GeoPoint3(5, 10, 0), read[0].SolidPosition);
            Assert.Equal(5.0, read[3].Radius);
            Assert.True(double.IsNaN(read[4].Radius));
            Assert.Equal(new[] { 8.0, 3.0, 30.0 }, new[] { read[5].BaseRadius, read[5].TopRadius, read[5].Height });
            Assert.Equal(7.0, read[7].Radius);
            At(new GeoPoint3(700, 0, 0), read[7].SolidPosition);
            Assert.Equal(new[] { 3.0, 5.0 }, new[] { read[9].TorusRadius, read[9].TubeRadius });
            Assert.Equal(4, read[10].Sides);
            Near(10.0, read[10].BaseRadius);
            Near(4.0, read[11].TopRadius);
            Assert.True(read[0].RecordHistory);
            Assert.False(read[0].ShowHistory);
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1032")]
        public void EveryPrimitiveMadeAgainHasTheSameVolume(string version)
        {
            DxfDatabase db = Open();
            var stream = new MemoryStream();
            db.Save(stream, version);
            stream.Position = 0;
            db = DxfDatabase.Open(stream);

            foreach (DxfUnknownEntity solid in Solids(db).Take(12))
            {
                double volume = Volume(solid);
                DxfSolidPrimitive p = solid.GetSolidPrimitive();
                GeoPoint3 at = p.SolidPosition;
                p.SolidPosition = new GeoPoint3(at.X, at.Y + 100, at.Z);
                solid.SetSolidPrimitive(p);
                Near(volume, Volume(solid));
                At(p.SolidPosition, solid.GetSolidPrimitive().SolidPosition);
            }
        }

        [Fact]
        public void ATurnedBoxSetHigherKeepsItsBase()
        {
            DxfDatabase db = Open();
            DxfUnknownEntity box = Solids(db)[1];
            DxfSolidPrimitive p = box.GetSolidPrimitive();
            GeoPoint3 at = p.SolidPosition;
            p.Height = 40;
            box.SetSolidPrimitive(p);

            Near(8000, Volume(box));
            At(at, box.GetSolidPrimitive().SolidPosition);
            Assert.Equal(40.0, box.GetSolidPrimitive().Height);

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, "AC1032");
            stream.Position = 0;
            DxfUnknownEntity back = Solids(DwgReader.Open(stream))[1];
            Assert.Equal(40.0, back.GetSolidPrimitive().Height);
            Near(8000, Volume(back));
        }

        [Fact]
        public void TheSizesOfEachKindAreSetAsAutoCadSetsThem()
        {
            DxfDatabase db = Open();
            List<DxfUnknownEntity> solids = Solids(db);

            void Set(int index, Action<DxfSolidPrimitive> change, double volume)
            {
                DxfSolidPrimitive p = solids[index].GetSolidPrimitive();
                change(p);
                solids[index].SetSolidPrimitive(p);
                Near(volume, Volume(solids[index]));
            }

            Set(2, p => p.Length = 16, 4800);
            Set(3, p => p.Radius = 9, Math.PI * 81 * 30);
            Set(5, p => p.TopRadius = 0, Math.PI * 10 * 64);
            Set(6, p => p.TopRadius = 2, Math.PI * 10 * (64 + 16 + 4));
            Set(7, p => p.Radius = 9, 4.0 / 3.0 * Math.PI * 729);
            Set(8, p => p.TorusRadius = 25, 2 * Math.PI * Math.PI * 25 * 25);
            Set(10, p => p.Sides = 6, 5196.15);
            Near(12.247449, solids[10].GetSolidPrimitive().BaseRadius);

            // A height below nought turns a box over, down from its base.
            Set(0, p => p.Height = -10, 2000);
            Assert.Equal(10.0, solids[0].GetSolidPrimitive().Height);
            At(new GeoPoint3(5, 10, 0), solids[0].GetSolidPrimitive().SolidPosition);
            Assert.Equal(-10.0, solids[0].GetTriangles(0.01, Tolerance.Default).Min(t => Math.Min(t.A.Z, t.B.Z)), 6);
        }

        [Fact]
        public void OnlyTheSwitchesChangedTheBodyIsLeftAlone()
        {
            DxfDatabase db = Open();
            DxfUnknownEntity box = Solids(db)[0];
            string before = string.Join("|", box.Groups.Select(g => g.Value));
            DxfSolidPrimitive p = box.GetSolidPrimitive();
            p.ShowHistory = true;
            p.RecordHistory = false;
            box.SetSolidPrimitive(p);

            Assert.Equal(before, string.Join("|", box.Groups.Select(g => g.Value)));
            Assert.True(box.GetSolidPrimitive().ShowHistory);
            Assert.False(box.GetSolidPrimitive().RecordHistory);
        }

        [Fact]
        public void WhatAutoCadRefusesIsRefused()
        {
            List<DxfUnknownEntity> solids = Solids(Open());
            DxfSolidPrimitive box = solids[0].GetSolidPrimitive();

            Assert.Throws<ArgumentOutOfRangeException>(() => box.Length = -5);
            Assert.Throws<ArgumentOutOfRangeException>(() => box.Height = 0);
            Assert.Throws<InvalidOperationException>(() => box.Radius = 3);
            Assert.Throws<ArgumentOutOfRangeException>(() => solids[10].GetSolidPrimitive().Sides = 2);
            Assert.Throws<ArgumentOutOfRangeException>(() => solids[11].GetSolidPrimitive().TopRadius = 0);
            Assert.Throws<ArgumentException>(() => solids[3].SetSolidPrimitive(box));
            Assert.Throws<InvalidOperationException>(() => solids[12].SetSolidPrimitive(box));
        }

        [Fact]
        public void ACopyInNoDrawingIsMadeAgain()
        {
            DxfDatabase db = Open();
            var copy = (DxfUnknownEntity)Solids(db)[0].Clone();
            DxfSolidPrimitive p = copy.GetSolidPrimitive();
            p.Width = 50;
            copy.SetSolidPrimitive(p);
            db.ModelSpace.AppendEntity(copy);

            Assert.Equal(50.0, copy.GetSolidPrimitive().Width);
            Near(15000, Volume(copy));
            Assert.Equal(20.0, Solids(db)[0].GetSolidPrimitive().Width);
        }
    }
}
