using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A handle looked up after entities are erased. An erase used to leave the next lookup of an erased or a missing handle
    /// to walk every entity of the drawing again, some 10 ms at 100,000 entities, each time; the index is kept now, and what
    /// is found is what was found before.
    /// </summary>
    public class DxfHandleLookupAfterEraseTests
    {
        private static DxfDatabase Lines(int count, bool read)
        {
            var database = new DxfDatabase("AC1032");

            for (int i = 0; i < count; i++)
            {
                database.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(i, 0, 0), new GeoPoint3(i, 1, 0)));
            }

            return read ? DxfDatabase.Parse(database.ToText()) : database;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoHundredErasesEachFollowedByALookupOfTheErasedAndOfAMissingHandle_TakeUnderAFifthOfASecond(
            bool read
        )
        {
            DxfDatabase database = Lines(20000, read);
            List<DxfEntity> lines = database.ModelSpace.ToList();
            List<string> handles = lines.Select(l => l.Handle).ToList();
            Assert.True(database.TryGetObject(handles[0], out _));
            Assert.False(database.TryGetObject("FFFFFFF", out _));
            var watch = Stopwatch.StartNew();

            for (int i = 0; i < 200; i++)
            {
                lines[i * 10].Erase();
                Assert.False(database.TryGetObject(handles[i * 10], out _));
                Assert.False(database.TryGetObject("FFFFFFF", out _));
                Assert.True(database.TryGetObject(handles[i * 10 + 1], out DxfDBObject living));
                Assert.Equal(handles[i * 10 + 1], living.Handle);
            }

            watch.Stop();
            Assert.True(watch.Elapsed.TotalSeconds < 0.2, "200 erases took " + watch.Elapsed.TotalSeconds + " s.");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheVerticesOfAnErasedPolylineAreFoundNoMore_AndThoseOfAnotherStillAre(bool read)
        {
            var database = new DxfDatabase("AC1032");

            for (int i = 0; i < 2; i++)
            {
                var polyline = new DxfPolyline3d(
                    DxfPoly3dType.SimplePoly,
                    new[] { new GeoPoint3(i, 0, 0), new GeoPoint3(i, 1, 1), new GeoPoint3(i, 2, 0) },
                    false
                );
                database.ModelSpace.AppendEntity(polyline);
            }

            if (read)
            {
                database = DxfDatabase.Parse(database.ToText());
            }

            List<DxfPolyline3d> polylines = database.ModelSpace.OfType<DxfPolyline3d>().ToList();
            string erased = polylines[0].ElementAt(1).Handle;
            string kept = polylines[1].ElementAt(1).Handle;
            Assert.True(database.TryGetObject(erased, out _));
            int before = database.ApproxNumObjects;

            polylines[0].Erase();

            Assert.False(database.TryGetObject(erased, out _));
            Assert.True(database.TryGetObject(kept, out DxfDBObject found));
            Assert.Equal(kept, found.Handle);

            // The polyline, its three vertices and its SEQEND are counted no more.
            Assert.Equal(before - 5, database.ApproxNumObjects);
            Assert.False(database.TryGetObject(erased, out _));
        }

        [Fact]
        public void AnEntityUnerased_IsFoundAgain_AndOneAppendedAfterAnEraseIsFound()
        {
            DxfDatabase database = Lines(100, true);
            DxfEntity line = database.ModelSpace.First();
            string handle = line.Handle;
            Assert.True(database.TryGetObject(handle, out _));

            line.Erase();
            Assert.False(database.TryGetObject(handle, out _));

            database.UneraseObjects(new[] { line });
            Assert.True(database.TryGetObject(handle, out DxfDBObject found));
            Assert.Equal(handle, found.Handle);

            var appended = new DxfCircle(GeoPoint3.Origin, new GeoVector3(0, 0, 1), 1.0);
            database.ModelSpace.AppendEntity(appended);
            Assert.True(database.TryGetObject(appended.Handle, out found));
            Assert.IsType<DxfCircle>(found);
        }
    }
}
