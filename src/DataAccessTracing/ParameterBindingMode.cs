namespace DataAccessTracing
{
    /// <summary>
    /// Specifies how parameters are matched to placeholders for tracing and validation.
    /// </summary>
    public enum ParameterBindingMode
    {
        /// <summary>
        /// Matches parameter names in the command text.
        /// </summary>
        Named,

        /// <summary>
        /// Matches question mark placeholders to parameters in collection order.
        /// </summary>
        Positional,

        /// <summary>
        /// Matches Oracle-style colon-prefixed placeholders to parameters in collection order.
        /// </summary>
        OraclePositional,
    }
}
