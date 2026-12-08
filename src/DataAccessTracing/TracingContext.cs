using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    // 引数の既定値 (null の場合の初期値への置き換えを含む) は、テストで省略して作成するためのもの。
    // DefaultOptions の現在の値ではなく初期値を使い、DefaultOptions を変更するテストの影響を受けないようにする。
    // ライブラリでは TracingContextStore がオプションからすべての値を指定して作成する。
    // ストップウォッチとタイマーはオプションの設定ではなく、テストで差し替えるためのもの。ライブラリでは常に既定値を使う。
    internal sealed class TracingContext(
        DataAccessTraceHandler traceHandler,
        bool isParameterValidationEnabled = false,
        ParameterBindingMode parameterBindingMode = ParameterBindingMode.Named,
        string[]? stackTraceExcludedNamespacePrefixes = null,
        SensitiveParameterMasking? sensitiveParameterMasking = null,
        bool isCallerMethodCaptureEnabled = true,
        TimeSpan longOpenConnectionThreshold = default,
        TimeSpan longRunningTransactionThreshold = default,
        OpenConnectionCounter? openConnectionCounter = null,
        bool isAsyncCallerMethodResolutionEnabled = false,
        Func<IStopwatch>? stopwatchFactory = null,
        ITimerScheduler? timerScheduler = null)
    {
        internal SensitiveParameterMasking SensitiveParameterMasking { get; } = sensitiveParameterMasking ?? new(SensitiveParameterMasking.DefaultKeywords, false);
        internal DataAccessTraceHandler TraceHandler { get; } = traceHandler;
        internal bool IsParameterValidationEnabled { get; private set; } = isParameterValidationEnabled;
        internal ParameterBindingMode ParameterBindingMode { get; } = parameterBindingMode;
        internal string[] StackTraceExcludedNamespacePrefixes { get; } = stackTraceExcludedNamespacePrefixes ?? DataAccessTracingOptions.DefaultNamespacePrefixes;
        internal bool IsCallerMethodCaptureEnabled { get; } = isCallerMethodCaptureEnabled;
        internal TimeSpan LongOpenConnectionThreshold { get; } = longOpenConnectionThreshold;
        internal TimeSpan LongRunningTransactionThreshold { get; } = longRunningTransactionThreshold;
        internal OpenConnectionCounter? OpenConnectionCounter { get; } = openConnectionCounter;
        internal bool IsAsyncCallerMethodResolutionEnabled { get; } = isAsyncCallerMethodResolutionEnabled;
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

        internal TracingContextStore(DataAccessTraceHandler traceHandler) : this(traceHandler, DataAccessTrace.DefaultOptions)
        {
        }

        internal TracingContextStore(DataAccessTraceHandler traceHandler, DataAccessTracingOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            // プレフィックスとキーワードが DefaultOptions で設定した値から変更されていなければ、コピー済みの値の参照がそのまま返る。
            var prefixes = options.GetNamespacePrefixes(nameof(options));
            var masking = options.GetSensitiveParameterMasking(nameof(options));
            _current = new TracingContext(traceHandler, options.IsParameterValidationEnabled, options.ParameterBindingMode, prefixes, masking,
                options.IsCallerMethodCaptureEnabled, options.LongOpenConnectionThreshold, options.LongRunningTransactionThreshold,
                CreateOpenConnectionCounter(options.OpenConnectionCountThreshold), options.IsAsyncCallerMethodResolutionEnabled);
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
