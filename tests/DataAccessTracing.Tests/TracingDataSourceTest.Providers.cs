#if LIBRARY_NET
using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataSourceTest
    {
        [Fact]
        public async Task FactoryWrapsDataSourceAndCallsProviderOverrides()
        {
            var innerFactory = new DataSourceProviderFactory();
            var opened = new List<ConnectionInfo>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = info => opened.Add(info),
                ConnectionClosed = _ => { },
            };
            var factory = new TracingProviderFactory(innerFactory, handler);
            using var source = Assert.IsType<TracingDataSource>(factory.CreateDataSource("input"));
            var inner = Assert.IsType<TestDataSource>(innerFactory.LastDataSource);
            Assert.Equal("input", innerFactory.ConnectionString);
            Assert.Equal(inner.ConnectionString, source.ConnectionString);

            using var closed = Assert.IsType<TracingConnection>(source.CreateConnection());
            Assert.Equal(ConnectionState.Closed, closed.State);
            Assert.IsType<TestConnection>(closed.InnerConnection);
            Assert.Same(factory, DbProviderFactories.GetFactory(closed));
            using var openedConnection = Assert.IsType<TracingConnection>(source.OpenConnection());
            using var asyncConnection = Assert.IsType<TracingConnection>(await source.OpenConnectionAsync(TestContext.Current.CancellationToken));
            Assert.Equal(ConnectionState.Open, openedConnection.State);
            Assert.Equal(ConnectionState.Open, asyncConnection.State);
            Assert.Equal(2, opened.Count);
            Assert.Same(openedConnection.Info, opened[0]);
            Assert.Same(asyncConnection.Info, opened[1]);
            Assert.Equal(1, inner.CreateConnectionCount);
            Assert.Equal(1, inner.OpenConnectionCount);
            Assert.Equal(1, inner.OpenConnectionAsyncCount);
            Assert.Equal(TestContext.Current.CancellationToken, inner.CancellationToken);
        }

        [Fact]
        public void FactoryWrapsCustomDataSourceOnEveryCall()
        {
            var innerFactory = new DataSourceProviderFactory();
            var factory = new TracingProviderFactory(innerFactory, new TestTraceHandler());
            using var first = Assert.IsType<TracingDataSource>(factory.CreateDataSource("first"));
            var firstInner = innerFactory.LastDataSource;

            // 2 回目以降は初回の判定結果を使い、内部のデータソースを破棄せずにラップする。
            using var second = Assert.IsType<TracingDataSource>(factory.CreateDataSource("second"));
            var secondInner = Assert.IsType<TestDataSource>(innerFactory.LastDataSource);
            Assert.NotSame(firstInner, secondInner);
            Assert.Equal("second", innerFactory.ConnectionString);
            Assert.Equal(0, secondInner.DisposeCount);
        }

        [Fact]
        public async Task InheritedOpenImplementationsAreDispatched()
        {
            var handler = new TestTraceHandler { ConnectionOpened = _ => { }, ConnectionClosed = _ => { } };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new DefaultTestDataSource();
            using var source = new TracingDataSource(inner, factory);
            using var connection = source.OpenConnection();
            using var asyncConnection = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
            Assert.IsType<TracingConnection>(connection);
            Assert.IsType<TracingConnection>(asyncConnection);
            Assert.Equal(ConnectionState.Open, connection.State);
            Assert.Equal(ConnectionState.Open, asyncConnection.State);
        }

        [Fact]
        public void InheritedCommandImplementationExecutes()
        {
            var executing = new List<string>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => executing.Add(info.CommandText),
                CommandExecuted = _ => { },
            };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var inner = new DefaultTestDataSource();
            using var source = new TracingDataSource(inner, factory);
            using var command = source.CreateCommand("SELECT 1");
            Assert.Equal(0, command.ExecuteNonQuery());
            Assert.Equal("SELECT 1", Assert.Single(executing));
        }

        [Fact]
        public void NpgsqlDataSourceCreatesTracingObjects()
        {
            var factory = new TracingProviderFactory(Npgsql.NpgsqlFactory.Instance, new TestTraceHandler());
            using var source = factory.CreateDataSource("Host=localhost;Database=test");
            Assert.IsType<TracingDataSource>(source);
            using var connection = source.CreateConnection();
            using var command = source.CreateCommand("SELECT 1");
            using var batch = source.CreateBatch();
            Assert.IsType<TracingConnection>(connection);
            Assert.Equal("SELECT 1", Assert.IsType<TracingCommand>(command).CommandText);
            Assert.IsType<TracingBatch>(batch);
            Assert.IsType<Npgsql.NpgsqlBatchCommand>(batch.CreateBatchCommand());
        }
    }
}
#endif
