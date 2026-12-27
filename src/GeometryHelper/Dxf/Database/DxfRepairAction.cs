namespace GeometryHelper.Dxf
{
    /// <summary>
    /// What <see cref="DxfDatabase.Recover(string, out DxfRepairReport)"/> or <see cref="DxfDatabase.Audit(bool)"/> did about one
    /// finding in a <see cref="DxfRepair"/>.
    /// </summary>
    public enum DxfRepairAction
    {
        /// <summary>Reported only, leaving the drawing untouched (for <c>Audit(false)</c> or an error that cannot be fixed in place).</summary>
        Reported,

        /// <summary>Repaired in place or added (a handle, owner, <c>$HANDSEED</c>, count, number, table record or section structure; an INSERT that closes a loop of blocks written as a text).</summary>
        Fixed,

        /// <summary>The entity or object was erased or left out (an entity holding a number that is not finite); counted in <see cref="DxfRepairReport.ErasedCount"/>.</summary>
        Erased,

        /// <summary>A broken or dangling entry was removed from a dictionary, as AutoCAD's AUDIT prints <c>Delete Entry</c>.</summary>
        EntryRemoved,
    }
}
