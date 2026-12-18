using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataReaderTest
    {
        [Fact]
        public void ForeachCloseConnectionAndEarlyExit()
        {
            foreach (var behavior in new[]
            {
                CommandBehavior.Default,
                CommandBehavior.SingleResult,
                CommandBehavior.CloseConnection,
                CommandBehavior.CloseConnection | CommandBehavior.SingleResult,
            })
            {
                foreach (bool earlyExit in new[] { false, true })
                {
                    using var table = new DataTable();
                    table.Columns.Add("value", typeof(int));
                    table.Rows.Add(10);
                    table.Rows.Add(20);
                    using var connection = new TestConnection(true);
                    var closed = new List<DataReaderInfo>();
                    var unused = new List<DbObjectInfo>();
                    var handler = new TestTraceHandler
                    {
                        DataReaderClosed = info => closed.Add(info),
                        UnusedObjectDetected = info => unused.Add(info),
                    };
                    var context = new TracingContext(handler);
                    using var innerReader = new TestDataReader(table.CreateDataReader(), connection, behavior);
                    bool closesOnCompletion = (behavior & CommandBehavior.CloseConnection) != 0 && !earlyExit;
                    int rowsRead = 0;

                    using (var reader = new TracingDataReader(innerReader, context, null, Guid.NewGuid(), null, behavior, null))
                    {
                        foreach (IDataRecord row in reader)
                        {
                            Assert.Equal(rowsRead == 0 ? 10 : 20, row.GetInt32(0));
                            rowsRead++;
                            if (earlyExit)
                                break;
                        }

                        Assert.Equal(closesOnCompletion, reader.IsClosed);
                        Assert.Equal(closesOnCompletion ? ConnectionState.Closed : ConnectionState.Open, connection.State);
                        Assert.Equal(closesOnCompletion ? 1 : 0, closed.Count);
                        Assert.False(innerReader.IsDisposed);
                    }

                    Assert.Equal(earlyExit ? 1 : 2, rowsRead);
                    Assert.True(innerReader.IsDisposed);
                    var info = Assert.Single(closed);
                    Assert.Equal(rowsRead, info.RowCount);
                    Assert.Empty(unused);
                    Assert.Equal((behavior & CommandBehavior.CloseConnection) != 0 ? ConnectionState.Closed : ConnectionState.Open, connection.State);
                }
            }
        }

        [Fact]
        public void Close()
        {
            using DataTable dt = CreateReaderTable(1, DBNull.Value);
            int readerCloseCount = 0;
            TestTraceHandler traceHandler = CreateReaderHandler(_ => readerCloseCount++);

            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            tracingCommand.Connection = tracingConnection;
            cmd.ExecuteReaderDataTable = dt;
            using (var dr = tracingCommand.ExecuteReader())
            {
                while (dr.Read())
                    ;
                Assert.Equal(0, readerCloseCount);
                dr.Close();
                Assert.Equal(1, readerCloseCount);
            }
            Assert.Equal(1, readerCloseCount);
        }

        [Fact]
#if LIBRARY_NET
        public async Task CloseAsync()
        {
            using DataTable dt = CreateReaderTable(1, DBNull.Value);
            int readerCloseCount = 0;
            TestTraceHandler traceHandler = CreateReaderHandler(_ => readerCloseCount++);

            await using var c = new TestConnection();
            await using var tracingConnection = new TracingConnection(c, traceHandler);
            await using var cmd = new TestCommand();
            await using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            tracingCommand.Connection = tracingConnection;
            cmd.ExecuteReaderDataTable = dt;
            await using (var dr = await tracingCommand.ExecuteReaderAsync(TestContext.Current.CancellationToken))
            {
                while (await dr.ReadAsync(TestContext.Current.CancellationToken))
                    ;
                Assert.Equal(0, readerCloseCount);
                await dr.CloseAsync();
                Assert.Equal(1, readerCloseCount);
            }
            Assert.Equal(1, readerCloseCount);
        }
#else
        public void CloseAsync() { }
#endif

        [Fact]
        public void DisposeTest()
        {
            TestTraceHandler traceHandler = CreateReaderHandler(_ => { });
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var tracingCommand = tracingConnection.CreateCommand();
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            var tracingDataReader = tracingCommand.ExecuteReader();
            var innerDataReader = tracingDataReader.GetPrivateFieldValue<TestDataReader>("_innerReader")!;
            Assert.False(innerDataReader.IsDisposed);
            tracingDataReader.Dispose();
            Assert.True(innerDataReader.IsDisposed);
        }

        [Fact]
#if LIBRARY_NET
        public async Task DisposeAsyncTest()
        {
            TestTraceHandler traceHandler = CreateReaderHandler(_ => { });
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var tracingCommand = tracingConnection.CreateCommand();
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            var tracingDataReader = tracingCommand.ExecuteReader();
            var innerDataReader = tracingDataReader.GetPrivateFieldValue<TestDataReader>("_innerReader")!;
            Assert.False(innerDataReader.IsDisposed);
            await tracingDataReader.DisposeAsync();
            Assert.True(innerDataReader.IsDisposed);
        }
#else
        public void DisposeAsyncTest() { }
#endif

        [Fact]
        public void DisposeWithCloseConnection()
        {
            int leakCount = 0;
            void Test(CommandBehavior commandBehavior)
            {
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    CommandExecuting = (_) => { },
                    CommandExecuted = (_) => { },
                    DataReaderClosed = (_) => { },
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.Connection, info.Kind);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var c = new TestConnection();
                var tracingConnection = new TracingConnection(c, traceHandler);
#pragma warning restore CA2000
                using var tracingCommand = tracingConnection.CreateCommand();
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                using var tracingDataReader = tracingCommand.ExecuteReader(commandBehavior);
                Assert.Equal(0, leakCount);
            }
            Test(CommandBehavior.CloseConnection);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);

            Test(CommandBehavior.Default);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);

            leakCount = 0;
            Test(CommandBehavior.CloseConnection | CommandBehavior.SingleResult);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);

            leakCount = 0;
            Test(CommandBehavior.SingleResult | CommandBehavior.SingleRow);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }

        [Fact]
#if LIBRARY_NET
        public async Task DisposeAsyncWithCloseConnection()
        {
            int leakCount = 0;
            async Task Test(CommandBehavior commandBehavior)
            {
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    CommandExecuting = (_) => { },
                    CommandExecuted = (_) => { },
                    DataReaderClosed = (_) => { },
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.Connection, info.Kind);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var c = new TestConnection();
                var tracingConnection = new TracingConnection(c, traceHandler);
#pragma warning restore CA2000
                await using var tracingCommand = tracingConnection.CreateCommand();
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                await using var tracingDataReader = await tracingCommand.ExecuteReaderAsync(commandBehavior);
                Assert.Equal(0, leakCount);
            }
            await Test(CommandBehavior.CloseConnection);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);

            await Test(CommandBehavior.Default);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);

            leakCount = 0;
            await Test(CommandBehavior.CloseConnection | CommandBehavior.SingleResult);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);

            leakCount = 0;
            await Test(CommandBehavior.SingleResult | CommandBehavior.SingleRow);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }
#else
        public void DisposeAsyncWithCloseConnection() { }
#endif

        [Fact]
        public void DisposeLeak()
        {
            int leakCount = 0;
            void Test()
            {
                Guid id = default;
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    CommandExecuting = (_) => { },
                    CommandExecuted = (_) => { },
                    DataReaderClosed = (_) => { },
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.DataReader, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(nameof(TracingDataReaderTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
                using var innerConnection = new TestConnection();
                using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                using var tracingCommand = tracingConnection.CreateCommand();
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                var tracingDataReader = tracingCommand.ExecuteReader();
                var info = tracingDataReader.GetPrivateFieldValue<DataReaderInfo>("_info");
                id = info?.Id ?? default;
                tracingDataReader.Close();
                Assert.Equal(0, leakCount);
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }
    }
}
