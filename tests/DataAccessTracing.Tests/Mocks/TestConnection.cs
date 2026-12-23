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

        private string _database = "TestDatabase";
        public override string Database => DatabaseException is null ? _database : throw DatabaseException;

        public override string DataSource => DataSourceException is null ? "TestDataSource" : throw DataSourceException;

        public Exception? DatabaseException { get; set; }

        public Exception? DataSourceException { get; set; }

        public override string ServerVersion => "1.2.3";

        public override int ConnectionTimeout => 42;

        private ConnectionState _state = ConnectionState.Closed;
        public override ConnectionState State => _state;

        // 転送の確認用に、データベースの変更やスキーマの取得などの操作を記録する。非同期版は同期版と区別して記録する。
        public List<string> Operations { get; } = [];

        public override void ChangeDatabase(string databaseName)
        {
            Operations.Add($"ChangeDatabase {databaseName}");
            _database = databaseName;
        }

        // 返した DataTable が呼び出し元に返ることを確認できるよう、操作をテーブル名にする。
        private DataTable RecordGetSchema(string operation)
        {
            Operations.Add(operation);
            return new DataTable(operation);
        }

        public override DataTable GetSchema() => RecordGetSchema("GetSchema");

        public override DataTable GetSchema(string collectionName) => RecordGetSchema($"GetSchema {collectionName}");

        public override DataTable GetSchema(string collectionName, string?[] restrictionValues)
            => RecordGetSchema($"GetSchema {collectionName} {string.Join(",", restrictionValues)}");

        public System.Transactions.Transaction? EnlistedTransaction { get; private set; }

        public override void EnlistTransaction(System.Transactions.Transaction? transaction) => EnlistedTransaction = transaction;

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

        // 状態を変えずに StateChange だけを発生させる。 Close を通知せずに Open を再度通知するプロバイダーなどの再現用。
        public void RaiseStateChange(ConnectionState originalState, ConnectionState currentState)
            => OnStateChange(new StateChangeEventArgs(originalState, currentState));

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

#if LIBRARY_NET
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

        // 非同期版の操作で受け取ったキャンセルトークン。
        public List<CancellationToken> CancellationTokens { get; } = [];

        public override Task ChangeDatabaseAsync(string databaseName, CancellationToken cancellationToken = default)
        {
            Operations.Add($"ChangeDatabaseAsync {databaseName}");
            CancellationTokens.Add(cancellationToken);
            _database = databaseName;
            return Task.CompletedTask;
        }

        private Task<DataTable> RecordGetSchemaAsync(string operation, CancellationToken cancellationToken)
        {
            CancellationTokens.Add(cancellationToken);
            return Task.FromResult(RecordGetSchema(operation));
        }

        public override Task<DataTable> GetSchemaAsync(CancellationToken cancellationToken = default)
            => RecordGetSchemaAsync("GetSchemaAsync", cancellationToken);

        public override Task<DataTable> GetSchemaAsync(string collectionName, CancellationToken cancellationToken = default)
            => RecordGetSchemaAsync($"GetSchemaAsync {collectionName}", cancellationToken);

        public override Task<DataTable> GetSchemaAsync(string collectionName, string?[] restrictionValues, CancellationToken cancellationToken = default)
            => RecordGetSchemaAsync($"GetSchemaAsync {collectionName} {string.Join(",", restrictionValues)}", cancellationToken);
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
