namespace GeometryHelper.Dxf
{
    /// <summary>
    /// What was wrong with a drawing, as <see cref="DxfDatabase.Recover(string, out DxfRepairReport)"/> and
    /// <see cref="DxfDatabase.Audit(bool)"/> name it in a <see cref="DxfRepair"/>, in the order a file is read: first the bytes and
    /// lines, then the sections, the records, the handles and the tables.
    /// </summary>
    public enum DxfRepairKind
    {
        /// <summary>Lines ended by a carriage return alone, as an old Macintosh writes them: read as lines, written with line feeds.</summary>
        LineEnds,

        /// <summary>
        /// Text in the wrong code page: a file of R2007 or later whose bytes are not UTF-8, read in the page its header names
        /// and written as UTF-8; or a header naming a page a DXF cannot be in, named ANSI_1252 instead.
        /// </summary>
        Encoding,

        /// <summary>A line where a group code should stand that is not a whole number from 0 to 1071: left out, the next line read as a code.</summary>
        BadGroupCode,

        /// <summary>A group code on the last line of the file with no value after it: left out.</summary>
        MissingValue,

        /// <summary>A file cut short, with no EOF: the section it ends in closed and the EOF written.</summary>
        Truncated,

        /// <summary>
        /// A section not closed before the next opens, an ENDSEC that closes nothing, a section with no name, or records outside
        /// every section: closed, left out, named from what it holds, or moved into ENTITIES where they are entities.
        /// </summary>
        SectionStructure,

        /// <summary>Sections out of AutoCAD's order (HEADER, CLASSES, TABLES, BLOCKS, ENTITIES, OBJECTS): put in that order.</summary>
        SectionOrder,

        /// <summary>
        /// A section missing: ENTITIES added empty; a HEADER naming R2000 added to a file whose records are of R13 or later; TABLES,
        /// BLOCKS or OBJECTS of such a file reported, not made.
        /// </summary>
        MissingSection,

        /// <summary>A BLOCK with no ENDBLK before the next BLOCK or the end of the section: its ENDBLK written.</summary>
        MissingEndBlk,

        /// <summary>A POLYLINE, or an INSERT with attributes, with no SEQEND after its vertices or attributes: its SEQEND written.</summary>
        MissingSeqEnd,

        /// <summary>A group of a number whose value is no number: the number it begins with, or nought.</summary>
        BadNumber,

        /// <summary>A number that is not finite (NaN, an infinity): the entity left out, nought elsewhere.</summary>
        NonFiniteNumber,

        /// <summary>A LWPOLYLINE whose count of vertices (group 90) is not the number of its vertices: set to that number.</summary>
        WrongVertexCount,

        /// <summary>A HATCH whose count of boundary paths (group 91) is not the number of its paths: set to that number.</summary>
        WrongLoopCount,

        /// <summary>A record of a file of R13 or later with no handle, or one that is not hexadecimal: given a new one.</summary>
        MissingHandle,

        /// <summary>A handle two records have: the later given a new one, the records it owns pointed at it.</summary>
        DuplicateHandle,

        /// <summary>A <c>$HANDSEED</c> not above every handle, or missing: set above them.</summary>
        HandseedTooLow,

        /// <summary>An owner (group 330) that names no record: the entity's block, the vertex's polyline or the entry's table named instead.</summary>
        BadOwner,

        /// <summary>A layer an entity is on that the layer table does not list: added with the defaults.</summary>
        MissingLayer,

        /// <summary>A linetype an entity names that the linetype table does not list: added, drawn solid.</summary>
        MissingLinetype,

        /// <summary>A text style a text names that the style table does not list: added with the defaults.</summary>
        MissingTextStyle,

        /// <summary>A dimension style a dimension, a leader or a tolerance names that the table does not list: added with the defaults.</summary>
        MissingDimStyle,

        /// <summary>An INSERT of a block the drawing does not define: kept, drawing nothing.</summary>
        MissingBlock,

        /// <summary>An entity of a type neither AutoCAD's own nor named in the CLASSES section: kept as it is.</summary>
        UnknownEntity,

        /// <summary>
        /// An entry of a DICTIONARY (or ACDBDICTIONARYWDFLT) that is broken: a name with no pointer after it, a pointer with no
        /// name before it, a pointer that is not a handle (not hexadecimal, or nought), or a pointer to a handle that no live
        /// record holds (<c>ePermanentlyErased</c> in AutoCAD): left out. Handles of unread object types left out when opening a
        /// DWG via <see cref="Dwg.DwgReader"/> are treated as live so their dictionary entries are kept.
        /// </summary>
        BrokenDictionaryEntry,

        /// <summary>
        /// What was left after the repairs still could not be read: only its entities kept (fixed), or an empty drawing (not
        /// fixed); or nothing of a DXF was found in the file, not one record (not fixed), the drawing empty.
        /// </summary>
        Unreadable,

        /// <summary>
        /// A block that inserts itself, directly or through other blocks (a damaged file can hold one; AutoCAD 2021 opens it and
        /// tells of it in AUDIT as <c>Blocks are self referencing</c>): the INSERT that closes the loop replaced by a text, as
        /// AUDIT deletes the reference. Listed after <see cref="Unreadable"/> so that the values of the kinds before it stay as
        /// they were.
        /// </summary>
        SelfReferencingBlock,

        /// <summary>
        /// A part of a DWG file whose check sum is wrong: read past it, as far as what it holds can be read. The kinds from
        /// here on are found by <see cref="Dwg.DwgReader.Recover(string, out DxfRepairReport)"/>.
        /// </summary>
        WrongCheckSum,

        /// <summary>
        /// The file header, the page map, the section map or the object map of a DWG file lost or broken: found by another
        /// way, from its copy or by a walk over the file.
        /// </summary>
        DamagedMap,

        /// <summary>A part of a DWG file, or an object of it, that could not be read and is not in the drawing.</summary>
        LostData,

        /// <summary>
        /// What the drawing needs and a DWG file lost, made anew: the header variables, a table, model space or paper space,
        /// the named object dictionary.
        /// </summary>
        Rebuilt,

        /// <summary>
        /// A handle of extended data (1005) that names no record: written nought, as AutoCAD's AUDIT sets it null. Found by
        /// <c>Recover</c> alone.
        /// </summary>
        BrokenExtendedDataHandle,

        /// <summary>
        /// An associative HATCH one of whose boundary objects is not there, made not associative as AutoCAD's AUDIT makes it,
        /// or a boundary object that lacks the HATCH among its reactors, given it. Found by <c>Recover</c> alone.
        /// </summary>
        BrokenHatchAssociation,
    }
}
