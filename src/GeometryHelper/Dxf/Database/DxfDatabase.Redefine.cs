using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryHelper.Dxf
{
    // A dynamic block of a drawing given the definition of another drawing's, its record and handle kept.
    public sealed partial class DxfBlockTableRecord
    {
        /// <summary>
        /// Gives this dynamic block the definition of a dynamic block of another drawing, as AutoCAD's
        /// <c>WblockCloneObjects</c> with Replace takes one over: its entities, their constraints, parameters and grips, its
        /// base point, units and description, its record and handle kept, so that its INSERTs stay its own and are set by the
        /// new definition. A rectangle 100 by 50 with Width and Height on it, given the definition of one 200 by 50, shows 200
        /// by 50 and reads Width 200.
        /// </summary>
        /// <param name="source">The dynamic block of another drawing.</param>
        /// <exception cref="ArgumentNullException">Thrown when the block is null.</exception>
        /// <exception cref="ArgumentException">Thrown when it is of this drawing or of none, or either block is not a dynamic one.</exception>
        /// <exception cref="InvalidOperationException">Thrown when this block is in no drawing or erased, its drawing keeps no
        /// dynamic blocks (one before R2010, AC1024), or an INSERT of it holds a state of the old definition in an anonymous
        /// block (<see cref="GetAnonymousBlocks"/>), which the new definition would not draw.</exception>
        public void RedefineDynamicBlock(DxfBlockTableRecord source)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            DxfDatabase database = _file?.Database;
            DxfDatabase other = source._file?.Database;

            if (database == null || IsErased)
            {
                throw new InvalidOperationException("The block " + Name + " is in no drawing, or erased.");
            }

            if (other == null || other == database || source.IsErased)
            {
                throw new ArgumentException("The block is taken from another drawing.", nameof(source));
            }

            if (!IsDynamicBlock || !source.IsDynamicBlock)
            {
                throw new ArgumentException("Both blocks are dynamic blocks.", nameof(source));
            }

            if (!_file.KeepsDynamicBlocks)
            {
                throw new InvalidOperationException(
                    "A drawing before R2010 (AC1024) keeps no dynamic blocks to be given another."
                );
            }

            if (GetAnonymousBlocks().Count > 0)
            {
                throw new InvalidOperationException(
                    "An INSERT of " + Name + " holds a state of the old definition: set it back with ResetBlock first."
                );
            }

            database.Redefine(this, source);
        }
    }

    public sealed partial class DxfDatabase
    {
        /// <summary>The definition of <paramref name="source"/>, of another drawing, put into a dynamic block of this one.</summary>
        internal void Redefine(DxfBlockTableRecord own, DxfBlockTableRecord source)
        {
            DxfDatabase other = source.File.Database;
            List<DxfEntity> entities = source.ToList();

            foreach (DxfEntity entity in own.ToList())
            {
                entity.Erase();
            }

            DxfDBDictionary extension = own.ExtensionDictionary;
            extension.Remove("ACAD_ENHANCEDBLOCK");

            var copied = new DxfFile.InsertCopies { BringsDynamicBlocks = true };
            File.Copies = copied;

            try
            {
                other.CloneObjects(entities, own, false, true, out _, null);
            }
            finally
            {
                File.Copies = null;
            }

            copied.Blocks[source.Name] = new List<string> { own.Name };

            if (!copied.Dynamic.Contains(source.Name, StringComparer.OrdinalIgnoreCase))
            {
                copied.Dynamic.Add(source.Name);
            }

            File.CopyDynamicBlocks(other.File, copied);
            own.Origin = source.Origin;
            own.Units = source.Units;
            own.Explodable = source.Explodable;
            own.Comments = source.Comments;
            own.BlockScaling = source.BlockScaling;
        }
    }
}
