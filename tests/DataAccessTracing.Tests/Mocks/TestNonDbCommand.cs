using System.Data;
using System.Diagnostics.CodeAnalysis;

namespace DataAccessTracing.Tests.Mocks
{
    // DbCommand を継承しない IDbCommand。処理は指定したコマンドに任せる。 DataAdapter には IDbDataAdapter を通してだけ設定できる。
    internal sealed class TestNonDbCommand(IDbCommand command) : IDbCommand
    {
#if NET
        [AllowNull]
#endif
        public string CommandText { get => command.CommandText; set => command.CommandText = value; }
        public int CommandTimeout { get => command.CommandTimeout; set => command.CommandTimeout = value; }
        public CommandType CommandType { get => command.CommandType; set => command.CommandType = value; }
        public IDbConnection? Connection { get => command.Connection; set => command.Connection = value; }
        public IDataParameterCollection Parameters => command.Parameters;
        public IDbTransaction? Transaction { get => command.Transaction; set => command.Transaction = value; }
        public UpdateRowSource UpdatedRowSource { get => command.UpdatedRowSource; set => command.UpdatedRowSource = value; }

        public void Cancel() => command.Cancel();
        public IDbDataParameter CreateParameter() => command.CreateParameter();
        public void Dispose() => command.Dispose();
        public int ExecuteNonQuery() => command.ExecuteNonQuery();
        public IDataReader ExecuteReader() => command.ExecuteReader();
        public IDataReader ExecuteReader(CommandBehavior behavior) => command.ExecuteReader(behavior);
        public object? ExecuteScalar() => command.ExecuteScalar();
        public void Prepare() => command.Prepare();
    }
}
