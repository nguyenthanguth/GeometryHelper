using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The association of a dimension (its DIMASSOC under ACAD_DIMASSOC) goes with the dimension when it is copied together
    /// with the objects it is tied to, as AutoCAD 2021's -XREF Bind, BLOCK, WBLOCK and INSERT keep it (measured in
    /// accoreconsole): the copy names the copies of the objects, and each of them lists the new DIMASSOC as a reactor.
    /// </summary>
    public class DxfCloneDimAssocTests
    {
        /// <summary>A drawing with a line from (0, 0) to (100, 0) and a DIMLINEAR tied to both of its ends.</summary>
        private static DxfDatabase Tied(out DxfLine line, out DxfRotatedDimension dimension)
        {
            var db = new DxfDatabase("AC1027");
            line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(line);
            dimension = Dimension(db, line.StartPoint, line.EndPoint);
            db.ModelSpace.AppendEntity(dimension);
            dimension.SetDimAssoc(
                new[]
                {
                    new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, line.Handle, 0, 0.0, line.StartPoint, null),
                    new DxfOsnapPointRef(1, DxfOsnapType.Endpoint, line.Handle, 0, 1.0, line.EndPoint, null),
                }
            );
            return db;
        }

        private static DxfRotatedDimension Dimension(DxfDatabase db, GeoPoint3 first, GeoPoint3 second)
        {
            var block = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block);
            return new DxfRotatedDimension(0.0, first, second, new GeoPoint3(100, 20, 0), string.Empty, null)
            {
                DimBlock = block,
            };
        }

        /// <summary>A host that holds a few entities already, so that the handles of its copies are not those of the originals.</summary>
        private static DxfDatabase Host()
        {
            var host = new DxfDatabase("AC1032");

            for (int i = 0; i < 7; i++)
            {
                host.ModelSpace.AppendEntity(new DxfCircle(new GeoPoint3(i * 10, 0, 0), GeoVector3.ZAxis, 1.0));
            }

            return host;
        }

        private static void AssertTiedToBothEnds(DxfRotatedDimension dimension, DxfLine line)
        {
            DxfDimAssoc assoc = dimension.DimAssoc;
            Assert.NotNull(assoc);
            Assert.Equal(dimension.Handle, assoc.DimensionHandle);
            Assert.Equal(3, assoc.AssociativityFlags);
            DxfOsnapPointRef[] references = assoc.PointReferences.ToArray();
            Assert.Equal(2, references.Length);
            Assert.Equal(DxfOsnapType.StartPoint, references[0].OsnapType);
            Assert.Equal(line.Handle, references[0].ObjectHandle);
            Assert.Equal(DxfOsnapType.Endpoint, references[1].OsnapType);
            Assert.Equal(line.Handle, references[1].ObjectHandle);
            Assert.Equal(1.0, references[1].NearParameter);
            Assert.Equal(new[] { assoc.Handle }, line.GetPersistentReactorIds());
            Assert.Equal(new[] { assoc.Handle }, dimension.GetPersistentReactorIds());
        }

        [Fact]
        public void ABoundExternalReference_KeepsTheDimensionTiedToTheCopyOfItsLine()
        {
            DxfDatabase referenced = Tied(out DxfLine original, out DxfRotatedDimension originalDimension);
            DxfDatabase host = Host();
            DxfBlockTableRecord x = host.AttachXref("x.dxf", "x");
            host.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, x));

            host.BindXref(x, referenced, false);

            DxfLine line = x.OfType<DxfLine>().Single();
            var dimension = x.OfType<DxfRotatedDimension>().Single();
            Assert.NotEqual(original.Handle, line.Handle);
            AssertTiedToBothEnds(dimension, line);
            AssertTiedToBothEnds(originalDimension, original);

            var again = DxfDatabase.Parse(host.ToText());
            var bound = again.BlockTable["x"].OfType<DxfRotatedDimension>().Single();
            AssertTiedToBothEnds(bound, again.BlockTable["x"].OfType<DxfLine>().Single());
            Assert.Equal(host.ToText(), again.ToText());
        }

        [Fact]
        public void AnInsertedExternalReference_KeepsTheDimensionTiedToTheCopyOfItsLine()
        {
            DxfDatabase referenced = Tied(out _, out _);
            DxfDatabase host = Host();
            DxfBlockTableRecord x = host.AttachXref("x.dxf", "x");
            host.ModelSpace.AppendEntity(new DxfBlockReference(GeoPoint3.Origin, x));

            host.BindXref(x, referenced, true);

            AssertTiedToBothEnds(x.OfType<DxfRotatedDimension>().Single(), x.OfType<DxfLine>().Single());
        }

        [Fact]
        public void ADrawingMadeABlock_KeepsTheDimensionTiedToTheCopyOfItsLine()
        {
            DxfDatabase source = Tied(out _, out _);
            DxfDatabase host = Host();

            DxfBlockTableRecord block = host.Insert("IN", source, true);

            AssertTiedToBothEnds(block.OfType<DxfRotatedDimension>().Single(), block.OfType<DxfLine>().Single());
        }

        [Fact]
        public void ADimensionAndItsLineCopiedTogetherWithinTheDrawing_AreTiedToEachOther_AndTheOriginalsStayTied()
        {
            DxfDatabase db = Tied(out DxfLine line, out DxfRotatedDimension dimension);
            var block = new DxfBlockTableRecord { Name = "COPY" };
            db.BlockTable.Add(block);

            db.WblockCloneObjects(new DxfEntity[] { dimension, line }, block);

            AssertTiedToBothEnds(block.OfType<DxfRotatedDimension>().Single(), block.OfType<DxfLine>().Single());
            AssertTiedToBothEnds(dimension, line);
        }

        [Fact]
        public void ADimensionCopiedAloneWithinTheDrawing_StaysTiedToTheLine_ItListsTheNewDimAssocToo()
        {
            DxfDatabase db = Tied(out DxfLine line, out DxfRotatedDimension dimension);
            var block = new DxfBlockTableRecord { Name = "COPY" };
            db.BlockTable.Add(block);
            string original = dimension.DimAssoc.Handle;

            db.WblockCloneObjects(new DxfEntity[] { dimension }, block);

            DxfDimAssoc assoc = block.OfType<DxfRotatedDimension>().Single().DimAssoc;
            Assert.NotNull(assoc);
            Assert.NotEqual(original, assoc.Handle);
            Assert.Equal(3, assoc.AssociativityFlags);
            Assert.All(assoc.PointReferences, r => Assert.Equal(line.Handle, r.ObjectHandle));
            Assert.Equal(
                new[] { original, assoc.Handle },
                line.GetPersistentReactorIds().OrderBy(h => h.Length).ThenBy(h => h)
            );
            Assert.Equal(original, dimension.DimAssoc.Handle);
        }

        [Fact]
        public void ADimensionCopiedAloneIntoAnotherDrawing_IsTiedToNothing_AndTheOriginalStaysTied()
        {
            DxfDatabase db = Tied(out DxfLine line, out DxfRotatedDimension dimension);
            DxfDatabase host = Host();

            db.WblockCloneObjects(new DxfEntity[] { dimension }, host.ModelSpace);

            Assert.Null(host.ModelSpace.OfType<DxfRotatedDimension>().Single().DimAssoc);
            AssertTiedToBothEnds(dimension, line);
        }

        /// <summary>Two lines and a dimension tied to the start of the first and the start of the second.</summary>
        private static DxfDatabase TiedToTwoLines(
            out DxfLine first,
            out DxfLine second,
            out DxfRotatedDimension dimension
        )
        {
            var db = new DxfDatabase("AC1027");
            first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            second = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(110, 0, 0));
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            dimension = Dimension(db, first.StartPoint, second.StartPoint);
            db.ModelSpace.AppendEntity(dimension);
            dimension.SetDimAssoc(
                new[]
                {
                    new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, first.Handle, 0, 0.0, first.StartPoint, null),
                    new DxfOsnapPointRef(1, DxfOsnapType.StartPoint, second.Handle, 0, 0.0, second.StartPoint, null),
                }
            );
            return db;
        }

        [Fact]
        public void ADimensionTiedToTwoLinesCopiedWithOneOfThemWithinTheDrawing_KeepsTheOtherPointOnTheOriginalLine()
        {
            DxfDatabase db = TiedToTwoLines(out DxfLine first, out DxfLine second, out DxfRotatedDimension dimension);
            var block = new DxfBlockTableRecord { Name = "COPY" };
            db.BlockTable.Add(block);

            db.WblockCloneObjects(new DxfEntity[] { first, dimension }, block);

            DxfLine copiedFirst = block.OfType<DxfLine>().Single();
            DxfDimAssoc assoc = block.OfType<DxfRotatedDimension>().Single().DimAssoc;
            Assert.NotNull(assoc);
            Assert.Equal(3, assoc.AssociativityFlags);
            DxfOsnapPointRef[] references = assoc.PointReferences.ToArray();
            Assert.Equal(copiedFirst.Handle, references[0].ObjectHandle);
            Assert.Equal(second.Handle, references[1].ObjectHandle);
            Assert.Equal(new[] { assoc.Handle }, copiedFirst.GetPersistentReactorIds());
            Assert.Contains(assoc.Handle, second.GetPersistentReactorIds());
            Assert.Contains(dimension.DimAssoc.Handle, second.GetPersistentReactorIds());
            Assert.NotEqual(assoc.Handle, dimension.DimAssoc.Handle);
        }

        [Fact]
        public void ADimensionTiedToTwoLinesCopiedWithOneOfThemIntoAnotherDrawing_IsTiedToTheCopiedOneOnly()
        {
            DxfDatabase db = TiedToTwoLines(out DxfLine first, out DxfLine second, out DxfRotatedDimension dimension);
            DxfDatabase host = Host();

            db.WblockCloneObjects(new DxfEntity[] { first, dimension }, host.ModelSpace);

            DxfDimAssoc assoc = host.ModelSpace.OfType<DxfRotatedDimension>().Single().DimAssoc;
            Assert.NotNull(assoc);
            Assert.Equal(1, assoc.AssociativityFlags);
            DxfOsnapPointRef reference = assoc.PointReferences.Single();
            Assert.Equal(0, reference.PointIndex);
            Assert.Equal(host.ModelSpace.OfType<DxfLine>().Single().Handle, reference.ObjectHandle);
            Assert.Equal(new[] { dimension.DimAssoc.Handle }, second.GetPersistentReactorIds());
        }

        [Fact]
        public void ADrawingInsertedMovedByATranslation_HasTheDimAssocPointsMovedToo()
        {
            DxfDatabase source = Tied(out _, out _);
            var host = new DxfDatabase("AC1032");

            host.Insert(
                GeoTransform3.Translation(new GeoVector3(500, 300, 0)),
                DxfDatabase.Parse(source.ToText()),
                true
            );

            DxfLine line = host.ModelSpace.OfType<DxfLine>().Single();
            DxfRotatedDimension dimension = host.ModelSpace.OfType<DxfRotatedDimension>().Single();
            Assert.Equal(new GeoPoint3(500, 300, 0), line.StartPoint);
            AssertTiedToBothEnds(dimension, line);
            DxfOsnapPointRef[] references = dimension.DimAssoc.PointReferences.ToArray();
            Assert.Equal(new GeoPoint3(500, 300, 0), references[0].Point);
            Assert.Equal(new GeoPoint3(600, 300, 0), references[1].Point);
        }

        [Fact]
        public void ADimensionTiedByAPerpendicularCopiedWithBothLines_NamesTheCopiesOfBoth()
        {
            var db = new DxfDatabase("AC1027");
            var first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            var second = new DxfLine(new GeoPoint3(0, 30, 0), new GeoPoint3(100, 30, 0));
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            DxfRotatedDimension dimension = Dimension(db, first.StartPoint, new GeoPoint3(0, 30, 0));
            db.ModelSpace.AppendEntity(dimension);
            var start = new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, first.Handle, 0, 0.0, first.StartPoint, null);
            var foot = new DxfOsnapPointRef(
                1,
                DxfOsnapType.Perpendicular,
                second.Handle,
                0,
                0.0,
                new GeoPoint3(0, 30, 0),
                null
            ).WithLastPoint(start);
            dimension.SetDimAssoc(new[] { start, foot });
            var block = new DxfBlockTableRecord { Name = "COPY" };
            db.BlockTable.Add(block);

            db.WblockCloneObjects(new DxfEntity[] { first, second, dimension }, block);

            DxfLine[] lines = block.OfType<DxfLine>().ToArray();
            DxfOsnapPointRef[] references = block
                .OfType<DxfRotatedDimension>()
                .Single()
                .DimAssoc.PointReferences.ToArray();
            Assert.Equal(2, references.Length);
            Assert.Equal(lines[0].Handle, references[0].ObjectHandle);
            Assert.Equal(lines[1].Handle, references[1].ObjectHandle);
            Assert.Equal(lines[0].Handle, references[1].LastPointReference.ObjectHandle);
        }

        /// <summary>
        /// A drawing with a line in the block B, B placed in the block O, O placed in model space, and a DIMLINEAR tied to both
        /// ends of the line through the two INSERTs.
        /// </summary>
        private static DxfDatabase Nested(
            out DxfBlockReference outer,
            out DxfLine line,
            out DxfRotatedDimension dimension
        )
        {
            var db = new DxfDatabase("AC1032");
            var inner = new DxfBlockTableRecord { Name = "B" };
            db.BlockTable.Add(inner);
            line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            inner.AppendEntity(line);
            var around = new DxfBlockTableRecord { Name = "O" };
            db.BlockTable.Add(around);
            var step = new DxfBlockReference(GeoPoint3.Origin, inner);
            around.AppendEntity(step);
            outer = new DxfBlockReference(GeoPoint3.Origin, around);
            db.ModelSpace.AppendEntity(outer);
            dimension = Dimension(db, line.StartPoint, line.EndPoint);
            db.ModelSpace.AppendEntity(dimension);
            var path = new[] { outer.Handle, step.Handle };
            dimension.SetDimAssoc(
                new[]
                {
                    Through(0, DxfOsnapType.StartPoint, line.Handle, 0.0, line.StartPoint, path),
                    Through(1, DxfOsnapType.Endpoint, line.Handle, 1.0, line.EndPoint, path),
                }
            );
            return db;
        }

        private static DxfOsnapPointRef Through(
            int index,
            DxfOsnapType snap,
            string handle,
            double parameter,
            GeoPoint3 point,
            string[] path
        ) =>
            new DxfOsnapPointRef(
                index,
                snap,
                handle,
                2,
                0,
                parameter,
                point,
                null,
                2,
                0,
                null,
                null,
                null,
                null,
                path,
                null
            );

        private static void AssertTiedThrough(DxfDatabase db, DxfRotatedDimension dimension, DxfBlockReference outer)
        {
            DxfDimAssoc assoc = dimension.DimAssoc;
            Assert.NotNull(assoc);
            DxfBlockTableRecord around = db.BlockTable["O"];
            var step = (DxfBlockReference)around.Single();
            DxfLine line = db.BlockTable["B"].OfType<DxfLine>().Single();

            Assert.All(assoc.PointReferences, r =>
            {
                Assert.Equal(new[] { outer.Handle, step.Handle }, r.PathHandles);
                Assert.Equal(line.Handle, r.ObjectHandle);
            });
            Assert.Equal(2, assoc.PointReferences.Count);
            Assert.Equal(new[] { assoc.Handle }, outer.GetPersistentReactorIds());
            Assert.Empty(step.GetPersistentReactorIds());
            Assert.Empty(line.GetPersistentReactorIds());
        }

        [Fact]
        public void ADimensionTiedIntoABlock_IsListedByTheInsertInTheSpaceAlone()
        {
            DxfDatabase db = Nested(out DxfBlockReference outer, out DxfLine line, out DxfRotatedDimension dimension);

            AssertTiedThrough(db, dimension, outer);

            DxfDatabase read = DxfDatabase.Parse(db.ToText());
            AssertTiedThrough(
                read,
                read.ModelSpace.OfType<DxfRotatedDimension>().Single(),
                read.ModelSpace.OfType<DxfBlockReference>().Single()
            );

            dimension.ReleaseDimAssoc();
            Assert.Empty(outer.GetPersistentReactorIds());
        }

        [Fact]
        public void CopiedWithTheInsert_ItIsTiedThroughTheCopyOfIt_ToTheSameObjectsOfTheBlock()
        {
            DxfDatabase db = Nested(out DxfBlockReference outer, out DxfLine line, out DxfRotatedDimension dimension);

            IReadOnlyList<DxfEntity> made = db.WblockCloneObjects(new DxfEntity[] { outer, dimension }, db.ModelSpace);

            AssertTiedThrough(db, (DxfRotatedDimension)made[1], (DxfBlockReference)made[0]);
            AssertTiedThrough(db, dimension, outer);
        }

        [Fact]
        public void CopiedWithoutTheInsert_ADimensionTiedIntoABlockIsTiedToNothing()
        {
            DxfDatabase db = Nested(out DxfBlockReference outer, out DxfLine line, out DxfRotatedDimension dimension);

            IReadOnlyList<DxfEntity> made = db.WblockCloneObjects(new DxfEntity[] { dimension }, db.ModelSpace);

            Assert.Null(((DxfDimension)made[0]).DimAssoc);
            AssertTiedThrough(db, dimension, outer);
        }

        [Fact]
        public void CopiedIntoAnotherDrawing_ItIsTiedThroughTheBlocksBrought()
        {
            DxfDatabase source = Nested(
                out DxfBlockReference outer,
                out DxfLine line,
                out DxfRotatedDimension dimension
            );
            DxfDatabase host = Host();

            IReadOnlyList<DxfEntity> made = source.WblockCloneObjects(
                new DxfEntity[] { outer, dimension },
                host.ModelSpace
            );

            AssertTiedThrough(host, (DxfRotatedDimension)made[1], (DxfBlockReference)made[0]);
        }

        [Fact]
        public void InsertedIntoAnotherDrawing_ItIsTiedThroughTheBlocksMerged()
        {
            DxfDatabase source = Nested(out _, out _, out _);
            DxfDatabase host = Host();

            host.Insert(GeoTransform3.Translation(new GeoVector3(0, 500, 0)), source, true);

            AssertTiedThrough(
                host,
                host.ModelSpace.OfType<DxfRotatedDimension>().Single(),
                host.ModelSpace.OfType<DxfBlockReference>().Single()
            );
        }

        [Fact]
        public void InsertedWhereABlockOfTheNameIsThere_TheTieIsLeftOut()
        {
            DxfDatabase source = Nested(out _, out _, out _);
            DxfDatabase host = Host();
            var own = new DxfBlockTableRecord { Name = "B" };
            host.BlockTable.Add(own);
            own.AppendEntity(new DxfCircle(GeoPoint3.Origin, GeoVector3.ZAxis, 5.0));

            host.Insert(GeoTransform3.Identity, source, true);

            Assert.Null(host.ModelSpace.OfType<DxfRotatedDimension>().Single().DimAssoc);
            Assert.Empty(host.ModelSpace.OfType<DxfBlockReference>().Single().GetPersistentReactorIds());
        }

        [Fact]
        public void SeveralDimensionsOnOneInsert_EachTakeOutTheirOwnReactorAlone()
        {
            DxfDatabase db = Nested(out DxfBlockReference outer, out DxfLine line, out DxfRotatedDimension first);
            string[] path = first.DimAssoc.PointReferences[0].PathHandles.ToArray();
            var other = new DxfBlockReference(new GeoPoint3(0, 300, 0), db.BlockTable["O"]);
            db.ModelSpace.AppendEntity(other);
            DxfRotatedDimension second = Dimension(db, line.StartPoint, line.EndPoint);
            db.ModelSpace.AppendEntity(second);
            var otherPath = new[] { other.Handle, path[1] };

            // Its two points on two INSERTs.
            second.SetDimAssoc(
                new[]
                {
                    Through(0, DxfOsnapType.StartPoint, line.Handle, 0.0, line.StartPoint, path),
                    Through(1, DxfOsnapType.Endpoint, line.Handle, 1.0, line.EndPoint, otherPath),
                }
            );
            string one = first.DimAssoc.Handle;
            string two = second.DimAssoc.Handle;
            Assert.Equal(new[] { one, two }, outer.GetPersistentReactorIds());
            Assert.Equal(new[] { two }, other.GetPersistentReactorIds());

            // Tied to the other alone, it leaves the reactor of the first where it is.
            second.SetDimAssoc(new[] { Through(1, DxfOsnapType.Endpoint, line.Handle, 1.0, line.EndPoint, otherPath) });
            Assert.Equal(two, second.DimAssoc.Handle);
            Assert.Equal(new[] { one }, outer.GetPersistentReactorIds());
            Assert.Equal(new[] { two }, other.GetPersistentReactorIds());

            second.SetDimAssoc(new[] { Through(1, DxfOsnapType.Endpoint, line.Handle, 1.0, line.EndPoint, path) });
            second.ReleaseDimAssoc();
            AssertTiedThrough(db, first, outer);
            Assert.Empty(other.GetPersistentReactorIds());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATieIntoAnExternalReference_IsToTheCopyInTheBlock_OnceItIsBound(bool insertBind)
        {
            var referenced = new DxfDatabase("AC1032");
            var there = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            referenced.ModelSpace.AppendEntity(there);
            DxfDatabase db = Host();
            DxfBlockTableRecord x = db.AttachXref("x.dxf", "x");
            var insert = new DxfBlockReference(GeoPoint3.Origin, x);
            db.ModelSpace.AppendEntity(insert);
            DxfRotatedDimension dimension = Dimension(db, there.StartPoint, there.EndPoint);
            db.ModelSpace.AppendEntity(dimension);
            DxfOsnapPointRef Tied(int index, DxfOsnapType snap, double parameter, GeoPoint3 point) =>
                new DxfOsnapPointRef(
                    index,
                    snap,
                    insert.Handle,
                    2,
                    0,
                    parameter,
                    point,
                    null,
                    2,
                    0,
                    null,
                    null,
                    new[] { there.Handle }
                );
            dimension.SetDimAssoc(
                new[]
                {
                    Tied(0, DxfOsnapType.StartPoint, 0.0, there.StartPoint),
                    Tied(1, DxfOsnapType.Endpoint, 1.0, there.EndPoint),
                }
            );
            string handle = dimension.DimAssoc.Handle;

            db.BindXref(x, referenced, insertBind);

            // AutoCAD 2021 opens the file with no error, and the dimension follows the INSERT moved there.
            DxfLine bound = x.OfType<DxfLine>().Single();
            Assert.NotEqual(there.Handle, bound.Handle);
            Assert.Equal(handle, dimension.DimAssoc.Handle);
            Assert.Equal(2, dimension.DimAssoc.PointReferences.Count);
            Assert.All(dimension.DimAssoc.PointReferences, r =>
            {
                Assert.Equal(new[] { insert.Handle }, r.PathHandles);
                Assert.Equal(bound.Handle, r.ObjectHandle);
                Assert.Empty(r.XrefHandles);
            });
            Assert.Equal(new[] { handle }, insert.GetPersistentReactorIds());
            Assert.Empty(bound.GetPersistentReactorIds());
        }

        // AutoCAD 2021 writes a snap into a block of an external reference as the INSERT and then a 301 for the nested INSERT
        // and one for the object, by their handles in the referenced file; bound, its -XREF Bind goes 331 through all three.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATieIntoANestedBlockOfAnExternalReference_IsThroughTheCopies_OnceItIsBound(bool insertBind)
        {
            var referenced = new DxfDatabase("AC1032");
            var inner = new DxfBlockTableRecord { Name = "INNER" };
            referenced.BlockTable.Add(inner);
            var there = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            inner.AppendEntity(there);
            var step = new DxfBlockReference(GeoPoint3.Origin, inner);
            referenced.ModelSpace.AppendEntity(step);
            DxfDatabase db = Host();
            DxfBlockTableRecord x = db.AttachXref("x.dxf", "x");
            var insert = new DxfBlockReference(GeoPoint3.Origin, x);
            db.ModelSpace.AppendEntity(insert);
            DxfRotatedDimension dimension = Dimension(db, there.StartPoint, there.EndPoint);
            db.ModelSpace.AppendEntity(dimension);
            var nested = new[] { step.Handle, there.Handle };
            dimension.SetDimAssoc(
                new[]
                {
                    Seen(0, DxfOsnapType.StartPoint, insert.Handle, 0.0, there.StartPoint, nested),
                    Seen(1, DxfOsnapType.Endpoint, insert.Handle, 1.0, there.EndPoint, nested),
                }
            );

            db.BindXref(x, referenced, insertBind);

            var boundStep = x.OfType<DxfBlockReference>().Single();
            DxfLine bound = db.BlockTable[boundStep.Name].OfType<DxfLine>().Single();
            Assert.NotEqual(there.Handle, bound.Handle);
            Assert.Equal(2, dimension.DimAssoc.PointReferences.Count);
            Assert.All(dimension.DimAssoc.PointReferences, r =>
            {
                Assert.Equal(new[] { insert.Handle, boundStep.Handle }, r.PathHandles);
                Assert.Equal(bound.Handle, r.ObjectHandle);
                Assert.Empty(r.XrefHandles);
            });
            Assert.Equal(new[] { dimension.DimAssoc.Handle }, insert.GetPersistentReactorIds());
        }

        private static DxfOsnapPointRef Seen(
            int index,
            DxfOsnapType snap,
            string insert,
            double parameter,
            GeoPoint3 point,
            string[] xref
        ) => new DxfOsnapPointRef(index, snap, insert, 2, 0, parameter, point, null, 2, 0, null, null, xref);

        /// <summary>The drawing of <see cref="Nested"/> with a LEADER from the start of the line, tied there through the two
        /// INSERTs, as AutoCAD 2021's QLEADER ties one.</summary>
        private static DxfDatabase Led(out DxfBlockReference outer, out DxfLine line, out DxfLeader leader)
        {
            DxfDatabase db = Nested(out outer, out line, out DxfRotatedDimension dimension);
            string[] path = dimension.DimAssoc.PointReferences[0].PathHandles.ToArray();
            dimension.Erase();
            leader = new DxfLeader();
            leader.AppendVertex(line.StartPoint);
            leader.AppendVertex(new GeoPoint3(30, 40, 0));
            db.ModelSpace.AppendEntity(leader);
            DxfDimension.Tie(
                leader,
                new List<DxfOsnapPointRef>
                {
                    Through(0, DxfOsnapType.StartPoint, line.Handle, 0.0, line.StartPoint, path),
                }
            );
            return db;
        }

        private static DxfDimAssoc AssocOf(DxfEntity entity) => DxfDimension.AssocOf(entity);

        private static void AssertLedThrough(DxfDatabase db, DxfLeader leader, DxfBlockReference outer, double y = 0)
        {
            DxfDimAssoc assoc = AssocOf(leader);
            Assert.NotNull(assoc);
            Assert.Equal(leader.Handle, assoc.DimensionHandle);
            var step = (DxfBlockReference)db.BlockTable["O"].Single();
            DxfLine line = db.BlockTable["B"].OfType<DxfLine>().Single();
            DxfOsnapPointRef reference = Assert.Single(assoc.PointReferences);
            Assert.Equal(new[] { outer.Handle, step.Handle }, reference.PathHandles);
            Assert.Equal(line.Handle, reference.ObjectHandle);
            Assert.Equal(y, reference.Point.Y, 6);
            Assert.Contains(assoc.Handle, outer.GetPersistentReactorIds());
        }

        [Fact]
        public void ALeaderCopiedWithTheInsert_IsTiedThroughTheCopyOfIt()
        {
            DxfDatabase db = Led(out DxfBlockReference outer, out _, out DxfLeader leader);

            IReadOnlyList<DxfEntity> made = db.WblockCloneObjects(new DxfEntity[] { outer, leader }, db.ModelSpace);

            AssertLedThrough(db, (DxfLeader)made[1], (DxfBlockReference)made[0]);
            AssertLedThrough(db, leader, outer);
            Assert.Single(((DxfBlockReference)made[0]).GetPersistentReactorIds());
        }

        [Fact]
        public void ALeaderCopiedAloneWithinTheDrawing_FollowsTheRuleOfADimension_AndIsTiedToNothingThroughABlock()
        {
            DxfDatabase db = Led(out DxfBlockReference outer, out _, out DxfLeader leader);

            IReadOnlyList<DxfEntity> made = db.WblockCloneObjects(new DxfEntity[] { leader }, db.ModelSpace);

            Assert.Null(AssocOf((DxfEntity)made[0]));
            AssertLedThrough(db, leader, outer);
        }

        // AutoCAD 2021: a LEADER of a line copied alone by COPY is tied to nothing; taken into a block by BLOCK, the line left
        // where it is, it stays tied to it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALeaderOfALineCopiedAlone_IsTiedToItOnlyInABlockDefinition(bool intoABlock)
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(line);
            var leader = new DxfLeader();
            leader.AppendVertex(line.StartPoint);
            leader.AppendVertex(new GeoPoint3(30, 40, 0));
            db.ModelSpace.AppendEntity(leader);
            DxfDimension.Tie(
                leader,
                new List<DxfOsnapPointRef>
                {
                    new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, line.Handle, 0, 0.0, line.StartPoint, null),
                }
            );
            var block = new DxfBlockTableRecord { Name = "HB" };
            db.BlockTable.Add(block);

            var copy = (DxfLeader)
                db.WblockCloneObjects(new DxfEntity[] { leader }, intoABlock ? block : db.ModelSpace)[0];

            if (intoABlock)
            {
                Assert.Equal(line.Handle, Assert.Single(AssocOf(copy).PointReferences).ObjectHandle);
            }
            else
            {
                Assert.Null(AssocOf(copy));
                Assert.Single(line.GetPersistentReactorIds());
            }
        }

        [Fact]
        public void ALeaderCopiedIntoAnotherDrawing_IsTiedThroughTheBlocksBrought()
        {
            DxfDatabase source = Led(out DxfBlockReference outer, out _, out DxfLeader leader);
            DxfDatabase host = Host();

            IReadOnlyList<DxfEntity> made = source.WblockCloneObjects(
                new DxfEntity[] { outer, leader },
                host.ModelSpace
            );

            AssertLedThrough(host, (DxfLeader)made[1], (DxfBlockReference)made[0]);
        }

        [Fact]
        public void ALeaderInsertedMovedIntoAnotherDrawing_IsTiedWhereItStands()
        {
            DxfDatabase source = Led(out _, out _, out _);
            DxfDatabase host = Host();

            host.Insert(GeoTransform3.Translation(new GeoVector3(0, 500, 0)), source, true);

            AssertLedThrough(
                host,
                host.ModelSpace.OfType<DxfLeader>().Single(),
                host.ModelSpace.OfType<DxfBlockReference>().Single(),
                500
            );
        }

        [Fact]
        public void ALeaderOfALine_IsTiedToTheCopyOfIt_InADrawingMadeABlock()
        {
            var source = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            source.ModelSpace.AppendEntity(line);
            var leader = new DxfLeader();
            leader.AppendVertex(line.StartPoint);
            leader.AppendVertex(new GeoPoint3(30, 40, 0));
            source.ModelSpace.AppendEntity(leader);
            DxfDimension.Tie(
                leader,
                new List<DxfOsnapPointRef>
                {
                    new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, line.Handle, 0, 0.0, line.StartPoint, null),
                }
            );

            DxfBlockTableRecord block = Host().Insert("IN", source, true);

            DxfDimAssoc assoc = AssocOf(block.OfType<DxfLeader>().Single());
            DxfLine copy = block.OfType<DxfLine>().Single();
            Assert.Equal(copy.Handle, Assert.Single(assoc.PointReferences).ObjectHandle);
            Assert.Equal(new[] { assoc.Handle }, copy.GetPersistentReactorIds());
        }

        [Fact]
        public void BoundInADrawingWithTiesToNoObject_TheReferenceIsBound_AndTheOtherTiesAreLeftAsTheyWere()
        {
            var referenced = new DxfDatabase("AC1032");
            var there = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            referenced.ModelSpace.AppendEntity(there);
            DxfDatabase db = Host();
            var insert = new DxfBlockReference(GeoPoint3.Origin, db.AttachXref("x.dxf", "x"));
            db.ModelSpace.AppendEntity(insert);
            var line = new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0));
            db.ModelSpace.AppendEntity(line);
            var start = new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, line.Handle, 0, 0.0, line.StartPoint, null);
            var end = new DxfOsnapPointRef(1, DxfOsnapType.Endpoint, line.Handle, 0, 1.0, line.EndPoint, null);
            DxfRotatedDimension beside = Dimension(db, line.StartPoint, line.EndPoint);
            db.ModelSpace.AppendEntity(beside);
            beside.SetDimAssoc(new[] { start, end });
            DxfRotatedDimension across = Dimension(db, line.StartPoint, there.EndPoint);
            db.ModelSpace.AppendEntity(across);
            across.SetDimAssoc(
                new[]
                {
                    start,
                    new DxfOsnapPointRef(
                        1,
                        DxfOsnapType.Endpoint,
                        insert.Handle,
                        2,
                        0,
                        1.0,
                        there.EndPoint,
                        null,
                        2,
                        0,
                        null,
                        null,
                        new[] { there.Handle }
                    ),
                }
            );

            // The line named by the ties is one the file has not, as another program may leave it.
            DxfDatabase read = DxfDatabase.Parse(
                Regex.Replace(db.ToText(), "(\n *331\r?\n)" + line.Handle + "(\r?\n)", "${1}FFF0${2}")
            );
            DxfBlockTableRecord x = read.BlockTable["x"];

            read.BindXref(x, referenced, false);

            DxfRotatedDimension[] dimensions = read.ModelSpace.OfType<DxfRotatedDimension>().ToArray();
            Assert.Equal(new[] { "FFF0", "FFF0" }, dimensions[0].DimAssoc.PointReferences.Select(r => r.ObjectHandle));
            Assert.Equal(
                new[] { "FFF0", x.OfType<DxfLine>().Single().Handle },
                dimensions[1].DimAssoc.PointReferences.Select(r => r.ObjectHandle)
            );
        }

        [Fact]
        public void ATieIntoAnExternalReference_IsCopiedWithItsInsert_TheHandleInTheFileKept()
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord x = db.AttachXref("x.dxf", "x");
            var insert = new DxfBlockReference(GeoPoint3.Origin, x);
            db.ModelSpace.AppendEntity(insert);
            DxfRotatedDimension dimension = Dimension(db, new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(dimension);
            dimension.SetDimAssoc(
                new[]
                {
                    new DxfOsnapPointRef(
                        0,
                        DxfOsnapType.StartPoint,
                        insert.Handle,
                        2,
                        0,
                        0.0,
                        GeoPoint3.Origin,
                        null,
                        2,
                        0,
                        null,
                        null,
                        new[] { "5E" }
                    ),
                }
            );

            IReadOnlyList<DxfEntity> made = db.WblockCloneObjects(new DxfEntity[] { insert, dimension }, db.ModelSpace);
            IReadOnlyList<DxfEntity> alone = db.WblockCloneObjects(new DxfEntity[] { dimension }, db.ModelSpace);

            DxfOsnapPointRef tied = ((DxfDimension)made[1]).DimAssoc.PointReferences.Single();
            Assert.Equal(made[0].Handle, tied.ObjectHandle);
            Assert.Equal(new[] { "5E" }, tied.XrefHandles);
            Assert.Null(((DxfDimension)alone[0]).DimAssoc);
        }
    }
}
