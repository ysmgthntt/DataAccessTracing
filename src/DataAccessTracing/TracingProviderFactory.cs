using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    /// <summary>
    /// A provider factory that wraps another provider factory to add tracing functionality.
    /// </summary>
    public class TracingProviderFactory : DbProviderFactory
    {
        private readonly DbProviderFactory _innerFactory;

        internal DbProviderFactory InnerFactory => _innerFactory;

        private DataAccessTraceHandler TraceHandler { get; }

        internal TracingContextStore ContextStore { get; }

        /// <summary>
        /// Gets or sets a value indicating whether parameter validation is enabled.
        /// </summary>
        /// <remarks>
        /// The initial value is taken from the options, or from
        /// <see cref="DataAccessTrace.IsParameterValidationEnabledDefault"/> when no options are supplied.
        /// The value is captured when a connection, command, or batch is created.
        /// </remarks>
        public bool IsParameterValidationEnabled
        {
            get => ContextStore.IsParameterValidationEnabled;
            set => ContextStore.IsParameterValidationEnabled = value;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="TracingProviderFactory"/> class.
        /// </summary>
        /// <param name="innerFactory">The provider factory to wrap.</param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="innerFactory"/> is <see langword="null"/>.
        /// </exception>
        public TracingProviderFactory(DbProviderFactory innerFactory) : this(innerFactory, DataAccessTrace.DefaultTraceHandler)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="TracingProviderFactory"/> class
        /// with the specified trace handler.
        /// </summary>
        /// <param name="innerFactory">The provider factory to wrap.</param>
        /// <param name="traceHandler">The trace handler to use for tracing.</param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="innerFactory"/> or <paramref name="traceHandler"/> is <see langword="null"/>.
        /// </exception>
        public TracingProviderFactory(DbProviderFactory innerFactory, DataAccessTraceHandler traceHandler)
        {
            ArgumentNullException.ThrowIfNull(innerFactory);
            ArgumentNullException.ThrowIfNull(traceHandler);
            if (innerFactory is TracingProviderFactory)
                throw new ArgumentException($"{nameof(innerFactory)} must not be {nameof(TracingProviderFactory)}.", nameof(innerFactory));
            _innerFactory = innerFactory;
            TraceHandler = traceHandler;
            ContextStore = new TracingContextStore(traceHandler);
        }

        /// <summary>
        /// Initializes a new instance with a trace handler and tracing options.
        /// </summary>
        /// <param name="innerFactory">The provider factory to wrap.</param>
        /// <param name="traceHandler">The trace handler, or null to use the default handler.</param>
        /// <param name="options">The tracing settings to copy.</param>
        /// <exception cref="ArgumentNullException">The factory or options is null.</exception>
        /// <exception cref="ArgumentException">The factory or options is invalid.</exception>
        public TracingProviderFactory(DbProviderFactory innerFactory, DataAccessTraceHandler? traceHandler, DataAccessTracingOptions options)
        {
            ArgumentNullException.ThrowIfNull(innerFactory);
            ArgumentNullException.ThrowIfNull(options);
            if (innerFactory is TracingProviderFactory)
                throw new ArgumentException($"{nameof(innerFactory)} must not be {nameof(TracingProviderFactory)}.", nameof(innerFactory));
            _innerFactory = innerFactory;
            TraceHandler = traceHandler ?? DataAccessTrace.DefaultTraceHandler;
            ContextStore = new TracingContextStore(TraceHandler, options);
        }

        private protected TracingProviderFactory()
        {
            var t = GetInnerFactoryType();
            var fi = t.GetField("Instance", BindingFlags.Public | BindingFlags.Static)!;
            _innerFactory = (DbProviderFactory)fi.GetValue(null)!;
            TraceHandler = DataAccessTrace.DefaultTraceHandler;
            ContextStore = new TracingContextStore(TraceHandler);
        }

        internal TracingProviderFactory(DbProviderFactory innerFactory, TracingContext context)
        {
            _innerFactory = innerFactory;
            TraceHandler = context.TraceHandler;
            ContextStore = new TracingContextStore(context);
        }

        private protected virtual Type GetInnerFactoryType() => throw new NotImplementedException();

        /// <inheritdoc />
        public override string ToString() => base.ToString() + ", InnerFactory: " + _innerFactory.ToString();

        //

        /// <inheritdoc />
        public override bool CanCreateDataSourceEnumerator => _innerFactory.CanCreateDataSourceEnumerator;

        /// <inheritdoc />
        public override DbCommand? CreateCommand()
        {
            var innerCommand = _innerFactory.CreateCommand();
            return innerCommand is null ? null : new TracingCommand(innerCommand, ContextStore.Current, null);
        }

        private bool? _noDeriveParametersMethod;

        /// <inheritdoc />
        public override DbCommandBuilder? CreateCommandBuilder()
        {
            var innerBuilder = _innerFactory.CreateCommandBuilder();
            if (innerBuilder is null)
                return null;

            if (_noDeriveParametersMethod is null)
                _noDeriveParametersMethod = innerBuilder.GetType().GetMethod("DeriveParameters", BindingFlags.Public | BindingFlags.Static) is null;

            if (_noDeriveParametersMethod.Value)
                return new TracingCommandBuilder(innerBuilder, ContextStore.Current);

            var t = typeof(TracingCommandBuilder<>).MakeGenericType(_innerFactory.GetType());
            var cb = (DbCommandBuilder?)Activator.CreateInstance(t, innerBuilder, ContextStore.Current);
            return cb;
        }

        /// <inheritdoc />
        public override DbConnection? CreateConnection()
        {
            var innerConnection = _innerFactory.CreateConnection();
            return innerConnection is null ? null : new TracingConnection(innerConnection, ContextStore.Current, this);
        }

        /// <inheritdoc />
        public override DbConnectionStringBuilder? CreateConnectionStringBuilder() => _innerFactory.CreateConnectionStringBuilder();

        /// <inheritdoc />
        public override DbDataAdapter? CreateDataAdapter()
        {
            var innerAdapter = _innerFactory.CreateDataAdapter();
            return innerAdapter is null ? null : new TracingDataAdapter(innerAdapter, ContextStore.Current);
        }

        /// <inheritdoc />
        public override DbDataSourceEnumerator? CreateDataSourceEnumerator() => _innerFactory.CreateDataSourceEnumerator();

        /// <inheritdoc />
        public override DbParameter? CreateParameter() => _innerFactory.CreateParameter();

#if !NETFRAMEWORK
        /// <inheritdoc />
        public override bool CanCreateCommandBuilder => _innerFactory.CanCreateCommandBuilder;
        /// <inheritdoc />
        public override bool CanCreateDataAdapter => _innerFactory.CanCreateDataAdapter;
#endif

#if NET
        /// <inheritdoc />
        public override bool CanCreateBatch => _innerFactory.CanCreateBatch;

        /// <inheritdoc />
        public override DbBatch CreateBatch()
        {
            var innerBatch = _innerFactory.CreateBatch();
            return new TracingBatch(innerBatch, ContextStore.Current, null);
        }

        /// <inheritdoc />
        public override DbBatchCommand CreateBatchCommand() => _innerFactory.CreateBatchCommand();

        private bool? _customDataSource;

        /// <inheritdoc />
        public override DbDataSource CreateDataSource(string connectionString)
        {
            if (_customDataSource is null)
            {
                var innerDataSource = _innerFactory.CreateDataSource(connectionString);
                if (innerDataSource.GetType().FullName != "System.Data.Common.DefaultDataSource")
                {
                    _customDataSource = true;
                    return new TracingDataSource(innerDataSource, TraceHandler, this);
                }
                _customDataSource = false;
                innerDataSource.Dispose();
            }
            else if (_customDataSource.Value)
            {
                var innerDataSource = _innerFactory.CreateDataSource(connectionString);
                return new TracingDataSource(innerDataSource, TraceHandler, this);
            }
            // DefaultDataSource は CreateDataSource を呼び出されたインスタンスの DbProviderFactory を使って動作する。
            // _innerFactory.CreateDataSource だと _innerFactory を使用した DefaultDataSource が作成されるため、
            // base を呼び出すことで TracingProviderFactory を使用した DefaultDataSource を作成することができる。
            return base.CreateDataSource(connectionString);
        }
#endif
    }

    internal sealed class TracingProviderFactory<TDbProviderFactory> : TracingProviderFactory
        where TDbProviderFactory : DbProviderFactory
    {
        public static readonly TracingProviderFactory<TDbProviderFactory> Instance = new();

        private protected override Type GetInnerFactoryType() => typeof(TDbProviderFactory);

        public override DbCommandBuilder? CreateCommandBuilder()
        {
            var innerBuilder = InnerFactory.CreateCommandBuilder();
            return innerBuilder is null ? null : new TracingCommandBuilder<TDbProviderFactory>(innerBuilder, ContextStore.Current);
        }
    }
}
