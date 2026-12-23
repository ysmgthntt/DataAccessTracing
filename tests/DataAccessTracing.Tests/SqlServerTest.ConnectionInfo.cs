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
    {
        // OnConnectionOpened は内部の接続の StateChange の中で通知されるため、その時点で実際の値を取得できることを確認する。
        [Fact]
        public void ConnectionInfoHasDataSourceAndDatabase()
        {
            var opened = new List<(string? DataSource, string? Database)>();
            var closed = new List<(string? DataSource, string? Database)>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => opened.Add((info.DataSource, info.Database)),
                ConnectionClosed = (info) => closed.Add((info.DataSource, info.Database)),
            };

            using DbConnection connection = new TracingProviderFactory(SqlClientFactory.Instance, traceHandler).CreateConnection()!;
            connection.ConnectionString = ConnectionString;
            connection.Open();
            connection.ChangeDatabase("tempdb");
            Assert.Equal("tempdb", connection.Database);
            connection.Close();

            var builder = new SqlConnectionStringBuilder(ConnectionString);
            Assert.Equal((builder.DataSource, builder.InitialCatalog), Assert.Single(opened));
            Assert.Equal((builder.DataSource, builder.InitialCatalog), Assert.Single(closed));
        }
    }
}
