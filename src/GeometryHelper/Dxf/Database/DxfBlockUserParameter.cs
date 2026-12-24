namespace GeometryHelper.Dxf
{
    /// <summary>
    /// What a user parameter of a block holds, the types of AutoCAD's parameters manager, each of the number it is kept as
    /// (170 of its BLOCKUSERPARAMETER).
    /// </summary>
    public enum DxfUserParameterType
    {
        /// <summary>A length: an INSERT shows it scaled as it is, 1.5 as 3 on an INSERT of scale 2.</summary>
        Distance = 0,

        /// <summary>An area: an INSERT of scale 2 shows 1.5 as 6.</summary>
        Area = 1,

        /// <summary>A volume: an INSERT of scale 2 shows 1.5 as 12.</summary>
        Volume = 2,

        /// <summary>A number of no unit.</summary>
        Real = 3,

        /// <summary>An angle: kept in degrees, as <see cref="DxfBlockUserParameter.Value"/> gives it; an INSERT's property is in radians.</summary>
        Angle = 4,

        /// <summary>A text.</summary>
        Text = 5,
    }

    /// <summary>
    /// A user parameter of a block, one of <see cref="DxfBlockTableRecord.UserParameters"/>: a variable of the block's
    /// parameters manager, of a name and a value or an expression of other variables, shown on every INSERT of the block as the
    /// dynamic property of its name.
    /// </summary>
    /// <remarks>What it holds is read once: changing the block afterwards does not change it.</remarks>
    public sealed class DxfBlockUserParameter
    {
        internal DxfBlockUserParameter(
            DxfBlockTableRecord block,
            string handle,
            string name,
            string description,
            DxfUserParameterType type,
            string expression,
            object value,
            int node,
            string nodeHandle
        )
        {
            Node = node;
            NodeHandle = nodeHandle;
            Block = block;
            Handle = handle;
            Name = name;
            Description = description;
            Type = type;
            Expression = expression;
            Value = value;
        }

        /// <summary>The id of the parameter's node of the evaluation graph; nought where the variable has none.</summary>
        internal int Node { get; }

        /// <summary>The handle of the parameter's node; null where the variable has none.</summary>
        internal string NodeHandle { get; }

        /// <summary>The block the parameter is of.</summary>
        internal DxfBlockTableRecord Block { get; }

        /// <summary>Gets the handle of the parameter's variable, its ACDBASSOCVARIABLE.</summary>
        public string Handle { get; }

        /// <summary>Gets the name of the parameter and of the property it gives each INSERT.</summary>
        public string Name { get; }

        /// <summary>Gets the description of the property; empty where none was given.</summary>
        public string Description { get; }

        /// <summary>Gets what the parameter holds.</summary>
        public DxfUserParameterType Type { get; }

        /// <summary>Gets the expression the value is worked out from, as <c>Width*0.5</c>; empty where the value stands alone.</summary>
        public string Expression { get; }

        /// <summary>
        /// Gets the value now, as the block keeps it: a <see cref="double"/> in the block's units, an angle in degrees, or a
        /// <see cref="string"/> of a text.
        /// </summary>
        public object Value { get; }
    }
}
