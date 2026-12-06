using DataAccessTracing.Diagnostics;

#pragma warning disable IDE0305

namespace DataAccessTracing
{
    // stackTraceExcludedNamespacePrefixes は useDefaultStackTracePrefixes が false の場合のみ使用し、true の場合は null になる。
    internal sealed class TracingContext(DataAccessTraceHandler traceHandler, bool isParameterValidationEnabled, ParameterBindingMode parameterBindingMode = ParameterBindingMode.Named,
        bool useDefaultStackTracePrefixes = true, string[]? stackTraceExcludedNamespacePrefixes = null,
        SensitiveParameterMasking? sensitiveParameterMasking = null, bool isCallerMethodCaptureEnabled = true,
        TimeSpan longOpenConnectionThreshold = default, TimeSpan longRunningTransactionThreshold = default)
    {
        private readonly SensitiveParameterMasking _sensitiveParameterMasking = sensitiveParameterMasking ?? DataAccessTrace.DefaultOptions.SensitiveParameterMasking;

        internal SensitiveParameterMasking SensitiveParameterMasking => _sensitiveParameterMasking;
        internal DataAccessTraceHandler TraceHandler => traceHandler;
        internal bool IsParameterValidationEnabled => isParameterValidationEnabled;
        internal ParameterBindingMode ParameterBindingMode => parameterBindingMode;
        internal bool UseDefaultStackTracePrefixes => useDefaultStackTracePrefixes;
        internal string[]? StackTraceExcludedNamespacePrefixes => stackTraceExcludedNamespacePrefixes;
        internal bool IsCallerMethodCaptureEnabled => isCallerMethodCaptureEnabled;
        internal TimeSpan LongOpenConnectionThreshold => longOpenConnectionThreshold;
        internal TimeSpan LongRunningTransactionThreshold => longRunningTransactionThreshold;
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
                    _current = new TracingContext(_current.TraceHandler, value, _current.ParameterBindingMode,
                        _current.UseDefaultStackTracePrefixes, _current.StackTraceExcludedNamespacePrefixes,
                        _current.SensitiveParameterMasking, _current.IsCallerMethodCaptureEnabled, _current.LongOpenConnectionThreshold,
                        _current.LongRunningTransactionThreshold);
            }
        }

        internal TracingContextStore(DataAccessTraceHandler traceHandler, DataAccessTracingOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            var useDefaultPrefixes = !options.StackTraceExcludedNamespacePrefixesSpecified;
            var prefixes = useDefaultPrefixes ? null : options.GetNamespacePrefixes(nameof(options));
            var masking = options.GetSensitiveParameterMasking(nameof(options));
            _current = new TracingContext(traceHandler, options.IsParameterValidationEnabled, options.ParameterBindingMode, useDefaultPrefixes, prefixes, masking,
                options.IsCallerMethodCaptureEnabled, options.LongOpenConnectionThreshold, options.LongRunningTransactionThreshold);
        }

        internal TracingContextStore(DataAccessTraceHandler traceHandler)
        {
            var defaults = DataAccessTrace.DefaultOptions;
            // DefaultOptions のプレフィックスは設定時にコピー済みで変更されない配列のため、参照を渡すだけでよい。
            // 初期値の場合は配列を使わず、既定のプレフィックスの判定を使う。
            var useDefaultPrefixes = !defaults.StackTraceExcludedNamespacePrefixesSpecified;
            _current = new TracingContext(traceHandler, defaults.IsParameterValidationEnabled, defaults.ParameterBindingMode,
                useDefaultPrefixes, useDefaultPrefixes ? null : defaults.GetNamespacePrefixes(nameof(defaults)),
                isCallerMethodCaptureEnabled: defaults.IsCallerMethodCaptureEnabled, longOpenConnectionThreshold: defaults.LongOpenConnectionThreshold,
                longRunningTransactionThreshold: defaults.LongRunningTransactionThreshold);
        }

        internal TracingContextStore(TracingContext context)
        {
            _current = context;
        }
    }
}
