using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable IDE0039

namespace DataAccessTracing.Tests
{
    public partial class TracingConnectionTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        [Fact]
        public void Constructor()
        {
            // for CallerMethod
            Func<DbConnection, DataAccessTraceHandler, TracingProviderFactory?, TracingConnection> CreateTracingConnection = (innerConnection, traceHandler, factory)
               => new(innerConnection, new TracingContext(traceHandler), factory);

            int openCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    Assert.Equal(DbObjectKind.Connection, info.Kind);
                    Assert.Equal(nameof(TracingConnectionTest), info.CreationMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(Constructor), info.CreationMethod?.Name);
                    openCount++;
                },
                ConnectionClosed = (_) => { },
            };
            using var closedConnection = new TestConnection();
            using var c1 = CreateTracingConnection(closedConnection, traceHandler, null);
            Assert.Equal(0, openCount);
            Assert.Equal(closedConnection, c1.InnerConnection);

            using var openedConnection = new TestConnection(true);
            using var c2 = CreateTracingConnection(openedConnection, traceHandler, null);
            Assert.Equal(1, openCount);
            Assert.Equal(openedConnection, c2.InnerConnection);
        }

        [Fact]
        public void PropertiesAndOperationsAreForwarded()
        {
            using var inner = new TestConnection();
            using var connection = new TracingConnection(inner, new TestTraceHandler());

            connection.ConnectionString = "first";
            Assert.Equal("first", inner.ConnectionString);
            inner.ConnectionString = "second";
            Assert.Equal("second", connection.ConnectionString);
            Assert.Equal(42, connection.ConnectionTimeout);
            Assert.Equal("TestDatabase", connection.Database);
            Assert.Equal("TestDataSource", connection.DataSource);
            Assert.Equal("1.2.3", connection.ServerVersion);

            connection.ChangeDatabase("OtherDatabase");
            Assert.Equal("OtherDatabase", connection.Database);
            Assert.Equal("GetSchema", connection.GetSchema().TableName);
            Assert.Equal("GetSchema Users", connection.GetSchema("Users").TableName);
            Assert.Equal("GetSchema Users a,b", connection.GetSchema("Users", ["a", "b"]).TableName);
            Assert.Equal(["ChangeDatabase OtherDatabase", "GetSchema", "GetSchema Users", "GetSchema Users a,b"], inner.Operations);

            using var transaction = new System.Transactions.CommittableTransaction();
            connection.EnlistTransaction(transaction);
            Assert.Same(transaction, inner.EnlistedTransaction);
        }

#if LIBRARY_NET
        [Fact]
        public async Task AsyncOperationsAreForwarded()
        {
            await using var inner = new TestConnection();
            await using var connection = new TracingConnection(inner, new TestTraceHandler());
            var cancellationToken = TestContext.Current.CancellationToken;

            await connection.ChangeDatabaseAsync("OtherDatabase", cancellationToken);
            Assert.Equal("OtherDatabase", connection.Database);
            Assert.Equal("GetSchemaAsync", (await connection.GetSchemaAsync(cancellationToken)).TableName);
            Assert.Equal("GetSchemaAsync Users", (await connection.GetSchemaAsync("Users", cancellationToken)).TableName);
            Assert.Equal("GetSchemaAsync Users a,b", (await connection.GetSchemaAsync("Users", ["a", "b"], cancellationToken)).TableName);
            Assert.Equal(["ChangeDatabaseAsync OtherDatabase", "GetSchemaAsync", "GetSchemaAsync Users", "GetSchemaAsync Users a,b"], inner.Operations);
            Assert.Equal([cancellationToken, cancellationToken, cancellationToken, cancellationToken], inner.CancellationTokens);
        }
#endif
    }
}
