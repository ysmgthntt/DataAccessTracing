using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    internal sealed class TracingContext(DataAccessTraceHandler traceHandler, bool isParameterValidationEnabled, ParameterBindingMode parameterBindingMode = ParameterBindingMode.Named)
    {
        internal DataAccessTraceHandler TraceHandler => traceHandler;
        internal bool IsParameterValidationEnabled => isParameterValidationEnabled;
        internal ParameterBindingMode ParameterBindingMode => parameterBindingMode;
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
                    _current = new TracingContext(_current.TraceHandler, value, _current.ParameterBindingMode);
            }
        }

        internal ParameterBindingMode ParameterBindingMode
        {
            get => _current.ParameterBindingMode;
            set
            {
                if (value is not (ParameterBindingMode.Named or ParameterBindingMode.Positional or ParameterBindingMode.OraclePositional))
                    throw new ArgumentOutOfRangeException(nameof(value));

                if (_current.ParameterBindingMode != value)
                    _current = new TracingContext(_current.TraceHandler, _current.IsParameterValidationEnabled, value);
            }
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
