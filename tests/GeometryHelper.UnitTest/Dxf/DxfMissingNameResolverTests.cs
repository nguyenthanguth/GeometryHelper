using System;
using System.Collections.Generic;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// <see cref="DxfDatabase.MissingNameResolver"/>: a drawing asks it once for a record of a name its linetype, text style or
    /// dimension style table has none of, before the setter of an entity refuses the name; with none set the drawing refuses
    /// as it always did.
    /// </summary>
    public class DxfMissingNameResolverTests
    {
        private static DxfDatabase Drawing(params DxfEntity[] entities)
        {
            var db = new DxfDatabase("AC1027");

            foreach (DxfEntity entity in entities)
            {
                db.ModelSpace.AppendEntity(entity);
            }

            return db;
        }

        private static DxfLine Line() => new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));

        private static DxfDBText Text() =>
            new DxfDBText
            {
                TextString = "A",
                Position = new GeoPoint3(0, 0, 0),
                Height = 5,
            };

        private static DxfRotatedDimension Dimension(DxfDatabase db)
        {
            var dimension = new DxfRotatedDimension(
                0.0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(100, 20, 0),
                string.Empty,
                null
            );
            var picture = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(picture);
            dimension.DimBlock = picture;
            db.ModelSpace.AppendEntity(dimension);
            return dimension;
        }

        /// <summary>A resolver of a drawing's own (the one that "has" every name in <paramref name="known"/>), which records what it is asked.</summary>
        private static Func<DxfSymbolTable, string, bool> Resolver(List<string> asked, params string[] known) =>
            (table, name) =>
            {
                asked.Add(name);

                if (!known.Contains(name))
                {
                    return false;
                }

                if (table is DxfLinetypeTable)
                {
                    table.Add(new DxfLinetypeTableRecord { Name = name });
                }
                else if (table is DxfTextStyleTable)
                {
                    table.Add(new DxfTextStyleTableRecord { Name = name, FileName = "arial.ttf" });
                }
                else
                {
                    table.Add(new DxfDimStyleTableRecord { Name = name, Dimtxt = 3.5 });
                }

                return true;
            };

        [Fact]
        public void WithNoResolver_ANameTheTablesHaveNotIsRefusedAsItAlwaysWas()
        {
            DxfDatabase db = Drawing(Line(), Text());
            DxfDimension dimension = Dimension(db);

            Assert.Null(db.MissingNameResolver);
            ArgumentException linetype = Assert.Throws<ArgumentException>(() =>
                db.ModelSpace.OfType<DxfLine>().Single().Linetype = "DASHED"
            );
            ArgumentException style = Assert.Throws<ArgumentException>(() =>
                db.ModelSpace.OfType<DxfDBText>().Single().TextStyleName = "NOTE"
            );
            ArgumentException dim = Assert.Throws<ArgumentException>(() => dimension.DimensionStyleName = "Plan");

            Assert.Contains("The linetype DASHED is not in the file's linetype table", linetype.Message);
            Assert.Contains("The drawing has no text style named NOTE.", style.Message);
            Assert.Contains("The drawing has no dimension style named Plan.", dim.Message);
        }

        [Fact]
        public void AMissingLinetype_IsResolvedOnce_AndTheSetGoesThrough()
        {
            DxfDatabase db = Drawing(Line(), Line());
            var asked = new List<string>();
            db.MissingNameResolver = Resolver(asked, "DASHED");
            DxfLine first = db.ModelSpace.OfType<DxfLine>().First();
            DxfLine second = db.ModelSpace.OfType<DxfLine>().Last();

            first.Linetype = "DASHED";
            second.Linetype = "dashed";

            Assert.Equal("DASHED", first.Linetype);
            Assert.Equal("dashed", second.Linetype);
            Assert.True(db.LinetypeTable.Has("DASHED"));
            Assert.Equal(new[] { "DASHED" }, asked);
        }

        [Fact]
        public void ANameTheTableHas_IsNeverAsked_AndAGetterAndHasAreNotAsked()
        {
            DxfDatabase db = Drawing(Line(), Text());
            db.LinetypeTable.Add(new DxfLinetypeTableRecord { Name = "HAVE" });
            var asked = new List<string>();
            db.MissingNameResolver = Resolver(asked, "HAVE", "OTHER");

            db.ModelSpace.OfType<DxfLine>().Single().Linetype = "have";
            Assert.False(db.TextStyleTable.Has("NOTE"));
            _ = db.ModelSpace.OfType<DxfDBText>().Single().TextStyle;
            _ = db.ModelSpace.OfType<DxfDBText>().Single().TextStyleName;

            Assert.Empty(asked);
        }

        [Fact]
        public void AResolverThatDoesNotTakeTheName_LeavesTheRefusalAsItWas_AfterOneAsk()
        {
            DxfDatabase db = Drawing(Line());
            var asked = new List<string>();
            db.MissingNameResolver = Resolver(asked);

            ArgumentException refused = Assert.Throws<ArgumentException>(() =>
                db.ModelSpace.OfType<DxfLine>().Single().Linetype = "DASHED"
            );

            Assert.Contains("The linetype DASHED is not in the file's linetype table", refused.Message);
            Assert.Equal(new[] { "DASHED" }, asked);
        }

        [Fact]
        public void AResolverThatThrowsAnArgumentException_IsARefusal_WithTheWordsOfTheLibrary()
        {
            DxfDatabase db = Drawing(Line(), Text());
            int calls = 0;
            db.MissingNameResolver = (table, name) =>
            {
                calls++;
                throw new ArgumentException("the resolver's own words");
            };

            ArgumentException linetype = Assert.Throws<ArgumentException>(() =>
                db.ModelSpace.OfType<DxfLine>().Single().Linetype = "DASHED"
            );
            ArgumentException style = Assert.Throws<ArgumentException>(() =>
                db.ModelSpace.OfType<DxfDBText>().Single().TextStyleName = "NOTE"
            );

            Assert.Contains("The linetype DASHED is not in the file's linetype table", linetype.Message);
            Assert.Contains("The drawing has no text style named NOTE.", style.Message);
            Assert.Equal(2, calls);
        }

        [Fact]
        public void AResolverThatSaysYesAndAddsNothing_IsAskedOnce_AndTheNameIsRefused()
        {
            DxfDatabase db = Drawing(Line());
            int calls = 0;
            db.MissingNameResolver = (table, name) =>
            {
                calls++;
                return true;
            };

            Assert.Throws<ArgumentException>(() => db.ModelSpace.OfType<DxfLine>().Single().Linetype = "DASHED");
            Assert.Equal(1, calls);
        }

        [Fact]
        public void AResolverThatSetsAnotherName_IsNotAskedAgainWhileItRuns()
        {
            DxfDatabase db = Drawing(Line(), Line());
            DxfLine other = db.ModelSpace.OfType<DxfLine>().Last();
            int calls = 0;
            db.MissingNameResolver = (table, name) =>
            {
                calls++;
                other.Linetype = "ELSEWHERE";
                return false;
            };

            Assert.Throws<ArgumentException>(() => db.ModelSpace.OfType<DxfLine>().First().Linetype = "DASHED");
            Assert.Equal(1, calls);
        }

        [Fact]
        public void AMissingTextStyle_IsResolved_ForATextAndAnMText()
        {
            var mtext = new DxfMText
            {
                Contents = "A",
                Location = new GeoPoint3(0, 0, 0),
                TextHeight = 5,
            };
            DxfDatabase db = Drawing(Text(), mtext);
            var asked = new List<string>();
            db.MissingNameResolver = Resolver(asked, "NOTE");

            db.ModelSpace.OfType<DxfDBText>().Single().TextStyleName = "NOTE";
            mtext.TextStyleName = "note";

            Assert.Equal("NOTE", db.ModelSpace.OfType<DxfDBText>().Single().TextStyleName);
            Assert.Equal("NOTE", mtext.TextStyleName);
            Assert.Equal("arial.ttf", db.TextStyleTable["NOTE"].FileName);
            Assert.Equal(new[] { "NOTE" }, asked);
        }

        [Fact]
        public void AMissingDimensionStyle_IsResolved_ForADimensionALeaderAndAToleranceKeepingTheRecordsOwnSettings()
        {
            var leader = new DxfLeader();
            leader.AppendVertex(new GeoPoint3(0.0, 0.0, 0.0));
            leader.AppendVertex(new GeoPoint3(10.0, 10.0, 0.0));
            var tolerance = new DxfTolerance
            {
                Text = "%%v0.05",
                Location = new GeoPoint3(0.0, 0.0, 0.0),
                Direction = new GeoVector3(1.0, 0.0, 0.0),
            };
            DxfDatabase db = Drawing(leader, tolerance);
            DxfDimension dimension = Dimension(db);
            var asked = new List<string>();
            db.MissingNameResolver = Resolver(asked, "Plan");

            dimension.DimensionStyleName = "Plan";
            leader.DimensionStyleName = "plan";
            tolerance.DimensionStyleName = "PLAN";

            Assert.Equal("Plan", dimension.DimensionStyleName);
            Assert.Equal("Plan", leader.DimensionStyleName);
            Assert.Equal("Plan", tolerance.DimensionStyleName);
            Assert.Equal(3.5, db.DimStyleTable["Plan"].Dimtxt, 6);
            Assert.Equal(new[] { "Plan" }, asked);
        }

        [Fact]
        public void AResolverNotSet_OnACopyOfADrawing_IsNotInherited()
        {
            DxfDatabase db = Drawing(Line());
            db.MissingNameResolver = Resolver(new List<string>(), "DASHED");

            DxfDatabase copy = DxfDatabase.Parse(db.ToText());

            Assert.Null(copy.MissingNameResolver);
            Assert.Throws<ArgumentException>(() => copy.ModelSpace.OfType<DxfLine>().Single().Linetype = "DASHED");
        }
    }
}
