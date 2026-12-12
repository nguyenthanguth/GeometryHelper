namespace GeometryHelper.IfcConvert.Core
{
    /// <summary>
    /// One report of how far the reading of an IFC file has got, handed to an <c>IProgress&lt;IfcConvertProgress&gt;</c>.
    /// </summary>
    /// <remarks>
    /// A file is read in two phases, one after the other: <see cref="IfcConvertPhase.Opening"/>, in percent of the file,
    /// then <see cref="IfcConvertPhase.Converting"/>, in products. The opening reports each new whole percent, 101 times
    /// at most, from 0 to 100 (the 29 MB steel_BF.ifc reported 101 times, the 114 MB B5F_steel_BF.ifc 100). The
    /// conversion reports each time another hundredth of the products is done: from 200 products up that is 100 to 150
    /// reports (the 21,754 products of steel_BF.ifc reported 101 times), and a model of fewer than 200 products reports
    /// after each product. The last report of a phase has <see cref="Completed"/> equal to <see cref="Total"/>. On a
    /// file converted on every core at once the reports of the conversion come from several threads, one at a time and
    /// with <see cref="Completed"/> only growing. Wrap the receiving side in <c>Progress&lt;T&gt;</c>, which posts to
    /// the thread it was made on, to update a window.
    /// </remarks>
    public sealed class IfcConvertProgress
    {
        /// <summary>
        /// Gets the part of the read this report belongs to.
        /// </summary>
        public IfcConvertPhase Phase { get; }

        /// <summary>
        /// Gets the full path of the IFC file being read.
        /// </summary>
        public string FilePath { get; }

        /// <summary>
        /// Gets how much of the phase is done: a percentage (0 to 100) while <see cref="Phase"/> is
        /// <see cref="IfcConvertPhase.Opening"/>, a number of products while it is <see cref="IfcConvertPhase.Converting"/>.
        /// </summary>
        public int Completed { get; }

        /// <summary>
        /// Gets how much there is in the phase: 100 while opening, the number of products to convert while converting.
        /// </summary>
        public int Total { get; }

        /// <summary>
        /// Gets <see cref="Completed"/> as a fraction of <see cref="Total"/>, from 0 to 1: 0.5 for 10 500 of 21 000
        /// products. 1 when there is nothing to do.
        /// </summary>
        public double Fraction => Total > 0 ? (double)Completed / Total : 1.0;

        /// <summary>
        /// Initializes a new instance of <see cref="IfcConvertProgress"/>.
        /// </summary>
        /// <param name="phase">The part of the read.</param>
        /// <param name="filePath">The full path of the IFC file.</param>
        /// <param name="completed">How much of the phase is done.</param>
        /// <param name="total">How much there is in the phase.</param>
        public IfcConvertProgress(IfcConvertPhase phase, string filePath, int completed, int total)
        {
            Phase = phase;
            FilePath = filePath ?? string.Empty;
            Completed = completed;
            Total = total;
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return $"{Phase} {Completed}/{Total} ({FilePath})";
        }
    }
}
