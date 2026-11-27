#if NET
using System.Data.Common;
using System.Runtime.CompilerServices;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing
{
    internal sealed class TracingDataSource : DbDataSource
    {
        private readonly DbDataSource _innerDataSource;
        private readonly DataAccessTraceHandler _traceHandler;
        private readonly TracingProviderFactory _factory;
        private readonly DataSourceInfo _info;

        internal TracingDataSource(DbDataSource innerDataSource, DataAccessTraceHandler traceHandler, TracingProviderFactory factory)
        {
            _innerDataSource = innerDataSource;
            _traceHandler = traceHandler;
            _factory = factory;
            _info = new();
        }

        public override string ConnectionString => _innerDataSource.ConnectionString;

        protected override DbConnection CreateDbConnection()
        {
            var innerConnection = CreateInnerConnection(_innerDataSource);
            return new TracingConnection(innerConnection, _traceHandler, _factory);
        }

        protected override DbConnection OpenDbConnection()
        {
            var innerConnection = OpenInnerConnection(_innerDataSource);
            return new TracingConnection(innerConnection, _traceHandler, _factory);
        }

        protected override async ValueTask<DbConnection> OpenDbConnectionAsync(CancellationToken cancellationToken)
        {
            var innerConnection = await OpenInnerConnectionAsync(_innerDataSource, cancellationToken).ConfigureAwait(false);
            return new TracingConnection(innerConnection, _traceHandler, _factory);
        }

        protected override DbCommand CreateDbCommand(string? commandText)
        {
            var innerCommand = CreateInnerCommand(_innerDataSource, commandText);
            return new TracingCommand(innerCommand, _traceHandler, null, _factory.IsParameterValidationEnabled);
        }

        protected override DbBatch CreateDbBatch()
        {
            var innerBatch = CreateInnerBatch(_innerDataSource);
            return new TracingBatch(innerBatch, _traceHandler, null, _factory.IsParameterValidationEnabled);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _innerDataSource.Dispose();

            base.Dispose(disposing);

            // dispose check
            if (disposing)
                GC.SuppressFinalize(this);
        }

        protected override async ValueTask DisposeAsyncCore()
        {
            await _innerDataSource.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsyncCore().ConfigureAwait(false);
            // dispose check
            GC.SuppressFinalize(this);
        }

        ~TracingDataSource()
        {
            try
            {
                _traceHandler.OnDisposeLeakDetected(_info);
            }
            catch { }
        }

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
