using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The classes of the CLASSES section, listed and counted once for every object written: a class listed and counted
    /// already costs no walk of the section, and the counts written stay those AutoCAD reads. And a block looked up by its
    /// handle between blocks added and erased, which reads no block table anew.
    /// </summary>
    public class DxfSpeed31Tests
    {
        private static readonly string[] Names = { "ACDBASSOCNETWORK", "ACDBASSOCACTION", "ACDBASSOCDEPENDENCY" };

        private static void Write(DxfFile file, string name)
        {
            file.AddClass(name, "AcDb" + name, 1025);
            file.CountClass(name);
        }

        private static DxfDatabase Listing(int others)
        {
            var db = new DxfDatabase("AC1032");

            for (int i = 0; i < others; i++)
            {
                Write(db.File, "OTHER" + i.ToString(CultureInfo.InvariantCulture));
            }

            foreach (string name in Names)
            {
                Write(db.File, name);
            }

            return db;
        }

        // The count (91) of each CLASS record written, by its DXF name.
        private static Dictionary<string, string> Counts(DxfDatabase db)
        {
            var stream = new MemoryStream();
            db.Save(stream);
            string[] lines = System.Text.Encoding.UTF8.GetString(stream.ToArray()).Replace("\r", "").Split('\n');
            var counts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string name = null;

            for (int i = 0; i + 1 < lines.Length; i += 2)
            {
                string code = lines[i].Trim();

                if (code == "0")
                {
                    name = null;
                }
                else if (code == "1" && i > 1 && lines[i - 1] == "CLASS")
                {
                    name = lines[i + 1].Trim();
                }
                else if (code == "91" && name != null)
                {
                    counts[name] = lines[i + 1].Trim();
                }
            }

            return counts;
        }

        [Fact]
        public void AClassCountedAlready_CostsNoWalkOfTheClasses()
        {
            DxfDatabase db = Listing(50);
            var watch = Stopwatch.StartNew();

            // As 4 000 arrays written one after another. A walk of the 53 classes each time took over a second.
            for (int i = 0; i < 4000; i++)
            {
                foreach (string name in Names)
                {
                    Write(db.File, name);
                }
            }

            Assert.InRange(watch.ElapsedMilliseconds, 0, 200);
            Assert.All(Names, name => Assert.Equal("1", Counts(db)[name]));
        }

        [Fact]
        public void BlocksAddedAndErasedBetweenLookupsByHandle_CostNoWalkOfTheTable()
        {
            var db = new DxfDatabase("AC1032");
            var blocks = new List<DxfBlockTableRecord>();
            var watch = Stopwatch.StartNew();

            // As 16 000 blocks of arrays copied, each looked up by its handle as it is made. Reading every block for each took
            // over ten seconds.
            for (int i = 0; i < 16000; i++)
            {
                var block = new DxfBlockTableRecord { Name = "B" + i.ToString(CultureInfo.InvariantCulture) };
                db.BlockTable.Add(block);
                Assert.Same(block, db.BlockTable.ByHandle(block.Handle));
                blocks.Add(block);
            }

            Assert.InRange(watch.ElapsedMilliseconds, 0, 4000);
            watch.Restart();

            foreach (DxfBlockTableRecord block in blocks.Take(500))
            {
                string handle = block.Handle;
                block.Erase();
                Assert.Null(db.BlockTable.ByHandle(handle));
                Assert.Same(blocks[15999], db.BlockTable.ByHandle(blocks[15999].Handle));
            }

            Assert.InRange(watch.ElapsedMilliseconds, 0, 2000);
        }

        [Fact]
        public void TheCounts_StayAsTheyWere_ThroughMoreObjectsErasingAndASecondSave()
        {
            DxfDatabase db = Listing(2);
            DxfFile file = db.File;

            // A class counted before it is listed is counted once it is.
            file.CountClass("LATE");
            file.AddClass("LATE", "AcDbLate", 1025);
            Assert.True(file.HasClass("late"));
            file.CountClass("LATE");
            Assert.Equal("1", Counts(db)["LATE"]);

            file.CountClassBy("LATE", 3);
            file.CountClass("LATE");
            Assert.Equal("4", Counts(db)["LATE"]);

            // A count brought back to none is made one again.
            file.CountClassBy("LATE", -4);
            Assert.Equal("0", Counts(db)["LATE"]);
            file.CountClass("LATE");
            Assert.Equal("1", Counts(db)["LATE"]);

            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            db.ModelSpace.AppendEntity(line);
            line.Erase();

            foreach (string name in Names.Concat(new[] { "OTHER0", "LATE" }))
            {
                file.CountClass(name);
            }

            Dictionary<string, string> first = Counts(db);
            Assert.Equal(first, Counts(db));
            Assert.All(Names, name => Assert.Equal("1", first[name]));
        }
    }
}
