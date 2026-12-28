using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GeometryHelper.Dwg;
using GeometryHelper.Dxf;
using GeometryHelper.Geometry;
using Xunit;

namespace GeometryHelper.UnitTest.Dwg
{
    /// <summary>
    /// Regression tests for the DWG writer findings of audit38 (rows 1-6, 8, 9, 11, 12).
    /// </summary>
    public class DwgAudit38Tests
    {
        private static bool ReadBlockHeaderUnloadedBit(byte[] dwgBytes, string blockName)
        {
            DwgContainer container = DwgContainer.Read(dwgBytes);
            int version = DwgContainer.NumberOf(container.Version);
            bool r2007Plus = version >= 1021;
            bool r2010Plus = version >= 1024;
            List<DwgClass> classes = DwgClass.ReadAll(container.Classes, container.Version);
            var objReader = new DwgObjectReader(container.Objects, classes, container.Version);

            foreach (KeyValuePair<ulong, long> entry in container.ObjectMap)
            {
                DwgObject obj = objReader.Read(entry.Key, entry.Value);

                if (obj == null || obj.Type != 0x31)
                {
                    continue;
                }

                string name = Encoding.ASCII.GetString(obj.RecordName ?? Array.Empty<byte>());

                if (!string.Equals(name, blockName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Re-read the BLOCK_HEADER data stream up to the 5th flag bit (loaded_bit: 0 = loaded, 1 = unloaded).
                var head = new DwgBitReader(container.Objects, entry.Value * 8, container.Objects.LongLength * 8);
                long size = head.ModularShort();
                long handleBits = r2010Plus ? head.ModularChar(false) : 0;
                long start = head.Position / 8;
                long end = (start + size) * 8;
                var raw = new DwgBitReader(container.Objects, start * 8, end);
                long handlesAt;

                if (r2010Plus)
                {
                    raw.ObjectType();
                    handlesAt = end - handleBits;
                }
                else
                {
                    raw.BitShort();
                    handlesAt = (start * 8) + (uint)raw.RawLong();
                }

                long dataEnd = r2007Plus
                    ? DwgBitReader.StringStream(container.Objects, raw.Position, handlesAt - 1, out _)
                    : handlesAt;
                var data = new DwgBitReader(container.Objects, raw.Position, dataEnd);

                // Common non-entity header: handle, EED, numReactors, xdicMissing, hasDsBinaryData.
                data.Handle(0);
                int eed;

                while ((eed = data.BitShort()) != 0)
                {
                    data.Handle(0);
                    data.Position += eed * 8L;
                }

                data.BitLong(); // numReactors

                if (version >= 1018)
                {
                    data.Bit(); // xdicMissing
                }

                if (version >= 1027)
                {
                    data.Bit(); // hasDsBinaryData
                }

                // ReadRecordHead:
                if (r2007Plus)
                {
                    data.BitShort();
                }
                else
                {
                    data.Text();
                    data.Bit();
                    data.BitShort();
                    data.Bit();
                }

                data.Bit(); // anonymous
                data.Bit(); // hasatts
                data.Bit(); // blkisxref
                data.Bit(); // xrefoverlaid
                return data.Bit(); // loaded_bit (1 = unloaded)
            }

            throw new InvalidOperationException("BLOCK_HEADER not found: " + blockName);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row01_ResolvedLoadedXref_WritesLoadedBitClearAndUnloadedXrefPreservesGroup71(string version)
        {
            var db = new DxfDatabase("AC1032");
            DxfBlockTableRecord xref = db.AttachXref("xref_target.dwg", "xref_target");
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), xref));

            // Mark as resolved (70 = 36 = 4 | 32), loaded (no group 71), matching AutoCAD / OpenCAD2D DXF.
            string dxfResolved = db.ToText()
                .Replace("AcDbBlockBegin\n  2\nxref_target\n 70\n4\n", "AcDbBlockBegin\n  2\nxref_target\n 70\n36\n");
            Assert.Contains("xref_target\n 70\n36\n", dxfResolved);

            byte[] dwgResolved = DwgWriter.ToDwg(dxfResolved, version);
            Assert.False(ReadBlockHeaderUnloadedBit(dwgResolved, "xref_target"));

            // Unloaded xref (70 = 4, 71 = 1) must set loaded_bit = true and survive round-trip.
            string dxfUnloaded = db.ToText()
                .Replace(
                    "AcDbBlockBegin\n  2\nxref_target\n 70\n4\n",
                    "AcDbBlockBegin\n  2\nxref_target\n 70\n4\n 71\n1\n"
                );
            byte[] dwgUnloaded = DwgWriter.ToDwg(dxfUnloaded, version);
            Assert.True(ReadBlockHeaderUnloadedBit(dwgUnloaded, "xref_target"));

            string roundTrippedResolved = Encoding.UTF8.GetString(DwgReader.ToDxf(dwgResolved)).Replace("\r\n", "\n");
            int resolvedIdx = roundTrippedResolved.IndexOf(
                "AcDbBlockBegin\n2\nxref_target\n",
                StringComparison.Ordinal
            );
            Assert.True(resolvedIdx >= 0);
            string resolvedSlice = roundTrippedResolved.Substring(
                resolvedIdx,
                Math.Min(120, roundTrippedResolved.Length - resolvedIdx)
            );
            Assert.DoesNotContain("\n71\n", resolvedSlice);

            string roundTrippedUnloaded = Encoding.UTF8.GetString(DwgReader.ToDxf(dwgUnloaded)).Replace("\r\n", "\n");
            int unloadedIdx = roundTrippedUnloaded.IndexOf(
                "AcDbBlockBegin\n2\nxref_target\n",
                StringComparison.Ordinal
            );
            Assert.True(unloadedIdx >= 0);
            string unloadedSlice = roundTrippedUnloaded.Substring(
                unloadedIdx,
                Math.Min(120, roundTrippedUnloaded.Length - unloadedIdx)
            );
            Assert.Contains("\n71\n1\n", unloadedSlice);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row02_MultiLeaderBlockContentWithAttribute_PreservesAttributeValueAndTrailingFields(string version)
        {
            var db = new DxfDatabase("AC1032");
            db.NamedObjectsDictionary.SetAt("ACAD_MLEADERSTYLE", new DxfDBDictionary());
            db.MLeaderStyleDictionary.SetAt("Standard", new DxfMLeaderStyle());

            var block = new DxfBlockTableRecord { Name = "TagBlk" };
            db.BlockTable.Add(block);
            var attDef = new DxfAttributeDefinition
            {
                Tag = "TAG",
                Prompt = "Tag",
                TextString = "A1",
                Position = new GeoPoint3(0, 0, 0),
                Height = 2.5,
            };
            block.AppendEntity(attDef);

            var mleader = new DxfMLeader { Scale = 2.5 };
            db.ModelSpace.AppendEntity(mleader);
            mleader.BlockContent = block;
            mleader.BlockPosition = new GeoPoint3(50, 50, 0);
            mleader.AddLeaderLine(new GeoPoint3(0, 0, 0));
            mleader.SetBlockAttribute(attDef, new DxfAttributeReference { Tag = "TAG", TextString = "B42" });

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfDatabase after = DwgReader.Open(stream);

            DxfBlockTableRecord afterBlock = after.BlockTable["TagBlk"];
            DxfAttributeDefinition afterAttDef = Assert.Single(afterBlock.OfType<DxfAttributeDefinition>());
            DxfMLeader afterLeader = Assert.Single(after.ModelSpace.OfType<DxfMLeader>());

            Assert.Equal("B42", afterLeader.GetBlockAttribute(afterAttDef).TextString);
            Assert.Equal(2.5, afterLeader.Scale, 9);
            string afterDxf = after.ToText().Replace("\r\n", "\n");
            int mlAt = afterDxf.IndexOf("AcDbMLeader\n", StringComparison.Ordinal);
            Assert.True(mlAt >= 0);
            Assert.Contains("\n302\nB42\n177\n1\n", afterDxf.Substring(mlAt));
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row03_MultiLineTolerance_PreservesLineFeedInsteadOfLiteralCaretJ(string version)
        {
            const string expected = "{\\Fgdt;j}%%v{\\Fgdt;n}0.05{\\Fgdt;m}%%v%%vA%%vB\nC";
            var db = new DxfDatabase("AC1032");
            var tol = new DxfTolerance
            {
                Location = new GeoPoint3(250, 180, 0),
                Direction = new GeoVector3(1, 0, 0),
                Text = expected,
            };
            db.ModelSpace.AppendEntity(tol);

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfDatabase after = DwgReader.Open(stream);

            DxfTolerance afterTol = Assert.Single(after.ModelSpace.OfType<DxfTolerance>());
            Assert.Equal(expected, afterTol.Text);
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        public void Row06_DynamicBlock_WrittenToR2000AndR2004Dwg_PreservesEvaluationGraphAndParameters(string version)
        {
            var db = new DxfDatabase("AC1032");
            var block = new DxfBlockTableRecord { Name = "DynPanel", Origin = new GeoPoint3(0, 0, 0) };
            db.BlockTable.Add(block);
            var edge = new DxfLine(new GeoPoint3(100, 0, 0), new GeoPoint3(100, 50, 0));
            block.AppendEntity(edge);
            DxfBlockLinearParameter width = block.AddLinearParameter(
                "Width",
                string.Empty,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                -20,
                DxfBlockParameterValueSet.Increments(50, 300, 10)
            );
            block.AddStretchAction(width, new GeoPoint2(90, -10), new GeoPoint2(110, 60), new DxfEntity[] { edge });
            db.ModelSpace.AppendEntity(new DxfBlockReference(new GeoPoint3(0, 0, 0), block));

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            List<DwgAnswerKey.Record> after = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            Assert.Contains(after, r => r.Type == "ACAD_EVALUATION_GRAPH");
            Assert.Contains(after, r => r.Type == "BLOCKLINEARPARAMETER");
            Assert.Contains(after, r => r.Type == "BLOCKSTRETCHACTION");
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row08_ClosedFitByKnotsSpline_PreservesFitMethodAndFitPointsInDwg(string version)
        {
            var tol = new Tolerance(1E-6, 1E-6);
            var fitInput = new[]
            {
                new GeoPoint3(300, 20, 0),
                new GeoPoint3(340, 10, 0),
                new GeoPoint3(370, 50, 0),
                new GeoPoint3(350, 90, 0),
                new GeoPoint3(310, 80, 0),
                new GeoPoint3(300, 20, 0),
            };
            var db = new DxfDatabase("AC1032");
            var spline = new DxfSpline { FitData = new DxfFitData(fitInput, 3, 1E-10) { Periodic = true } };
            db.ModelSpace.AppendEntity(spline);

            Assert.True(spline.HasFitData);
            Assert.Equal(6, spline.NumFitPoints);

            var stream = new MemoryStream();
            DwgWriter.Write(db, stream, version);
            stream.Position = 0;
            DxfDatabase after = DwgReader.Open(stream);

            DxfSpline afterSpline = Assert.Single(after.ModelSpace.OfType<DxfSpline>());
            Assert.True(afterSpline.HasFitData);
            Assert.True(afterSpline.Closed);
            Assert.True(afterSpline.NurbsData.Periodic);
            Assert.Equal(6, afterSpline.NumFitPoints);

            for (int i = 0; i < fitInput.Length; i++)
            {
                Assert.True(
                    fitInput[i].IsEqualTo(afterSpline.GetFitPointAt(i), tol),
                    "Fit point " + i + " differed: " + afterSpline.GetFitPointAt(i)
                );
            }

            Assert.Equal(spline.NumControlPoints, afterSpline.NumControlPoints);

            for (int i = 0; i < spline.NumControlPoints; i++)
            {
                Assert.True(
                    spline.GetControlPointAt(i).IsEqualTo(afterSpline.GetControlPointAt(i), tol),
                    "Control point " + i + " differed: " + afterSpline.GetControlPointAt(i)
                );
            }
        }

        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row08_AutoCadR2013PlusClosedFitSpline_ReadsClosedAndPeriodicFlags(string version)
        {
            // AutoCAD 2021 writes splineFlags = 9 (bit 4 clear) in AC1027/AC1032 DWG for all fit-point splines,
            // inferring closed (70 bit 1) when first and last fit points coincide and periodic (bit 2) when equal
            // non-zero start/end tangents are present: 1067 for closed periodic, 1065 for coincident-end non-periodic,
            // 1064 for open.
            var db = new DxfDatabase("AC1032");
            var closedPeriodic = new DxfSpline
            {
                FitData = new DxfFitData(
                    new[]
                    {
                        new GeoPoint3(300, 20, 0),
                        new GeoPoint3(340, 10, 0),
                        new GeoPoint3(370, 50, 0),
                        new GeoPoint3(350, 90, 0),
                        new GeoPoint3(310, 80, 0),
                        new GeoPoint3(300, 20, 0),
                    },
                    3,
                    1E-10
                )
                {
                    StartTangent = new GeoVector3(0.61131045418136287, -0.7913906659852002, 0),
                    EndTangent = new GeoVector3(0.61131045418136287, -0.7913906659852002, 0),
                    TangentsExist = true,
                },
            };
            var closedNonPeriodic = new DxfSpline
            {
                FitData = new DxfFitData(
                    new[]
                    {
                        new GeoPoint3(0, 0, 0),
                        new GeoPoint3(10, 20, 0),
                        new GeoPoint3(30, 10, 0),
                        new GeoPoint3(0, 0, 0),
                    },
                    3,
                    1E-10
                ),
            };
            var open = new DxfSpline
            {
                FitData = new DxfFitData(
                    new[] { new GeoPoint3(100, 0, 0), new GeoPoint3(120, 30, 0), new GeoPoint3(150, 10, 0) },
                    3,
                    1E-10
                ),
            };
            db.ModelSpace.AppendEntity(closedPeriodic);
            db.ModelSpace.AppendEntity(closedNonPeriodic);
            db.ModelSpace.AppendEntity(open);

            // Clear DXF closed/periodic bits on the AcDbSpline records so DwgWriter emits splineFlags = 9
            // (bit 4 clear, matching AutoCAD 2021's SAVEAS to AC1027/AC1032).
            string dxf = System.Text.RegularExpressions.Regex.Replace(
                db.ToText().Replace("\r\n", "\n"),
                @"(AcDbSpline\n(?:210\n[^\n]+\n220\n[^\n]+\n230\n[^\n]+\n)? 70\n)(\d+)(\n)",
                m =>
                    m.Groups[1].Value
                    + (int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) & ~3)
                    + m.Groups[3].Value
            );
            byte[] dwg = DwgWriter.ToDwg(dxf, version);

            List<DwgAnswerKey.Record> records = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            List<DwgAnswerKey.Record> splines = records.Where(r => r.Type == "SPLINE").ToList();
            Assert.Equal(3, splines.Count);
            Assert.Contains(splines[0].Groups, g => g.Key == 70 && g.Value.Trim() == "1067");
            Assert.Contains(splines[1].Groups, g => g.Key == 70 && g.Value.Trim() == "1065");
            Assert.Contains(splines[2].Groups, g => g.Key == 70 && g.Value.Trim() == "1064");

            using (var ms = new MemoryStream(dwg))
            {
                DxfDatabase after = DwgReader.Open(ms);
                List<DxfSpline> read = after.ModelSpace.OfType<DxfSpline>().ToList();
                Assert.Equal(3, read.Count);
                Assert.True(read[0].Closed);
                Assert.True(read[0].NurbsData.Periodic);
                Assert.True(read[1].Closed);
                Assert.False(read[1].NurbsData.Periodic);
                Assert.False(read[2].Closed);
                Assert.False(read[2].NurbsData.Periodic);
            }
        }

        // AutoCAD 2021 read a DWG that said "closed" in the flags of a fit spline whose last point is its first (13 where it
        // writes 9 itself) with other control points and tangents than the DXF of the same: of a spline through (20,45),
        // (50,55), (80,45), (60,35) and back, its second control point at (20.68, 49.95) for (23.56, 54.92). The object is
        // written as that of the same spline whose DXF does not say closed.
        [Theory]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void AClosedFitSpline_IsWrittenToDwgWithoutTheClosedBitAutoCadReadsOtherwise(string version)
        {
            var db = new DxfDatabase("AC1032");
            var points = new[]
            {
                new GeoPoint3(20, 45, 0),
                new GeoPoint3(50, 55, 0),
                new GeoPoint3(80, 45, 0),
                new GeoPoint3(60, 35, 0),
                new GeoPoint3(20, 45, 0),
            };
            var spline = new DxfSpline
            {
                FitData = new DxfFitData(points, 3, 1E-10)
                {
                    StartTangent = new GeoVector3(0.33738034956353197, 0.941368418701408, 0),
                    EndTangent = new GeoVector3(0.33738034956353197, 0.941368418701408, 0),
                    TangentsExist = true,
                },
            };
            db.ModelSpace.AppendEntity(spline);
            string text = db.ToText().Replace("\r\n", "\n");
            string open = System.Text.RegularExpressions.Regex.Replace(
                text,
                @"(AcDbSpline\n(?:210\n[^\n]+\n220\n[^\n]+\n230\n[^\n]+\n)? 70\n)(\d+)(\n)",
                m =>
                    m.Groups[1].Value
                    + (int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) & ~1)
                    + m.Groups[3].Value
            );
            Assert.NotEqual(text, open);
            ulong handle = ulong.Parse(spline.Handle.ToString(), System.Globalization.NumberStyles.HexNumber);

            Assert.Equal(
                ObjectBytes(DwgWriter.ToDwg(open, version), handle),
                ObjectBytes(DwgWriter.ToDwg(text, version), handle)
            );
        }

        // The bytes of one object of a DWG, its size first.
        private static byte[] ObjectBytes(byte[] dwg, ulong handle)
        {
            DwgContainer container = DwgContainer.Read(dwg);
            int at = (int)container.ObjectMap.Single(pair => pair.Key == handle).Value;
            int size = (container.Objects[at] | (container.Objects[at + 1] << 8)) & 0x7FFF;
            return container.Objects.Skip(at).Take(size + 2).ToArray();
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row09_BreakDataOnDimension_RoundTripsThroughDwgWithoutLoss(string version)
        {
            var db = new DxfDatabase("AC1032");
            var line = new DxfLine(new GeoPoint3(50, -10, 0), new GeoPoint3(50, 50, 0));
            db.ModelSpace.AppendEntity(line);
            var dimBlock = new DxfBlockTableRecord { Name = "DimBlk" };
            db.BlockTable.Add(dimBlock);
            var dim = new DxfRotatedDimension(
                0,
                new GeoPoint3(0, 0, 0),
                new GeoPoint3(100, 0, 0),
                new GeoPoint3(50, 20, 0),
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = dimBlock,
            };
            db.ModelSpace.AppendEntity(dim);

            string dxf = db.ToText().Replace("\r\n", "\n");
            // Register BREAKDATA class and attach an extension dictionary with ACAD_BREAKDATA -> BREAKDATA.
            string breakClass =
                "  0\nCLASS\n  1\nBREAKDATA\n  2\nAcDbBreakData\n  3\nObjectDBX Classes\n 90\n1024\n 91\n1\n280\n0\n281\n0\n";
            int classesEnd = dxf.IndexOf(
                "  0\nENDSEC\n",
                dxf.IndexOf("CLASSES\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            dxf = dxf.Insert(classesEnd, breakClass);

            string dimHandle = dim.Handle;
            string lineHandle = line.Handle;
            string dimTag = "  5\n" + dimHandle + "\n";
            int dimAt = dxf.IndexOf(dimTag, StringComparison.Ordinal);
            Assert.True(dimAt >= 0);
            dxf = dxf.Insert(dimAt + dimTag.Length, "102\n{ACAD_XDICTIONARY\n360\nF801\n102\n}\n");

            string objectsAdd =
                "  0\nDICTIONARY\n  5\nF801\n330\n"
                + dimHandle
                + "\n100\nAcDbDictionary\n280\n1\n281\n1\n  3\nACAD_BREAKDATA\n360\nF802\n"
                + "  0\nBREAKDATA\n  5\nF802\n102\n{ACAD_REACTORS\n330\nF801\n102\n}\n330\nF801\n"
                + "100\nAcDbBreakData\n 70\n1\n330\n"
                + dimHandle
                + "\n 90\n1\n"
                + "100\nAcDbBreakPointRef\n 71\n1\n 72\n2\n 91\n5\n"
                + " 10\n11\n 20\n22\n 30\n33\n 11\n44\n 21\n55\n 31\n66\n"
                + "331\n"
                + lineHandle
                + "\n 73\n2\n 92\n7\n";
            int objEnd = dxf.IndexOf(
                "  0\nENDSEC\n",
                dxf.IndexOf("OBJECTS\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            dxf = dxf.Insert(objEnd, objectsAdd);

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            List<DwgAnswerKey.Record> after = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record brk = Assert.Single(after, r => r.Type == "BREAKDATA");
            Assert.Contains(brk.Groups, g => g.Key == 70 && g.Value.Trim() == "1");
            Assert.Contains(brk.Groups, g => g.Key == 90 && g.Value.Trim() == "1");
            Assert.Contains(brk.Groups, g => g.Key == 71 && g.Value.Trim() == "1");
            Assert.Contains(brk.Groups, g => g.Key == 72 && g.Value.Trim() == "2");
            Assert.Contains(brk.Groups, g => g.Key == 91 && g.Value.Trim() == "5");
            Assert.Contains(brk.Groups, g => g.Key == 73 && g.Value.Trim() == "2");
            Assert.Contains(brk.Groups, g => g.Key == 92 && g.Value.Trim() == "7");
            Assert.Contains(brk.Groups, g =>
                g.Key == 331 && g.Value.Trim().Equals(lineHandle, StringComparison.OrdinalIgnoreCase)
            );
        }

        [Theory]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row09_TextObjectContextData_RoundTripsThroughR2010PlusDwgWithoutLoss(string version)
        {
            var db = new DxfDatabase("AC1032");
            var text = new DxfDBText
            {
                TextString = "Annotative Note",
                Position = new GeoPoint3(0, 110, 0),
                Height = 2.5,
            };
            db.ModelSpace.AppendEntity(text);

            string dxf = db.ToText().Replace("\r\n", "\n");
            string ctxClass =
                "  0\nCLASS\n  1\nACDB_TEXTOBJECTCONTEXTDATA_CLASS\n  2\nAcDbTextObjectContextData\n  3\nObjectDBX Classes\n 90\n1153\n 91\n1\n280\n0\n281\n0\n";
            int classesEnd = dxf.IndexOf(
                "  0\nENDSEC\n",
                dxf.IndexOf("CLASSES\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            dxf = dxf.Insert(classesEnd, ctxClass);

            // Grab an existing SCALE handle if present, else synthesize one under ACAD_SCALELIST (or use 0).
            string textHandle = text.Handle;
            string textTag = "  5\n" + textHandle + "\n";
            int textAt = dxf.IndexOf(textTag, StringComparison.Ordinal);
            Assert.True(textAt >= 0);
            dxf = dxf.Insert(textAt + textTag.Length, "102\n{ACAD_XDICTIONARY\n360\nF901\n102\n}\n");

            string objectsAdd =
                "  0\nDICTIONARY\n  5\nF901\n330\n"
                + textHandle
                + "\n100\nAcDbDictionary\n280\n1\n281\n1\n  3\nACDB_CONTEXTDATA_MANAGER\n360\nF902\n"
                + "  0\nDICTIONARY\n  5\nF902\n330\nF901\n100\nAcDbDictionary\n281\n1\n  3\nACDB_ANNOTATIONSCALES\n350\nF903\n"
                + "  0\nDICTIONARY\n  5\nF903\n330\nF902\n100\nAcDbDictionary\n281\n1\n  3\n*A1\n350\nF904\n"
                + "  0\nACDB_TEXTOBJECTCONTEXTDATA_CLASS\n  5\nF904\n102\n{ACAD_REACTORS\n330\nF903\n102\n}\n330\nF903\n"
                + "100\nAcDbObjectContextData\n 70\n4\n290\n1\n"
                + "100\nAcDbAnnotScaleObjectContextData\n340\n0\n 70\n2\n 50\n30\n 10\n12\n 20\n110\n 11\n56\n 21\n78\n";
            int objEnd = dxf.IndexOf(
                "  0\nENDSEC\n",
                dxf.IndexOf("OBJECTS\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            dxf = dxf.Insert(objEnd, objectsAdd);

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            List<DwgAnswerKey.Record> after = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record ctx = Assert.Single(after, r => r.Type == "ACDB_TEXTOBJECTCONTEXTDATA_CLASS");
            Assert.Contains(ctx.Groups, g => g.Key == 290 && g.Value.Trim() == "1");
            Assert.Contains(ctx.Groups, g =>
                g.Key == 50
                && Math.Abs(double.Parse(g.Value.Trim(), System.Globalization.CultureInfo.InvariantCulture) - 30.0)
                    < 1E-6
            );
            Assert.Contains(ctx.Groups, g =>
                g.Key == 20
                && Math.Abs(double.Parse(g.Value.Trim(), System.Globalization.CultureInfo.InvariantCulture) - 110.0)
                    < 1E-6
            );
            Assert.Contains(ctx.Groups, g =>
                g.Key == 11
                && Math.Abs(double.Parse(g.Value.Trim(), System.Globalization.CultureInfo.InvariantCulture) - 56.0)
                    < 1E-6
            );
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row04_ArcDimension_RoundTripsThroughDwgWithoutLoss(string version)
        {
            var tol = new Tolerance(1E-6, 1E-6);
            var db = new DxfDatabase("AC1032");
            var dimBlock = new DxfBlockTableRecord { Name = "ArcDimBlk" };
            db.BlockTable.Add(dimBlock);
            var arcDim = new DxfArcDimension(
                new GeoPoint3(300, 0, 0),
                new GeoPoint3(360, 0, 0),
                new GeoPoint3(300, 60, 0),
                new GeoPoint3(343.3, 5, 0),
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = dimBlock,
                IsPartial = true,
                ArcStartParam = 0.2,
                ArcEndParam = 1.4,
                HasLeader = true,
                Leader1Point = new GeoPoint3(311, 12, 0),
                Leader2Point = new GeoPoint3(322, 44, 0),
            };
            db.ModelSpace.AppendEntity(arcDim);

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            using (var ms = new MemoryStream(dwg))
            {
                DxfDatabase after = DwgReader.Open(ms);
                DxfArcDimension afterDim = Assert.Single(after.ModelSpace.OfType<DxfArcDimension>());
                Assert.True(new GeoPoint3(300, 0, 0).IsEqualTo(afterDim.CenterPoint, tol));
                Assert.True(new GeoPoint3(360, 0, 0).IsEqualTo(afterDim.XLine1Point, tol));
                Assert.True(new GeoPoint3(300, 60, 0).IsEqualTo(afterDim.XLine2Point, tol));
                Assert.True(new GeoPoint3(343.3, 5, 0).IsEqualTo(afterDim.ArcPoint, tol));
                Assert.True(afterDim.IsPartial);
                Assert.Equal(0.2, afterDim.ArcStartParam, 6);
                Assert.Equal(1.4, afterDim.ArcEndParam, 6);
                Assert.True(afterDim.HasLeader);
                Assert.True(new GeoPoint3(311, 12, 0).IsEqualTo(afterDim.Leader1Point, tol));
                Assert.True(new GeoPoint3(322, 44, 0).IsEqualTo(afterDim.Leader2Point, tol));
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row04_LargeRadialDimension_RoundTripsThroughDwgWithoutLoss(string version)
        {
            var tol = new Tolerance(1E-6, 1E-6);
            var db = new DxfDatabase("AC1032");
            var dimBlock = new DxfBlockTableRecord { Name = "JogDimBlk" };
            db.BlockTable.Add(dimBlock);
            var jogDim = new DxfRadialDimensionLarge(
                new GeoPoint3(450, 50, 0),
                new GeoPoint3(529, 62.7, 0),
                new GeoPoint3(480, 50, 0),
                new GeoPoint3(501, 55.8, 0),
                0.7853981633974483,
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = dimBlock,
            };
            db.ModelSpace.AppendEntity(jogDim);

            byte[] dwg = DwgWriter.ToDwg(db.ToText(), version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            using (var ms = new MemoryStream(dwg))
            {
                DxfDatabase after = DwgReader.Open(ms);
                DxfRadialDimensionLarge afterDim = Assert.Single(after.ModelSpace.OfType<DxfRadialDimensionLarge>());
                Assert.True(new GeoPoint3(450, 50, 0).IsEqualTo(afterDim.Center, tol));
                Assert.True(new GeoPoint3(529, 62.7, 0).IsEqualTo(afterDim.ChordPoint, tol));
                Assert.True(new GeoPoint3(480, 50, 0).IsEqualTo(afterDim.OverrideCenter, tol));
                Assert.True(new GeoPoint3(501, 55.8, 0).IsEqualTo(afterDim.JogPoint, tol));
                Assert.Equal(0.7853981633974483, afterDim.JogAngle, 6);
            }
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row04_DimAssoc_RoundTripsThroughDwgWithoutLoss(string version)
        {
            var db = new DxfDatabase("AC1032");
            var arc = new DxfArc(new GeoPoint3(300, 0, 0), 60, 0, Math.PI / 2.0);
            db.ModelSpace.AppendEntity(arc);
            var dimBlock = new DxfBlockTableRecord { Name = "AssocDimBlk" };
            db.BlockTable.Add(dimBlock);
            var dim = new DxfRotatedDimension(
                0,
                new GeoPoint3(300, 0, 0),
                new GeoPoint3(360, 0, 0),
                new GeoPoint3(330, 20, 0),
                string.Empty,
                db.DimStyleTable["Standard"]
            )
            {
                DimBlock = dimBlock,
            };
            db.ModelSpace.AppendEntity(dim);

            string dxf = db.ToText().Replace("\r\n", "\n");
            string dimHandle = dim.Handle;
            string arcHandle = arc.Handle;
            string dimTag = "  5\n" + dimHandle + "\n";
            int dimAt = dxf.IndexOf(dimTag, StringComparison.Ordinal);
            Assert.True(dimAt >= 0);
            dxf = dxf.Insert(dimAt + dimTag.Length, "102\n{ACAD_XDICTIONARY\n360\nFA01\n102\n}\n");

            string objectsAdd =
                "  0\nDICTIONARY\n  5\nFA01\n330\n"
                + dimHandle
                + "\n100\nAcDbDictionary\n280\n1\n281\n1\n  3\nACAD_DIMASSOC\n360\nFA02\n"
                + "  0\nDIMASSOC\n  5\nFA02\n102\n{ACAD_REACTORS\n330\nFA01\n102\n}\n330\nFA01\n"
                + "100\nAcDbDimAssoc\n330\n"
                + dimHandle
                + "\n 90\n3\n 70\n0\n 71\n0\n"
                + "  1\nAcDbOsnapPointRef\n 72\n1\n331\n"
                + arcHandle
                + "\n 73\n2\n 91\n0\n 40\n0\n 10\n300\n 20\n0\n 30\n0\n 75\n0\n"
                + "  1\nAcDbOsnapPointRef\n 72\n1\n331\n"
                + arcHandle
                + "\n 73\n2\n 91\n0\n 40\n1.5\n 10\n360\n 20\n0\n 30\n0\n 75\n0\n";
            int objEnd = dxf.IndexOf(
                "  0\nENDSEC\n",
                dxf.IndexOf("OBJECTS\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            dxf = dxf.Insert(objEnd, objectsAdd);

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            List<DwgAnswerKey.Record> after = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            DwgAnswerKey.Record assoc = Assert.Single(after, r => r.Type == "DIMASSOC");
            Assert.Contains(assoc.Groups, g => g.Key == 90 && g.Value.Trim() == "3");
            Assert.Equal(2, assoc.Groups.Count(g => g.Key == 1 && g.Value.Trim() == "AcDbOsnapPointRef"));
            Assert.Equal(
                2,
                assoc.Groups.Count(g =>
                    g.Key == 331 && g.Value.Trim().Equals(arcHandle, StringComparison.OrdinalIgnoreCase)
                )
            );
        }

        [Theory]
        [InlineData("AC1015")]
        [InlineData("AC1018")]
        [InlineData("AC1021")]
        [InlineData("AC1024")]
        [InlineData("AC1027")]
        [InlineData("AC1032")]
        public void Row05_AssociativeArray_RoundTripsThroughDwgWithoutLoss(string version)
        {
            var db = new DxfDatabase("AC1032");
            var line1 = new DxfLine(new GeoPoint3(0, 0, 0), new GeoPoint3(10, 0, 0));
            var line2 = new DxfLine(new GeoPoint3(20, 0, 0), new GeoPoint3(30, 0, 0));
            db.ModelSpace.AppendEntity(line1);
            db.ModelSpace.AppendEntity(line2);

            string dxf = db.ToText().Replace("\r\n", "\n");
            string h1 = line1.Handle;
            string h2 = line2.Handle;
            string modelHandle = db.ModelSpace.Handle;
            string modelTag = "  5\n" + modelHandle + "\n";
            int modelAt = dxf.IndexOf(modelTag, StringComparison.Ordinal);
            Assert.True(modelAt >= 0);
            dxf = dxf.Insert(modelAt + modelTag.Length, "102\n{ACAD_XDICTIONARY\n360\nFB00\n102\n}\n");

            string objectsAdd =
                "  0\nDICTIONARY\n  5\nFB00\n330\n"
                + modelHandle
                + "\n100\nAcDbDictionary\n280\n1\n281\n1\n  3\nACAD_ASSOCNETWORK\n360\nFB01\n"
                + "  0\nACDBASSOCNETWORK\n  5\nFB01\n330\nFB00\n"
                + "100\nAcDbAssocAction\n 90\n2\n 90\n0\n330\n0\n360\n0\n 90\n0\n 90\n0\n 90\n0\n 90\n0\n 90\n0\n 90\n0\n 90\n0\n"
                + "100\nAcDbAssocNetwork\n 90\n0\n 90\n1\n 90\n1\n360\nFB02\n 90\n0\n"
                + "  0\nACDBASSOCACTION\n  5\nFB02\n330\nFB01\n"
                + "100\nAcDbAssocAction\n 90\n2\n 90\n0\n330\nFB01\n360\nFB03\n 90\n1\n 90\n1\n 90\n1\n360\nFB04\n"
                + " 90\n0\n 90\n2\n360\nFB05\n360\nFB06\n 90\n0\n 90\n2\n"
                + " 90\n0\n  1\nItems\n 90\n0\n 90\n1\n 90\n2\n330\n0\n330\n0\n"
                + " 90\n0\n  1\nItemSpacing\n 90\n1\n 90\n1\n 40\n20\n330\n0\n330\n0\n"
                + "  0\nACDBASSOCARRAYACTIONBODY\n  5\nFB03\n330\nFB02\n"
                + "100\nAcDbAssocActionBody\n 90\n2\n"
                + "100\nAcDbAssocArrayActionBody\n 90\n1\n  1\nAcDbAssocArrayPathParameters\n 90\n0\n 90\n2\n"
                + "  1\nAcDbAssocArrayItem\n"
                + "100\nAcDbAssocArrayItem\n 90\n0\n 90\n0\n 90\n0\n 90\n0\n 90\n8\n 11\n0\n 21\n0\n 31\n0\n330\n"
                + h1
                + "\n100\nAcDbAssocArrayItem\n 90\n0\n 90\n1\n 90\n0\n 90\n0\n 90\n12\n"
                + " 40\n1\n 40\n0\n 40\n0\n 40\n20\n 40\n0\n 40\n1\n 40\n0\n 40\n0\n 40\n0\n 40\n0\n 40\n1\n 40\n0\n 40\n0\n 40\n0\n 40\n0\n 40\n1\n330\n"
                + h2
                + "\n 40\n1\n 40\n0\n 40\n0\n 40\n0\n 40\n0\n 40\n1\n 40\n0\n 40\n0\n 40\n0\n 40\n0\n 40\n1\n 40\n0\n 40\n0\n 40\n0\n 40\n0\n 40\n1\n"
                + "  0\nACDBASSOCDEPENDENCY\n  5\nFB04\n330\nFB02\n"
                + "100\nAcDbAssocDependency\n 90\n2\n 90\n0\n290\n1\n290\n0\n290\n1\n290\n1\n 90\n0\n330\n"
                + h1
                + "\n290\n0\n330\n0\n330\n0\n360\n0\n 90\n1\n"
                + "  0\nACDBASSOCVERTEXACTIONPARAM\n  5\nFB05\n330\nFB02\n"
                + "100\nAcDbAssocActionParam\n 90\n1\n 90\n0\n  1\nBaseNormal\n"
                + "100\nAcDbAssocSingleDependencyActionParam\n 90\n0\n330\n0\n"
                + "100\nAcDbAssocVertexActionParam\n 90\n0\n 10\n0\n 20\n0\n 30\n1\n"
                + "  0\nACDBASSOCEDGEACTIONPARAM\n  5\nFB06\n330\nFB02\n"
                + "100\nAcDbAssocActionParam\n 90\n1\n 90\n0\n  1\nRowProfile\n"
                + "100\nAcDbAssocSingleDependencyActionParam\n 90\n0\n330\nFB04\n"
                + "100\nAcDbAssocEdgeActionParam\n 90\n0\n330\n0\n290\n1\n 90\n47\n 90\n1\n 90\n23\n 10\n0\n 20\n0\n 30\n0\n 10\n20\n 20\n0\n 30\n0\n";

            int objEnd = dxf.IndexOf(
                "  0\nENDSEC\n",
                dxf.IndexOf("OBJECTS\n", StringComparison.Ordinal),
                StringComparison.Ordinal
            );
            dxf = dxf.Insert(objEnd, objectsAdd);

            byte[] dwg = DwgWriter.ToDwg(dxf, version, out IDictionary<string, int> leftOut);
            Assert.Empty(leftOut);

            List<DwgAnswerKey.Record> after = DwgAnswerKey.Parse(DwgReader.ToDxf(dwg));
            Assert.Single(after, r => r.Type == "ACDBASSOCNETWORK");
            Assert.Single(after, r => r.Type == "ACDBASSOCACTION");
            DwgAnswerKey.Record body = Assert.Single(after, r => r.Type == "ACDBASSOCARRAYACTIONBODY");
            Assert.Contains(body.Groups, g => g.Key == 1 && g.Value.Trim() == "AcDbAssocArrayPathParameters");
            Assert.Single(after, r => r.Type == "ACDBASSOCDEPENDENCY");
            DwgAnswerKey.Record vparam = Assert.Single(after, r => r.Type == "ACDBASSOCVERTEXACTIONPARAM");
            Assert.Contains(vparam.Groups, g => g.Key == 1 && g.Value.Trim() == "BaseNormal");
            DwgAnswerKey.Record eparam = Assert.Single(after, r => r.Type == "ACDBASSOCEDGEACTIONPARAM");
            Assert.Contains(eparam.Groups, g => g.Key == 1 && g.Value.Trim() == "RowProfile");
        }
    }
}
