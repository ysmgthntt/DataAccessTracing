using DataAccessTracing.Diagnostics;

#pragma warning disable IDE0305

namespace DataAccessTracing
{
    internal sealed class TracingContext(DataAccessTraceHandler traceHandler, bool isParameterValidationEnabled, ParameterBindingMode parameterBindingMode = ParameterBindingMode.Named,
        string[]? stackTraceExcludedNamespacePrefixes = null,
        SensitiveParameterMasking? sensitiveParameterMasking = null, bool isCallerMethodCaptureEnabled = true,
        TimeSpan longOpenConnectionThreshold = default, TimeSpan longRunningTransactionThreshold = default,
        OpenConnectionCounter? openConnectionCounter = null)
    {
        internal SensitiveParameterMasking SensitiveParameterMasking { get; } = sensitiveParameterMasking ?? DataAccessTrace.DefaultOptions.SensitiveParameterMasking;
        internal DataAccessTraceHandler TraceHandler { get; } = traceHandler;
        internal bool IsParameterValidationEnabled { get; private set; } = isParameterValidationEnabled;
        internal ParameterBindingMode ParameterBindingMode { get; } = parameterBindingMode;
        // null の場合は配列を使わず、既定のプレフィックス ("System.", "Microsoft.") の固定の判定を使う。
        internal string[]? StackTraceExcludedNamespacePrefixes { get; } = stackTraceExcludedNamespacePrefixes;
        internal bool IsCallerMethodCaptureEnabled { get; } = isCallerMethodCaptureEnabled;
        internal TimeSpan LongOpenConnectionThreshold { get; } = longOpenConnectionThreshold;
        internal TimeSpan LongRunningTransactionThreshold { get; } = longRunningTransactionThreshold;
        internal OpenConnectionCounter? OpenConnectionCounter { get; } = openConnectionCounter;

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
            // DefaultOptions の場合、プレフィックスとマスキングは設定時にコピー済みで変更されないため、参照がそのまま返る。
            var prefixes = options.StackTraceExcludedNamespacePrefixesSpecified ? options.GetNamespacePrefixes(nameof(options)) : null;
            var masking = options.GetSensitiveParameterMasking(nameof(options));
            _current = new TracingContext(traceHandler, options.IsParameterValidationEnabled, options.ParameterBindingMode, prefixes, masking,
                options.IsCallerMethodCaptureEnabled, options.LongOpenConnectionThreshold, options.LongRunningTransactionThreshold,
                CreateOpenConnectionCounter(options.OpenConnectionCountThreshold));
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
