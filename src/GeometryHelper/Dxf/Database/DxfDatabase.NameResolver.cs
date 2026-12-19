using System;

namespace GeometryHelper.Dxf
{
    // A drawing that asks for a record it has not, once, before it refuses a name set on an entity.
    public sealed partial class DxfDatabase
    {
        private bool _resolving;

        /// <summary>
        /// Gets or sets a function the drawing asks, once, when a name set on an entity is one its linetype table, text style
        /// table or dimension style table has no record of, before it refuses the name. It is given the table and the name; it
        /// adds the record of that name to the table where it can and returns true, and the name is looked up again, the entity
        /// refused if it is still not there. Null, the default, refuses at once, as a drawing always has.
        /// </summary>
        /// <remarks>
        /// <para>
        /// It is for a small drawing made from a larger one that does not carry every record of it: a program that read a line
        /// from an application's drawing of 1 000 linetypes holds the line in a drawing of the one linetype it uses, and
        /// <c>line.Linetype = "DASHED"</c> is refused by that small drawing. A function that adds the record of DASHED when
        /// it is asked costs nothing for a line that is never given a linetype, where adding all 1 000 records to every small
        /// drawing costs the library 14 ms.
        /// </para>
        /// <para>
        /// It is asked by the setters that look a name up in the drawing: <see cref="DxfEntity.Linetype"/>,
        /// <see cref="DxfDBText.TextStyleName"/> and <see cref="DxfMText.TextStyleName"/>, and the <c>DimensionStyleName</c> of a
        /// dimension, a leader and a tolerance. A name the drawing has is not asked, and nothing else calls it: not a getter,
        /// <see cref="DxfSymbolTable.Has"/>, a copy or a file written. It is not asked again while it runs, so a record it adds
        /// by setting a name on an entity does not call it again. A name the function does not take (it returns false), or one the
        /// table refuses (it throws <see cref="ArgumentException"/>), is refused as it always was, with the same words.
        /// </para>
        /// </remarks>
        public Func<DxfSymbolTable, string, bool> MissingNameResolver { get; set; }

        /// <summary>Asks <see cref="MissingNameResolver"/> for a record of a name the table has none of; whether it added one to look for.</summary>
        internal bool Resolved(DxfSymbolTable table, string name)
        {
            Func<DxfSymbolTable, string, bool> resolver = MissingNameResolver;

            if (resolver == null || _resolving)
            {
                return false;
            }

            _resolving = true;

            try
            {
                return resolver(table, name);
            }
            catch (ArgumentException)
            {
                return false;
            }
            finally
            {
                _resolving = false;
            }
        }
    }
}
