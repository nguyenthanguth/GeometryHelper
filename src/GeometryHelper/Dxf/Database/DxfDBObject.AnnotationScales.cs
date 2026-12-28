using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;
using GeometryHelper.Geometry;

namespace GeometryHelper.Dxf
{
    public abstract partial class DxfDBObject
    {
        // The class of the contexts of a HATCH and a MULTILEADER, as AutoCAD 2021 lists them in CLASSES; those of the other
        // kinds are named where the entity is (DxfDBText, DxfMText, DxfBlockReference).
        private const string HatchContextType = "ACDB_HATCHSCALECONTEXTDATA_CLASS";
        private const string MLeaderContextType = "ACDB_MLEADEROBJECTCONTEXTDATA_CLASS";
        private protected const string HatchContextMarker = "AcDbHatchObjectContextData";

        // The dictionary of the manager that holds a hatch's view contexts, and the class of each.
        private const string HatchViewCollection = "ACDB_ANNOTATIONSCALE_VIEW_COLLECTION";
        private const string HatchViewContextType = "ACDB_HATCHVIEWCONTEXTDATA_CLASS";

        /// <summary>
        /// The view context a copy of an annotative HATCH in no file carries until it is added to a drawing: its original's, or its
        /// original's default context as it was before the copy was moved. Held by the HATCH itself, which stays the same object
        /// when its record is written into the drawing; null for any other object, which holds none.
        /// </summary>
        internal virtual DxfCopiedView CopiedView
        {
            get => null;
            set { }
        }

        // The entities the library makes annotative, each by the context AutoCAD 2021 gives it.
        private static readonly HashSet<string> MadeAnnotative = new HashSet<string>(StringComparer.Ordinal)
        {
            "TEXT",
            "MTEXT",
            "ATTDEF",
            "HATCH",
            "MULTILEADER",
            "LEADER",
        };

        /// <summary>
        /// Gets the scales the object is shown at, as AutoCAD's <c>ObjectContexts.GetContexts</c>: the scale each context under
        /// ACDB_ANNOTATIONSCALES points at, in the order of its dictionary (the default first, as AutoCAD writes it), each a
        /// <see cref="DxfAnnotationScale"/> of the drawing's list. An INSERT of an annotative block, or an attribute of one, that
        /// holds no context is shown at the scale named 1:1 (<see cref="HasContext"/>), which this gives where the drawing's list
        /// has it. A text of two scales, 1:1 and 1:50, gives those two; an object that is not annotative gives none.
        /// </summary>
        /// <returns>The scales; none for an object that is never annotative or is not annotative now, and for one in no file.</returns>
        public IReadOnlyList<DxfObjectContext> GetContexts()
        {
            var scales = new List<DxfObjectContext>();

            if (_item == null || AnnotativeKind() == AnnotationKind.None)
            {
                return scales;
            }

            DxfFile own = _item.CopiedContexts != null ? _item.File.Origin : _item.File;

            foreach (ScaleContext held in ScaleContexts())
            {
                DxfItem scale = own.ObjectItem(held.Scale);

                if (scale != null && scale.Type == "SCALE" && !scale.IsRemoved)
                {
                    scales.Add(new DxfAnnotationScale(scale));
                }
            }

            if (scales.Count == 0 && own.Database != null)
            {
                DxfAnnotationScale unit = DxfObjectContextCollection.Find(own.Database, "1:1");

                if (unit != null && HasContext(unit))
                {
                    scales.Add(unit);
                }
            }

            return scales;
        }

        /// <summary>
        /// Makes the object shown at another scale, as AutoCAD's <c>ObjectContexts.AddContext</c> (the command OBJECTSCALE, Add): a
        /// context of the scale is written next to the others under ACDB_ANNOTATIONSCALES of its extension dictionary, named
        /// <c>*A</c> and one more than the highest number the object holds, not the default (290 of 0), and made from the default
        /// context as AutoCAD 2021 makes it (checked on a TEXT, an MTEXT, an ATTDEF, a HATCH and an INSERT of an annotative block
        /// drawn at 1:1 and 1:50): a TEXT and an attribute definition keep their point, angle and mode; an MTEXT keeps its place
        /// and direction and has its width, the height of its box and the width and height of its words (40, 41, 42, 43)
        /// multiplied by the default's scale over the new one's (an MTEXT 40 wide at 1:1 is 2000 wide at 1:50); a HATCH has the
        /// lines of its pattern (43, 44, 45, 46, 49) multiplied so, and 1 over the scale in its group 40 (50 at 1:50), and has its
        /// view context written first from its default context as it stands, replaced where it has one (<c>KeepHatchView</c>:
        /// a hatch moved by (100, 50) and then given 1:2 holds 43 of 100, 44 of 50 in its view, as -OBJECTSCALE Add writes it); an INSERT
        /// has its three factors multiplied so (50 at 1:50 for a 1 at 1:1) and each attribute of it that holds contexts is
        /// given one as well, its point moved out from the INSERT's by the same factor: the attribute at (300, 1003) of an
        /// INSERT at (300, 1000) is at (300, 1150) at 1:50. An INSERT that holds no context gets the scale as its one context,
        /// the default, its record's factors and those of the context multiplied by 1 over the scale, as AutoCAD 2021 gave
        /// it. A MULTILEADER holding text is laid out again: its scale (40) is 1 over the new scale's, its sizes (the
        /// text height, the arrowhead, the landing gap, the dogleg) multiplied by the default's scale over the new one's, the landing
        /// and its lines kept, and the content moved out from the landing by the new dogleg: text 0.2 high at 1:50 is 0.4 at 1:100,
        /// a dogleg of 0.36 is 0.72, and the words stand 9.72 right of the landing (check GHAN4). The record of the other kinds is
        /// kept: their size at the other scale is worked out from it. A LEADER is given the default context's points as they
        /// are, as AutoCAD 2021's -OBJECTSCALE Add gave them: its arrow and words are sized from its dimension variables.
        /// </summary>
        /// <param name="context">The scale, of the object's drawing's list.</param>
        /// <exception cref="ArgumentNullException">Thrown when the scale is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the scale is not one of this drawing's list.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the object is not annotative (<see cref="Annotative"/>), as AutoCAD
        /// answers eNotApplicable; is in no file, is erased, or is a copy in no file that carries its original's contexts.</exception>
        /// <exception cref="NotSupportedException">Thrown for a dimension, whose picture the library does not lay out (the
        /// presenter does: a context per scale each with its own block), for a multileader that holds neither words nor a block, and
        /// for the other annotative kinds whose contexts the library does not make for a second scale yet.</exception>
        public void AddContext(DxfObjectContext context)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            DxfFile file = InFile("be shown at a scale");

            if (_item.CopiedContexts != null)
            {
                throw new InvalidOperationException(
                    "The "
                        + KindName()
                        + " is a copy in no file that carries its original's contexts: add it to a drawing first."
                );
            }

            DxfAnnotationScale scale = DxfObjectContextCollection.Listed(file.Database, context, nameof(context));

            if (Annotative != DxfAnnotativeStates.True)
            {
                throw new InvalidOperationException(
                    "A "
                        + KindName()
                        + " that is not annotative is not shown at a scale, as AutoCAD answers eNotApplicable."
                );
            }

            if (HasContext(scale))
            {
                return;
            }

            string kind = _item.Type;

            if (
                kind != "TEXT"
                && kind != "MTEXT"
                && kind != "ATTDEF"
                && kind != "HATCH"
                && kind != "INSERT"
                && kind != "MULTILEADER"
                && kind != "LEADER"
            )
            {
                throw new NotSupportedException(
                    "A "
                        + KindName()
                        + " is not shown at a second scale here yet: AutoCAD lays it out again at each scale, which the library does not do."
                );
            }

            List<ScaleContext> held = ScaleContexts();

            if (held.Count == 0 && kind == "INSERT")
            {
                ((DxfBlockReference)this).AddFirstContext(scale);
                return;
            }

            if (held.Count == 0)
            {
                throw new InvalidOperationException(
                    "The " + KindName() + " holds no context to be shown at another scale from."
                );
            }

            ScaleContext first = held.Find(c => c.IsDefault);
            DxfItem source = FindContext(string.IsNullOrEmpty(first.Key) ? held[0].Key : first.Key);
            double factor = ScaleRatioOf(file, ScaleHandleOf(source.File.ObjectGroupsOf(source))) / scale.Scale;

            if (!Guard.IsFinite(factor) || factor <= 0.0)
            {
                throw new InvalidOperationException(
                    "The scale of the default context of the " + KindName() + " is not one the library can work from."
                );
            }

            if (kind == "MULTILEADER")
            {
                RegisterContextClass(file, MLeaderContextType);
                WriteContext(
                    EnsureContextDictionary(_item),
                    MLeaderContextType,
                    scale,
                    false,
                    MLeaderLaidOut(ContextData(source), scale, factor)
                );
                return;
            }

            // A hatch takes its view context as the default context stands now, before the new context is written.
            KeepHatchView();
            AddDerived(_item, source, scale, factor, null);

            if (kind == "INSERT")
            {
                AddToAttributes(_item, scale, factor, InsertPointOf(source));
            }
        }

        /// <summary>
        /// Makes an entity annotative as AutoCAD 2021 writes it, at the scale of its place: its extended data
        /// <c>AcadAnnotative</c> (a multileader its group 293 instead), an extension dictionary holding
        /// AcDbContextDataManager and ACDB_ANNOTATIONSCALES, and in it the default context of the scale CANNOSCALE names, or 1:1
        /// in paper space. A HATCH has the lines of its pattern multiplied by 1 over the scale, as AutoCAD 2021 multiplies them;
        /// a LEADER has its arrow and text sizes brought to their sizes on the sheet (<c>SizeForSheet</c>).
        /// </summary>
        private void MakeEntityAnnotative(DxfFile file)
        {
            string kind = _item.Type;

            if (!MadeAnnotative.Contains(kind))
            {
                throw new NotSupportedException(
                    "A "
                        + KindName()
                        + " is not made annotative here yet: AutoCAD lays out one picture of it at each scale, which the library does not write."
                );
            }

            if (!file.Supports(1021))
            {
                throw new InvalidOperationException(
                    "A DXF older than R2007 (AC1021) has no annotative objects: AutoCAD 2008, which saves R2007, brought them."
                );
            }

            DxfDatabase database = file.Database;
            string place = (this as DxfEntity)?.BlockName;
            string name =
                place != null && place.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase)
                    ? "1:1"
                    : database?.Cannoscale;
            DxfAnnotationScale scale = database == null ? null : DxfObjectContextCollection.Find(database, name);

            if (scale == null)
            {
                throw new InvalidOperationException(
                    "The drawing's list of scales has no scale named "
                        + (name ?? "(none)")
                        + ", which the object is first shown at: add it with DxfObjectContextCollection.AddContext."
                );
            }

            double ratio = scale.Scale;
            var groups = new List<KeyValuePair<int, string>>();

            switch (kind)
            {
                case "TEXT":
                case "ATTDEF":
                    TextContext(groups, kind == "ATTDEF");
                    break;
                case "MTEXT":
                    MTextContextGroups(groups);
                    break;
                case "HATCH":
                    HatchContextGroups(groups, 1.0 / ratio);
                    break;
                case "LEADER":
                    LeaderContext(groups);
                    break;
                default:
                    MLeaderContextGroups(groups);
                    break;
            }

            string type = ContextTypeOf(kind);
            RegisterContextClass(file, type);

            if (kind == "MULTILEADER")
            {
                ((DxfMLeader)this).EnableAnnotationScale = true;
            }
            else
            {
                WriteXData(AnnotativeOn(), false);
            }

            if (this is DxfLeader leader)
            {
                SizeForSheet(leader, ratio);
            }

            DxfDBDictionary scales = EnsureContextDictionary(_item);
            WriteContext(scales, type, scale, true, groups);
        }

        /// <summary>
        /// Carries the points of every context of a LEADER with it, its direction (11) and its offsets (12, 13) as vectors, as
        /// AutoCAD 2021's MOVE, ROTATE, SCALE and MIRROR carried both contexts of a leader of 1:50 and 1:2: it draws the leader
        /// by the context of the scale shown, so that one left behind stayed where it was.
        /// </summary>
        internal void TransformLeaderContexts(GeoTransform3 transform)
        {
            foreach (ScaleContext held in ScaleContexts())
            {
                DxfItem context = FindContext(held.Key);

                if (context == null)
                {
                    continue;
                }

                var groups = new List<KeyValuePair<int, string>>();
                double x = 0.0,
                    y = 0.0;
                bool placed = false;

                foreach (DxfTypedValue group in context.File.TailOf(context, 0))
                {
                    if (group.TypeCode == 100)
                    {
                        placed = group.Value.Trim() == ScaleContextMarker;
                        continue;
                    }

                    int code = group.TypeCode;

                    if (!placed || code == 340)
                    {
                        continue;
                    }

                    // The three groups of a point, gathered and written when its last comes.
                    if (code >= 10 && code <= 13)
                    {
                        x = NumberOf(group);
                    }
                    else if (code >= 20 && code <= 23)
                    {
                        y = NumberOf(group);
                    }
                    else if (code >= 30 && code <= 33)
                    {
                        double z = NumberOf(group);

                        if (code == 30)
                        {
                            GeoPoint3 point = transform.Transform(new GeoPoint3(x, y, z));
                            AddPoint(groups, 10, point.X, point.Y, point.Z);
                        }
                        else
                        {
                            GeoVector3 vector = transform.Transform(new GeoVector3(x, y, z));

                            // The direction stays of unit length under a scale, as AutoCAD 2021 keeps it.
                            if (code == 31 && vector.Length > 0.0)
                            {
                                vector = vector.Normalize();
                            }

                            AddPoint(groups, code - 20, vector.X, vector.Y, vector.Z);
                        }
                    }
                    else
                    {
                        groups.Add(new KeyValuePair<int, string>(code, group.Value));
                    }
                }

                if (groups.Count > 0)
                {
                    ReplaceContextData(context, groups);
                }
            }
        }

        /// <summary>Whether the object may hold annotation contexts: it opens with an extension dictionary, or was copied with them.</summary>
        internal bool HasContexts =>
            _item != null && (_item.CopiedContexts != null || _item.File.OpensWithExtensionDictionary(_item));

        /// <summary>
        /// What writes into the record of an object, once it is out of annotation, what AutoCAD 2021 keeps of it: what it shows
        /// at the scale CANNOSCALE names (1:1 in paper space), where it holds that scale, else at its default one (check G49).
        /// Null where there is nothing to write. A TEXT or an MTEXT takes its place and sizes, a LEADER its vertices, a
        /// HATCH the lines of its pattern, a multileader its context data and a dimension its picture, words and points; a
        /// LEADER and a dimension take the DIMSCALE of the scale kept, a multileader the scale CANNOSCALE names as its own,
        /// held or not.
        /// </summary>
        /// <remarks>A dimension is given its picture block at once, so that the pictures of the other scales are the ones erased.</remarks>
        private Action CurrentScaleKept()
        {
            List<ScaleContext> held = ScaleContexts();

            if (held.Count == 0)
            {
                return null;
            }

            DxfDatabase database = _item.File.Database;
            bool paper =
                (this as DxfEntity)?.BlockName?.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase) == true;
            string current = paper ? "1:1" : database?.Cannoscale;
            int standard = held.FindIndex(c => c.IsDefault);
            // The held scales are read by their names: looking the current one up in the drawing's list, for each of 2,000
            // texts, took as long again as taking them out.
            int at = held.FindIndex(c =>
                ScaleOf(_item.File, c.Scale, out string name, out _)
                && string.Equals(name, current, StringComparison.OrdinalIgnoreCase)
            );
            at = at >= 0 ? at : standard;
            DxfItem context = at < 0 ? null : FindContext(held[at].Key);

            if (context == null)
            {
                return null;
            }

            double ratio = ScaleRatioOf(_item.File, held[at].Scale);
            double factor =
                at != standard && standard >= 0 && ScaleOf(_item.File, held[standard].Scale, out _, out double of)
                    ? ScaleRatioFactor(of, ratio)
                    : 1.0;

            switch (this)
            {
                case DxfMText words:
                    return words.KeptOfContext(context, at == standard, factor);
                case DxfDBText text:
                    return at == standard ? (Action)null : text.KeptOfContext(context, factor);
                case DxfLeader leader:
                    return leader.KeptOfContext(context, at == standard, ratio);
                case DxfMLeader mleader:
                    // AutoCAD 2021 writes the current scale's factor, even of a scale the multileader does not hold.
                    double overall = DxfObjectContextCollection.Find(database, current)?.Scale ?? ratio;
                    return mleader.KeptOfContext(at == standard ? null : ContextData(context), 1.0 / overall);
                case DxfDimension _:
                    return DimensionKeptOfContext(context, at == standard, ratio);
                case DxfHatch _:
                    if (at != standard)
                    {
                        TakeHatchLines(context);
                    }

                    return null;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Changes the points of the context of a LEADER that AutoCAD 2021's vertex methods change: that of the scale
        /// CANNOSCALE names (1:1 in paper space), else the default one; the contexts of other scales are left as they are.
        /// AutoCAD draws an annotative leader by its context, which holds no end of its hook line.
        /// </summary>
        internal void ChangeLeaderContext(Action<List<GeoPoint3>> change)
        {
            if (!HasContexts)
            {
                return;
            }

            DxfDatabase database = _item.File.Database;
            bool paper =
                (this as DxfEntity)?.BlockName?.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase) == true;
            string shown =
                database == null
                    ? null
                    : DxfObjectContextCollection.Find(database, paper ? "1:1" : database.Cannoscale)?.Handle;
            List<ScaleContext> held = ScaleContexts();
            int at = held.FindIndex(c => shown != null && DxfDatabase.SameHandle(c.Scale, shown));
            at = at >= 0 ? at : held.FindIndex(c => c.IsDefault);
            DxfItem context = at < 0 ? null : FindContext(held[at].Key);

            if (context != null)
            {
                WriteLeaderPoints(context, change, null);
            }
        }

        /// <summary>Lays the points and the direction of every context of a LEADER as its record's were laid in a plane set.</summary>
        internal void LayLeaderContexts(Func<GeoPoint3, GeoPoint3> point, Func<GeoVector3, GeoVector3> direction)
        {
            if (!HasContexts)
            {
                return;
            }

            foreach (ScaleContext held in ScaleContexts())
            {
                DxfItem context = FindContext(held.Key);

                if (context != null)
                {
                    WriteLeaderPoints(
                        context,
                        points =>
                        {
                            for (int i = 0; i < points.Count; i++)
                            {
                                points[i] = point(points[i]);
                            }
                        },
                        direction
                    );
                }
            }
        }

        // The data of a LEADER's context written with its points changed: the count (70), the points (10), the direction (11),
        // the side of the hook line (290) and the offsets (12, 13).
        private void WriteLeaderPoints(
            DxfItem context,
            Action<List<GeoPoint3>> change,
            Func<GeoVector3, GeoVector3> direction
        )
        {
            var points = new List<double[]>();
            var way = new[] { 1.0, 0.0, 0.0 };
            var after = new List<KeyValuePair<int, string>>();
            bool placed = false;

            foreach (DxfTypedValue group in context.File.TailOf(context, 0))
            {
                if (group.TypeCode == 100)
                {
                    placed = group.Value.Trim() == ScaleContextMarker;
                    continue;
                }

                if (!placed)
                {
                    continue;
                }

                switch (group.TypeCode)
                {
                    case 340:
                    case 70:
                        break;
                    case 10:
                        points.Add(new[] { NumberOf(group), 0.0, 0.0 });
                        break;
                    case 20 when points.Count > 0:
                        points[points.Count - 1][1] = NumberOf(group);
                        break;
                    case 30 when points.Count > 0:
                        points[points.Count - 1][2] = NumberOf(group);
                        break;
                    case 11:
                        way[0] = NumberOf(group);
                        break;
                    case 21:
                        way[1] = NumberOf(group);
                        break;
                    case 31:
                        way[2] = NumberOf(group);
                        break;
                    default:
                        after.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
                        break;
                }
            }

            var changed = points.ConvertAll(p => new GeoPoint3(p[0], p[1], p[2]));
            change(changed);
            var along = new GeoVector3(way[0], way[1], way[2]);
            along = direction == null ? along : direction(along);
            var groups = new List<KeyValuePair<int, string>> { Pair(70, changed.Count) };

            foreach (GeoPoint3 vertex in changed)
            {
                AddPoint(groups, 10, vertex.X, vertex.Y, vertex.Z);
            }

            AddPoint(groups, 11, along.X, along.Y, along.Z);

            // The side of the hook line, as a context is made (see LeaderContext).
            if (_item.File.ValueOf(_item, 340) != null && changed.Count >= 2)
            {
                double side = changed[changed.Count - 2].GetVectorTo(changed[changed.Count - 1]).DotProduct(along);
                int at = after.FindIndex(g => g.Key == 290);

                if (at >= 0)
                {
                    after[at] = Pair(290, (int)Rec(74, side < 0.0 ? 1 : 0));
                }
            }

            groups.AddRange(after);
            ReplaceContextData(context, groups);
        }

        // The sizes of a LEADER made annotative are those on the sheet, its DIMSCALE nought: each the size it was drawn with
        // over the scale, so that it is drawn as before at the scale it is made at. AutoCAD 2021 at 1:50 made a leader of
        // DIMSCALE 3, DIMASZ 0.5 and DIMTXT 0.25 one of 0, 0.03 and 0.015; DIMGAP it left, and at 1:1 it wrote DIMSCALE alone.
        private static void SizeForSheet(DxfLeader leader, double ratio)
        {
            double scale = leader.Dimscale > 0.0 ? leader.Dimscale : 1.0;
            double arrow = leader.Dimasz;
            double text = leader.Dimtxt;
            leader.Dimscale = 0.0;

            if (arrow * scale * ratio != arrow)
            {
                leader.Dimasz = arrow * scale * ratio;
            }

            if (text * scale * ratio != text && text * scale * ratio > 0.0)
            {
                leader.Dimtxt = text * scale * ratio;
            }
        }

        /// <summary>
        /// Gives an attribute of an INSERT of an annotative block, which holds no context, the one AutoCAD 2021's -INSERT gives it
        /// (probe GHA3, a block of a circle and an attribute definition at 1:50): a context of the scale, the default, of the class
        /// of an attribute's (ACDB_MTEXTATTRIBUTEOBJECTCONTEXTDATA_CLASS) holding the attribute's angle and point as its record
        /// has them; no extended data <c>AcadAnnotative</c> comes with it. One that holds contexts already is left.
        /// </summary>
        internal void AddFirstAttributeContext(DxfAnnotationScale scale)
        {
            DxfFile file = InFile("be shown at a scale");

            if (_item.Type != "ATTRIB")
            {
                throw new InvalidOperationException("Only an attribute of an INSERT is given a first context here.");
            }

            if (ContextEntries(_item).Count > 0)
            {
                return;
            }

            var groups = new List<KeyValuePair<int, string>>();
            TextContext(groups, true);
            string type = DxfDBText.AttributeContextType;
            RegisterContextClass(file, type);
            WriteContext(EnsureContextDictionary(_item), type, scale, true, groups);
        }

        /// <summary>The class of the contexts of an entity's kind.</summary>
        private static string ContextTypeOf(string kind)
        {
            switch (kind)
            {
                case "TEXT":
                    return DxfDBText.TextContextType;
                case "ATTDEF":
                    return DxfDBText.AttributeContextType;
                case "MTEXT":
                    return DxfMText.ContextType;
                case "LEADER":
                    return "ACDB_LEADEROBJECTCONTEXTDATA_CLASS";
                case "HATCH":
                    return HatchContextType;
                default:
                    return MLeaderContextType;
            }
        }

        /// <summary>Writes a context into ACDB_ANNOTATIONSCALES: the groups every context begins with, then those of its kind.</summary>
        private static void WriteContext(
            DxfDBDictionary scales,
            string type,
            DxfAnnotationScale scale,
            bool isDefault,
            List<KeyValuePair<int, string>> groups
        )
        {
            scales.Add(NextContextKey(scales), type, b =>
            {
                b.Group(100, ContextDataMarker);
                b.Group(70, "4");
                b.Group(290, isDefault ? "1" : "0");
                b.Group(100, ScaleContextMarker);
                b.Group(340, scale.Handle);

                foreach (KeyValuePair<int, string> group in groups)
                {
                    b.Group(group.Key, group.Value);
                }
            });
        }

        /// <summary>The number of a group of the object's record; the fallback where it holds none.</summary>
        private double Rec(int code, double fallback) => RecordNumber(_item, code, fallback);

        private static KeyValuePair<int, string> Pair(int code, double value) =>
            new KeyValuePair<int, string>(code, Numbers.Exact(value + 0.0));

        private static KeyValuePair<int, string> Pair(int code, int value) =>
            new KeyValuePair<int, string>(code, value.ToString(CultureInfo.InvariantCulture));

        /// <summary>
        /// The groups of the context of a TEXT or an attribute definition, as AutoCAD 2021 writes them (checked on a TEXT, an
        /// ATTDEF at 1:1 and 1:50): the horizontal mode (70), the angle in degrees (50), the point (10, 20), the second point
        /// (11, 21) where the text is not aligned left on its baseline, else (0, 0), and for a definition the 290 of 0 that says
        /// no MTEXT follows.
        /// </summary>
        private void TextContext(List<KeyValuePair<int, string>> groups, bool definition)
        {
            bool aligned = Rec(72, 0.0) != 0.0 || Rec(73, 0.0) != 0.0;
            groups.Add(Pair(70, (int)Rec(72, 0.0)));
            groups.Add(Pair(50, Rec(50, 0.0)));
            groups.Add(Pair(10, Rec(10, 0.0)));
            groups.Add(Pair(20, Rec(20, 0.0)));
            groups.Add(Pair(11, aligned ? Rec(11, 0.0) : 0.0));
            groups.Add(Pair(21, aligned ? Rec(21, 0.0) : 0.0));

            if (definition)
            {
                groups.Add(Pair(290, 0));
            }
        }

        /// <summary>
        /// The groups of the context of an MTEXT, as AutoCAD 2021 writes them (checked at 1:1 and 1:50): the attachment (70), the
        /// direction (10, 20, 30), the location (11, 21, 31), the width (40), the height of its box (41), the width and height of
        /// its words (42, 43) and the 71 of 0.
        /// </summary>
        private void MTextContextGroups(List<KeyValuePair<int, string>> groups)
        {
            var mtext = (DxfMText)this;
            GeoVector3 along = mtext.ReadingDirection;
            groups.Add(Pair(70, (int)Rec(71, 1.0)));
            groups.Add(Pair(10, along.X));
            groups.Add(Pair(20, along.Y));
            groups.Add(Pair(30, along.Z));
            groups.Add(Pair(11, Rec(10, 0.0)));
            groups.Add(Pair(21, Rec(20, 0.0)));
            groups.Add(Pair(31, Rec(30, 0.0)));
            groups.Add(Pair(40, Rec(41, 0.0)));
            (double height, List<KeyValuePair<int, string>> columns) = mtext.ContextColumnsToBe();
            groups.Add(Pair(41, height));
            groups.Add(Pair(42, mtext.ActualWidth));
            groups.Add(Pair(43, mtext.ActualHeight));
            groups.AddRange(columns);
        }

        /// <summary>
        /// The groups of the context of a HATCH, as AutoCAD 2021 writes them (checked at 1:1 and 1:50, on one loop and on two):
        /// the subclass AcDbHatchObjectContextData, the lines of the pattern as the record holds them (78, then 53, 43, 44, 45,
        /// 46, 79 and the dashes 49 of each), the scale (40), 1 over the scale of the context, the direction of the pattern (10,
        /// 20, 30), the cosine and sine of its angle, the number of loops (90) and for each loop its type (90) and a 290 of 1.
        /// The lines of the record are multiplied by <paramref name="factor"/> first, as AutoCAD 2021 multiplies them when it
        /// makes a hatch annotative at a scale.
        /// </summary>
        private void HatchContextGroups(List<KeyValuePair<int, string>> groups, double factor)
        {
            DxfFile file = _item.File;
            IReadOnlyList<DxfTypedValue> record = file.GroupsOf(_item);
            int lines = 0;
            int at = -1;

            for (int i = 0; i < record.Count; i++)
            {
                if (record[i].TypeCode == 78 && at < 0)
                {
                    at = i;
                    Numbers.TryRead(record[i].Value, out double count);
                    lines = (int)count;
                }
            }

            groups.Add(new KeyValuePair<int, string>(100, HatchContextMarker));
            groups.Add(Pair(78, lines));

            if (at >= 0)
            {
                // The lines of the record, scaled in place, and given to the context as they stand then.
                for (int i = at + 1; i < record.Count; i++)
                {
                    int code = record[i].TypeCode;

                    if (code == 98 || code == 47 || code >= 1000 || code == 450 || code == 100)
                    {
                        break;
                    }

                    if (code == 43 || code == 44 || code == 45 || code == 46 || code == 49)
                    {
                        if (Numbers.TryRead(record[i].Value, out double number))
                        {
                            string scaled = record[i].Value.Trim();

                            if (factor != 1.0)
                            {
                                scaled = Numbers.Exact(number * factor + 0.0);
                                file.SetValueAt(_item, i, scaled);
                            }

                            groups.Add(new KeyValuePair<int, string>(code, scaled));
                        }
                    }
                    else if (code == 53 || code == 79)
                    {
                        groups.Add(new KeyValuePair<int, string>(code, record[i].Value.Trim()));
                    }
                }
            }

            // The direction is a vector of the world, whatever the plane of the hatch, as AutoCAD 2021 writes it: a pattern at 30
            // degrees on a hatch of normal (0, 1, 0) holds (-0.866, 0, 0.5), not (0.866, 0.5, 0).
            double angle = Rec(52, 0.0) * (Math.PI / 180.0);
            var normal = new GeoVector3(Rec(210, 0.0), Rec(220, 0.0), Rec(230, 1.0));
            GeoVector3 direction = new DxfOcsTransform.Axes(normal).ToWorld(
                new GeoVector3(Math.Cos(angle), Math.Sin(angle), 0.0)
            );
            groups.Add(Pair(40, factor));
            groups.Add(Pair(10, direction.X));
            groups.Add(Pair(20, direction.Y));
            groups.Add(Pair(30, direction.Z));

            // The loops: the count (91) and the type of each (92) in the order the record lists them.
            var types = new List<string>();
            bool inLoops = false;

            foreach (DxfTypedValue group in record)
            {
                if (group.TypeCode == 91)
                {
                    inLoops = true;
                }
                else if (inLoops && group.TypeCode == 92)
                {
                    types.Add(group.Value.Trim());
                }
                else if (group.TypeCode == 75)
                {
                    break;
                }
            }

            groups.Add(Pair(90, types.Count));

            foreach (string type in types)
            {
                groups.Add(new KeyValuePair<int, string>(90, type));
                groups.Add(Pair(290, 1));
            }
        }

        /// <summary>
        /// The groups of the context of a MULTILEADER: those of its own context data (from its 300 <c>CONTEXT_DATA{</c> to its
        /// 301 <c>}</c>, the braces left out), as AutoCAD 2021 writes the context of the scale it is made annotative at.
        /// </summary>
        private void MLeaderContextGroups(List<KeyValuePair<int, string>> groups)
        {
            bool inside = false;

            foreach (DxfTypedValue group in _item.File.GroupsOf(_item))
            {
                if (group.TypeCode == 300 && group.Value.Trim() == "CONTEXT_DATA{")
                {
                    inside = true;
                }
                else if (group.TypeCode == 301 && inside)
                {
                    return;
                }
                else if (inside)
                {
                    groups.Add(new KeyValuePair<int, string>(group.TypeCode, group.Value));
                }
            }
        }

        /// <summary>The point of an INSERT's context (10, 20); the world's origin where it holds none.</summary>
        private static GeoPoint3 InsertPointOf(DxfItem context)
        {
            double x = 0.0;
            double y = 0.0;
            string marker = null;
            bool gotX = false;
            bool gotY = false;

            foreach (DxfTypedValue group in context.File.ObjectGroupsOf(context))
            {
                if (group.TypeCode == 100)
                {
                    marker = group.Value.Trim();
                }
                else if (marker == ScaleContextMarker && group.TypeCode == 10 && !gotX)
                {
                    gotX = Numbers.TryRead(group.Value, out x);
                }
                else if (marker == ScaleContextMarker && group.TypeCode == 20 && !gotY)
                {
                    gotY = Numbers.TryRead(group.Value, out y);
                }
            }

            return new GeoPoint3(x, y, 0.0);
        }

        /// <summary>
        /// How an annotative TEXT, attribute, MTEXT or HATCH is drawn at a scale, the presenter's reading of AutoCAD's: the number
        /// its sizes read at the context the library reads it at (<see cref="HasContext"/>'s 1:1, else the default) are multiplied
        /// by to be the sizes at <paramref name="at"/> (the paper size over the scale), or, for a hatch, the number the lines of
        /// its pattern, which the record holds at the default's scale, are multiplied by. 1 for an object not annotative or of
        /// no context of a kind it knows. An object not shown at the scale is drawn at its default context's scale where
        /// <paramref name="allVisible"/> is true (ANNOALLVISIBLE, matching AutoCAD 2021), and not at all where it is false.
        /// </summary>
        internal bool TryFactorAt(DxfAnnotationScale at, bool allVisible, out double factor)
        {
            factor = 1.0;
            string type = null;
            string other = null;
            bool hatch = false;

            switch (_item?.Type)
            {
                case "TEXT":
                case "ATTDEF":
                case "ATTRIB":
                    type = DxfDBText.TextContextType;
                    other = DxfDBText.AttributeContextType;
                    break;
                case "MTEXT":
                    type = DxfMText.ContextType;
                    other = type;
                    break;
                case "HATCH":
                    type = HatchContextType;
                    other = type;
                    hatch = true;
                    break;
                default:
                    return true;
            }

            // An annotative object holds an extension dictionary: one look at the record says it has none.
            if (
                at == null
                || (_item.CopiedContexts == null && _item.File.ExtensionDictionaryOf(_item) == null)
                || Annotative != DxfAnnotativeStates.True
            )
            {
                return true;
            }

            ShownContexts contexts = ContextsOfType(type, other);

            if (contexts == null)
            {
                return true;
            }

            return TryContextsFactorAt(
                contexts,
                hatch ? contexts.DefaultRatio : contexts.ShownRatio,
                at,
                allVisible,
                out factor
            );
        }

        /// <summary>
        /// How an INSERT of an annotative block that holds contexts is drawn at a scale, the presenter's reading of AutoCAD's:
        /// false where it is not shown at the scale and <paramref name="allVisible"/> is false; otherwise true, with
        /// <paramref name="factor"/> the number the factors the library reads it at (<see cref="DxfBlockReference.ScaleFactors"/>,
        /// at 1:1 where present else at the default) are multiplied by to be those at <paramref name="at"/> (or at its default
        /// context's scale where it lacks <paramref name="at"/> and <paramref name="allVisible"/> is true, matching AutoCAD 2021):
        /// 2 for an INSERT at 1:50 drawn at 1:100, and 50 for one of default 1:50 with 1:1 drawn at 1:50 or at unsupported 1:2.
        /// 1 for one that is not annotative or holds no context.
        /// </summary>
        internal bool TryInsertFactorAt(DxfAnnotationScale at, bool allVisible, out double factor)
        {
            factor = 1.0;

            if (
                !(this is DxfBlockReference)
                || at == null
                || (_item.CopiedContexts == null && _item.File.ExtensionDictionaryOf(_item) == null)
                || Annotative != DxfAnnotativeStates.True
            )
            {
                return true;
            }

            ShownContexts contexts = ContextsOfType(DxfBlockReference.ContextType, DxfBlockReference.ContextType);

            if (contexts != null)
            {
                return TryContextsFactorAt(contexts, contexts.ShownRatio, at, allVisible, out factor);
            }

            List<ScaleContext> held = ScaleContexts();

            if (held.Count == 0)
            {
                return true;
            }

            if (!HasContext(at))
            {
                return allVisible;
            }

            ScaleContext first = held.Find(c => c.IsDefault);
            string scale = string.IsNullOrEmpty(first.Scale) ? held[0].Scale : first.Scale;
            DxfFile own = _item.CopiedContexts != null ? _item.File.Origin : _item.File;
            factor = ScaleRatioFactor(ScaleRatioOf(own, scale), at.Scale);
            return true;
        }

        /// <summary>
        /// Computes the display multiplier for an annotative entity with <paramref name="contexts"/> at scale
        /// <paramref name="at"/>: false when <paramref name="at"/> is unsupported and <paramref name="allVisible"/> is false,
        /// else true scaling from <paramref name="fromRatio"/> to <paramref name="at"/> (when supported) or to
        /// <see cref="ShownContexts.DefaultRatio"/> (when unsupported and <paramref name="allVisible"/> is true).
        /// </summary>
        private bool TryContextsFactorAt(
            ShownContexts contexts,
            double fromRatio,
            DxfAnnotationScale at,
            bool allVisible,
            out double factor
        )
        {
            double target = at.Scale;

            if (!HasContext(at))
            {
                if (!allVisible)
                {
                    factor = 1.0;
                    return false;
                }

                target = contexts.DefaultRatio;
            }

            factor = ScaleRatioFactor(fromRatio, target);
            return true;
        }

        private static double ScaleRatioFactor(double fromRatio, double toRatio)
        {
            double factor = fromRatio / toRatio;
            return Guard.IsFinite(factor) && factor > 0.0 ? factor : 1.0;
        }

        /// <summary>
        /// Multiplies the lines of a hatch's pattern, its record's 43, 44, 45, 46 and 49, by a factor, as the presenter draws
        /// an annotative hatch at another scale on a copy.
        /// </summary>
        internal static void ScaleHatchLines(DxfItem hatch, double factor)
        {
            IReadOnlyList<DxfTypedValue> record = hatch.File.GroupsOf(hatch);
            bool lines = false;

            for (int i = 0; i < record.Count; i++)
            {
                int code = record[i].TypeCode;

                if (code == 78)
                {
                    lines = true;
                }
                else if (code == 98 || code == 47 || code >= 1000 || code == 450 || code == 100)
                {
                    if (lines)
                    {
                        break;
                    }
                }
                else if (
                    lines
                    && (code == 43 || code == 44 || code == 45 || code == 46 || code == 49)
                    && Numbers.TryRead(record[i].Value, out double number)
                )
                {
                    hatch.File.SetValueAt(hatch, i, Numbers.Exact(number * factor + 0.0));
                }
            }
        }

        /// <summary>The context of a name under ACDB_ANNOTATIONSCALES of the object's extension dictionary; null where it has none.</summary>
        private DxfItem FindContext(string key)
        {
            foreach (KeyValuePair<string, DxfItem> entry in ContextEntries())
            {
                if (entry.Key == key)
                {
                    return entry.Value;
                }
            }

            return null;
        }

        /// <summary>The units of the paper over those of the drawing of the SCALE a handle names; 1 where it names none.</summary>
        private static double ScaleRatioOf(DxfFile file, string handle) =>
            ScaleOf(file, handle, out _, out double ratio) ? ratio : 1.0;

        /// <summary>The name of a new entry of ACDB_ANNOTATIONSCALES: <c>*A</c> and one more than the highest number of such a name it holds.</summary>
        private static string NextContextKey(DxfDBDictionary scales)
        {
            int top = 0;

            foreach (DxfDBDictionaryEntry entry in scales)
            {
                string key = entry.Key;

                if (
                    key.Length > 2
                    && key.StartsWith("*A", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(key.Substring(2), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                    && n > top
                )
                {
                    top = n;
                }
            }

            return "*A" + NextContextNumber(scales, top).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// The dictionary ACDB_ANNOTATIONSCALES of the record's extension dictionary, the extension dictionary and
        /// AcDbContextDataManager made where it has none, as AutoCAD writes them.
        /// </summary>
        private static DxfDBDictionary EnsureContextDictionary(DxfItem owner)
        {
            DxfFile file = owner.File;
            string handle = file.ExtensionDictionaryOf(owner);
            DxfItem extension;

            if (handle == null)
            {
                extension = DxfTable.MakeExtensionDictionary(file, owner, false);
            }
            else
            {
                extension = file.ObjectItem(handle);
            }

            var root = (DxfDBDictionary)OfObject(extension);
            DxfDBDictionary manager = ChildDictionary(root, ContextManagerName);

            if (manager == null)
            {
                manager = (DxfDBDictionary)OfObject(root.Add(ContextManagerName, "DICTIONARY", OwnedDictionary));
            }

            DxfDBDictionary scales = ChildDictionary(manager, DxfObjectContextManager.AnnotationScales);

            if (scales == null)
            {
                scales = (DxfDBDictionary)OfObject(
                    manager.Add(DxfObjectContextManager.AnnotationScales, "DICTIONARY", OwnedDictionary)
                );
            }

            return scales;
        }

        /// <summary>
        /// Writes a context of the scale made from a context the object holds, not the default, its numbers multiplied as
        /// <see cref="AddContext"/> says. For the attribute of an INSERT <paramref name="insert"/> is the point of the INSERT's
        /// context, which the attribute's moves out from.
        /// </summary>
        private static void AddDerived(
            DxfItem owner,
            DxfItem source,
            DxfAnnotationScale scale,
            double factor,
            GeoPoint3? insert
        )
        {
            DxfDBDictionary scales = EnsureContextDictionary(owner);
            IReadOnlyList<DxfTypedValue> groups = source.File.ObjectGroupsOf(source);
            string type = source.Type;
            RegisterContextClass(owner.File, type, groups);

            scales.Add(NextContextKey(scales), type, b =>
            {
                string marker = null;
                bool flagged = false;
                bool scaled = false;

                foreach (DxfTypedValue group in groups)
                {
                    int code = group.TypeCode;
                    string value = group.Value;

                    if (code == 100)
                    {
                        marker = value.Trim();
                    }
                    else if (code == 290 && marker == ContextDataMarker && !flagged)
                    {
                        flagged = true;
                        value = "0";
                    }
                    else if (code == 340 && marker == ScaleContextMarker && !scaled)
                    {
                        scaled = true;
                        value = scale.Handle;
                    }
                    else if (marker == HatchContextMarker && code == 40)
                    {
                        value = Numbers.Exact(1.0 / scale.Scale);
                    }
                    else if (insert != null && marker == ScaleContextMarker && (code == 10 || code == 20))
                    {
                        // An attribute's point moves out from its INSERT's.
                        double from = code == 10 ? insert.Value.X : insert.Value.Y;

                        if (Numbers.TryRead(value, out double at))
                        {
                            value = Numbers.Exact(from + (at - from) * factor + 0.0);
                        }
                    }
                    else if (ScaledByFactor(type, marker, code) && Numbers.TryRead(value, out double number))
                    {
                        value = Numbers.Exact(number * factor + 0.0);
                    }

                    b.Group(code, value);
                }
            });
        }

        /// <summary>Whether a number of a context is multiplied by the factor between two scales: the sizes of the kinds the library derives.</summary>
        private static bool ScaledByFactor(string type, string marker, int code)
        {
            if (marker == null || marker == ContextDataMarker)
            {
                return false;
            }

            switch (type)
            {
                case DxfMText.ContextType:
                    // 44, 45 and 46 are the columns' width, gutter and heights.
                    return (code >= 40 && code <= 46);
                case HatchContextType:
                    return marker == HatchContextMarker
                        && (code == 43 || code == 44 || code == 45 || code == 46 || code == 49);
                case DxfBlockReference.ContextType:
                    return code == 41 || code == 42 || code == 43;
                default:
                    return false;
            }
        }

        /// <summary>Lists and counts an annotative context class in the file's CLASSES section.</summary>
        private static void RegisterContextClass(DxfFile file, string type, IReadOnlyList<DxfTypedValue> groups = null)
        {
            string cppName = ClassOf(type);

            if (cppName == type && groups != null)
            {
                for (int i = groups.Count - 1; i >= 0; i--)
                {
                    if (groups[i].TypeCode == 100)
                    {
                        cppName = groups[i].Value.Trim();
                        break;
                    }
                }
            }

            file.AddClass(type, cppName, 1153);
            file.CountClass(type);
        }

        /// <summary>The CLASSES entry's C++ name of a context's record type, as AutoCAD 2021 lists it.</summary>
        private static string ClassOf(string type)
        {
            switch (type)
            {
                case DxfDBText.TextContextType:
                    return "AcDbTextObjectContextData";
                case DxfDBText.AttributeContextType:
                    return "AcDbMTextAttributeObjectContextData";
                case DxfMText.ContextType:
                    return "AcDbMTextObjectContextData";
                case "ACDB_LEADEROBJECTCONTEXTDATA_CLASS":
                    return "AcDbLeaderObjectContextData";
                case HatchContextType:
                    return "AcDbHatchScaleContextData";
                case HatchViewContextType:
                    return "AcDbHatchViewContextData";
                case MLeaderContextType:
                    return "AcDbMLeaderObjectContextData";
                case DxfBlockReference.ContextType:
                    return "AcDbBlkRefObjectContextData";
                case "ACDB_ALDIMOBJECTCONTEXTDATA_CLASS":
                    return "AcDbAlignedDimensionObjectContextData";
                case "ACDB_RADIMOBJECTCONTEXTDATA_CLASS":
                    return "AcDbRadialDimensionObjectContextData";
                case "ACDB_DMDIMOBJECTCONTEXTDATA_CLASS":
                    return "AcDbDiametricDimensionObjectContextData";
                case "ACDB_ANGDIMOBJECTCONTEXTDATA_CLASS":
                    return "AcDbAngularDimensionObjectContextData";
                case "ACDB_ORDDIMOBJECTCONTEXTDATA_CLASS":
                    return "AcDbOrdinateDimensionObjectContextData";
                case "ACDB_RADIMLRGOBJECTCONTEXTDATA_CLASS":
                    return "AcDbRadialDimensionLargeObjectContextData";
                default:
                    return type;
            }
        }

        /// <summary>
        /// The first context of an INSERT of an annotative block that holds none: the scale as the default, the point and the
        /// angle of the record and the factors given, as AutoCAD 2021 wrote it.
        /// </summary>
        private protected static void WriteFirstReferenceContext(
            DxfItem insert,
            DxfAnnotationScale scale,
            GeoVector3 factors
        )
        {
            DxfFile file = insert.File;
            DxfDBDictionary scales = EnsureContextDictionary(insert);
            RegisterContextClass(file, DxfBlockReference.ContextType);
            var groups = new List<KeyValuePair<int, string>>
            {
                Pair(50, RecordNumber(insert, 50, 0.0)),
                Pair(10, RecordNumber(insert, 10, 0.0)),
                Pair(20, RecordNumber(insert, 20, 0.0)),
                Pair(30, RecordNumber(insert, 30, 0.0)),
                Pair(41, factors.X),
                Pair(42, factors.Y),
                Pair(43, factors.Z),
            };
            WriteContext(scales, DxfBlockReference.ContextType, scale, true, groups);
        }

        /// <summary>
        /// Gives each attribute of an INSERT that holds contexts a context of the scale, from its default, its point moved out
        /// from the INSERT's point by the factor; one that is shown at the scale already is left.
        /// </summary>
        private protected static void AddToAttributes(
            DxfItem insert,
            DxfAnnotationScale scale,
            double factor,
            GeoPoint3 at
        )
        {
            DxfFile file = insert.File;
            int count = file.RecordCount(insert);

            for (int r = 1; r < count; r++)
            {
                if (file.RecordType(insert, r) != "ATTRIB")
                {
                    continue;
                }

                DxfItem attribute = file.FollowerOf(insert, r);
                List<KeyValuePair<string, DxfItem>> entries = ContextEntries(attribute);
                DxfItem source = null;
                bool shown = false;

                foreach (KeyValuePair<string, DxfItem> entry in entries)
                {
                    IReadOnlyList<DxfTypedValue> groups = entry.Value.File.ObjectGroupsOf(entry.Value);
                    shown |= DxfDatabase.SameHandle(ScaleHandleOf(groups), scale.Handle);

                    if (source == null || IsDefaultContext(groups))
                    {
                        source = entry.Value;
                    }
                }

                if (source != null && !shown)
                {
                    double own = ScaleRatioOf(file, ScaleHandleOf(source.File.ObjectGroupsOf(source)));
                    AddDerived(attribute, source, scale, own / scale.Scale, at);
                }
            }
        }

        /// <summary>Whether a context's groups say it is the default (the 290 of 1 of AcDbObjectContextData).</summary>
        private protected static bool IsDefaultContext(IReadOnlyList<DxfTypedValue> groups)
        {
            string marker = null;

            foreach (DxfTypedValue group in groups)
            {
                if (group.TypeCode == 100)
                {
                    marker = group.Value.Trim();
                }
                else if (group.TypeCode == 290 && marker == ContextDataMarker)
                {
                    return group.Value.Trim() == "1";
                }
            }

            return false;
        }

        /// <summary>The number of a group of an object's record; the fallback where it holds none.</summary>
        private protected static double RecordNumber(DxfItem item, int code, double fallback)
        {
            string text = item.File.ValueOf(item, code);
            return text != null && Numbers.TryRead(text, out double value) && Guard.IsFinite(value) ? value : fallback;
        }
    }
}
