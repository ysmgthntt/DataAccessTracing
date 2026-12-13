using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;
using DataAccessTracing.Internal;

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
        // 既定の除外プレフィックス。DefaultOptions の初期値として使用する。
        // テストでプレフィックスを省略して TracingContext を作成した場合の既定値にも使用する。
        internal static string[] DefaultNamespacePrefixes { get; } = ["System.", "Microsoft."];

        private readonly bool _isDefault;

        // 検証・コピー済みの値と、その元になった公開プロパティの値の組。
        // DefaultOptions は設定時に組を作り、それ以外は DefaultOptions の組を引き継ぐ。
        // 公開プロパティが変更されていなければ (参照が同じなら)、TracingContext 作成時のコピーを避けてコピー済みの値を使う。
        // コピー済みの値は変更せず (変更時はオブジェクトや配列ごと置き換える)、TracingContext には参照を渡すだけで作成時点の値を保持できる。

        private SensitiveParameterMasking _sensitiveParameterMasking;
        private IEnumerable<string> _sensitiveParameterMaskingSource;
        private string[] _namespacePrefixArray;
        private IEnumerable<string> _namespacePrefixArraySource;
        private HashSet<string> _suppressedCommandTextHashes;
        private IEnumerable<string> _suppressedCommandTextHashesSource;
        private HashSet<string> _suppressedCallerMethods;
        private IEnumerable<string> _suppressedCallerMethodsSource;
        private HashSet<InvalidParameterReason> _suppressedInvalidParameterReasons;
        private IEnumerable<InvalidParameterReason> _suppressedInvalidParameterReasonsSource;
        private HashSet<ProblematicCommandTextReason> _suppressedProblematicCommandTextReasons;
        private IEnumerable<ProblematicCommandTextReason> _suppressedProblematicCommandTextReasonsSource;

        /// <summary>
        /// Initializes a new instance with the current values of <see cref="DataAccessTrace.DefaultOptions"/>.
        /// </summary>
        public DataAccessTracingOptions() : this(DataAccessTrace.DefaultOptions)
        {
        }

        internal DataAccessTracingOptions(DataAccessTracingOptions source)
        {
            // IsParameterInfoValueMaskingEnabled の setter がマスキングを作り直すため、プロパティより先に設定する。
            _sensitiveParameterMasking = source._sensitiveParameterMasking;
            _sensitiveParameterMaskingSource = source._sensitiveParameterMaskingSource;
            _namespacePrefixArray = source._namespacePrefixArray;
            _namespacePrefixArraySource = source._namespacePrefixArraySource;
            _suppressedCommandTextHashes = source._suppressedCommandTextHashes;
            _suppressedCommandTextHashesSource = source._suppressedCommandTextHashesSource;
            _suppressedCallerMethods = source._suppressedCallerMethods;
            _suppressedCallerMethodsSource = source._suppressedCallerMethodsSource;
            _suppressedInvalidParameterReasons = source._suppressedInvalidParameterReasons;
            _suppressedInvalidParameterReasonsSource = source._suppressedInvalidParameterReasonsSource;
            _suppressedProblematicCommandTextReasons = source._suppressedProblematicCommandTextReasons;
            _suppressedProblematicCommandTextReasonsSource = source._suppressedProblematicCommandTextReasonsSource;

            // ハンドラー
            TraceHandler = source.TraceHandler;

            // パラメーター
            ParameterBindingMode = source.ParameterBindingMode;
            SensitiveParameterNameKeywords = source.SensitiveParameterNameKeywords;
            IsParameterInfoValueMaskingEnabled = source.IsParameterInfoValueMaskingEnabled;

            // 検証
            IsParameterValidationEnabled = source.IsParameterValidationEnabled;
            IsCommandTextValidationEnabled = source.IsCommandTextValidationEnabled;
            ValidationSuppressedCommandTextHashes = source.ValidationSuppressedCommandTextHashes;
            ValidationSuppressedCallerMethods = source.ValidationSuppressedCallerMethods;
            ValidationSuppressedInvalidParameterReasons = source.ValidationSuppressedInvalidParameterReasons;
            ValidationSuppressedProblematicCommandTextReasons = source.ValidationSuppressedProblematicCommandTextReasons;

            // 呼び出し元メソッドの取得
            IsCallerMethodCaptureEnabled = source.IsCallerMethodCaptureEnabled;
            StackTraceExcludedNamespacePrefixes = source.StackTraceExcludedNamespacePrefixes;
            IsAsyncCallerMethodResolutionEnabled = source.IsAsyncCallerMethodResolutionEnabled;

            // 検出のしきい値
            LongOpenConnectionThreshold = source.LongOpenConnectionThreshold;
            LongRunningTransactionThreshold = source.LongRunningTransactionThreshold;
            OpenConnectionCountThreshold = source.OpenConnectionCountThreshold;
        }

        private DataAccessTracingOptions(DataAccessTraceHandler traceHandler)
        {
            // IsParameterInfoValueMaskingEnabled の setter がマスキングを作り直すため、プロパティより先に設定する。
            _sensitiveParameterMasking = new(SensitiveParameterMasking.DefaultKeywords, false);
            _namespacePrefixArray = DefaultNamespacePrefixes;
            _suppressedCommandTextHashes = [];
            _suppressedCallerMethods = [];
            _suppressedInvalidParameterReasons = [];
            _suppressedProblematicCommandTextReasons = [];

            // プロパティは _isDefault を設定する前に代入し、setter での DefaultOptions 用のコピーや凍結チェックを行わない。

            // ハンドラー
            TraceHandler = traceHandler;

            // パラメーター
            ParameterBindingMode = ParameterBindingMode.Named;
            SensitiveParameterNameKeywords = Array.AsReadOnly(SensitiveParameterMasking.DefaultKeywords);
            IsParameterInfoValueMaskingEnabled = false;

            // 検証
            IsParameterValidationEnabled = false;
            IsCommandTextValidationEnabled = false;
            ValidationSuppressedCommandTextHashes = Array.AsReadOnly<string>([]);
            ValidationSuppressedCallerMethods = Array.AsReadOnly<string>([]);
            ValidationSuppressedInvalidParameterReasons = Array.AsReadOnly<InvalidParameterReason>([]);
            ValidationSuppressedProblematicCommandTextReasons = Array.AsReadOnly<ProblematicCommandTextReason>([]);

            // 呼び出し元メソッドの取得
            IsCallerMethodCaptureEnabled = true;
            StackTraceExcludedNamespacePrefixes = Array.AsReadOnly(DefaultNamespacePrefixes);
            IsAsyncCallerMethodResolutionEnabled = false;

            // 検出のしきい値
            LongOpenConnectionThreshold = TimeSpan.Zero;
            LongRunningTransactionThreshold = TimeSpan.Zero;
            OpenConnectionCountThreshold = 0;

            _sensitiveParameterMaskingSource = SensitiveParameterNameKeywords;
            _namespacePrefixArraySource = StackTraceExcludedNamespacePrefixes;
            _suppressedCommandTextHashesSource = ValidationSuppressedCommandTextHashes;
            _suppressedCallerMethodsSource = ValidationSuppressedCallerMethods;
            _suppressedInvalidParameterReasonsSource = ValidationSuppressedInvalidParameterReasons;
            _suppressedProblematicCommandTextReasonsSource = ValidationSuppressedProblematicCommandTextReasons;
            _isDefault = true;
        }

        internal static DataAccessTracingOptions CreateDefault() => new(new DefaultDataAccessTraceHandler());

        // ---- ハンドラー ----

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

        // ---- パラメーター ----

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
                if (value is not (ParameterBindingMode.Named or ParameterBindingMode.Positional or ParameterBindingMode.OraclePositional or ParameterBindingMode.NamedCaseSensitive))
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
                if (_isDefault)
                {
                    var keywords = SensitiveParameterMasking.CopyKeywords(value, nameof(value));
                    ThrowIfDefaultFrozen();
                    value = Array.AsReadOnly(keywords);
                    _sensitiveParameterMasking = new(keywords, IsParameterInfoValueMaskingEnabled);
                    _sensitiveParameterMaskingSource = value;
                }
                field = value;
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
                // コピー済みのマスキングを常に現在の値に合わせ、TracingContext 作成時に作り直さずに使えるようにする。
                if (_sensitiveParameterMasking.IsParameterInfoValueMaskingEnabled != value)
                    _sensitiveParameterMasking = new(_sensitiveParameterMasking.Keywords, value);
            }
        }

        // ---- 検証 ----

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
        /// Gets or sets whether command text validation is enabled.
        /// </summary>
        /// <remarks>
        /// The default is <see langword="false"/>. When enabled, the command text is checked before execution, without full SQL parsing, for mistakes such as
        /// <c>WHERE 1 = 1</c>, <c>WHERE A = A</c>, <c>A = NULL</c>, UPDATE or DELETE statements without a WHERE clause, and conditions that mix AND and OR without parentheses. See <see cref="ProblematicCommandTextReason"/> for details.
        /// The command text is checked before parameter expansion. Stored procedure calls are not checked.
        /// When a mistake is detected, <see cref="DataAccessTraceHandler.OnProblematicCommandTextDetected"/> is called.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        // 実験中
        internal bool IsCommandTextValidationEnabled
        {
            get;
            set
            {
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the hashes of command texts whose validation problems are not reported.
        /// </summary>
        /// <remarks>
        /// Each value is a <see cref="CommandExecutionInfo.CommandTextHash"/>, which suppresses all reasons, or a hash and a reason name separated by a colon,
        /// such as <c>3f9a1c2e7b0d4a51:MissingInCommandText</c>. The hash is included in the messages of validation exceptions.
        /// Changing the command text changes its hash, so a suppression no longer applies after the command text is fixed.
        /// The default is an empty collection. For <see cref="DataAccessTrace.DefaultOptions"/>, the value is validated and copied when set.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">A value containing <see langword="null"/>, an invalid hash or an unknown reason name is set to <see cref="DataAccessTrace.DefaultOptions"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public IEnumerable<string> ValidationSuppressedCommandTextHashes
        {
            get;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var hashes = value.ToArray();
                    var entries = ValidationSuppression.CreateCommandTextHashes(hashes, nameof(value));
                    ThrowIfDefaultFrozen();
                    value = Array.AsReadOnly(hashes);
                    _suppressedCommandTextHashes = entries;
                    _suppressedCommandTextHashesSource = value;
                }
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the caller methods whose validation problems are not reported.
        /// </summary>
        /// <remarks>
        /// Each value is a method name qualified with its type name, as in <c>MyApp.OrderRepository.GetOrders</c>, which suppresses all reasons,
        /// or a method name and a reason name separated by a colon. Method names are case-sensitive, and overloads are not distinguished.
        /// Requires <see cref="IsCallerMethodCaptureEnabled"/>. The <c>MoveNext</c> method of an async method or iterator also matches the original method name.
        /// The default is an empty collection. For <see cref="DataAccessTrace.DefaultOptions"/>, the value is validated and copied when set.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">A value containing <see langword="null"/>, a name without a type name or an unknown reason name is set to <see cref="DataAccessTrace.DefaultOptions"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public IEnumerable<string> ValidationSuppressedCallerMethods
        {
            get;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var methods = value.ToArray();
                    var entries = ValidationSuppression.CreateCallerMethods(methods, nameof(value));
                    ThrowIfDefaultFrozen();
                    value = Array.AsReadOnly(methods);
                    _suppressedCallerMethods = entries;
                    _suppressedCallerMethodsSource = value;
                }
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the invalid parameter reasons that are not reported.
        /// </summary>
        /// <remarks>
        /// Each specified reason is suppressed for all commands.
        /// The default is an empty collection. For <see cref="DataAccessTrace.DefaultOptions"/>, the value is validated and copied when set.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">A value containing an undefined reason is set to <see cref="DataAccessTrace.DefaultOptions"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        // ValidationSuppressedProblematicCommandTextReasons に合わせて一旦隠す。
        internal IEnumerable<InvalidParameterReason> ValidationSuppressedInvalidParameterReasons
        {
            get;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var reasons = value.ToArray();
                    var entries = ValidationSuppression.CreateInvalidParameterReasons(reasons, nameof(value));
                    ThrowIfDefaultFrozen();
                    value = Array.AsReadOnly(reasons);
                    _suppressedInvalidParameterReasons = entries;
                    _suppressedInvalidParameterReasonsSource = value;
                }
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the problematic command text reasons that are not reported.
        /// </summary>
        /// <remarks>
        /// Each specified reason is suppressed for all commands.
        /// The default is an empty collection. For <see cref="DataAccessTrace.DefaultOptions"/>, the value is validated and copied when set.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">A value containing an undefined reason is set to <see cref="DataAccessTrace.DefaultOptions"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        // 実験中
        internal IEnumerable<ProblematicCommandTextReason> ValidationSuppressedProblematicCommandTextReasons
        {
            get;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var reasons = value.ToArray();
                    var entries = ValidationSuppression.CreateProblematicCommandTextReasons(reasons, nameof(value));
                    ThrowIfDefaultFrozen();
                    value = Array.AsReadOnly(reasons);
                    _suppressedProblematicCommandTextReasons = entries;
                    _suppressedProblematicCommandTextReasonsSource = value;
                }
                field = value;
            }
        }

        // ---- 呼び出し元メソッドの取得 ----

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
        /// Gets or sets the namespace prefixes excluded from caller stack traces.
        /// </summary>
        /// <remarks>
        /// The default is <c>"System."</c> and <c>"Microsoft."</c>. Setting a value replaces the defaults,
        /// so include them to keep framework methods excluded, for example by appending to the current value.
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
                    value = Array.AsReadOnly(prefixes);
                    _namespacePrefixArray = prefixes;
                    _namespacePrefixArraySource = value;
                }
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets whether caller and creation methods captured in async methods are resolved to the async methods themselves.
        /// </summary>
        /// <remarks>
        /// The default is <see langword="false"/>, which returns the compiler-generated <c>MoveNext</c> method of the state machine.
        /// When this is <see langword="true"/>, the async method is looked up by reflection once per state machine type and cached. Async lambdas are not resolved.
        /// The exact caller is not guaranteed: when captured after an asynchronous operation of the provider resumes, the caller's frames are no longer on the stack.
        /// This has no effect on .NET Framework 3.5.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced.</exception>
        public bool IsAsyncCallerMethodResolutionEnabled
        {
            get;
            set
            {
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        // ---- 検出のしきい値 ----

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

        // ---- TracingContext 作成時に使用する ----

        // キーワードが変更されていなければ、コピー済みのマスキングをそのまま使う。
        internal SensitiveParameterMasking GetSensitiveParameterMasking(string paramName)
            => ReferenceEquals(SensitiveParameterNameKeywords, _sensitiveParameterMaskingSource)
                ? _sensitiveParameterMasking
                : new(SensitiveParameterMasking.CopyKeywords(SensitiveParameterNameKeywords, paramName), IsParameterInfoValueMaskingEnabled);

        // プレフィックスが変更されていなければ、コピー済みの配列をそのまま使う。
        internal string[] GetNamespacePrefixes(string paramName)
            => ReferenceEquals(StackTraceExcludedNamespacePrefixes, _namespacePrefixArraySource)
                ? _namespacePrefixArray
                : CopyNamespacePrefixes(StackTraceExcludedNamespacePrefixes, paramName);

        // ハッシュ、メソッド名、理由が変更されていなければ、検証済みの指定をそのまま使う。
        internal ValidationSuppression GetValidationSuppression(string paramName)
        {
            var hashes = ReferenceEquals(ValidationSuppressedCommandTextHashes, _suppressedCommandTextHashesSource)
                ? _suppressedCommandTextHashes
                : ValidationSuppression.CreateCommandTextHashes(ValidationSuppressedCommandTextHashes, paramName);
            var methods = ReferenceEquals(ValidationSuppressedCallerMethods, _suppressedCallerMethodsSource)
                ? _suppressedCallerMethods
                : ValidationSuppression.CreateCallerMethods(ValidationSuppressedCallerMethods, paramName);
            var invalidParameterReasons = ReferenceEquals(ValidationSuppressedInvalidParameterReasons, _suppressedInvalidParameterReasonsSource)
                ? _suppressedInvalidParameterReasons
                : ValidationSuppression.CreateInvalidParameterReasons(ValidationSuppressedInvalidParameterReasons, paramName);
            var problematicCommandTextReasons = ReferenceEquals(ValidationSuppressedProblematicCommandTextReasons, _suppressedProblematicCommandTextReasonsSource)
                ? _suppressedProblematicCommandTextReasons
                : ValidationSuppression.CreateProblematicCommandTextReasons(ValidationSuppressedProblematicCommandTextReasons, paramName);
            return hashes.Count == 0 && methods.Count == 0 && invalidParameterReasons.Count == 0 && problematicCommandTextReasons.Count == 0
                ? ValidationSuppression.Empty
                : new(hashes, methods, invalidParameterReasons, problematicCommandTextReasons);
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
