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

        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            Validate();
            ExecuteAction?.Invoke();
            if (ThrowException is not null)
                throw ThrowException;
            if (ExecuteReaderDataTable is null)
                return new TestDataReader(null!, (TestConnection?)Connection, behavior);
            else
#pragma warning disable CA2000
                return new TestDataReader(new DataTableReader(ExecuteReaderDataTable), (TestConnection?)Connection, behavior);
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
                return new TestDataReader(null!, (TestConnection?)Connection, behavior);
            else
#pragma warning disable CA2000
                return new TestDataReader(new DataTableReader(ExecuteReaderDataTable), (TestConnection?)Connection, behavior);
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
