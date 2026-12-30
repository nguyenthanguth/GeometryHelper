using System;
using System.Collections.Generic;
using System.Globalization;

namespace GeometryHelper.Dxf
{
    /// <summary>How an entity or a drawing names its plot style, as AutoCAD's <c>PlotStyleNameType</c>.</summary>
    public enum DxfPlotStyleNameType
    {
        /// <summary>The plot style of its layer.</summary>
        ByLayer = 0,

        /// <summary>The plot style of the block reference it is drawn through.</summary>
        ByBlock = 1,

        /// <summary>The default of the drawing's plot style names (ACAD_PLOTSTYLENAME), Normal.</summary>
        DictionaryDefault = 2,

        /// <summary>The plot style the object named stands for.</summary>
        ById = 3,
    }

    /// <summary>
    /// A plot style named by its object, as AutoCAD's <c>PlotStyleDescriptor</c>: how it is named, and by
    /// <see cref="DxfPlotStyleNameType.ById"/> the placeholder of the drawing's plot style names, such as
    /// <c>db.PlotStyleNameDictionary.GetAt("Normal")</c>.
    /// </summary>
    public readonly struct DxfPlotStyleDescriptor : IEquatable<DxfPlotStyleDescriptor>
    {
        /// <summary>Initializes a descriptor, as AutoCAD's <c>new PlotStyleDescriptor(id, type)</c>.</summary>
        /// <param name="id">The object of the plot style, read for <see cref="DxfPlotStyleNameType.ById"/> alone; null for none.</param>
        /// <param name="type">How the plot style is named.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the type is none of <see cref="DxfPlotStyleNameType"/>.</exception>
        public DxfPlotStyleDescriptor(DxfDBObject id, DxfPlotStyleNameType type)
        {
            if (!Enum.IsDefined(typeof(DxfPlotStyleNameType), type))
            {
                throw new ArgumentOutOfRangeException(nameof(type), type, "A plot style is named in one of four ways.");
            }

            Id = id;
            Type = type;
        }

        /// <summary>Gets the object of the plot style, as AutoCAD's <c>Id</c>: null unless <see cref="Type"/> is <see cref="DxfPlotStyleNameType.ById"/>, or where the drawing has not the object named.</summary>
        public DxfDBObject Id { get; }

        /// <summary>Gets how the plot style is named, as AutoCAD's <c>Type</c>.</summary>
        public DxfPlotStyleNameType Type { get; }

        /// <summary>Whether two descriptors name a plot style the same way, by the same object.</summary>
        /// <param name="other">The other descriptor.</param>
        /// <returns>True where they are alike.</returns>
        public bool Equals(DxfPlotStyleDescriptor other) => Type == other.Type && ReferenceEquals(Id, other.Id);

        /// <summary>Whether an object is a descriptor that <see cref="Equals(DxfPlotStyleDescriptor)"/> takes for this one.</summary>
        /// <param name="obj">The object.</param>
        /// <returns>True where it is.</returns>
        public override bool Equals(object obj) => obj is DxfPlotStyleDescriptor other && Equals(other);

        /// <summary>A code of the descriptor for a hashed collection.</summary>
        /// <returns>The code.</returns>
        public override int GetHashCode() => ((Id?.GetHashCode() ?? 0) * 397) ^ (int)Type;

        /// <summary>Gives the descriptor as a line for debugging: its type and the handle of its object.</summary>
        /// <returns>The line, such as <c>ById F</c>.</returns>
        public override string ToString() => Id == null ? Type.ToString() : Type + " " + Id.Handle;

        /// <summary>Whether two descriptors are alike.</summary>
        /// <param name="left">One.</param>
        /// <param name="right">The other.</param>
        /// <returns>True where they are.</returns>
        public static bool operator ==(DxfPlotStyleDescriptor left, DxfPlotStyleDescriptor right) => left.Equals(right);

        /// <summary>Whether two descriptors differ.</summary>
        /// <param name="left">One.</param>
        /// <param name="right">The other.</param>
        /// <returns>True where they do.</returns>
        public static bool operator !=(DxfPlotStyleDescriptor left, DxfPlotStyleDescriptor right) =>
            !left.Equals(right);

        // The record of a plot style name a descriptor by its object names in a drawing: a placeholder of that drawing.
        internal static DxfDBObject Held(DxfDBObject id, DxfFile file, string parameter)
        {
            if (id == null)
            {
                return null;
            }

            if (id.Handle == null || id.IsErased || id.Item.File != file || id.Item.Type != "ACDBPLACEHOLDER")
            {
                throw new ArgumentException(
                    "A plot style is named by a placeholder of the drawing's plot style names, as AutoCAD answers eNotThatKindOfClass.",
                    parameter
                );
            }

            return id;
        }
    }

    public abstract partial class DxfEntity
    {
        /// <summary>
        /// Gets or sets the plot style of the entity by its object, as AutoCAD's <c>PlotStyleNameId</c>: by its layer where the
        /// record gives no 380 and no 390, by its block with a 380 of 1, else by the placeholder its 390 points at.
        /// </summary>
        /// <value>
        /// Set, as AutoCAD 2021 sets it: <see cref="DxfPlotStyleNameType.ByLayer"/> takes the groups out,
        /// <see cref="DxfPlotStyleNameType.ByBlock"/> writes 380 1, <see cref="DxfPlotStyleNameType.ById"/> the 390 of the
        /// placeholder, and by layer where none is given; <see cref="DxfPlotStyleNameType.DictionaryDefault"/> writes the 390 of
        /// the dictionary's default, and reads back by that object. The object given is read for ById alone.
        /// </value>
        /// <exception cref="ArgumentException">Thrown when the object given by id is no placeholder of the entity's drawing.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the entity is in no drawing or erased; when the drawing plots
        /// by colour (<see cref="DxfDatabase.PlotStyleMode"/>), as AutoCAD answers ePlotStyleInColorDependentMode; or when the
        /// file is older than R2000 (AC1015), which has no plot styles.</exception>
        public DxfPlotStyleDescriptor PlotStyleNameId
        {
            get
            {
                string handle = Item.File.CommonValue(Item, 390);
                DxfFile file = Item.File;

                if (handle != null)
                {
                    DxfItem held = file.ObjectItem(handle.Trim());
                    return new DxfPlotStyleDescriptor(held == null ? null : OfObject(held), DxfPlotStyleNameType.ById);
                }

                return new DxfPlotStyleDescriptor(
                    null,
                    file.CommonValue(Item, 380)?.Trim() == "1"
                        ? DxfPlotStyleNameType.ByBlock
                        : DxfPlotStyleNameType.ByLayer
                );
            }
            set
            {
                if (!IsResident || IsErased)
                {
                    throw new InvalidOperationException(
                        "The entity is in no drawing, or erased, and takes no plot style."
                    );
                }

                DxfFile file = Item.File;
                file.Requires(1015, "plot styles of entities", "R2000 (AC1015)");
                DxfDatabase database = file.Database;

                if (database == null || database.PlotStyleMode)
                {
                    throw new InvalidOperationException(
                        "The drawing plots by colour, and an entity takes no plot style, as AutoCAD answers ePlotStyleInColorDependentMode."
                    );
                }

                DxfDBObject held = null;

                if (value.Type == DxfPlotStyleNameType.ById)
                {
                    held = DxfPlotStyleDescriptor.Held(value.Id, file, nameof(value));
                }
                else if (value.Type == DxfPlotStyleNameType.DictionaryDefault)
                {
                    held = database.DefaultPlotStyle();
                }

                file.SetPlotStyle(Item, value.Type == DxfPlotStyleNameType.ByBlock ? "1" : null, held?.Handle);
            }
        }
    }

    public sealed partial class DxfDatabase
    {
        /// <summary>
        /// Gets or sets the plot style new entities are given, by its object, as AutoCAD's <c>PlotStyleNameId</c>:
        /// <c>$CEPSNTYPE</c> and, by id, <c>$CEPSNID</c>; by layer where the header gives none.
        /// </summary>
        /// <value>
        /// Set, as AutoCAD 2021 sets it: by id the placeholder is written as <c>$CEPSNID</c>; the other types take no object. A
        /// drawing that plots by colour takes each type too.
        /// </value>
        /// <exception cref="ArgumentException">Thrown when the type is by id and the object is none, or no placeholder of the
        /// drawing, as AutoCAD answers eInvalidInput and eNotThatKindOfClass.</exception>
        /// <exception cref="InvalidOperationException">Thrown when the file is older than R2000 (AC1015), which has no plot styles.</exception>
        public DxfPlotStyleDescriptor PlotStyleNameId
        {
            get
            {
                IReadOnlyList<DxfTypedValue> type = File.HeaderOf("$CEPSNTYPE");
                int kind =
                    type != null
                    && type.Count > 0
                    && int.TryParse(type[0].Value?.Trim(), out int read)
                    && read >= 0
                    && read <= 3
                        ? read
                        : 0;
                DxfDBObject held = null;

                if (kind == (int)DxfPlotStyleNameType.ById)
                {
                    IReadOnlyList<DxfTypedValue> id = File.HeaderOf("$CEPSNID");
                    DxfItem item = id == null || id.Count == 0 ? null : File.ObjectItem(id[0].Value?.Trim());
                    held = item == null ? null : DxfDBObject.OfObject(item);
                }

                return new DxfPlotStyleDescriptor(held, (DxfPlotStyleNameType)kind);
            }
            set
            {
                File.Requires(1015, "plot styles", "R2000 (AC1015)");
                DxfDBObject held = null;

                if (value.Type == DxfPlotStyleNameType.ById)
                {
                    held = DxfPlotStyleDescriptor.Held(value.Id, File, nameof(value))
                        ?? throw new ArgumentException(
                            "A current plot style by id is given its placeholder, as AutoCAD answers eInvalidInput.",
                            nameof(value)
                        );
                }

                if (value == PlotStyleNameId)
                {
                    return;
                }

                File.SetHeader(
                    "$CEPSNTYPE",
                    new[] { new DxfTypedValue(380, ((int)value.Type).ToString(CultureInfo.InvariantCulture)) }
                );

                if (held != null)
                {
                    File.SetHeader("$CEPSNID", new[] { new DxfTypedValue(390, held.Handle) });
                }
            }
        }

        // The default of the plot style names, the dictionary's 340; the entry Normal where it names none.
        internal DxfDBObject DefaultPlotStyle()
        {
            DxfDBDictionary names = PlotStyleNameDictionary;

            if (names == null)
            {
                return null;
            }

            string handle = File.ValueOf(names.Item, 340)?.Trim();
            DxfItem item = handle == null ? null : File.ObjectItem(handle);
            return item != null ? DxfDBObject.OfObject(item)
                : names.Contains("Normal") ? names.GetAt("Normal")
                : null;
        }
    }
}
