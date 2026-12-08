using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestConnection : DbConnection
    {
        public TestConnection() { }

        public TestConnection(bool open)
        {
            if (open)
                _state = ConnectionState.Open;
        }

#if NET
        [AllowNull]
#endif
        public override string ConnectionString { get; set; } = "";

        public override string Database => "";

        public override string DataSource => "";

        public override string ServerVersion => "";

        private ConnectionState _state = ConnectionState.Closed;
        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName) { }

        public override void Close()
        {
            var oldState = _state;
            _state = ConnectionState.Closed;
            if (_state != oldState)
                OnStateChange(new StateChangeEventArgs(oldState, _state));
        }

        public override void Open()
        {
            if (string.IsNullOrEmpty(ConnectionString))
                throw new InvalidOperationException();
            if (_state != ConnectionState.Closed)
                throw new InvalidOperationException();

            var oldState = _state;
            _state = ConnectionState.Open;
            if (_state != oldState)
                OnStateChange(new StateChangeEventArgs(oldState, _state));
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            if (_state != ConnectionState.Open)
                throw new InvalidOperationException();

            return LastTransaction = new TestTransaction(this, isolationLevel) { DisposeException = TransactionDisposeException };
        }

        public TestTransaction? LastTransaction { get; private set; }

        public Exception? TransactionDisposeException { get; set; }

        public DataTable? ExecuteReaderDataTable;

        protected override DbCommand CreateDbCommand() => new TestCommand() { Connection = this, ExecuteReaderDataTable = ExecuteReaderDataTable };

        //

        protected override DbProviderFactory? DbProviderFactory => TestProviderFactory.Instance;

        //

#if !NET35
        public override async Task OpenAsync(CancellationToken cancellationToken)
        {
            await base.OpenAsync(cancellationToken).ConfigureAwait(false);
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }

#if NET
        protected override async ValueTask<DbTransaction> BeginDbTransactionAsync(IsolationLevel isolationLevel, CancellationToken cancellationToken)
        {
            var trans = await base.BeginDbTransactionAsync(isolationLevel, cancellationToken).ConfigureAwait(false);
            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
            return trans;
        }

        public override bool CanCreateBatch => true;

        public int CreateBatchCount { get; private set; }

        protected override DbBatch CreateDbBatch()
        {
            CreateBatchCount++;
            return new TestBatch { Connection = this };
        }

        public override async Task CloseAsync()
        {
            await base.CloseAsync().ConfigureAwait(false);
            await Task.Delay(10).ConfigureAwait(false);
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync().ConfigureAwait(false);
            await Task.Delay(10).ConfigureAwait(false);
        }
#endif
#endif

        //

        public bool IsDisposed { get; private set; }

        public Exception? DisposeException { get; set; }

        // false の場合、Dispose で StateChange を発生させずに閉じる (StateChange を発生させないプロバイダーの再現用)。
        public bool RaisesStateChangeOnDispose { get; set; } = true;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (RaisesStateChangeOnDispose)
                    Close();
                else
                    _state = ConnectionState.Closed;
                IsDisposed = true;
            }

            base.Dispose(disposing);

            if (disposing && DisposeException is not null)
                throw DisposeException;
        }
    }
}
