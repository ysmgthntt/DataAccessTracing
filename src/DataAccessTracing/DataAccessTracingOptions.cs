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

        // ---- DefaultOptions のみで使用する ----
        // 設定時に値を検証・コピーして保持し、以降は変更しない (変更時はオブジェクトや配列ごと置き換える)。
        // そのため TracingContext には参照を渡すだけで、作成時点の値を保持できる。

        private SensitiveParameterMasking? _defaultSensitiveParameterMasking;
        private string[]? _defaultNamespacePrefixes;

        // ---- DefaultOptions 以外で使用する ----
        // DefaultOptions からコピーした時点の公開プロパティの値と、DefaultOptions がコピー済みの値を保持する。
        // 公開プロパティが変更されていなければ (参照が同じなら)、TracingContext 作成時のコピーを避けてコピー済みの値を使う。

        private readonly IEnumerable<string>? _inheritedKeywords;
        private readonly SensitiveParameterMasking? _inheritedMasking;

        // DefaultOptions のプレフィックスが初期値の場合は、getter の値と配列 (null) が一致しないため保持しない。
        // 保持するのは DefaultOptions の StackTraceExcludedNamespacePrefixesSpecified が true の場合のみで、
        // そのとき DefaultOptions の _defaultNamespacePrefixes は必ず非 null のため、
        // _inheritedNamespacePrefixArray が非 null であることを、引き継いだプレフィックスがあることの判定に使う。
        private readonly IEnumerable<string>? _inheritedNamespacePrefixes;
        private readonly string[]? _inheritedNamespacePrefixArray;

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
            LongOpenConnectionThreshold = source.LongOpenConnectionThreshold;
            LongRunningTransactionThreshold = source.LongRunningTransactionThreshold;
            OpenConnectionCountThreshold = source.OpenConnectionCountThreshold;

            if (source._isDefault)
            {
                _inheritedKeywords = source.SensitiveParameterNameKeywords;
                _inheritedMasking = source._defaultSensitiveParameterMasking;
                if (source.StackTraceExcludedNamespacePrefixesSpecified)
                {
                    _inheritedNamespacePrefixes = source.StackTraceExcludedNamespacePrefixes;
                    _inheritedNamespacePrefixArray = source._defaultNamespacePrefixes;
                }
            }
        }

        private DataAccessTracingOptions(DataAccessTraceHandler traceHandler)
        {
            // _isDefault を設定する前に代入し、setter での DefaultOptions 用のコピーや凍結チェックを行わない。
            TraceHandler = traceHandler;
            IsParameterValidationEnabled = false;
            ParameterBindingMode = ParameterBindingMode.Named;
            SensitiveParameterNameKeywords = Array.AsReadOnly(SensitiveParameterMasking.DefaultKeywords);
            IsParameterInfoValueMaskingEnabled = false;
            StackTraceExcludedNamespacePrefixes = new List<string>() { "System.", "Microsoft." }.AsReadOnly();
            StackTraceExcludedNamespacePrefixesSpecified = false;
            IsCallerMethodCaptureEnabled = true;
            LongOpenConnectionThreshold = TimeSpan.Zero;
            LongRunningTransactionThreshold = TimeSpan.Zero;
            OpenConnectionCountThreshold = 0;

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
        /// An empty collection disables masking.
        /// For <see cref="DataAccessTrace.DefaultOptions"/>, the value is validated and copied when set.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">A value containing a <see langword="null"/> or empty string is set to <see cref="DataAccessTrace.DefaultOptions"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public IEnumerable<string> SensitiveParameterNameKeywords
        {
            get;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (!_isDefault)
                {
                    field = value;
                    return;
                }

                var keywords = SensitiveParameterMasking.CopyKeywords(value, nameof(value));
                ThrowIfDefaultFrozen();
                field = Array.AsReadOnly(keywords);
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
                // _defaultSensitiveParameterMasking は DefaultOptions の場合のみ非 null のため、DefaultOptions の場合のみ置き換える。
                if (_defaultSensitiveParameterMasking is not null)
                    _defaultSensitiveParameterMasking = new(_defaultSensitiveParameterMasking.Keywords, value);
            }
        }

        /// <summary>
        /// Gets or sets the namespace prefixes excluded from caller stack traces.
        /// </summary>
        /// <remarks>
        /// Matching is ordinal and case-sensitive. An empty collection excludes no prefixes.
        /// For <see cref="DataAccessTrace.DefaultOptions"/>, the value is validated and copied when set.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">A value containing a <see langword="null"/> is set to <see cref="DataAccessTrace.DefaultOptions"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public IEnumerable<string> StackTraceExcludedNamespacePrefixes
        {
            get;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var prefixes = CopyNamespacePrefixes(value, nameof(value));
                    ThrowIfDefaultFrozen();
                    _defaultNamespacePrefixes = prefixes;
                    value = Array.AsReadOnly(prefixes);
                }
                field = value;
                StackTraceExcludedNamespacePrefixesSpecified = true;
            }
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

        /// <summary>
        /// Gets or sets the time after which a connection that is still open is reported.
        /// </summary>
        /// <remarks>
        /// The default is <see cref="TimeSpan.Zero"/>, which disables detection.
        /// When the threshold elapses after a connection is opened, <see cref="DataAccessTraceHandler.OnLongOpenConnectionDetected"/> is called.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">The value is negative or exceeds <see cref="int.MaxValue"/> milliseconds.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public TimeSpan LongOpenConnectionThreshold
        {
            get;
            set
            {
                ThrowIfInvalidThreshold(value);
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the time after which a transaction that has not been completed is reported.
        /// </summary>
        /// <remarks>
        /// The default is <see cref="TimeSpan.Zero"/>, which disables detection.
        /// When the threshold elapses after a transaction begins, <see cref="DataAccessTraceHandler.OnLongRunningTransactionDetected"/> is called.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">The value is negative or exceeds <see cref="int.MaxValue"/> milliseconds.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public TimeSpan LongRunningTransactionThreshold
        {
            get;
            set
            {
                ThrowIfInvalidThreshold(value);
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the number of simultaneously open connections at which a notification is made.
        /// </summary>
        /// <remarks>
        /// The default is 0, which disables detection. Connections are counted per tracing provider factory instance or independently created data source, not process-wide.
        /// Data sources created by a tracing factory share its count. This count is a diagnostic aid for problems such as connection leaks, not an exact count of all connections.
        /// When the count reaches the threshold, <see cref="DataAccessTraceHandler.OnTooManyOpenConnectionsDetected"/> is called.
        /// Another notification is made when the count reaches the threshold again after dropping to half the threshold or below.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public int OpenConnectionCountThreshold
        {
            get;
            set
            {
                if (value < 0)
                    throw new ArgumentOutOfRangeException(nameof(value), "The threshold must not be negative.");
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        // false の場合はプレフィックスの配列を使わず、既定のプレフィックス ("System.", "Microsoft.") の固定の判定を使う。
        internal bool StackTraceExcludedNamespacePrefixesSpecified { get; private set; }

        // ---- TracingContext 作成時に使用する ----

        internal SensitiveParameterMasking GetSensitiveParameterMasking(string paramName)
        {
            if (_isDefault)
                return SensitiveParameterMasking;

            // DefaultOptions から引き継いだキーワードが変更されていなければ、コピー済みの配列をそのまま使う。
            if (_inheritedMasking is not null && ReferenceEquals(SensitiveParameterNameKeywords, _inheritedKeywords))
            {
                return _inheritedMasking.IsParameterInfoValueMaskingEnabled == IsParameterInfoValueMaskingEnabled
                    ? _inheritedMasking
                    : new(_inheritedMasking.Keywords, IsParameterInfoValueMaskingEnabled);
            }

            return new(SensitiveParameterMasking.CopyKeywords(SensitiveParameterNameKeywords, paramName), IsParameterInfoValueMaskingEnabled);
        }

        // StackTraceExcludedNamespacePrefixesSpecified が true の場合のみ使用する。
        internal string[] GetNamespacePrefixes(string paramName)
        {
            Debug.Assert(StackTraceExcludedNamespacePrefixesSpecified);
            // _defaultNamespacePrefixes は DefaultOptions の場合のみ非 null のため、DefaultOptions の場合はコピー済みの配列を使う。
            if (_defaultNamespacePrefixes is not null)
                return _defaultNamespacePrefixes;

            // DefaultOptions から引き継いだプレフィックスが変更されていなければ、コピー済みの配列をそのまま使う。
            if (_inheritedNamespacePrefixArray is not null && ReferenceEquals(StackTraceExcludedNamespacePrefixes, _inheritedNamespacePrefixes))
                return _inheritedNamespacePrefixArray;

            return CopyNamespacePrefixes(StackTraceExcludedNamespacePrefixes, paramName);
        }

        // ---- DefaultOptions のみで使用する ----

        internal SensitiveParameterMasking SensitiveParameterMasking
        {
            get
            {
                Debug.Assert(_isDefault);
                return _defaultSensitiveParameterMasking ?? throw new InvalidOperationException("SensitiveParameterMasking is available only for DefaultOptions.");
            }
        }

        // StackTraceExcludedNamespacePrefixesSpecified が false の場合は使用しない。
        internal string[]? DefaultNamespacePrefixes
        {
            get
            {
                Debug.Assert(_isDefault);
                return _defaultNamespacePrefixes;
            }
        }

        // for Test
        // setter では StackTraceExcludedNamespacePrefixesSpecified が true になるため、テストで初期状態に戻せるようにする。
        internal void ResetStackTraceExcludedNamespacePrefixes()
        {
            Debug.Assert(_isDefault);
            StackTraceExcludedNamespacePrefixes = ["System.", "Microsoft."];
            _defaultNamespacePrefixes = null;
            StackTraceExcludedNamespacePrefixesSpecified = false;
        }

        // ---- ヘルパー ----

        private static string[] CopyNamespacePrefixes(IEnumerable<string> prefixes, string paramName)
        {
            var copied = prefixes.ToArray();
            if (Array.Exists(copied, prefix => prefix is null))
                throw new ArgumentException("Namespace prefixes must not contain null.", paramName);
            return copied;
        }

        private static void ThrowIfInvalidThreshold(TimeSpan value)
        {
            if (value < TimeSpan.Zero || value.TotalMilliseconds > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(value), "The threshold must not be negative and must not exceed Int32.MaxValue milliseconds.");
        }

        private void ThrowIfDefaultFrozen([CallerMemberName] string propertyName = "")
        {
            if (_isDefault)
                DataAccessTrace.ThrowIfReplaced($"{nameof(DataAccessTrace.DefaultOptions)}.{propertyName}");
        }
    }
}
