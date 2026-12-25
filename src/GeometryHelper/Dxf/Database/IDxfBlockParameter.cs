namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A parameter of a dynamic block that an action may follow or carry: a <see cref="DxfBlockLinearParameter"/>, a
    /// <see cref="DxfBlockPointParameter"/>, a <see cref="DxfBlockXYParameter"/>, a <see cref="DxfBlockPolarParameter"/>, a
    /// <see cref="DxfBlockRotationParameter"/> or a <see cref="DxfBlockFlipParameter"/>. An action that carries a parameter
    /// takes it along with its entities, as a selection set of AutoCAD's Block Editor that holds it does
    /// (<see cref="DxfBlockTableRecord.AddMoveAction(IDxfBlockParameter, System.Collections.Generic.IEnumerable{DxfEntity}, System.Collections.Generic.IEnumerable{IDxfBlockParameter}, double, double)"/>).
    /// </summary>
    public interface IDxfBlockParameter
    {
        /// <summary>Gets the handle of the parameter's object in the OBJECTS section.</summary>
        string Handle { get; }
    }
}
