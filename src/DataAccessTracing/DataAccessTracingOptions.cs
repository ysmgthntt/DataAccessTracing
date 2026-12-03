using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    /// <summary>
    /// Specifies tracing settings for a provider factory or data source.
    /// </summary>
    /// <remarks>
    /// Settings are copied when passed to a tracing object.
    /// The initial defaults are taken from <see cref="DataAccessTrace"/>.
    /// </remarks>
    public sealed class DataAccessTracingOptions
    {
        /// <summary>
        /// Gets or sets the trace handler used by the tracing object.
        /// </summary>
        /// <remarks>
        /// The initial value is the default handler when these options are created.
        /// The default can be set using <see cref="DataAccessTrace.SetDefaultTraceHandler"/>.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        public DataAccessTraceHandler TraceHandler
        {
            get;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                field = value;
            }
        } = DataAccessTrace.DefaultTraceHandler;

        /// <summary>
        /// Gets or sets whether parameter validation is enabled.
        /// </summary>
        public bool IsParameterValidationEnabled { get; set; } = DataAccessTrace.IsParameterValidationEnabledDefault;

        /// <summary>
        /// Gets or sets the parameter binding mode used for tracing and validation.
        /// </summary>
        /// <remarks>
        /// The default is <see cref="ParameterBindingMode.Named"/>. The mode is copied at construction
        /// and does not change the provider's binding behavior.
        /// </remarks>
        public ParameterBindingMode ParameterBindingMode { get; set; } = ParameterBindingMode.Named;

        /// <summary>
        /// Gets or sets the keywords that identify parameters whose values are masked.
        /// </summary>
        /// <remarks>
        /// A parameter is masked when its name contains any keyword (ordinal, case-insensitive).
        /// The initial value comes from <see cref="DataAccessTrace.SensitiveParameterNameKeywords"/>.
        /// A <see langword="null"/> value disables masking.
        /// </remarks>
        public IEnumerable<string>? SensitiveParameterNameKeywords { get; set; } = DataAccessTrace.SensitiveParameterNameKeywords;

        /// <summary>
        /// Gets or sets whether sensitive values in <see cref="ParameterInfo"/> are also masked.
        /// </summary>
        /// <remarks>
        /// Masking always applies to <see cref="CommandExecutionInfo.GetParameterExpandedCommandText"/>.
        /// When this is <see langword="true"/>, <see cref="CommandExecutionInfo.GetParameters"/> also returns masked values.
        /// The initial value comes from <see cref="DataAccessTrace.IsParameterInfoValueMaskingEnabledDefault"/>.
        /// </remarks>
        public bool IsParameterInfoValueMaskingEnabled { get; set; } = DataAccessTrace.IsParameterInfoValueMaskingEnabledDefault;

        internal bool StackTraceExcludedNamespacePrefixesSpecified { get; private set; } = DataAccessTrace.ExcludedPrefixesChanged;

        /// <summary>
        /// Gets or sets the namespace prefixes excluded from caller stack traces.
        /// </summary>
        /// <remarks>
        /// The initial value comes from <see cref="DataAccessTrace.StackTraceExcludedNamespacePrefixes"/>.
        /// Matching is ordinal and case-sensitive. A null value excludes no prefixes.
        /// </remarks>
        public IEnumerable<string>? StackTraceExcludedNamespacePrefixes
        {
            get;
            set
            {
                field = value;
                StackTraceExcludedNamespacePrefixesSpecified = true;
            }
        } = DataAccessTrace.StackTraceExcludedNamespacePrefixes;
    }
}
