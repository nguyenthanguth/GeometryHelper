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
        public void ADimensionCopiedAlone_IsTiedToNothing_AndTheOriginalStaysTied()
        {
            DxfDatabase db = Tied(out DxfLine line, out DxfRotatedDimension dimension);
            var block = new DxfBlockTableRecord { Name = "COPY" };
            db.BlockTable.Add(block);

            db.WblockCloneObjects(new DxfEntity[] { dimension }, block);

            Assert.Null(block.OfType<DxfRotatedDimension>().Single().DimAssoc);
            AssertTiedToBothEnds(dimension, line);
        }

        [Fact]
        public void ADimensionTiedToTwoLinesCopiedWithOneOfThem_KeepsTheTieToTheCopiedOne()
        {
            var db = new DxfDatabase("AC1027");
            var first = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            var second = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(110, 0, 0));
            db.ModelSpace.AppendEntity(first);
            db.ModelSpace.AppendEntity(second);
            DxfRotatedDimension dimension = Dimension(db, first.StartPoint, second.StartPoint);
            db.ModelSpace.AppendEntity(dimension);
            dimension.SetDimAssoc(
                new[]
                {
                    new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, first.Handle, 0, 0.0, first.StartPoint, null),
                    new DxfOsnapPointRef(1, DxfOsnapType.StartPoint, second.Handle, 0, 0.0, second.StartPoint, null),
                }
            );
            var block = new DxfBlockTableRecord { Name = "COPY" };
            db.BlockTable.Add(block);

            db.WblockCloneObjects(new DxfEntity[] { first, dimension }, block);

            DxfDimAssoc assoc = block.OfType<DxfRotatedDimension>().Single().DimAssoc;
            Assert.NotNull(assoc);
            Assert.Equal(1, assoc.AssociativityFlags);
            DxfOsnapPointRef reference = assoc.PointReferences.Single();
            Assert.Equal(0, reference.PointIndex);
            Assert.Equal(block.OfType<DxfLine>().Single().Handle, reference.ObjectHandle);
            Assert.Equal(new[] { assoc.Handle }, block.OfType<DxfLine>().Single().GetPersistentReactorIds());
            Assert.DoesNotContain(assoc.Handle, second.GetPersistentReactorIds());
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
    }
}
