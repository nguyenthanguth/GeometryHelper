using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dxf
{
    /// <summary>
    /// The colours and the text frame of what a MULTILEADER breaks into, as AutoCAD 2021's <c>EXPLODE</c> gives them (probed in
    /// its console, frm to frm4): a colour of BYBLOCK or BYLAYER of the words (92), the leader lines (91) and the block (93)
    /// is the multileader's own colour, the MTEXT's colour of the context data (90) is not read, and a multileader with a text
    /// frame gives it last, a closed five-point LWPOLYLINE of the colour BYBLOCK, the multileader's linetype and the lines'
    /// lineweight.
    /// </summary>
    public class DxfMLeaderColoursAndFrameTests
    {
        private static DxfDatabase Drawing() => DxfDatabase.Parse(DxfFileEzdxfDrawings.R2018);

        private static DxfMLeader Words(DxfDatabase db)
        {
            var leader = new DxfMLeader
            {
                MText = new DxfMText
                {
                    Contents = "ABC",
                    Location = new GeoPoint3(30, 20, 0),
                    TextHeight = 4,
                },
            };
            db.ModelSpace.AppendEntity(leader);
            leader.AddLeaderLine(new GeoPoint3(0, 0, 0));

            // The words are written with a colour of their own: the style's BYBLOCK again.
            leader.TextColor = DxfColor.ByBlock;
            return leader;
        }

        private static DxfMLeader Read(DxfDatabase db, string handle) =>
            db.ModelSpace.OfType<DxfMLeader>().Single(m => m.Handle == handle);

        private static string Look(DxfEntity e) => e.ColorIndex + "/" + e.TrueColor;

        private static void All(string expected, IEnumerable<DxfEntity> parts) =>
            Assert.All(parts, p => Assert.Equal(expected, Look(p)));

        [Theory]
        [InlineData(1)]
        [InlineData(0)]
        [InlineData(256)]
        public void AColourOfByLayerOrByBlock_IsTheMultileadersOwn_ForWordsAndLines(int own)
        {
            DxfMLeader leader = Words(Drawing());
            leader.ColorIndex = own;

            foreach (DxfColor colour in new[] { DxfColor.ByLayer, DxfColor.ByBlock })
            {
                leader.TextColor = colour;
                leader.LeaderLineColor = colour;

                All(own + "/", leader.Explode());
                All(own + "/", leader.ExplodeBroken());
            }
        }

        [Fact]
        public void AColourOfTheIndexOrTrue_IsThePartsOwn_AndATrueColourOfTheMultileaderIsKept()
        {
            DxfMLeader leader = Words(Drawing());
            leader.ColorIndex = 1;
            leader.TextColor = DxfColor.FromRgb(10, 20, 30);
            leader.LeaderLineColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 5);

            IReadOnlyList<DxfEntity> parts = leader.Explode();

            Assert.Equal(0x0A141E, parts.OfType<DxfMText>().Single().TrueColor);
            All("5/", parts.Where(p => !(p is DxfMText)));

            leader.TextColor = DxfColor.ByLayer;
            leader.LeaderLineColor = DxfColor.ByLayer;
            leader.Color = DxfColor.FromRgb(10, 20, 30);
            Assert.All(leader.Explode(), p => Assert.Equal(0x0A141E, p.TrueColor));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABlockOfAColourOfByLayer_IsTheMultileadersOwnColour(bool byLayer)
        {
            DxfDatabase db = Drawing();
            var block = new DxfBlockTableRecord { Name = "MARK" };
            db.BlockTable.Add(block);
            block.AppendEntity(new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(1, 0, 0)));
            var leader = new DxfMLeader();
            db.ModelSpace.AppendEntity(leader);
            leader.BlockContent = block;
            leader.BlockPosition = new GeoPoint3(30, 20, 0);
            leader.ColorIndex = 1;
            leader.BlockColor = byLayer ? DxfColor.ByLayer : DxfColor.ByBlock;

            Assert.Equal(1, leader.Explode().OfType<DxfBlockReference>().Single().ColorIndex);

            leader.BlockColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 5);
            Assert.Equal(5, leader.Explode().OfType<DxfBlockReference>().Single().ColorIndex);
        }

        [Fact]
        public void TheColourOfTheContextsMText_IsNotRead()
        {
            DxfDatabase db = Drawing();
            DxfMLeader leader = Words(db);
            leader.ColorIndex = 1;
            leader.TextColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3);
            string text = db.ToText();
            // Red (90) in the context data beside a text colour (92) of green, and then beside BYBLOCK.
            string red = text.Replace(" 90\n-1023410173\n", " 90\n-1023410175\n");
            Assert.NotEqual(text, red);
            DxfMLeader read = Read(DxfDatabase.Parse(red), leader.Handle);

            Assert.Equal(3, read.MText.ColorIndex);
            Assert.Equal(3, read.Explode().OfType<DxfMText>().Single().ColorIndex);

            DxfDatabase again = DxfDatabase.Parse(red.Replace(" 92\n-1023410173\n", " 92\n-1056964608\n"));
            read = Read(again, leader.Handle);

            Assert.Equal(1, read.Explode().OfType<DxfMText>().Single().ColorIndex);
            // Read, words of no colour of their own carry none of the context's.
            Assert.Equal(256, read.MText.ColorIndex);
        }

        [Fact]
        public void TheWordsOfEachScalesContext_TakeTheTextColourOfTheRecord()
        {
            DxfDatabase db = Drawing();
            DxfMLeader leader = Words(db);
            DxfObjectContextCollection scales = db.ObjectContextManager.GetContextCollection("ACDB_ANNOTATIONSCALES");

            foreach (double drawing in new[] { 1.0, 50.0, 100.0 })
            {
                scales.AddContext(
                    new DxfAnnotationScale
                    {
                        Name = "1:" + drawing.ToString("0"),
                        PaperUnits = 1,
                        DrawingUnits = drawing,
                    }
                );
            }

            leader.Annotative = DxfAnnotativeStates.True;
            leader.AddContext((DxfAnnotationScale)scales.GetContext("1:50"));
            leader.AddContext((DxfAnnotationScale)scales.GetContext("1:100"));
            leader.ColorIndex = 1;
            leader.TextColor = DxfColor.FromColorIndex(DxfColorMethod.ByAci, 3);
            var read = new List<int>();

            foreach (string name in new[] { "1:50", "1:100" })
            {
                Assert.True(leader.TryContextDataAt((DxfAnnotationScale)scales.GetContext(name), true, out var data));
                var shown = (DxfMLeader)leader.Clone();

                if (data != null)
                {
                    // The context's MTEXT given red (90), which AutoCAD ignores.
                    int at = data.FindIndex(data.FindIndex(g => g.Key == 304), g => g.Key == 90);
                    Assert.True(at >= 0);
                    data[at] = new KeyValuePair<int, string>(90, "-1023410175");
                    shown.SetContextData(data);
                    read.Add(1);
                }

                Assert.Equal(3, shown.Explode().OfType<DxfMText>().Single().ColorIndex);
            }

            Assert.NotEmpty(read);
        }

        [Fact]
        public void AFramedMultileader_GivesItsFrameLast_OfByBlockAndItsOwnLineType_RoundTheInkALandingGapOff()
        {
            InFolder(folder =>
            {
                DxfDatabase db = Drawing();
                db.FontSearchPath = folder;
                DxfMLeader leader = Words(db);
                leader.Color = DxfColor.FromRgb(10, 20, 30);
                leader.LineWeight = DxfLineWeight.LineWeight030;
                leader.LeaderLineWeight = DxfLineWeight.LineWeight050;
                leader.LinetypeScale = 3;
                leader.LandingGap = 1;
                int without = leader.Explode().Count;
                leader.EnableFrameText = true;

                foreach (IReadOnlyList<DxfEntity> parts in new[] { leader.Explode(), leader.ExplodeBroken() })
                {
                    Assert.Equal(without + 1, parts.Count);
                    DxfPolyline frame = Assert.IsType<DxfPolyline>(parts.Last());
                    Assert.Equal(5, frame.NumberOfVertices);
                    Assert.False(frame.Closed);
                    Assert.Equal(0, frame.ColorIndex);
                    Assert.Null(frame.TrueColor);
                    Assert.Equal(leader.Linetype, frame.Linetype);
                    Assert.Equal(DxfLineWeight.LineWeight050, frame.LineWeight);
                    Assert.Equal(3.0, frame.LinetypeScale);

                    // The ink of "ABC" 4 high, each capital 8/3 by 4 and 4 to the next, and the gap of 1 round it.
                    GeoPoint3 words = parts.OfType<DxfMText>().Single().Location;
                    GeoAabb3 box = frame.GeometricExtents;
                    Assert.Equal(words.X - 1, box.Min.X, 6);
                    Assert.Equal(box.Min.Y + 6, box.Max.Y, 6);
                }

                // Where the leader lines are invisible, the words are framed still.
                leader.LeaderLineType = DxfLeaderType.InVisibleLeader;
                Assert.Equal(2, leader.Explode().Count);
                Assert.True(leader.GeometricExtents.Max.Y >= leader.Explode().Last().GeometricExtents.Max.Y);
            });
        }

        [Theory]
        [InlineData(0.0, false)]
        [InlineData(30.0, false)]
        [InlineData(0.0, true)]
        [InlineData(30.0, true)]
        public void TheFrameOfTurnedOrMirroredWords_StandsRoundThemTheWayTheyRun(double degrees, bool mirrored)
        {
            InFolder(folder =>
            {
                DxfDatabase db = Drawing();
                db.FontSearchPath = folder;
                DxfMLeader leader = Words(db);
                leader.LandingGap = 1;
                leader.EnableFrameText = true;
                var place = new GeoPoint3(30, 20, 0);
                leader.TransformBy(GeoTransform3.RotationAxis(place, GeoVector3.ZAxis, degrees * Math.PI / 180));

                if (mirrored)
                {
                    leader.TransformBy(GeoTransform3.Mirror(new GeoPlane3(new GeoPoint3(100, 0, 0), GeoVector3.XAxis)));
                }

                IReadOnlyList<DxfEntity> parts = leader.Explode();
                DxfMText words = parts.OfType<DxfMText>().Single();
                var frame = (DxfPolyline)parts.Last();
                GeoVector3 along = words.Direction;
                GeoVector3 up = words.Normal.CrossProduct(along);
                double[] x = new double[4];
                double[] y = new double[4];

                for (int i = 0; i < 4; i++)
                {
                    GeoVector3 from = words.Location.GetVectorTo(frame.GetPoint3dAt(i));
                    x[i] = from.DotProduct(along);
                    y[i] = from.DotProduct(up);
                }

                // From the top left round, in the words' own axes: the ink of 3 capitals 4 apart, each 8/3 wide and 4 high, and the gap.
                Assert.Equal(x[0], x[3], 6);
                Assert.Equal(x[1], x[2], 6);
                Assert.Equal(y[0], y[1], 6);
                Assert.Equal(y[2], y[3], 6);
                Assert.Equal(6.0, y[0] - y[3], 6);
                Assert.Equal(8 + (8.0 / 3.0) + 2, x[1] - x[0], 6);
            });
        }

        [Fact]
        public void TheFrameOfAScaledMultileader_StandsTheScaledGapOff()
        {
            InFolder(folder =>
            {
                DxfDatabase db = Drawing();
                db.FontSearchPath = folder;
                DxfMLeader leader = Words(db);
                leader.LandingGap = 1;
                leader.EnableFrameText = true;
                leader.TransformBy(GeoTransform3.Scaling(2));

                var frame = (DxfPolyline)leader.Explode().Last();

                Assert.Equal(2 * (8 + (8.0 / 3.0) + 2), frame.GeometricExtents.Max.X - frame.GeometricExtents.Min.X, 6);
            });
        }

        [Fact]
        public void TheDisplayReadOfAText_GivesItsNormal_AsThePropertyDoes()
        {
            DxfDatabase db = Drawing();
            var down = new DxfDBText
            {
                TextString = "ABC",
                Height = 4,
                Normal = new GeoVector3(0, 0, -1),
            };
            var up = new DxfDBText { TextString = "ABC", Height = 4 };
            var tag = new DxfAttributeDefinition
            {
                Tag = "T",
                Height = 4,
                Normal = new GeoVector3(0, 0, -1),
            };
            db.ModelSpace.AppendEntity(down);
            db.ModelSpace.AppendEntity(up);
            db.ModelSpace.AppendEntity(tag);

            foreach (DxfDBText text in new[] { down, up, tag })
            {
                Assert.Equal(text.Normal, text.ReadForDisplay().Normal);
            }
        }

        /// <summary>A folder holding txt.shx, a unifont of capitals each inked 8/3 by 4 at 4 high and 4 to the next; deleted after the test.</summary>
        private static void InFolder(Action<string> test)
        {
            string folder = Path.Combine(Path.GetTempPath(), "gh-mleader-frame-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);

            try
            {
                byte[] capital = { 1, 0x64, 0x40, 2, 0x6C, 0x20, 0 };
                var bytes = new List<byte>(Encoding.ASCII.GetBytes("AutoCAD-86 unifont 1.0\r\n\u001A"));
                byte[] header = Encoding.ASCII.GetBytes("GH TEST").Concat(new byte[] { 0, 6, 2, 2, 0, 0, 0 }).ToArray();
                bytes.AddRange(BitConverter.GetBytes(28u));
                bytes.AddRange(BitConverter.GetBytes((ushort)header.Length));
                bytes.AddRange(header);

                foreach (char c in " ABCDEFGHIJKLMNOPQRSTUVWXYZ")
                {
                    byte[] record = new byte[] { 0 }
                        .Concat(c == ' ' ? new byte[] { 2, 0x60, 0 } : capital)
                        .ToArray();
                    bytes.AddRange(BitConverter.GetBytes((ushort)c));
                    bytes.AddRange(BitConverter.GetBytes((ushort)record.Length));
                    bytes.AddRange(record);
                }

                File.WriteAllBytes(Path.Combine(folder, "txt.shx"), bytes.ToArray());
                test(folder);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }
    }
}
