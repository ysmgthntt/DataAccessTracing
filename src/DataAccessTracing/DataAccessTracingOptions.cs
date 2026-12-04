using System.Diagnostics;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    /// <summary>
    /// Specifies tracing settings for a provider factory or data source.
    /// </summary>
    /// <remarks>
    /// Settings are copied when passed to a tracing object.
    /// A new instance starts with the current values of <see cref="DataAccessTrace.DefaultOptions"/>.
    /// </remarks>
    public sealed class DataAccessTracingOptions
    {
        private readonly bool _isDefault;

        // DefaultOptions のみで使用する。設定時にキーワードを確定させておき、TracingContext 作成ごとのコピーを避ける。
        private SensitiveParameterMasking? _defaultSensitiveParameterMasking;

        /// <summary>
        /// Initializes a new instance with the current values of <see cref="DataAccessTrace.DefaultOptions"/>.
        /// </summary>
        public DataAccessTracingOptions() : this(DataAccessTrace.DefaultOptions)
        {
        }

        internal DataAccessTracingOptions(DataAccessTracingOptions source)
        {
            TraceHandler = source.TraceHandler;
            IsParameterValidationEnabled = source.IsParameterValidationEnabled;
            ParameterBindingMode = source.ParameterBindingMode;
            SensitiveParameterNameKeywords = source.SensitiveParameterNameKeywords;
            IsParameterInfoValueMaskingEnabled = source.IsParameterInfoValueMaskingEnabled;
            StackTraceExcludedNamespacePrefixes = source.StackTraceExcludedNamespacePrefixes;
            StackTraceExcludedNamespacePrefixesSpecified = source.StackTraceExcludedNamespacePrefixesSpecified;
            IsCallerMethodCaptureEnabled = source.IsCallerMethodCaptureEnabled;
        }

        private DataAccessTracingOptions(DataAccessTraceHandler traceHandler)
        {
            TraceHandler = traceHandler;
            IsParameterValidationEnabled = false;
            ParameterBindingMode = ParameterBindingMode.Named;
            SensitiveParameterNameKeywords = Array.AsReadOnly(SensitiveParameterMasking.DefaultKeywords);
            IsParameterInfoValueMaskingEnabled = false;
            StackTraceExcludedNamespacePrefixes = new List<string>() { "System.", "Microsoft." }.AsReadOnly();
            StackTraceExcludedNamespacePrefixesSpecified = false;
            IsCallerMethodCaptureEnabled = true;

            _isDefault = true;
            _defaultSensitiveParameterMasking = new(SensitiveParameterMasking.DefaultKeywords, false);
        }

        internal static DataAccessTracingOptions CreateDefault() => new(new DefaultDataAccessTraceHandler());

        /// <summary>
        /// Gets or sets the trace handler used by the tracing object.
        /// </summary>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public DataAccessTraceHandler TraceHandler
        {
            get;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets whether parameter validation is enabled.
        /// </summary>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public bool IsParameterValidationEnabled
        {
            get;
            set
            {
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the parameter binding mode used for tracing and validation.
        /// </summary>
        /// <remarks>
        /// The mode is copied at construction and does not change the provider's binding behavior.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">The value is not a supported binding mode.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public ParameterBindingMode ParameterBindingMode
        {
            get;
            set
            {
                if (value is not (ParameterBindingMode.Named or ParameterBindingMode.Positional or ParameterBindingMode.OraclePositional))
                    throw new ArgumentOutOfRangeException(nameof(value), "The parameter binding mode is not supported.");
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the keywords that identify parameters whose values are masked.
        /// </summary>
        /// <remarks>
        /// A parameter is masked when its name contains any keyword (ordinal, case-insensitive).
        /// A <see langword="null"/> value disables masking.
        /// For <see cref="DataAccessTrace.DefaultOptions"/>, the value is validated and copied when set.
        /// </remarks>
        /// <exception cref="ArgumentException">A value containing a <see langword="null"/> or empty string is set to <see cref="DataAccessTrace.DefaultOptions"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public IEnumerable<string>? SensitiveParameterNameKeywords
        {
            get;
            set
            {
                if (!_isDefault)
                {
                    field = value;
                    return;
                }

                var keywords = SensitiveParameterMasking.CopyKeywords(value, nameof(value));
                ThrowIfDefaultFrozen();
                field = keywords is null ? null : Array.AsReadOnly(keywords);
                _defaultSensitiveParameterMasking = new(keywords, IsParameterInfoValueMaskingEnabled);
            }
        }

        /// <summary>
        /// Gets or sets whether sensitive values in <see cref="ParameterInfo"/> are also masked.
        /// </summary>
        /// <remarks>
        /// Masking always applies to <see cref="CommandExecutionInfo.GetParameterExpandedCommandText"/>.
        /// When this is <see langword="true"/>, <see cref="CommandExecutionInfo.GetParameters"/> also returns masked values.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public bool IsParameterInfoValueMaskingEnabled
        {
            get;
            set
            {
                ThrowIfDefaultFrozen();
                field = value;
                if (_isDefault)
                    _defaultSensitiveParameterMasking = new(_defaultSensitiveParameterMasking!.Keywords, value);
            }
        }

        internal bool StackTraceExcludedNamespacePrefixesSpecified { get; private set; }

        /// <summary>
        /// Gets or sets the namespace prefixes excluded from caller stack traces.
        /// </summary>
        /// <remarks>
        /// Matching is ordinal and case-sensitive. A null value excludes no prefixes.
        /// Unlike other settings, this value of <see cref="DataAccessTrace.DefaultOptions"/> can be changed at any time
        /// and also affects tracing objects created without options. For it, the value is validated and copied when set.
        /// </remarks>
        /// <exception cref="ArgumentException">A value containing a <see langword="null"/> is set to <see cref="DataAccessTrace.DefaultOptions"/>.</exception>
        public IEnumerable<string>? StackTraceExcludedNamespacePrefixes
        {
            get;
            set
            {
                // DefaultOptions の値はコマンド実行時に毎回列挙されるため、設定時にコピーして呼び出し元での変更の影響を受けないようにする。
                if (_isDefault)
                {
                    var prefixes = CopyNamespacePrefixes(value, nameof(value));
                    value = prefixes is null ? null : Array.AsReadOnly(prefixes);
                }
                field = value;
                StackTraceExcludedNamespacePrefixesSpecified = true;
            }
        }

        internal static string[]? CopyNamespacePrefixes(IEnumerable<string>? prefixes, string paramName)
        {
            if (prefixes is null)
                return null;
            var copied = prefixes.ToArray();
            if (Array.Exists(copied, prefix => prefix is null))
                throw new ArgumentException("Namespace prefixes must not contain null.", paramName);
            return copied;
        }

        /// <summary>
        /// Gets or sets whether the caller and creation methods are captured from the stack trace.
        /// </summary>
        /// <remarks>
        /// The default is <see langword="true"/>. Capturing builds a stack trace for each object creation and command execution.
        /// When this is <see langword="false"/>, the caller method of command and batch executions
        /// and <see cref="DbObjectInfo.CreationMethod"/> are <see langword="null"/>.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public bool IsCallerMethodCaptureEnabled
        {
            get;
            set
            {
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        // DefaultOptions でのみ使用する。
        internal SensitiveParameterMasking SensitiveParameterMasking
        {
            get
            {
                Debug.Assert(_isDefault);
                return _defaultSensitiveParameterMasking!;
            }
        }

        internal SensitiveParameterMasking GetSensitiveParameterMasking(string paramName)
            => _isDefault
            ? SensitiveParameterMasking
            : new(SensitiveParameterMasking.CopyKeywords(SensitiveParameterNameKeywords, paramName), IsParameterInfoValueMaskingEnabled);

        private void ThrowIfDefaultFrozen([CallerMemberName] string propertyName = "")
        {
            if (_isDefault)
                DataAccessTrace.ThrowIfReplaced($"{nameof(DataAccessTrace.DefaultOptions)}.{propertyName}");
        }
    }
}
