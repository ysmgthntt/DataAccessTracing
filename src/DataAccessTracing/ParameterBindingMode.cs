namespace DataAccessTracing
{
    /// <summary>
    /// Specifies how parameters are matched to placeholders for tracing and validation.
    /// </summary>
    public enum ParameterBindingMode
    {
        /// <summary>
        /// Matches parameter names in the command text, ignoring case (ordinal).
        /// </summary>
        /// <remarks>
        /// This matches how most databases and providers resolve parameter names.
        /// Use <see cref="NamedCaseSensitive"/> for those that match names case-sensitively, such as SQLite.
        /// </remarks>
        Named,

        /// <summary>
        /// Matches question mark placeholders to parameters in collection order.
        /// </summary>
        Positional,

        /// <summary>
        /// Matches Oracle-style colon-prefixed placeholders to parameters in collection order.
        /// </summary>
        OraclePositional,

        /// <summary>
        /// Matches parameter names in the command text, case-sensitively (ordinal).
        /// </summary>
        NamedCaseSensitive,
    }
}
