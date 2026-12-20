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

        private CollectionSetting<string, SensitiveParameterMasking> _sensitiveParameterMasking;
        private CollectionSetting<string, string[]> _namespacePrefixes;
        private CollectionSetting<string, HashSet<string>> _suppressedCommandTextHashes;
        private CollectionSetting<string, HashSet<string>> _suppressedCallerMethods;
        private CollectionSetting<InvalidParameterReason, HashSet<InvalidParameterReason>> _suppressedParameterReasons;
        private CollectionSetting<CommandTextIssue, HashSet<CommandTextIssue>> _suppressedCommandTextReasons;

        /// <summary>
        /// Initializes a new instance with the current values of <see cref="DataAccessTrace.DefaultOptions"/>.
        /// </summary>
        public DataAccessTracingOptions() : this(DataAccessTrace.DefaultOptions)
        {
        }

        internal DataAccessTracingOptions(DataAccessTracingOptions source)
        {
            // ハンドラー
            TraceHandler = source.TraceHandler;

            // パラメーター
            ParameterBindingMode = source.ParameterBindingMode;
            // IsParameterInfoValueMaskingEnabled の setter がマスキングを参照するため、先に設定する。
            _sensitiveParameterMasking = source._sensitiveParameterMasking;
            IsParameterInfoValueMaskingEnabled = source.IsParameterInfoValueMaskingEnabled;

            // 検証
            IsParameterValidationEnabled = source.IsParameterValidationEnabled;
            IsCommandTextValidationEnabled = source.IsCommandTextValidationEnabled;
            _suppressedCommandTextHashes = source._suppressedCommandTextHashes;
            _suppressedCallerMethods = source._suppressedCallerMethods;
            _suppressedParameterReasons = source._suppressedParameterReasons;
            _suppressedCommandTextReasons = source._suppressedCommandTextReasons;

            // 呼び出し元メソッドの取得
            IsCallerMethodCaptureEnabled = source.IsCallerMethodCaptureEnabled;
            _namespacePrefixes = source._namespacePrefixes;
            IsAsyncCallerMethodResolutionEnabled = source.IsAsyncCallerMethodResolutionEnabled;

            // 検出
            LongOpenConnectionThreshold = source.LongOpenConnectionThreshold;
            LongRunningTransactionThreshold = source.LongRunningTransactionThreshold;
            OpenConnectionCountThreshold = source.OpenConnectionCountThreshold;
            RepeatedQueryThreshold = source.RepeatedQueryThreshold;
            IsLiteralInsteadOfParameterDetectionEnabled = source.IsLiteralInsteadOfParameterDetectionEnabled;
        }

        private DataAccessTracingOptions(DataAccessTraceHandler traceHandler)
        {
            // プロパティは _isDefault を設定する前に代入し、setter での DefaultOptions 用のコピーや凍結チェックを行わない。

            // ハンドラー
            TraceHandler = traceHandler;

            // パラメーター
            ParameterBindingMode = ParameterBindingMode.Named;
            // IsParameterInfoValueMaskingEnabled の setter がマスキングを参照するため、先に設定する。
            var keywords = SensitiveParameterMasking.DefaultKeywords;
            _sensitiveParameterMasking = new(keywords, new(keywords, false));
            IsParameterInfoValueMaskingEnabled = false;

            // 検証
            IsParameterValidationEnabled = false;
            IsCommandTextValidationEnabled = false;
            _suppressedCommandTextHashes = new([], []);
            _suppressedCallerMethods = new([], []);
            _suppressedParameterReasons = new([], []);
            _suppressedCommandTextReasons = new([], []);

            // 呼び出し元メソッドの取得
            IsCallerMethodCaptureEnabled = true;
            _namespacePrefixes = new(DefaultNamespacePrefixes, DefaultNamespacePrefixes);
            IsAsyncCallerMethodResolutionEnabled = false;

            // 検出
            LongOpenConnectionThreshold = TimeSpan.Zero;
            LongRunningTransactionThreshold = TimeSpan.Zero;
            OpenConnectionCountThreshold = 0;
            RepeatedQueryThreshold = 0;
            IsLiteralInsteadOfParameterDetectionEnabled = false;

            _isDefault = true;
        }

        internal static DataAccessTracingOptions CreateDefault() => new(new DefaultDataAccessTraceHandler());

        // ---- ハンドラー ----

        /// <summary>
        /// Gets or sets the trace handler used by the tracing object.
        /// </summary>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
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
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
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
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        public IEnumerable<string> SensitiveParameterNameKeywords
        {
            get => _sensitiveParameterMasking.Items;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var keywords = SensitiveParameterMasking.CopyKeywords(value, nameof(value));
                    SetForDefault(ref _sensitiveParameterMasking, keywords, new SensitiveParameterMasking(keywords, IsParameterInfoValueMaskingEnabled));
                }
                else
                {
                    _sensitiveParameterMasking.Items = value;
                }
            }
        }

        /// <summary>
        /// Gets or sets whether sensitive values in <see cref="ParameterInfo"/> are also masked.
        /// </summary>
        /// <remarks>
        /// Masking always applies to <see cref="CommandExecutionInfo.GetParameterExpandedCommandText"/>.
        /// When this is <see langword="true"/>, <see cref="CommandExecutionInfo.GetParameters"/> also returns masked values.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        public bool IsParameterInfoValueMaskingEnabled
        {
            get;
            set
            {
                ThrowIfDefaultFrozen();
                field = value;
                // コピー済みのマスキングを常に現在の値に合わせ、TracingContext 作成時に作り直さずに使えるようにする。
                var masking = _sensitiveParameterMasking.Validated;
                if (masking.IsParameterInfoValueMaskingEnabled != value)
                    _sensitiveParameterMasking.Validated = new(masking.Keywords, value);
            }
        }

        // ---- 検証 ----

        /// <summary>
        /// Gets or sets whether parameter validation is enabled.
        /// </summary>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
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
        /// <c>WHERE 1 = 1</c>, <c>WHERE A = A</c>, <c>A = NULL</c>, UPDATE or DELETE statements without a WHERE clause, and conditions that mix AND and OR without parentheses. See <see cref="CommandTextIssue"/> for details.
        /// The command text is checked before parameter expansion. Stored procedure calls are not checked.
        /// When a mistake is detected, <see cref="DataAccessTraceHandler.OnCommandTextIssueDetected"/> is called.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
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
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        public IEnumerable<string> ValidationSuppressedCommandTextHashes
        {
            get => _suppressedCommandTextHashes.Items;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var hashes = value.ToArray();
                    SetForDefault(ref _suppressedCommandTextHashes, hashes, ValidationSuppression.CreateCommandTextHashes(hashes, nameof(value)));
                }
                else
                {
                    _suppressedCommandTextHashes.Items = value;
                }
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
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        public IEnumerable<string> ValidationSuppressedCallerMethods
        {
            get => _suppressedCallerMethods.Items;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var methods = value.ToArray();
                    SetForDefault(ref _suppressedCallerMethods, methods, ValidationSuppression.CreateCallerMethods(methods, nameof(value)));
                }
                else
                {
                    _suppressedCallerMethods.Items = value;
                }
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
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        // ValidationSuppressedCommandTextReasons に合わせて一旦隠す。
        internal IEnumerable<InvalidParameterReason> ValidationSuppressedParameterReasons
        {
            get => _suppressedParameterReasons.Items;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var reasons = value.ToArray();
                    SetForDefault(ref _suppressedParameterReasons, reasons, ValidationSuppression.CreateParameterReasons(reasons, nameof(value)));
                }
                else
                {
                    _suppressedParameterReasons.Items = value;
                }
            }
        }

        /// <summary>
        /// Gets or sets the command text issues that are not reported.
        /// </summary>
        /// <remarks>
        /// Each specified reason is suppressed for all commands.
        /// The default is an empty collection. For <see cref="DataAccessTrace.DefaultOptions"/>, the value is validated and copied when set.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">A value containing an undefined reason is set to <see cref="DataAccessTrace.DefaultOptions"/>.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        // 実験中
        internal IEnumerable<CommandTextIssue> ValidationSuppressedCommandTextReasons
        {
            get => _suppressedCommandTextReasons.Items;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var reasons = value.ToArray();
                    SetForDefault(ref _suppressedCommandTextReasons, reasons, ValidationSuppression.CreateCommandTextReasons(reasons, nameof(value)));
                }
                else
                {
                    _suppressedCommandTextReasons.Items = value;
                }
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
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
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
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        public IEnumerable<string> StackTraceExcludedNamespacePrefixes
        {
            get => _namespacePrefixes.Items;
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (_isDefault)
                {
                    var prefixes = CopyNamespacePrefixes(value, nameof(value));
                    SetForDefault(ref _namespacePrefixes, prefixes, prefixes);
                }
                else
                {
                    _namespacePrefixes.Items = value;
                }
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
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        public bool IsAsyncCallerMethodResolutionEnabled
        {
            get;
            set
            {
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        // ---- 検出 ----

        /// <summary>
        /// Gets or sets the time after which a connection that is still open is reported.
        /// </summary>
        /// <remarks>
        /// The default is <see cref="TimeSpan.Zero"/>, which disables detection.
        /// When the threshold elapses after a connection is opened, <see cref="DataAccessTraceHandler.OnLongOpenConnectionDetected"/> is called.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">The value is negative or exceeds <see cref="int.MaxValue"/> milliseconds.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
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
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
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
        /// A value other than 0 must be 2 or greater. For example, 2 detects a second connection opened while another one is open.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">The value is negative or 1.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        public int OpenConnectionCountThreshold
        {
            get;
            set
            {
                // 1 は接続を開くたびに通知され、「この数を超えたら通知」と解釈した誤設定であることが多いため、受け付けない。
                if (value is < 0 or 1)
                    throw new ArgumentOutOfRangeException(nameof(value), "The threshold must be 0 (disabled) or 2 or greater.");
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets the number of executions of the same query at which a notification is made,
        /// to detect the N+1 query problem, where a query is executed repeatedly, such as once per item in a loop.
        /// </summary>
        /// <remarks>
        /// The default is 0, which disables detection; otherwise, the value must be 2 or greater.
        /// <see cref="ValidationSuppressedCommandTextHashes"/> and <see cref="ValidationSuppressedCallerMethods"/> do not apply to this detection.
        /// Queries are counted by command text with literals normalized, in the current <see cref="DataAccessTraceScope"/>,
        /// or per open connection outside a scope. Commands without a connection, such as those created by a data source, and fills on a closed connection are counted only in a scope.
        /// <see cref="DataAccessTraceHandler.OnRepeatedQueryDetected"/> is called once per command shape and counting range, on the first execution whose count reaches or exceeds the executing command's threshold.
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException">The value is negative or 1.</exception>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        // 実験中
        internal int RepeatedQueryThreshold
        {
            get;
            set
            {
                // 1 は初回の実行で通知され、「この回数を超えたら通知」と解釈した誤設定であることが多いため、受け付けない。
                if (value is < 0 or 1)
                    throw new ArgumentOutOfRangeException(nameof(value), "The threshold must be 0 (disabled) or 2 or greater.");
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        /// <summary>
        /// Gets or sets a value indicating whether commands that embed values as literals instead of parameters are detected.
        /// </summary>
        /// <remarks>
        /// The default is <see langword="false"/>. When enabled, a command text whose shape, with literals replaced by placeholders, matches an earlier command
        /// but whose literal values differ, such as <c>WHERE Id = 1</c> and then <c>WHERE Id = 2</c>, is reported by <see cref="DataAccessTraceHandler.OnLiteralInsteadOfParameterDetected"/>.
        /// This works independently of <see cref="IsCommandTextValidationEnabled"/>, and is not affected by <see cref="ValidationSuppressedCommandTextHashes"/>
        /// or <see cref="ValidationSuppressedCallerMethods"/>. Stored procedure calls are not checked.
        /// </remarks>
        /// <exception cref="InvalidOperationException">The value of <see cref="DataAccessTrace.DefaultOptions"/> is set after providers have been replaced, or on .NET Framework, after <c>ConfiguredTracingProviderFactory</c> has been used.</exception>
        // 実験中
        internal bool IsLiteralInsteadOfParameterDetectionEnabled
        {
            get;
            set
            {
                ThrowIfDefaultFrozen();
                field = value;
            }
        }

        // ---- TracingContext 作成時に使用する ----

        // キーワードが変更されていなければ、コピー済みのマスキングをそのまま使う。
        internal SensitiveParameterMasking GetSensitiveParameterMasking(string paramName)
            => _sensitiveParameterMasking.IsUnchanged
                ? _sensitiveParameterMasking.Validated
                : new(SensitiveParameterMasking.CopyKeywords(SensitiveParameterNameKeywords, paramName), IsParameterInfoValueMaskingEnabled);

        // プレフィックスが変更されていなければ、コピー済みの配列をそのまま使う。
        internal string[] GetNamespacePrefixes(string paramName)
            => _namespacePrefixes.IsUnchanged
                ? _namespacePrefixes.Validated
                : CopyNamespacePrefixes(StackTraceExcludedNamespacePrefixes, paramName);

        // ハッシュ、メソッド名、理由が変更されていなければ、検証済みの指定をそのまま使う。
        internal ValidationSuppression GetValidationSuppression(string paramName)
        {
            var hashes = _suppressedCommandTextHashes.IsUnchanged
                ? _suppressedCommandTextHashes.Validated
                : ValidationSuppression.CreateCommandTextHashes(ValidationSuppressedCommandTextHashes, paramName);
            var methods = _suppressedCallerMethods.IsUnchanged
                ? _suppressedCallerMethods.Validated
                : ValidationSuppression.CreateCallerMethods(ValidationSuppressedCallerMethods, paramName);
            var invalidParameterReasons = _suppressedParameterReasons.IsUnchanged
                ? _suppressedParameterReasons.Validated
                : ValidationSuppression.CreateParameterReasons(ValidationSuppressedParameterReasons, paramName);
            var commandTextIssues = _suppressedCommandTextReasons.IsUnchanged
                ? _suppressedCommandTextReasons.Validated
                : ValidationSuppression.CreateCommandTextReasons(ValidationSuppressedCommandTextReasons, paramName);
            return hashes.Count == 0 && methods.Count == 0 && invalidParameterReasons.Count == 0 && commandTextIssues.Count == 0
                ? ValidationSuppression.Empty
                : new(hashes, methods, invalidParameterReasons, commandTextIssues);
        }

        // ---- ヘルパー ----

        // コレクションの設定値 (Items) と、それを検証した値 (Validated) のキャッシュの組。
        // DefaultOptions は設定時に組を作り、それ以外は Options のコピー時に構造体ごと引き継ぐ。
        // Items が作成時の参照のままなら (元の参照に戻した場合も含む)、TracingContext 作成時に検証やコピーをせず Validated を使う。
        // Validated は変更せず (変更時はオブジェクトや配列ごと置き換える)、TracingContext には参照を渡すだけで作成時点の値を保持できる。
        private struct CollectionSetting<T, TValidated>
        {
            private readonly IEnumerable<T> _source;

            internal CollectionSetting(T[] items, TValidated validated)
            {
                _source = Array.AsReadOnly(items);
                Items = _source;
                Validated = validated;
            }

            internal IEnumerable<T> Items { get; set; }
            internal TValidated Validated { get; set; }
            internal readonly bool IsUnchanged => ReferenceEquals(Items, _source);
        }

        // DefaultOptions の設定時に、コピー・検証済みの値で組を作り直す。
        // 検証は呼び出し側で済ませ、検証エラーを凍結チェックより先に通知する。
        private void SetForDefault<T, TValidated>(ref CollectionSetting<T, TValidated> setting, T[] items, TValidated validated,
            [CallerMemberName] string propertyName = "")
        {
            ThrowIfDefaultFrozen(propertyName);
            setting = new(items, validated);
        }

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
                DataAccessTrace.ThrowIfDefaultOptionsFrozen($"{nameof(DataAccessTrace.DefaultOptions)}.{propertyName}");
        }
    }
}
