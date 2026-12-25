using System;
using System.Collections.Generic;
using System.Globalization;
using GeometryHelper.Export;

namespace GeometryHelper.Dxf
{
    /// <summary>
    /// A column of the block properties table of a dynamic block, AutoCAD's column of its Block Properties Table: the
    /// property of a parameter of the block that a row sets, the distance of a linear parameter, the distance along x or
    /// along y of an XY parameter, the x or the y of a point parameter, the distance or the angle of a polar parameter, the
    /// angle of a rotation parameter or the
    /// state of the visibility parameter; or an attribute definition of the block, whose attribute a row fills in. See
    /// <see cref="DxfBlockTableRecord.AddBlockPropertiesTable"/>.
    /// </summary>
    /// <remarks>
    /// <c>DxfBlockPropertiesTableColumn.Distance(width)</c> is the column of the Width of a plate: a row of the value 200 sets
    /// Width to 200. <c>DxfBlockPropertiesTableColumn.Attribute(mark)</c> is the column of the attribute MARK: a row of the
    /// text P200 gives the INSERT's attribute MARK the value P200.
    /// </remarks>
    public sealed class DxfBlockPropertiesTableColumn
    {
        private DxfBlockPropertiesTableColumn(
            DxfBlockTableRecord block,
            int node,
            string handle,
            string name,
            string connection,
            DxfBlockParameterValueSet valueSet,
            bool isAngle,
            DxfAttributeDefinition attribute,
            IReadOnlyList<string> states = null
        )
        {
            States = states;
            Block = block;
            Node = node;
            Handle = handle;
            Name = name;
            Connection = connection;
            ValueSet = valueSet;
            IsAngle = isAngle;
            Definition = attribute;
        }

        /// <summary>The block the column's parameter or attribute definition is of.</summary>
        internal DxfBlockTableRecord Block { get; }

        /// <summary>The id of the node of the column's parameter (its 90); nought for an attribute definition.</summary>
        internal int Node { get; }

        /// <summary>Gets the handle of the column's parameter or attribute definition, as the drawing names it.</summary>
        public string Handle { get; }

        /// <summary>Gets the name of the property the column sets, as Width, or the tag of its attribute definition.</summary>
        public string Name { get; }

        /// <summary>The parameter's connection the column sets (its 301): UpdatedDistance, UpdatedDistanceX, UpdatedDistanceY or UpdatedAngle; empty for an attribute definition.</summary>
        internal string Connection { get; }

        /// <summary>
        /// The place of the column's property among its parameter's two (its first 170): 1 for the distance or the y along y
        /// and for a polar parameter's angle, 0 otherwise. AutoCAD 2021 takes the property by this, not by the connection.
        /// </summary>
        internal int Part { get; private set; }

        /// <summary>Whether the column's parameter is a polar parameter, whose distance of nought AutoCAD 2021 did not apply.</summary>
        internal bool IsPolar { get; private set; }

        /// <summary>The values a distance or an angle may take; null for an attribute, or a distance or an angle of any value.</summary>
        internal DxfBlockParameterValueSet ValueSet { get; }

        /// <summary>Whether the column gives an angle, in radians, rather than a distance.</summary>
        internal bool IsAngle { get; }

        /// <summary>The attribute definition of the column, whose cells are texts; null for a parameter's column, of numbers.</summary>
        internal DxfAttributeDefinition Definition { get; }

        /// <summary>The names of the states of the visibility parameter of the column, whose cells name one; null for another column.</summary>
        internal IReadOnlyList<string> States { get; }

        /// <summary>Gets what the column sets.</summary>
        public DxfBlockPropertiesTableColumnKind Kind
        {
            get
            {
                switch (Connection)
                {
                    case "":
                        return DxfBlockPropertiesTableColumnKind.Attribute;
                    case "VisibilityState":
                        return DxfBlockPropertiesTableColumnKind.Visibility;
                    case "UserVariable":
                        return DxfBlockPropertiesTableColumnKind.UserParameter;
                    case "UpdatedAngle":
                        return DxfBlockPropertiesTableColumnKind.Angle;
                    case "UpdatedDistanceX":
                    case "UpdatedX":
                        return DxfBlockPropertiesTableColumnKind.X;
                    case "UpdatedDistanceY":
                    case "UpdatedY":
                        return DxfBlockPropertiesTableColumnKind.Y;
                    case "UpdatedDistance":
                        return IsConstraint
                            ? DxfBlockPropertiesTableColumnKind.Other
                            : DxfBlockPropertiesTableColumnKind.Distance;
                    default:
                        return DxfBlockPropertiesTableColumnKind.Other;
                }
            }
        }

        /// <summary>
        /// Gets the value of the column where no row matches, as the text Custom of a user parameter of AutoCAD's Parking
        /// sample: a <see cref="double"/>, a <see cref="string"/>, or null for none.
        /// </summary>
        public object UnmatchedValue { get; private set; }

        /// <summary>Gives the column a value of where no row matches.</summary>
        /// <param name="value">A finite <see cref="double"/> for a column of numbers, a <see cref="string"/> of one line for one
        /// of texts, or null for none.</param>
        /// <returns>A column as this one but of the value; this one is left as it is.</returns>
        /// <exception cref="ArgumentException">Thrown when the value is neither null, a finite <see cref="double"/> nor a
        /// <see cref="string"/> of one line.</exception>
        public DxfBlockPropertiesTableColumn WithUnmatchedValue(object value)
        {
            if (!DxfBlockPropertiesTableRow.IsCell(value))
            {
                throw new ArgumentException(
                    "A value of no match is a finite double or a string of one line.",
                    nameof(value)
                );
            }

            var column = (DxfBlockPropertiesTableColumn)MemberwiseClone();
            column.UnmatchedValue = value;
            return column;
        }

        /// <summary>A column as a table holds it, read from a drawing.</summary>
        internal static DxfBlockPropertiesTableColumn Read(
            DxfBlockTableRecord block,
            int node,
            string handle,
            string name,
            string connection,
            DxfBlockParameterValueSet valueSet,
            DxfAttributeDefinition attribute,
            IReadOnlyList<string> states,
            object unmatched,
            bool isText,
            bool isConstraint,
            bool isPolar,
            bool isUserAngle = false
        ) =>
            new DxfBlockPropertiesTableColumn(
                block,
                node,
                handle,
                name,
                connection,
                valueSet,
                connection == "UpdatedAngle" || isUserAngle,
                attribute,
                states
            )
            {
                Part =
                    connection == "UpdatedDistanceY"
                    || connection == "UpdatedY"
                    || (connection == "UpdatedAngle" && isPolar)
                        ? 1
                        : 0,
                IsPolar = isPolar,
                UnmatchedValue = unmatched,
                IsText = isText,
                IsConstraint = isConstraint,
            };

        /// <summary>Whether the cells of a user parameter's column are texts, rather than reals.</summary>
        internal bool IsText { get; private set; }

        /// <summary>Whether the column's parameter is a constraint parameter.</summary>
        internal bool IsConstraint { get; private set; }

        /// <summary>
        /// Makes the column of the distance of a constraint parameter, its connection UpdatedDistance as AutoCAD writes it: each
        /// row gives the distance, above the point tolerance and of the parameter's value set where it has one. Its
        /// <see cref="Kind"/> reads <see cref="DxfBlockPropertiesTableColumnKind.Other"/>. The column of an angular one gives its
        /// angle in radians, its connection UpdatedAngle and its kind <see cref="DxfBlockPropertiesTableColumnKind.Angle"/>.
        /// </summary>
        /// <param name="parameter">One of <see cref="DxfBlockTableRecord.ConstraintParameters"/>.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        public static DxfBlockPropertiesTableColumn Distance(DxfBlockConstraintParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.Handle,
                parameter.Name,
                parameter.Type == DxfConstraintParameterType.Angular ? "UpdatedAngle" : "UpdatedDistance",
                parameter.ValueSet,
                parameter.Type == DxfConstraintParameterType.Angular,
                null
            )
            {
                IsConstraint = true,
            };
        }

        /// <summary>
        /// Makes the column of a user parameter, its connection UserVariable as AutoCAD writes it: each row gives a number in the
        /// block's units, or a text; of an angle, the angle in radians, as AutoCAD 2021 sets 90 degrees by a cell of 1.5708.
        /// </summary>
        /// <param name="parameter">One of <see cref="DxfBlockTableRecord.UserParameters"/>.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the parameter is worked out from an expression or has
        /// no node in the block's evaluation graph.</exception>
        public static DxfBlockPropertiesTableColumn UserParameter(DxfBlockUserParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            Guard.Argument(
                parameter.NodeHandle != null,
                nameof(parameter),
                "A column is of a user parameter of the block's graph."
            );
            Guard.Argument(
                parameter.Expression.Length == 0 || Numbers.TryRead(parameter.Expression, out _),
                nameof(parameter),
                "A row does not set a parameter that an expression works out."
            );

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.NodeHandle,
                parameter.Name,
                "UserVariable",
                null,
                parameter.Type == DxfUserParameterType.Angle,
                null
            )
            {
                IsText = parameter.Type == DxfUserParameterType.Text,
            };
        }

        /// <summary>
        /// Makes the column of the distance of a linear parameter, its connection UpdatedDistance as AutoCAD writes it: each row
        /// gives the distance, of nought or more and of the parameter's value set where it has one.
        /// </summary>
        /// <param name="parameter">The linear parameter.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        public static DxfBlockPropertiesTableColumn Distance(DxfBlockLinearParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.Handle,
                parameter.Name,
                "UpdatedDistance",
                parameter.ValueSet,
                false,
                null
            );
        }

        /// <summary>
        /// Makes the column of the distance along x of an XY parameter, its connection UpdatedDistanceX as AutoCAD's Parking
        /// sample writes it: each row gives the distance, of nought or more and of the parameter's set along x where
        /// it has one.
        /// </summary>
        /// <param name="parameter">The XY parameter.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        public static DxfBlockPropertiesTableColumn X(DxfBlockXYParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.Handle,
                parameter.XName,
                "UpdatedDistanceX",
                parameter.XValueSet,
                false,
                null
            );
        }

        /// <summary>
        /// Makes the column of the distance along y of an XY parameter, its connection UpdatedDistanceY: each row gives the
        /// distance, of nought or more and of the parameter's set along y where it has one.
        /// </summary>
        /// <param name="parameter">The XY parameter.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        public static DxfBlockPropertiesTableColumn Y(DxfBlockXYParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.Handle,
                parameter.YName,
                "UpdatedDistanceY",
                parameter.YValueSet,
                false,
                null
            )
            {
                Part = 1,
            };
        }

        /// <summary>
        /// Makes the column of the x of a point parameter, its connection UpdatedX as a lookup table's: each row gives the
        /// x, of any sign, as the property X of an INSERT reads it.
        /// </summary>
        /// <param name="parameter">The point parameter.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        public static DxfBlockPropertiesTableColumn X(DxfBlockPointParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.Handle,
                parameter.Name + " X",
                "UpdatedX",
                null,
                false,
                null
            );
        }

        /// <summary>
        /// Makes the column of the y of a point parameter, its connection UpdatedY as a lookup table's: each row gives the
        /// y, of any sign, as the property Y of an INSERT reads it.
        /// </summary>
        /// <param name="parameter">The point parameter.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        public static DxfBlockPropertiesTableColumn Y(DxfBlockPointParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.Handle,
                parameter.Name + " Y",
                "UpdatedY",
                null,
                false,
                null
            )
            {
                Part = 1,
            };
        }

        /// <summary>
        /// Makes the column of the distance of a polar parameter, its connection UpdatedDistance as a linear parameter's: each
        /// row gives the distance, above the point tolerance (AutoCAD 2021 did not apply a polar parameter's nought) and of the
        /// parameter's distance set where it has one.
        /// </summary>
        /// <param name="parameter">The polar parameter.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        public static DxfBlockPropertiesTableColumn Distance(DxfBlockPolarParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.Handle,
                parameter.DistanceName,
                "UpdatedDistance",
                parameter.DistanceValueSet,
                false,
                null
            )
            {
                IsPolar = true,
            };
        }

        /// <summary>
        /// Makes the column of the angle of a polar parameter, its connection UpdatedAngle: each row gives the angle in radians,
        /// of the parameter's angle set where it has one.
        /// </summary>
        /// <param name="parameter">The polar parameter.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        public static DxfBlockPropertiesTableColumn Angle(DxfBlockPolarParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.Handle,
                parameter.AngleName,
                "UpdatedAngle",
                parameter.AngleValueSet,
                true,
                null
            )
            {
                IsPolar = true,
                Part = 1,
            };
        }

        /// <summary>
        /// Makes the column of the angle of a rotation parameter, its connection UpdatedAngle: each row gives the angle in
        /// radians from the parameter's base angle, of its value set where it has one.
        /// </summary>
        /// <param name="parameter">The rotation parameter.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the parameter is null.</exception>
        public static DxfBlockPropertiesTableColumn Angle(DxfBlockRotationParameter parameter)
        {
            if (parameter == null)
            {
                throw new ArgumentNullException(nameof(parameter));
            }

            return new DxfBlockPropertiesTableColumn(
                parameter.Block,
                parameter.Node,
                parameter.Handle,
                parameter.Name,
                "UpdatedAngle",
                parameter.ValueSet,
                true,
                null
            );
        }

        /// <summary>
        /// Makes the column of the visibility state of a block, its connection VisibilityState as AutoCAD 2021 wrote the column
        /// its <c>AddItem</c> gave a visibility parameter (plugin D26b): each row gives the name of one of the states, which the
        /// row shows. A block of the states Open and Closed given the rows (100, "Open") and (200, "Closed") of Width and this
        /// column shows Closed at the row 1.
        /// </summary>
        /// <param name="block">The dynamic block, given its visibility parameter by
        /// <see cref="DxfBlockTableRecord.AddVisibilityParameter"/>.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the block is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the block has no visibility parameter.</exception>
        public static DxfBlockPropertiesTableColumn Visibility(DxfBlockTableRecord block)
        {
            if (block == null)
            {
                throw new ArgumentNullException(nameof(block));
            }

            DxfItem node = block.IsResident ? DxfDynamicBlockWriter.NodeOf(block, "BLOCKVISIBILITYPARAMETER") : null;

            if (
                node == null
                || !int.TryParse(
                    DxfDynamicProperties.Text(DxfDynamicProperties.Section(node.Groups, "AcDbEvalExpr"), 90)?.Trim(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int id
                )
            )
            {
                throw new ArgumentException("The block " + block.Name + " has no visibility parameter.", nameof(block));
            }

            List<DxfTypedValue> own = DxfDynamicProperties.Section(node.Groups, "AcDbBlockVisibilityParameter");
            var states = new List<string>();

            foreach (DxfTypedValue state in own)
            {
                if (state.TypeCode == 303)
                {
                    states.Add(DxfReader.Decode(state.Value ?? string.Empty));
                }
            }

            string name = DxfReader.NameOf(DxfDynamicProperties.Text(own, 301) ?? string.Empty);
            return new DxfBlockPropertiesTableColumn(
                block,
                id,
                node.Handle,
                name,
                "VisibilityState",
                null,
                false,
                null,
                states.AsReadOnly()
            );
        }

        /// <summary>
        /// Makes the column of an attribute definition of the block, of no connection as AutoCAD writes it: each row gives the
        /// text the INSERT's attribute of its tag is given.
        /// </summary>
        /// <param name="definition">The attribute definition, of the block the table is given to.</param>
        /// <returns>The column.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the attribute definition is null.</exception>
        public static DxfBlockPropertiesTableColumn Attribute(DxfAttributeDefinition definition)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            return new DxfBlockPropertiesTableColumn(
                null,
                0,
                definition.Handle,
                definition.Tag,
                string.Empty,
                null,
                false,
                definition
            );
        }
    }
}
