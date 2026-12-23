using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingConnectionTest
    {
        [Fact]
        public void DataSourceAndDatabase()
        {
            var opened = new List<(string? DataSource, string? Database)>();
            var closed = new List<(string? DataSource, string? Database)>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => opened.Add((info.DataSource, info.Database)),
                ConnectionClosed = (info) => closed.Add((info.DataSource, info.Database)),
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            Assert.Null(connection.Info.DataSource);
            Assert.Null(connection.Info.Database);

            connection.Open();
            Assert.Equal(("TestDataSource", "TestDatabase"), Assert.Single(opened));

            // Close 後も、どこに接続していたかを参照できる。
            connection.Close();
            Assert.Equal(("TestDataSource", "TestDatabase"), Assert.Single(closed));
            Assert.Equal("TestDataSource", connection.Info.DataSource);
            Assert.Equal("TestDatabase", connection.Info.Database);
        }

        [Fact]
        public void DatabaseIsCapturedOnEachOpen()
        {
            var opened = new List<string?>();
            var closed = new List<string?>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => opened.Add(info.Database),
                ConnectionClosed = (info) => closed.Add(info.Database),
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            connection.Open();
            // Open の後にデータベースを切り替えても、次の Open までは変わらない。
            connection.ChangeDatabase("AnotherDatabase");
            Assert.Equal("AnotherDatabase", connection.Database);
            Assert.Equal("TestDatabase", connection.Info.Database);
            connection.Close();
            connection.Open();
            connection.Close();

            Assert.Equal(["TestDatabase", "AnotherDatabase"], opened);
            Assert.Equal(["TestDatabase", "AnotherDatabase"], closed);
        }

        [Fact]
        public void DataSourceAndDatabaseOfAlreadyOpenedConnection()
        {
            var opened = new List<(string? DataSource, string? Database)>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => opened.Add((info.DataSource, info.Database)),
                ConnectionClosed = (_) => { },
            };

            using var innerConnection = new TestConnection(true);
            using var connection = new TracingConnection(innerConnection, traceHandler);
            Assert.Equal(("TestDataSource", "TestDatabase"), Assert.Single(opened));
        }

        // プロバイダーが取得時に例外を投げても、接続の Open には影響しない。
        [Fact]
        public void DataSourceAndDatabaseAreNullWhenProviderThrows()
        {
            var opened = new List<(string? DataSource, string? Database)>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => opened.Add((info.DataSource, info.Database)),
                ConnectionClosed = (_) => { },
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            connection.Open();
            connection.Close();

            // 取得できなかった方だけが null になり、前回の Open の値も残らない。
            innerConnection.DataSourceException = new NotSupportedException();
            connection.Open();
            Assert.Equal(System.Data.ConnectionState.Open, connection.State);
            connection.Close();

            innerConnection.DataSourceException = null;
            innerConnection.DatabaseException = new NullReferenceException();
            connection.Open();
            Assert.Equal(System.Data.ConnectionState.Open, connection.State);
            connection.Close();

            Assert.Equal([("TestDataSource", "TestDatabase"), (null, "TestDatabase"), ("TestDataSource", null)], opened);
        }
    }
}
