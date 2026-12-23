using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// An external reference with many blocks and dimension styles bound: each table is renamed in one walk of the copy of the
    /// drawing referenced, not one walk for each record (182 blocks and 14 dimension styles of a drawing of 43 MB: 18.5 s one
    /// by one), the records and what refers to them named as binding names them.
    /// </summary>
    public class DxfXrefBindManyTests
    {
        private const int Blocks = 300;
        private const int Styles = 20;

        private static DxfDatabase Referenced(int lines)
        {
            var x = new DxfDatabase("AC1027");
            DxfBlockTableRecord previous = null;

            for (int i = 0; i < Blocks; i++)
            {
                var block = new DxfBlockTableRecord { Name = "B" + i.ToString(CultureInfo.InvariantCulture) };
                x.BlockTable.Add(block);
                block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(i + 1, 5, 0)));
                block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(5, i + 1, 0)));

                if (previous != null)
                {
                    block.AppendEntity(new DxfBlockReference(new GeoPoint3(1, 1, 0), previous));
                }

                x.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(i * 10, 0, 0), block));
                previous = block;
            }

            for (int i = 0; i < Styles; i++)
            {
                string name = "DS" + i.ToString(CultureInfo.InvariantCulture);
                x.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = name });

                if (i % 4 == 0)
                {
                    x.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = name + "$0" });
                }
            }

            var random = new Random(5);

            for (int i = 0; i < lines; i++)
            {
                double at = random.NextDouble() * 100000;
                x.ModelSpace.AppendEntity(new DxfLine(new GeoPoint3(at, i, 0), new GeoPoint3(at + 50, i + 10, 0)));
            }

            return x;
        }

        [Fact]
        public void ABoundReferenceOfManyBlocksAndStyles_NamesThemAfterItAndTheirReferencesWithThem()
        {
            DxfDatabase referenced = Referenced(100);
            var host = new DxfDatabase("AC1027");
            DxfBlockTableRecord x = host.AttachXref("comp.dxf", "comp");
            host.BlockTable.Add(new DxfBlockTableRecord { Name = "comp$0$B7" });
            host.DimStyleTable.Add(new DxfDimStyleTableRecord { Name = "comp$0$DS3" });

            host.BindXref(x, referenced, false);

            Assert.False(x.IsFromExternalReference);
            Assert.True(host.BlockTable.Has("comp$0$B299"));
            Assert.True(host.BlockTable.Has("comp$0$B0"));
            Assert.True(host.BlockTable.Has("comp$1$B7"));
            Assert.False(host.BlockTable.Has("B7"));
            Assert.Equal(Blocks + 2, host.BlockTable.Count(block => !block.IsLayout));
            Assert.Equal("comp$1$B7", host.BlockTable["comp$0$B8"].OfType<DxfBlockReference>().Single().Name);
            Assert.Equal(
                Enumerable
                    .Range(0, Blocks)
                    .Select(i => (i == 7 ? "comp$1$B" : "comp$0$B") + i.ToString(CultureInfo.InvariantCulture)),
                x.OfType<DxfBlockReference>().Select(insert => insert.Name)
            );
            Assert.True(host.DimStyleTable.Has("comp$0$DS0"));
            Assert.True(host.DimStyleTable.Has("comp$0$DS0$0"));
            Assert.True(host.DimStyleTable.Has("comp$1$DS3"));
            Assert.True(host.DimStyleTable.Has("comp$0$DS16$0"));
            Assert.False(host.DimStyleTable.Has("DS4"));
            Assert.DoesNotContain("comp|", host.ToText(), StringComparison.Ordinal);
        }

        // AutoCAD 2021 refuses a layer name with a star after its first letter (`Invalid symbol table record name`).
        [Fact]
        public void ALayerAutoCadNamesItself_KeepsItsNameInABind()
        {
            var made = new DxfDatabase("AC1032");
            made.LayerTable.Add(new DxfLayerTableRecord { Name = "BACKUPS" });
            made.LayerTable.Add(new DxfLayerTableRecord { Name = "WALL" });
            made.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)) { Layer = "BACKUPS" }
            );
            made.ModelSpace.AppendEntity(
                new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 1, 0)) { Layer = "WALL" }
            );
            DxfDatabase referenced = DxfDatabase.Parse(made.ToText().Replace("BACKUPS", "*ADSK_ASSOC_ENTITY_BACKUPS"));
            var host = new DxfDatabase("AC1032");
            DxfBlockTableRecord x = host.AttachXref("surf.dxf", "surf");

            host.BindXref(x, referenced, false);

            Assert.Equal(
                new[] { "*ADSK_ASSOC_ENTITY_BACKUPS", "surf$0$WALL" },
                x.Select(e => e.Layer).OrderBy(n => n, StringComparer.Ordinal)
            );
            Assert.True(host.LayerTable.Has("*ADSK_ASSOC_ENTITY_BACKUPS"));
            Assert.DoesNotContain("$*", host.ToText(), StringComparison.Ordinal);
        }

        [Fact]
        public void ABoundReferenceOf300BlocksAnd20Styles_IsBoundInUnderThreeSeconds()
        {
            DxfDatabase referenced = DxfDatabase.Parse(Referenced(30000).ToText());
            var host = new DxfDatabase("AC1027");
            DxfBlockTableRecord x = host.AttachXref("comp.dxf", "comp");

            var watch = Stopwatch.StartNew();
            host.BindXref(x, referenced, false);
            watch.Stop();

            Assert.True(host.BlockTable.Has("comp$0$B299"));
            Assert.True(host.DimStyleTable.Has("comp$0$DS19"));
            Assert.True(
                watch.Elapsed.TotalSeconds < 3,
                "The bind took " + watch.Elapsed.TotalSeconds.ToString(CultureInfo.InvariantCulture) + " s."
            );
        }
    }
}
