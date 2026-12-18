using System.Data.Common;
using DataAccessTracing.Tests.Mocks;
#if !NET35
using Microsoft.Data.SqlClient;
#else
using System.Data.SqlClient;
#endif

namespace DataAccessTracing.Tests
{
    public partial class SqlServerTest
#if !NET35
        (SqlServerFixture fixture) : IClassFixture<SqlServerFixture>
#else
        : IUseFixture<DataAccessTracing.Tests.Net35.SqlServerFixture>
#endif
    {
#if !NET35
        private string ConnectionString { get; } = fixture.ConnectionString;
#else
        private string ConnectionString { get; set; } = "";
        public void SetFixture(DataAccessTracing.Tests.Net35.SqlServerFixture fixture)
        {
            ConnectionString = fixture.ConnectionString;
        }
#endif

        private void RunWithProviders(Action<DbProviderFactory, DbConnection, DbTransaction> test, TestTraceHandler? traceHandler = null)
        {
            DbProviderFactory[] factories =
            [
                SqlClientFactory.Instance,
                traceHandler is null
                    ? new TracingProviderFactory(SqlClientFactory.Instance)
                    : new TracingProviderFactory(SqlClientFactory.Instance, traceHandler),
            ];

            foreach (var factory in factories)
            {
                using var connection = factory.CreateConnection()!;
                connection.ConnectionString = ConnectionString;
                connection.Open();
                using var transaction = connection.BeginTransaction();
                using (var setup = connection.CreateCommand())
                {
                    setup.Transaction = transaction;
                    setup.CommandText = @"
                        CREATE TABLE CommandBuilderTestRows (
                            Id INT NOT NULL PRIMARY KEY,
                            Name NVARCHAR(50) NULL
                        );
                        INSERT INTO CommandBuilderTestRows (Id, Name)
                        VALUES (1, N'Original'), (2, N'Delete');";
                    setup.ExecuteNonQuery();
                }

                test(factory, connection, transaction);
                transaction.Rollback();
            }
        }
    }
}
