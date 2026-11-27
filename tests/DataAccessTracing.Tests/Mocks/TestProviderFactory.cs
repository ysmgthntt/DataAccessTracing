using System.Data;
using System.Data.Common;

namespace DataAccessTracing.Tests.Mocks
{
    internal sealed class TestProviderFactory : DbProviderFactory
    {
        public static readonly TestProviderFactory Instance = new();

        public TestProviderFactory() { }

        public DataTable? ExecuteReaderDataTable { get; set; }

        public override DbConnection? CreateConnection() => new TestConnection() { ExecuteReaderDataTable = ExecuteReaderDataTable };

        public override DbCommand? CreateCommand() => new TestCommand() { ExecuteReaderDataTable = ExecuteReaderDataTable };

        public override DbDataAdapter CreateDataAdapter() => new TestDataAdapter();

        public bool WithDeriveParameters { get; set; }

        public override DbCommandBuilder? CreateCommandBuilder()
            => WithDeriveParameters ? new TestCommandBuilderWithDeriveParameters() : new TestCommandBuilder();
    }
}
