using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestCommand : DbCommand
    {
#if NET
        [AllowNull]
#endif
        public override string CommandText { get; set; } = "";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        public Action<DbConnection?>? SettingConnection;
        protected override DbConnection? DbConnection
        {
            get;
            set
            {
                SettingConnection?.Invoke(value);
                field = value;
            }
        }

        protected override DbParameterCollection DbParameterCollection { get; } = new TestParameterCollection();

        public Action<DbTransaction?>? SettingTransaction;
        protected override DbTransaction? DbTransaction
        {
            get;
            set
            {
                SettingTransaction?.Invoke(value);
                field = value;
            }
        }

        public override void Cancel()
        { }

        public Action? ExecuteAction;
        public Exception? ThrowException;

        public int ExecuteNonQueryResult;

        public override int ExecuteNonQuery()
        {
            Validate();
            ExecuteAction?.Invoke();
            if (ThrowException is not null)
                throw ThrowException;
            return ExecuteNonQueryResult;
        }

        public object ExecuteScalarResult = null!;

        public override object ExecuteScalar()
        {
            Validate();
            ExecuteAction?.Invoke();
            if (ThrowException is not null)
                throw ThrowException;
            return ExecuteScalarResult;
        }

        public override void Prepare()
        { }

        protected override DbParameter CreateDbParameter() => new TestParameter();

        public DataTable? ExecuteReaderDataTable;

        // 最後に作成した DataReader。破棄されたかどうかの確認に使用する。
        public TestDataReader? LastReader { get; private set; }

        // 作成する DataReader の Dispose 時に throw する例外。
        public Exception? ReaderDisposeException;

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            Validate();
            ExecuteAction?.Invoke();
            if (ThrowException is not null)
                throw ThrowException;
            if (ExecuteReaderDataTable is null)
                return LastReader = new TestDataReader(null!, (TestConnection?)Connection, behavior) { DisposeException = ReaderDisposeException };
            else
#pragma warning disable CA2000
                return LastReader = new TestDataReader(new DataTableReader(ExecuteReaderDataTable), (TestConnection?)Connection, behavior) { DisposeException = ReaderDisposeException };
#pragma warning restore CA2000
        }

#if !NET35
        public override async Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken)
        {
            Validate();
            ExecuteAction?.Invoke();
            if (ThrowException is not null)
                throw ThrowException;
            return ExecuteNonQueryResult;
        }

        public override async Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken)
        {
            Validate();
            ExecuteAction?.Invoke();
            if (ThrowException is not null)
                throw ThrowException;
            return ExecuteScalarResult;
        }

        protected override async Task<DbDataReader> ExecuteDbDataReaderAsync(CommandBehavior behavior, CancellationToken cancellationToken)
        {
            Validate();
            ExecuteAction?.Invoke();
            if (ThrowException is not null)
                throw ThrowException;
            if (ExecuteReaderDataTable is null)
                return LastReader = new TestDataReader(null!, (TestConnection?)Connection, behavior) { DisposeException = ReaderDisposeException };
            else
#pragma warning disable CA2000
                return LastReader = new TestDataReader(new DataTableReader(ExecuteReaderDataTable), (TestConnection?)Connection, behavior) { DisposeException = ReaderDisposeException };
#pragma warning restore CA2000
        }
#endif

        //

        public bool IsDisposed { get; set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                IsDisposed = true;

            base.Dispose(disposing);
        }

        //

        void Validate()
        {
            if (Connection is not TestConnection || Connection.State != ConnectionState.Open)
                throw new InvalidOperationException();
            (Transaction as TestTransaction)?.CheckAvailable();
        }
    }
}
