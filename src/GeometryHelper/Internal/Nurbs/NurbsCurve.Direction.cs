using System;

namespace GeometryHelper.Internal.Nurbs
{
    internal sealed partial class NurbsCurve
    {
        /// <summary>
        /// Gets how fast the curve has to be going, in drawing units for the whole of its domain, to count as moving: a
        /// trillionth of its size at the speed an even run over the domain would have.
        /// </summary>
        internal double StillSpeed => 1E-12 * Extent * (Degree / (End - Start));

        /// <summary>
        /// Gets the unit direction the curve runs in at a parameter: its derivative, or where that is nought, as at a
        /// cusp or where the first control points coincide, the first of its higher derivatives that is not (at the end of
        /// the domain, where the curve arrives, that derivative signed for the way in).
        /// </summary>
        /// <param name="t">The parameter, put inside the domain.</param>
        /// <param name="tangent">Dim numbers to write the direction to.</param>
        /// <returns>false when every derivative to the degree vanishes, which only a curve that stands still does.</returns>
        internal bool TryTangent(double t, double[] tangent)
        {
            double[][] derivatives = Derivatives(t, Degree);
            double rate = Degree / (End - Start);
            double still = 1E-12 * Extent;

            // At the end only the way in is there: a curve that comes to rest there arrives along minus its second derivative,
            // along its third, and so on; the sign of an order is -1 to the power of the order plus one.
            bool atEnd = Clamp(t) >= End;

            for (int order = 1; order <= Degree; order++)
            {
                still *= rate;
                double square = 0.0;

                for (int k = 0; k < Dim; k++)
                {
                    square += derivatives[order][k] * derivatives[order][k];
                }

                double length = Math.Sqrt(square);

                if (length > still)
                {
                    double sign = atEnd && order % 2 == 0 ? -1.0 : 1.0;

                    for (int k = 0; k < Dim; k++)
                    {
                        tangent[k] = sign * derivatives[order][k] / length;
                    }

                    return true;
                }
            }

            return false;
        }
    }
}
