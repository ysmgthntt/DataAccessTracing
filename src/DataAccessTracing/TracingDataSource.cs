#if NET
using System.Data.Common;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    /// <summary>
    /// A data source that wraps another data source to add tracing functionality.
    /// </summary>
    /// <remarks>
    /// Disposing this data source also disposes the wrapped data source.
    /// </remarks>
    public sealed class TracingDataSource : DbDataSource
    {
        private readonly DbDataSource _innerDataSource;
        private readonly DataAccessTraceHandler _traceHandler;
        private readonly TracingProviderFactory? _factory;
        private readonly TracingContextStore _contextStore;
        private readonly DataSourceInfo _info;

        /// <summary>
        /// Gets or sets a value indicating whether parameter validation is enabled.
        /// </summary>
        /// <remarks>
        /// The initial value comes from the options, or from
        /// <see cref="DataAccessTrace.DefaultOptions"/> when no options are supplied.
        /// The value is captured when a connection, command, or batch is created.
        /// A data source created by a tracing factory uses the factory's setting.
        /// </remarks>
        public bool IsParameterValidationEnabled
        {
            get => _contextStore.IsParameterValidationEnabled;
            set
            {
                if (_factory is not null)
                    throw new InvalidOperationException("Cannot set IsParameterValidationEnabled when using a TracingProviderFactory.");
                _contextStore.IsParameterValidationEnabled = value;
            }
        }

#if LITERAL_INSTEAD_OF_PARAMETER_DETECTION
        /// <summary>
        /// Gets a snapshot of the command shapes detected embedding values as literals instead of parameters, in detection order.
        /// </summary>
        /// <returns>The detected commands, or an empty array if the detection is disabled.</returns>
        /// <remarks>
        /// A data source created by a tracing factory shares the list with the factory.
        /// </remarks>
        // 実験中
        internal LiteralInsteadOfParameterCommand[] GetLiteralInsteadOfParameterCommands() => _contextStore.GetLiteralInsteadOfParameterCommands();
#endif

        /// <summary>
        /// Initializes a new instance with the default trace handler.
        /// </summary>
        /// <param name="innerDataSource">The data source to wrap. It is disposed with this instance.</param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="innerDataSource"/> is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="innerDataSource"/> is a <see cref="TracingDataSource"/>.
        /// </exception>
        public TracingDataSource(DbDataSource innerDataSource) : this(innerDataSource, DataAccessTrace.DefaultTraceHandler)
        {
        }

        /// <summary>
        /// Initializes a new instance with the data source and trace handler to use.
        /// </summary>
        /// <param name="innerDataSource">The data source to wrap. It is disposed with this instance.</param>
        /// <param name="traceHandler">The trace handler to use.</param>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="innerDataSource"/> or <paramref name="traceHandler"/> is <see langword="null"/>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="innerDataSource"/> is a <see cref="TracingDataSource"/>.
        /// </exception>
        public TracingDataSource(DbDataSource innerDataSource, DataAccessTraceHandler traceHandler)
        {
            ArgumentNullException.ThrowIfNull(innerDataSource);
            ArgumentNullException.ThrowIfNull(traceHandler);
            if (innerDataSource is TracingDataSource)
                throw new ArgumentException($"{nameof(innerDataSource)} must not be {nameof(TracingDataSource)}.", nameof(innerDataSource));
            _innerDataSource = innerDataSource;
            _traceHandler = traceHandler;
            _contextStore = new TracingContextStore(traceHandler);
            _info = new(_contextStore.Current);
        }

        /// <summary>
        /// Initializes a new instance with tracing options.
        /// </summary>
        /// <param name="innerDataSource">The data source to wrap. It is disposed with this instance.</param>
        /// <param name="options">The tracing settings to copy.</param>
        /// <exception cref="ArgumentNullException">The data source or options is null.</exception>
        /// <exception cref="ArgumentException">The data source or options is invalid.</exception>
        public TracingDataSource(DbDataSource innerDataSource, DataAccessTracingOptions options)
        {
            ArgumentNullException.ThrowIfNull(innerDataSource);
            ArgumentNullException.ThrowIfNull(options);
            if (innerDataSource is TracingDataSource)
                throw new ArgumentException($"{nameof(innerDataSource)} must not be {nameof(TracingDataSource)}.", nameof(innerDataSource));
            _innerDataSource = innerDataSource;
            _traceHandler = options.TraceHandler;
            try
            {
                _contextStore = new TracingContextStore(_traceHandler, options);
                _info = new(_contextStore.Current);
            }
            catch
            {
                // オプションが不正な場合。呼び出し元はインスタンスを受け取れず Dispose できないため、Dispose 漏れとして通知しない。
                GC.SuppressFinalize(this);
                throw;
            }
        }

        internal TracingDataSource(DbDataSource innerDataSource, TracingProviderFactory factory)
        {
            _innerDataSource = innerDataSource;
            _factory = factory;
            _contextStore = factory.ContextStore;
            _traceHandler = _contextStore.Current.TraceHandler;
            _info = new(_contextStore.Current);
        }

        /// <inheritdoc />
        public override string ConnectionString => _innerDataSource.ConnectionString;

        /// <inheritdoc />
        protected override DbConnection CreateDbConnection()
        {
            var innerConnection = CreateInnerConnection(_innerDataSource);
            return WrapConnection(innerConnection);
        }

        /// <inheritdoc />
        protected override DbConnection OpenDbConnection()
        {
            var innerConnection = OpenInnerConnection(_innerDataSource);
            return WrapConnection(innerConnection);
        }

        /// <inheritdoc />
        protected override async ValueTask<DbConnection> OpenDbConnectionAsync(CancellationToken cancellationToken)
        {
            var innerConnection = await OpenInnerConnectionAsync(_innerDataSource, cancellationToken).ConfigureAwait(false);
            return WrapConnection(innerConnection);
        }

        // Open 済みの接続で OnConnectionOpened などで例外が発生した場合、呼び出し元は内部の接続を受け取れず破棄できないため、ここで破棄する。
        // 破棄時の例外は無視し、きっかけとなった例外を伝える。
        private TracingConnection WrapConnection(DbConnection innerConnection)
        {
            try
            {
                return new TracingConnection(innerConnection, _contextStore.Current, _factory);
            }
            catch
            {
                try
                {
                    innerConnection.Dispose();
                }
                catch { }
                throw;
            }
        }

        /// <inheritdoc />
        protected override DbCommand CreateDbCommand(string? commandText)
        {
            var innerCommand = CreateInnerCommand(_innerDataSource, commandText);
            return new TracingCommand(innerCommand, _contextStore.Current, null);
        }

        /// <inheritdoc />
        protected override DbBatch CreateDbBatch()
        {
            var innerBatch = CreateInnerBatch(_innerDataSource);
            return new TracingBatch(innerBatch, _contextStore.Current, null);
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _innerDataSource.Dispose();

            base.Dispose(disposing);

            // dispose check
            if (disposing)
                GC.SuppressFinalize(this);
        }

        /// <inheritdoc />
        protected override async ValueTask DisposeAsyncCore()
        {
            await _innerDataSource.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsyncCore().ConfigureAwait(false);
            // dispose check
            GC.SuppressFinalize(this);
        }

        /// <inheritdoc />
        ~TracingDataSource() => DataAccessTraceHandler.NotifyDisposeLeak(_traceHandler, _info);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(CreateDbConnection))]
        private static extern DbConnection CreateInnerConnection(DbDataSource dataSource);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(OpenDbConnection))]
        private static extern DbConnection OpenInnerConnection(DbDataSource dataSource);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(OpenDbConnectionAsync))]
        private static extern ValueTask<DbConnection> OpenInnerConnectionAsync(DbDataSource dataSource, CancellationToken cancellationToken);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(CreateDbCommand))]
        private static extern DbCommand CreateInnerCommand(DbDataSource dataSource, string? commandText);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = nameof(CreateDbBatch))]
        private static extern DbBatch CreateInnerBatch(DbDataSource dataSource);
    }
}
#endif
