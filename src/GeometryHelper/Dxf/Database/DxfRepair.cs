using System.Collections.Generic;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// One thing found wrong with a drawing by <see cref="DxfDatabase.Recover(string, out DxfRepairReport)"/> or
    /// <see cref="DxfDatabase.Audit(bool)"/>: its kind, a sentence saying what and where, the line of the file or the handle of the
    /// record, and whether it was fixed. "Line 7 is not a group code ('1O') and was left out." is a repair of the kind
    /// <see cref="DxfRepairKind.BadGroupCode"/> on line 7, fixed.
    /// </summary>
    public sealed class DxfRepair
    {
        // What the message says without what was done about it; null where the message says only that.
        private readonly string _foundMessage;

        internal DxfRepair(
            DxfRepairKind kind,
            string message,
            int line,
            string handle,
            bool isFixed,
            DxfRepairAction action,
            bool isFixable,
            string objectType = null,
            string entryName = null,
            string targetHandle = null,
            string foundMessage = null,
            IReadOnlyList<string> blockPath = null
        )
        {
            _foundMessage = foundMessage;
            Kind = kind;
            Message = message;
            Line = line;
            Handle = handle;
            IsFixed = isFixed;
            Action = action;
            IsFixable = isFixable;
            ObjectType = objectType;
            EntryName = entryName;
            TargetHandle = targetHandle;
            BlockPath = blockPath;
        }

        /// <summary>Gets what was wrong.</summary>
        public DxfRepairKind Kind { get; }

        /// <summary>Gets a sentence saying what was wrong, where, and what was done about it.</summary>
        public string Message { get; }

        /// <summary>Gets the line of the file it was found on, counted from 1; 0 where it is said by handle or of the whole file.</summary>
        public int Line { get; }

        /// <summary>Gets the handle of the record it was found in; null where it is said by line or the record has none.</summary>
        public string Handle { get; }

        /// <summary>Gets whether it was fixed: false for what is only reported, as an INSERT of a block the drawing does not define, and for everything <see cref="DxfDatabase.Audit(bool)"/> finds without fixing.</summary>
        public bool IsFixed { get; }

        /// <summary>Gets what was done about the finding: reported only, fixed in place, entity erased, or dictionary entry removed.</summary>
        public DxfRepairAction Action { get; }

        /// <summary>Gets whether the finding can be fixed by <see cref="DxfDatabase.Audit(bool)"/> with <c>fix: true</c> (or was fixed by <see cref="DxfDatabase.Recover(string, out DxfRepairReport)"/>); false for findings that are only reported, such as an INSERT of an undefined block or an orphan object with no known owner.</summary>
        public bool IsFixable { get; }

        /// <summary>Gets the DXF type name of the record it was found in (such as <c>DICTIONARY</c>, <c>ACDBDICTIONARYWDFLT</c>, <c>LINE</c> or <c>POLYLINE</c>); null for whole-file, header or missing-table findings.</summary>
        public string ObjectType { get; }

        /// <summary>Gets the dictionary entry name for a <see cref="DxfRepairKind.BrokenDictionaryEntry"/> (such as <c>BAD_GRP</c>); null where there is no entry name or for other kinds.</summary>
        public string EntryName { get; }

        /// <summary>Gets the offending or assigned handle text associated with the finding (such as the missing handle <c>FACE</c> or <c>0</c> of a broken dictionary entry, the bad owner handle of <see cref="DxfRepairKind.BadOwner"/>, the new handle given for <see cref="DxfRepairKind.MissingHandle"/> or <see cref="DxfRepairKind.DuplicateHandle"/>, or the low <c>$HANDSEED</c> text); null where none applies.</summary>
        public string TargetHandle { get; }

        /// <summary>
        /// Gets the names of the blocks of a <see cref="DxfRepairKind.SelfReferencingBlock"/>, in the order AUDIT lists them: the block
        /// the walk began with, each block it inserts in turn, and last the block the closing INSERT places, which is one of
        /// those before it. <c>A</c> and <c>B</c> inserting each other, found from <c>A</c>, are <c>A</c>, <c>B</c>, <c>A</c>; the
        /// INSERT that closes the loop stands in the last but one (<see cref="Handle"/>). Null for the other kinds.
        /// </summary>
        public IReadOnlyList<string> BlockPath { get; }

        /// <summary>
        /// Gives the finding as it stands where what was done about it could not be: not fixed, reported only, its message the
        /// finding alone, and no new handle given (the bad owner of a <see cref="DxfRepairKind.BadOwner"/> is the finding, and stays).
        /// </summary>
        internal DxfRepair NotFixed() =>
            new DxfRepair(
                Kind,
                _foundMessage ?? Message,
                Line,
                Handle,
                false,
                DxfRepairAction.Reported,
                IsFixable,
                ObjectType,
                EntryName,
                Kind == DxfRepairKind.BadOwner ? TargetHandle : null,
                null,
                BlockPath
            );

        /// <summary>Gives the message.</summary>
        /// <returns>The message.</returns>
        public override string ToString() => Message;
    }
}
