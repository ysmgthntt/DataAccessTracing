using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;
using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing
{
    // 引数の既定値 (null の場合の初期値への置き換えを含む) は、テストで省略して作成するためのもの。
    // DefaultOptions の現在の値ではなく初期値を使い、DefaultOptions を変更するテストの影響を受けないようにする。
    // ライブラリでは TracingContextStore がオプションからすべての値を指定して作成する。
    // ストップウォッチとタイマーはオプションの設定ではなく、テストで差し替えるためのもの。ライブラリでは常に既定値を使う。
    internal sealed class TracingContext(
        DataAccessTraceHandler traceHandler,
        ParameterBindingMode parameterBindingMode = ParameterBindingMode.Named,
        SensitiveParameterMasking? sensitiveParameterMasking = null,
        bool isParameterValidationEnabled = false,
        bool isCommandTextValidationEnabled = false,
        ValidationSuppression? validationSuppression = null,
        bool isCallerMethodCaptureEnabled = true,
        string[]? stackTraceExcludedNamespacePrefixes = null,
        bool isAsyncCallerMethodResolutionEnabled = false,
        TimeSpan longOpenConnectionThreshold = default,
        TimeSpan longRunningTransactionThreshold = default,
        OpenConnectionCounter? openConnectionCounter = null,
        int repeatedCommandThreshold = 0,
#if LITERAL_INSTEAD_OF_PARAMETER_DETECTION
        LiteralVariationTracker? literalVariationTracker = null,
#endif
        Func<IStopwatch>? stopwatchFactory = null,
        ITimerScheduler? timerScheduler = null)
    {
        // ハンドラー
        internal DataAccessTraceHandler TraceHandler { get; } = traceHandler;

        // パラメーター
        internal ParameterBindingMode ParameterBindingMode { get; } = parameterBindingMode;
        // 多くのプロバイダー (大文字と小文字を区別しないサーバーの照合順序の SQL Server、 Npgsql、 MySQL など) に合わせ、
        // NamedCaseSensitive 以外では大文字と小文字を区別しない。部分文字列の比較と GroupBy / Distinct の両方で使うため、組で持つ。
        internal StringComparison ParameterNameComparison { get; } = parameterBindingMode == ParameterBindingMode.NamedCaseSensitive
            ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        internal StringComparer ParameterNameComparer { get; } = parameterBindingMode == ParameterBindingMode.NamedCaseSensitive
            ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        internal SensitiveParameterMasking SensitiveParameterMasking { get; } = sensitiveParameterMasking ?? new(SensitiveParameterMasking.DefaultKeywords, false);

        // 検証
        internal bool IsParameterValidationEnabled { get; private set; } = isParameterValidationEnabled;
        internal bool IsCommandTextValidationEnabled { get; } = isCommandTextValidationEnabled;
        internal ValidationSuppression ValidationSuppression { get; } = validationSuppression ?? ValidationSuppression.Empty;

        // 呼び出し元メソッドの取得
        internal bool IsCallerMethodCaptureEnabled { get; } = isCallerMethodCaptureEnabled;
        internal string[] StackTraceExcludedNamespacePrefixes { get; } = stackTraceExcludedNamespacePrefixes ?? DataAccessTracingOptions.DefaultNamespacePrefixes;
        internal bool IsAsyncCallerMethodResolutionEnabled { get; } = isAsyncCallerMethodResolutionEnabled;

        // 検出
        internal TimeSpan LongOpenConnectionThreshold { get; } = longOpenConnectionThreshold;
        internal TimeSpan LongRunningTransactionThreshold { get; } = longRunningTransactionThreshold;
        internal OpenConnectionCounter? OpenConnectionCounter { get; } = openConnectionCounter;
        internal int RepeatedCommandThreshold { get; } = repeatedCommandThreshold;
#if LITERAL_INSTEAD_OF_PARAMETER_DETECTION
        // null の場合はリテラル違いの検出を行わない。
        internal LiteralVariationTracker? LiteralVariationTracker { get; } = literalVariationTracker;
#endif

        // テスト用の差し替え
        internal Func<IStopwatch> StopwatchFactory { get; } = stopwatchFactory ?? SystemStopwatch.Factory;
        internal ITimerScheduler TimerScheduler { get; } = timerScheduler ?? SystemTimerScheduler.Instance;

        // 作成済みのオブジェクトは作成時の TracingContext を保持し続けるため、変更せずに複製を作る。
        internal TracingContext WithParameterValidation(bool enabled)
        {
            var context = (TracingContext)MemberwiseClone();
            context.IsParameterValidationEnabled = enabled;
            return context;
        }
    }

    internal sealed class TracingContextStore
    {
        private TracingContext _current;

        internal TracingContext Current => _current;

        internal bool IsParameterValidationEnabled
        {
            get => _current.IsParameterValidationEnabled;
            set
            {
                if (_current.IsParameterValidationEnabled != value)
                    _current = _current.WithParameterValidation(value);
            }
        }

#if LITERAL_INSTEAD_OF_PARAMETER_DETECTION
        // 検出が無効な場合は空の配列を返す。複製した TracingContext も同じ tracker を共有するため、現在の context から取得すればよい。
        internal LiteralInsteadOfParameterCommand[] GetLiteralInsteadOfParameterCommands()
            => _current.LiteralVariationTracker?.GetDetectedCommands() ?? [];
#endif

        internal TracingContextStore(DataAccessTraceHandler traceHandler) : this(traceHandler, DataAccessTrace.DefaultOptions)
        {
        }

        internal TracingContextStore(DataAccessTraceHandler traceHandler, DataAccessTracingOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            // プレフィックスとキーワードが DefaultOptions で設定した値から変更されていなければ、コピー済みの値の参照がそのまま返る。
            var masking = options.GetSensitiveParameterMasking(nameof(options));
            var prefixes = options.GetNamespacePrefixes(nameof(options));
            var suppression = options.GetValidationSuppression(nameof(options));
#if LITERAL_INSTEAD_OF_PARAMETER_DETECTION
            // リテラル違いの検出が無効な場合は、リテラルの値を覚えない。
            var literalVariationTracker = options.IsLiteralInsteadOfParameterDetectionEnabled ? new LiteralVariationTracker() : null;
#endif
            _current = new TracingContext(traceHandler, options.ParameterBindingMode, masking,
                options.IsParameterValidationEnabled, options.IsCommandTextValidationEnabled, suppression,
                options.IsCallerMethodCaptureEnabled, prefixes, options.IsAsyncCallerMethodResolutionEnabled,
                options.LongOpenConnectionThreshold, options.LongRunningTransactionThreshold, CreateOpenConnectionCounter(options.OpenConnectionCountThreshold),
                options.RepeatedCommandThreshold
#if LITERAL_INSTEAD_OF_PARAMETER_DETECTION
                , literalVariationTracker);
#else
                );
#endif
        }

        internal TracingContextStore(TracingContext context)
        {
            _current = context;
        }

        // 0 の場合は同時に開いている接続数の検出を行わない。
        private static OpenConnectionCounter? CreateOpenConnectionCounter(int threshold)
            => threshold == 0 ? null : new(threshold);
    }
}
