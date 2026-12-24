using System.Collections.Generic;
using System.Linq;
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
