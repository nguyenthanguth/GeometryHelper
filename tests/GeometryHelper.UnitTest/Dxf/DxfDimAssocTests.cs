using System;
using System.Linq;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The DIMASSOC of an associative dimension, as AutoCAD 2021 writes one: under ACAD_DIMASSOC in the dimension's extension
    /// dictionary, its references to the objects snapped to, and the reactors on the dimension and the objects; read back from
    /// the file, written anew, and taken out again.
    /// </summary>
    public class DxfDimAssocTests
    {
        private static DxfDatabase Drawing(out DxfLine line, out DxfRotatedDimension dimension)
        {
            var db = new DxfDatabase("AC1027");
            line = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(100, 0, 0));
            db.ModelSpace.AppendEntity(line);
            dimension = new DxfRotatedDimension(
                0.0,
                line.StartPoint,
                line.EndPoint,
                new GeoPoint3(100, 20, 0),
                string.Empty,
                null
            );
            dimension.DimBlock = Block(db);
            db.ModelSpace.AppendEntity(dimension);
            return db;
        }

        private static DxfBlockTableRecord Block(DxfDatabase db)
        {
            var block = new DxfBlockTableRecord { Name = "*D" };
            db.BlockTable.Add(block);
            return block;
        }

        private static DxfOsnapPointRef[] BothEnds(DxfLine line) =>
            new[]
            {
                new DxfOsnapPointRef(1, DxfOsnapType.Endpoint, line.Handle, 0, 1.0, line.EndPoint, null),
                new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, line.Handle, 0, 0.0, line.StartPoint, null),
            };

        [Fact]
        public void ADimensionTiedToBothEndsOfALine_IsWrittenAsAutoCadWritesIt_AndReadBack()
        {
            DxfDatabase db = Drawing(out DxfLine line, out DxfRotatedDimension dimension);
            Assert.Null(dimension.DimAssoc);

            DxfDimAssoc assoc = dimension.SetDimAssoc(BothEnds(line));

            Assert.Equal(dimension.Handle, assoc.DimensionHandle);
            Assert.Equal(3, assoc.AssociativityFlags);
            Assert.False(assoc.IsTransSpace);
            Assert.Equal(new[] { assoc.Handle }, line.GetPersistentReactorIds());
            Assert.Equal(new[] { assoc.Handle }, dimension.GetPersistentReactorIds());
            Assert.Equal(dimension.ExtensionDictionary.Handle, assoc.OwnerHandle);

            string text = db.ToText().Replace("\r\n", "\n");
            Assert.Contains("ACAD_DIMASSOC", text);
            Assert.Contains("  1\nDIMASSOC\n  2\nAcDbDimAssoc\n", text);
            Assert.Contains(
                "100\nAcDbDimAssoc\n330\n"
                    + dimension.Handle
                    + "\n 90\n3\n 70\n0\n 71\n0\n  1\nAcDbOsnapPointRef\n 72\n13\n331\n"
                    + line.Handle
                    + "\n",
                text
            );

            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            var read = (DxfRotatedDimension)again.GetObject(dimension.Handle);
            DxfOsnapPointRef[] references = read.DimAssoc.PointReferences.ToArray();
            Assert.Equal(2, references.Length);
            Assert.Equal(0, references[0].PointIndex);
            Assert.Equal(DxfOsnapType.StartPoint, references[0].OsnapType);
            Assert.Equal(1, references[1].PointIndex);
            Assert.Equal(DxfOsnapType.Endpoint, references[1].OsnapType);
            Assert.Equal(1.0, references[1].NearParameter);
            Assert.Equal(new GeoPoint3(100, 0, 0), references[1].Point);
            Assert.Equal(line.Handle, references[1].ObjectHandle);
            Assert.Equal(2, references[1].SubentType);
        }

        [Fact]
        public void ADimensionOnALayoutTiedThroughAViewport_IsTransSpatial_WithTheViewportBeforeTheObject_AsAutoCad2021WritesIt()
        {
            DxfDatabase db = Drawing(out DxfLine line, out DxfRotatedDimension dimension);
            var viewport = new DxfViewport();
            db.PaperSpace.AppendEntity(viewport);

            DxfDimAssoc assoc = dimension.SetDimAssoc(
                BothEnds(line).Select(r => r.WithViewport(viewport.Handle)).ToArray()
            );

            Assert.True(assoc.IsTransSpace);
            Assert.Contains(assoc.Handle, viewport.GetPersistentReactorIds());
            string text = db.ToText().Replace("\r\n", "\n");
            Assert.Contains(
                "\n 90\n3\n 70\n1\n 71\n0\n  1\nAcDbOsnapPointRef\n 72\n13\n331\n"
                    + viewport.Handle
                    + "\n331\n"
                    + line.Handle
                    + "\n",
                text
            );

            DxfDatabase again = DxfDatabase.Parse(db.ToText());
            var read = (DxfRotatedDimension)again.GetObject(dimension.Handle);
            Assert.True(read.DimAssoc.IsTransSpace);
            Assert.All(read.DimAssoc.PointReferences, r => Assert.Equal(viewport.Handle, r.ViewportHandle));
            Assert.All(read.DimAssoc.PointReferences, r => Assert.Equal(line.Handle, r.ObjectHandle));
        }

        [Fact]
        public void ARadiusTiedToTheCenterOfACircle_HasTheSecondPointTied_AsAutoCadNumbersIt()
        {
            var db = new DxfDatabase("AC1027");
            var circle = new DxfCircle(new GeoPoint3(200, 0, 0), new GeoVector3(0, 0, 1), 25.0);
            db.ModelSpace.AppendEntity(circle);
            var radius = new DxfRadialDimension(circle.Center, new GeoPoint3(225, 0, 0), 10.0, string.Empty, null);
            radius.DimBlock = Block(db);
            db.ModelSpace.AppendEntity(radius);

            DxfDimAssoc assoc = radius.SetDimAssoc(
                new[] { new DxfOsnapPointRef(1, DxfOsnapType.Center, circle.Handle, 0, 0.0, circle.Center, null) }
            );

            Assert.Equal(2, assoc.AssociativityFlags);
            Assert.Equal(DxfOsnapType.Center, Assert.Single(assoc.PointReferences).OsnapType);
            Assert.Equal(1, assoc.PointReferences[0].PointIndex);
        }

        [Fact]
        public void ADimensionTiedAnew_KeepsItsDimAssoc_AndTheObjectNoLongerNamedLosesTheReactor()
        {
            DxfDatabase db = Drawing(out DxfLine line, out DxfRotatedDimension dimension);
            var other = new DxfLine(new GeoPoint3(0, 50, 0), new GeoPoint3(100, 50, 0));
            db.ModelSpace.AppendEntity(other);
            string first = dimension.SetDimAssoc(BothEnds(line)).Handle;

            DxfDimAssoc assoc = dimension.SetDimAssoc(
                new[] { new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, other.Handle, 0, 0.0, other.StartPoint, null) }
            );

            Assert.Equal(first, assoc.Handle);
            Assert.Equal(1, assoc.AssociativityFlags);
            Assert.Empty(line.GetPersistentReactorIds());
            Assert.Equal(new[] { first }, other.GetPersistentReactorIds());
            Assert.Equal(
                other.Handle,
                Assert
                    .Single(DxfDatabase.Parse(db.ToText()).ModelSpace.OfType<DxfRotatedDimension>())
                    .DimAssoc.PointReferences[0]
                    .ObjectHandle
            );
        }

        [Fact]
        public void ADimensionReleased_HasNoExtensionDictionaryLeft_AndTheLineNoReactor()
        {
            DxfDatabase db = Drawing(out DxfLine line, out DxfRotatedDimension dimension);
            DxfDimAssoc assoc = dimension.SetDimAssoc(BothEnds(line));

            dimension.ReleaseDimAssoc();

            Assert.True(assoc.IsErased);
            Assert.Null(dimension.DimAssoc);
            Assert.Null(dimension.ExtensionDictionary);
            Assert.Empty(line.GetPersistentReactorIds());
            Assert.Empty(dimension.GetPersistentReactorIds());
            Assert.DoesNotContain("DIMASSOC\n  5", db.ToText().Replace("\r\n", "\n"));
            Assert.Equal(new GeoPoint3(100, 0, 0), dimension.XLine2Point);
        }

        [Fact]
        public void APerpendicularFromTheStartOfALine_IsWrittenWithItsLastPoint_AsAutoCad2021WritesIt_AndReadBack()
        {
            // AutoCAD 2021's DIMALIGNED from the start of the line (0, 0)-(60, 0), _end, to _per on the line (100, -20)-(100, 60):
            // the second point's reference has 75 = 1, then the reference of the point it was drawn from, the start of the first.
            DxfDatabase db = Drawing(out DxfLine line, out DxfRotatedDimension dimension);
            var upright = new DxfLine(new GeoPoint3(100, -20, 0), new GeoPoint3(100, 60, 0));
            db.ModelSpace.AppendEntity(upright);
            var start = new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, line.Handle, 0, 0.0, line.StartPoint, null);
            DxfOsnapPointRef foot = new DxfOsnapPointRef(
                1,
                DxfOsnapType.Perpendicular,
                upright.Handle,
                0,
                0.25,
                new GeoPoint3(100, 0, 0),
                null
            ).WithLastPoint(start);

            dimension.SetDimAssoc(new[] { start, foot });

            string text = db.ToText().Replace("\r\n", "\n");
            Assert.Contains(" 72\n8\n331\n" + upright.Handle + "\n 73\n2\n 91\n0\n", text);
            Assert.Contains(
                " 75\n1\n  1\nAcDbOsnapPointRef\n 72\n13\n331\n" + line.Handle + "\n 73\n2\n 91\n0\n",
                text
            );
            Assert.Equal(new[] { dimension.DimAssoc.Handle }, upright.GetPersistentReactorIds());

            DxfDatabase again = DxfDatabase.Parse(text);
            var read = (DxfRotatedDimension)again.GetObject(dimension.Handle);
            DxfOsnapPointRef[] references = read.DimAssoc.PointReferences.ToArray();
            Assert.Equal(2, references.Length);
            Assert.Null(references[0].LastPointReference);
            Assert.Equal(DxfOsnapType.Perpendicular, references[1].OsnapType);
            Assert.Equal(0.25, references[1].NearParameter);
            Assert.Equal(DxfOsnapType.StartPoint, references[1].LastPointReference.OsnapType);
            Assert.Equal(line.Handle, references[1].LastPointReference.ObjectHandle);
            Assert.Null(references[1].LastPointReference.LastPointReference);
            Assert.Equal(text, again.ToText().Replace("\r\n", "\n"));
        }

        [Fact]
        public void APerpendicularFromAPointTiedToNothing_HasALastPointOfNoObject_AndThePointAfterItIsStillRead()
        {
            // AutoCAD 2021's DIMLINEAR whose first point was _per, drawn from the last point (280, 160), tied to nothing: 72 = 0
            // and no 331; the second point, an end of a line, follows it and is the second reference, not a third.
            DxfDatabase db = Drawing(out DxfLine line, out DxfRotatedDimension dimension);
            var upright = new DxfLine(new GeoPoint3(100, -20, 0), new GeoPoint3(100, 60, 0));
            db.ModelSpace.AppendEntity(upright);
            DxfOsnapPointRef foot = new DxfOsnapPointRef(
                0,
                DxfOsnapType.Perpendicular,
                upright.Handle,
                0,
                2.25,
                new GeoPoint3(100, 160, 0),
                null
            ).WithLastPoint(new GeoPoint3(280, 160, 0));
            var end = new DxfOsnapPointRef(1, DxfOsnapType.Endpoint, line.Handle, 0, 1.0, line.EndPoint, null);

            dimension.SetDimAssoc(new[] { foot, end });

            string text = db.ToText().Replace("\r\n", "\n");
            Assert.Contains(" 75\n1\n  1\nAcDbOsnapPointRef\n 72\n0\n 40\n", text);

            DxfOsnapPointRef[] references = (
                (DxfRotatedDimension)DxfDatabase.Parse(text).GetObject(dimension.Handle)
            ).DimAssoc.PointReferences.ToArray();
            Assert.Equal(2, references.Length);
            Assert.Equal(DxfOsnapType.None, references[0].LastPointReference.OsnapType);
            Assert.Null(references[0].LastPointReference.ObjectHandle);
            Assert.Equal(new GeoPoint3(280, 160, 0), references[0].LastPointReference.Point);
            Assert.Equal(1, references[1].PointIndex);
            Assert.Equal(DxfOsnapType.Endpoint, references[1].OsnapType);
            Assert.Equal(line.Handle, references[1].ObjectHandle);
        }

        [Fact]
        public void ReferencesThatTieOnePointTwice_OrNameNoObject_AreRefused()
        {
            DxfDatabase db = Drawing(out DxfLine line, out DxfRotatedDimension dimension);

            Assert.Throws<ArgumentException>(() =>
                dimension.SetDimAssoc(
                    new[]
                    {
                        new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, line.Handle, 0, 0.0, line.StartPoint, null),
                        new DxfOsnapPointRef(0, DxfOsnapType.Endpoint, line.Handle, 0, 1.0, line.EndPoint, null),
                    }
                )
            );
            Assert.Throws<ArgumentException>(() =>
                dimension.SetDimAssoc(
                    new[] { new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, "FFFF", 0, 0.0, line.StartPoint, null) }
                )
            );
            Assert.Throws<ArgumentException>(() => dimension.SetDimAssoc(Array.Empty<DxfOsnapPointRef>()));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new DxfOsnapPointRef(4, DxfOsnapType.Endpoint, line.Handle, 0, 1.0, line.EndPoint, null)
            );
            Assert.Null(dimension.DimAssoc);
        }

        [Fact]
        public void AnXrefDimAssocWithGroups301And302_KeepsItsXrefHandlesWhenReadAndWrittenAnew()
        {
            DxfDatabase db = Drawing(out DxfLine line, out DxfRotatedDimension dimension);
            dimension.SetDimAssoc(BothEnds(line));

            // Replace the DIMASSOC body with AutoCAD 2021's exact Xref layout: group 301 after 91, group 302 after 92.
            string dxf = db.ToText().Replace("\r\n", "\n");
            string dimHandle = dimension.Handle;
            string lineHandle = line.Handle;
            int bodyAt = dxf.IndexOf("100\nAcDbDimAssoc\n", StringComparison.Ordinal);
            Assert.True(bodyAt >= 0);
            int bodyEnd = dxf.IndexOf("\n  0\n", bodyAt, StringComparison.Ordinal);
            Assert.True(bodyEnd > bodyAt);

            string xrefBody =
                "100\nAcDbDimAssoc\n330\n"
                + dimHandle
                + "\n 90\n3\n 70\n0\n 71\n0\n"
                + "  1\nAcDbOsnapPointRef\n 72\n6\n331\n"
                + lineHandle
                + "\n 73\n2\n 91\n0\n301\n155\n 40\n0.5\n 10\n0.0\n 20\n0.0\n 30\n0.0\n332\n"
                + lineHandle
                + "\n 74\n2\n 92\n0\n302\n156\n 75\n0\n"
                + "  1\nAcDbOsnapPointRef\n 72\n1\n331\n"
                + lineHandle
                + "\n 73\n2\n 91\n0\n301\n155\n 40\n1.0\n 10\n0.0\n 20\n0.0\n 30\n2E+50\n 75\n0";
            string withXref = dxf.Substring(0, bodyAt) + xrefBody + dxf.Substring(bodyEnd);

            DxfDatabase parsed = DxfDatabase.Parse(withXref);
            var read = (DxfRotatedDimension)parsed.GetObject(dimHandle);
            DxfOsnapPointRef[] refs = read.DimAssoc.PointReferences.ToArray();
            Assert.Equal(2, refs.Length);

            // Re-writing through SetDimAssoc (and copying via WithViewport/WithLastPoint) must keep 301 and 302.
            read.SetDimAssoc(refs);
            string rewritten = parsed.ToText().Replace("\r\n", "\n");
            Assert.Contains("331\n" + lineHandle + "\n 73\n2\n 91\n0\n301\n155\n 40\n0.5\n", rewritten);
            Assert.Contains("332\n" + lineHandle + "\n 74\n2\n 92\n0\n302\n156\n 75\n0\n", rewritten);
            Assert.Contains("331\n" + lineHandle + "\n 73\n2\n 91\n0\n301\n155\n 40\n1\n", rewritten);

            var viewport = new DxfViewport();
            parsed.PaperSpace.AppendEntity(viewport);
            read.SetDimAssoc(new[] { refs[0].WithViewport(viewport.Handle), refs[1].WithLastPoint(refs[0]) });
            string copied = parsed.ToText().Replace("\r\n", "\n");
            Assert.Contains(
                "331\n" + viewport.Handle + "\n331\n" + lineHandle + "\n 73\n2\n 91\n0\n301\n155\n",
                copied
            );
            Assert.Contains(
                "332\n" + viewport.Handle + "\n332\n" + lineHandle + "\n 74\n2\n 92\n0\n302\n156\n",
                copied
            );
            Assert.Contains(
                " 75\n1\n  1\nAcDbOsnapPointRef\n 72\n6\n331\n" + lineHandle + "\n 73\n2\n 91\n0\n301\n155\n",
                copied
            );
        }

        [Fact]
        public void ALastPointReferenceObjectAndIntersection_ReceiveAndReleaseDimAssocReactors()
        {
            DxfDatabase db = Drawing(out DxfLine lineA, out DxfRotatedDimension dimension);
            var lineB = new DxfLine(new GeoPoint3(50, -20, 0), new GeoPoint3(50, 20, 0));
            var lineC = new DxfLine(new GeoPoint3(0, 40, 0), new GeoPoint3(50, 40, 0));
            var upright = new DxfLine(new GeoPoint3(100, -20, 0), new GeoPoint3(100, 60, 0));
            db.ModelSpace.AppendEntity(lineB);
            db.ModelSpace.AppendEntity(lineC);
            db.ModelSpace.AppendEntity(upright);

            var crossing = new DxfOsnapPointRef(
                0,
                DxfOsnapType.Intersection,
                lineA.Handle,
                0,
                0.5,
                new GeoPoint3(50, 0, 0),
                lineB.Handle
            );
            DxfOsnapPointRef foot = new DxfOsnapPointRef(
                1,
                DxfOsnapType.Perpendicular,
                upright.Handle,
                0,
                0.25,
                new GeoPoint3(100, 0, 0),
                null
            ).WithLastPoint(crossing);

            DxfDimAssoc assoc = dimension.SetDimAssoc(new[] { crossing, foot });
            Assert.Equal(new[] { assoc.Handle }, lineA.GetPersistentReactorIds());
            Assert.Equal(new[] { assoc.Handle }, lineB.GetPersistentReactorIds());
            Assert.Equal(new[] { assoc.Handle }, upright.GetPersistentReactorIds());

            // Retie point 0 to lineC while point 1 keeps its LastPointReference to lineA and lineB:
            // AutoCAD 2021 keeps the DIMASSOC reactor on lineA and lineB.
            var startC = new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, lineC.Handle, 0, 0.0, lineC.StartPoint, null);
            dimension.SetDimAssoc(new[] { startC, foot });
            Assert.Equal(new[] { assoc.Handle }, lineA.GetPersistentReactorIds());
            Assert.Equal(new[] { assoc.Handle }, lineB.GetPersistentReactorIds());
            Assert.Equal(new[] { assoc.Handle }, lineC.GetPersistentReactorIds());
            Assert.Equal(new[] { assoc.Handle }, upright.GetPersistentReactorIds());

            // Releasing the DIMASSOC removes its reactor from LastPointReference objects too.
            dimension.ReleaseDimAssoc();
            Assert.Empty(lineA.GetPersistentReactorIds());
            Assert.Empty(lineB.GetPersistentReactorIds());
            Assert.Empty(lineC.GetPersistentReactorIds());
            Assert.Empty(upright.GetPersistentReactorIds());

            // A LastPointReference naming a missing object is refused, leaving no DIMASSOC.
            DxfOsnapPointRef badFoot = new DxfOsnapPointRef(
                1,
                DxfOsnapType.Perpendicular,
                upright.Handle,
                0,
                0.25,
                new GeoPoint3(100, 0, 0),
                null
            ).WithLastPoint(
                new DxfOsnapPointRef(0, DxfOsnapType.StartPoint, "FFFF", 0, 0.0, new GeoPoint3(0, 0, 0), null)
            );
            Assert.Throws<ArgumentException>(() => dimension.SetDimAssoc(new[] { startC, badFoot }));
            Assert.Null(dimension.DimAssoc);
        }
    }
}
