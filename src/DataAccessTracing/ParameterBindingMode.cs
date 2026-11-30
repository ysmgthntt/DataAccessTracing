namespace DataAccessTracing
{
    /// <summary>
    /// Specifies how parameters are matched to placeholders for tracing and validation.
    /// </summary>
    internal enum ParameterBindingMode
    {
        /// <summary>
        /// Matches parameter names in the command text.
        /// </summary>
        Named,

        /// <summary>
        /// Matches question mark placeholders to parameters in collection order.
        /// </summary>
        PositionalQuestionMark,
        //OraclePositional,
    }
}
