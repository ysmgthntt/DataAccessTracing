#if LIBRARY_NET
using System.Data.Common;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestDataSource : DbDataSource
    {
        public override string ConnectionString => "test connection string";
        public int CreateConnectionCount { get; private set; }
        public int OpenConnectionCount { get; private set; }
        public int OpenConnectionAsyncCount { get; private set; }
        public int CreateCommandCount { get; private set; }
        public int CreateBatchCount { get; private set; }
        public int DisposeCount { get; private set; }
        public int DisposeAsyncCount { get; private set; }
        public CancellationToken CancellationToken { get; private set; }
        public string? CommandText { get; private set; }
        public Exception? Error { get; set; }
        public TestConnection? LastConnection { get; private set; }
        public Exception? ConnectionDisposeException { get; set; }

        private void ThrowIfRequested()
        {
            if (Error is not null)
                throw Error;
        }

        protected override DbConnection CreateDbConnection()
        {
            CreateConnectionCount++;
            ThrowIfRequested();
            return LastConnection = new TestConnection();
        }

        protected override DbConnection OpenDbConnection()
        {
            OpenConnectionCount++;
            ThrowIfRequested();
            return LastConnection = new TestConnection(true) { DisposeException = ConnectionDisposeException };
        }

        protected override ValueTask<DbConnection> OpenDbConnectionAsync(CancellationToken cancellationToken = default)
        {
            OpenConnectionAsyncCount++;
            CancellationToken = cancellationToken;
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfRequested();
#pragma warning disable CA2000
            return ValueTask.FromResult<DbConnection>(LastConnection = new TestConnection(true) { DisposeException = ConnectionDisposeException });
#pragma warning restore CA2000
        }

        protected override DbCommand CreateDbCommand(string? commandText = null)
        {
            CreateCommandCount++;
            CommandText = commandText;
            ThrowIfRequested();
            return new TestCommand { CommandText = commandText! };
        }

        protected override DbBatch CreateDbBatch()
        {
            CreateBatchCount++;
            ThrowIfRequested();
            return new TestBatch();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                DisposeCount++;
        }

        protected override ValueTask DisposeAsyncCore()
        {
            DisposeAsyncCount++;
            return ValueTask.CompletedTask;
        }
    }

    internal sealed class DefaultTestDataSource : DbDataSource
    {
        public override string ConnectionString => "test";
        protected override DbConnection CreateDbConnection() => new TestConnection { ConnectionString = ConnectionString };
    }
}
#endif
