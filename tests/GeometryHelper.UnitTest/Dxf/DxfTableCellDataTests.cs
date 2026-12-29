using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// A cell's tooltip and custom data, which AutoCAD 2021 keeps in the cell of the table's TABLECONTENT: its
    /// <c>SetToolTip</c> and <c>SetCustomData</c>.
    /// </summary>
    public class DxfTableCellDataTests
    {
        private static DxfTable Table(DxfDatabase db)
        {
            var table = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 4, 3, 9.0, 30.0);
            db.ModelSpace.AppendEntity(table);
            table.SetTextString(1, 1, "one");
            return table;
        }

        private static DxfTable Only(DxfDatabase db) => db.ModelSpace.OfType<DxfTable>().Single();

        private static void Filled(DxfTable table)
        {
            table.SetToolTip(1, 1, "a tip\\Pof two");
            table.SetCustomData(1, 1, "Key", "val");
            table.SetCustomData(1, 1, "Num", 7);
            table.SetCustomData(1, 1, "Real", 2.5);
            table.SetCustomData(2, 1, 5);
            table.SetToolTip(3, 2, "µ 中");
        }

        private static void AssertFilled(DxfTable table)
        {
            Assert.Equal("a tip\\Pof two", table.GetToolTip(1, 1));
            Assert.Equal("val", table.GetCustomData(1, 1, "Key"));
            Assert.Equal(7, table.GetCustomData(1, 1, "Num"));
            Assert.Equal(2.5, table.GetCustomData(1, 1, "Real"));
            Assert.Equal(5, table.GetCustomData(2, 1));
            Assert.Equal("µ 中", table.GetToolTip(3, 2));
            Assert.Equal("one", table.TextString(1, 1));
        }

        [Fact]
        public void ACellWithNone_GivesAnEmptyTooltipAndNought_AndRefusesAKey()
        {
            var db = new DxfDatabase("AC1032");
            DxfTable table = Table(db);
            Assert.Equal(string.Empty, table.GetToolTip(1, 1));
            Assert.Equal(0, table.GetCustomData(1, 1));
            Assert.Throws<KeyNotFoundException>(() => table.GetCustomData(1, 1, "Key"));
            table.SetCustomData(1, 1, "Key", "v");

            // AutoCAD 2021 tells KEY from Key.
            Assert.Throws<KeyNotFoundException>(() => table.GetCustomData(1, 1, "KEY"));
        }

        [Fact]
        public void WhatIsSet_IsRead_AndKeptThroughTheDxfAndTheDwg()
        {
            var db = new DxfDatabase("AC1032");
            DxfTable table = Table(db);
            Filled(table);
            AssertFilled(table);
            AssertFilled(Only(DxfDatabase.Parse(db.ToText())));

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, "AC1032");
            AssertFilled(Only(DwgReader.Open(new MemoryStream(stream.ToArray()))));
        }

        [Fact]
        public void AValueSetAgain_TakesThePlaceOfTheOld()
        {
            var db = new DxfDatabase("AC1032");
            DxfTable table = Table(db);
            Filled(table);
            table.SetCustomData(1, 1, "Key", 11);
            table.SetToolTip(1, 1, string.Empty);

            DxfTable read = Only(DxfDatabase.Parse(db.ToText()));
            Assert.Equal(11, read.GetCustomData(1, 1, "Key"));
            Assert.Equal(7, read.GetCustomData(1, 1, "Num"));
            Assert.Equal(string.Empty, read.GetToolTip(1, 1));
        }

        [Fact]
        public void TheDataGoWithTheirCell_AsRowsArePutInAndTheTextChanges()
        {
            var db = new DxfDatabase("AC1032");
            DxfTable table = Table(db);
            Filled(table);
            table.InsertRows(1, 9.0, 1);
            table.SetTextString(2, 1, "two");

            DxfTable read = Only(DxfDatabase.Parse(db.ToText()));
            Assert.Equal("a tip\\Pof two", read.GetToolTip(2, 1));
            Assert.Equal(7, read.GetCustomData(2, 1, "Num"));
            Assert.Equal(string.Empty, read.GetToolTip(1, 1));
        }

        [Fact]
        public void ATableInNoDrawing_OneBeforeR2007_AndOtherValues_AreRefused()
        {
            var loose = new DxfTable(new GeoPoint3(0.0, 0.0, 0.0), 3, 3, 9.0, 30.0);
            Assert.Throws<InvalidOperationException>(() => loose.SetToolTip(1, 1, "tip"));

            var old = new DxfDatabase("AC1018");
            DxfTable table = Table(old);
            Assert.Throws<InvalidOperationException>(() => table.SetToolTip(1, 1, "tip"));

            DxfTable made = Table(new DxfDatabase("AC1032"));
            Assert.Throws<ArgumentException>(() => made.SetCustomData(1, 1, "Key", new object()));
            Assert.Throws<ArgumentException>(() => made.SetCustomData(1, 1, "ACAD_ROUNDTRIP_2008_CELL_CHECKSUM", 1));
            Assert.Throws<ArgumentException>(() => made.SetToolTip(1, 1, "two\nlines"));
            Assert.Throws<ArgumentOutOfRangeException>(() => made.SetToolTip(9, 1, "tip"));
        }
    }
}
