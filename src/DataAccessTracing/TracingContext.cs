using DataAccessTracing.Diagnostics;

#pragma warning disable IDE0305

namespace DataAccessTracing
{
    internal sealed class TracingContext(DataAccessTraceHandler traceHandler, bool isParameterValidationEnabled, ParameterBindingMode parameterBindingMode = ParameterBindingMode.Named,
        bool useGlobalStackTracePrefixes = true, bool useDefaultStackTracePrefixes = false, string[]? stackTraceExcludedNamespacePrefixes = null,
        SensitiveParameterMasking? sensitiveParameterMasking = null)
    {
        private readonly SensitiveParameterMasking _sensitiveParameterMasking = sensitiveParameterMasking ?? DataAccessTrace.DefaultSensitiveParameterMasking;

        internal SensitiveParameterMasking SensitiveParameterMasking => _sensitiveParameterMasking;
        internal DataAccessTraceHandler TraceHandler => traceHandler;
        internal bool IsParameterValidationEnabled => isParameterValidationEnabled;
        internal ParameterBindingMode ParameterBindingMode => parameterBindingMode;
        internal bool UseGlobalStackTracePrefixes => useGlobalStackTracePrefixes;
        internal bool UseDefaultStackTracePrefixes => useDefaultStackTracePrefixes;
        internal string[]? StackTraceExcludedNamespacePrefixes => stackTraceExcludedNamespacePrefixes;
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
                        _current.UseGlobalStackTracePrefixes, _current.UseDefaultStackTracePrefixes, _current.StackTraceExcludedNamespacePrefixes,
                        _current.SensitiveParameterMasking);
            }
        }

        internal TracingContextStore(DataAccessTraceHandler traceHandler, DataAccessTracingOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (options.ParameterBindingMode is not (ParameterBindingMode.Named or ParameterBindingMode.Positional or ParameterBindingMode.OraclePositional))
                throw new ArgumentOutOfRangeException(nameof(options), "The parameter binding mode is not supported.");
            var useDefaultPrefixes = !options.StackTraceExcludedNamespacePrefixesSpecified;
            string[]? prefixes = null;
            if (!useDefaultPrefixes)
            {
                var configuredPrefixes = options.StackTraceExcludedNamespacePrefixes;
                if (configuredPrefixes is not null)
                {
                    prefixes = configuredPrefixes.ToArray();
                    if (Array.Exists(prefixes, prefix => prefix is null))
                        throw new ArgumentException("Namespace prefixes must not contain null.", nameof(options));
                }
            }
            var masking = new SensitiveParameterMasking(
                SensitiveParameterMasking.CopyKeywords(options.SensitiveParameterNameKeywords, nameof(options)),
                options.IsParameterInfoValueMaskingEnabled);
            _current = new TracingContext(traceHandler, options.IsParameterValidationEnabled, options.ParameterBindingMode, false, useDefaultPrefixes, prefixes, masking);
        }

        internal TracingContextStore(DataAccessTraceHandler traceHandler)
        {
            _current = new TracingContext(traceHandler, DataAccessTrace.IsParameterValidationEnabledDefault);
        }

        internal TracingContextStore(TracingContext context)
        {
            _current = context;
        }
    }
}
