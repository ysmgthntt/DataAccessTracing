using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable IDE0039

namespace DataAccessTracing.Tests
{
    public partial class TracingCommandTest
    {
        [Fact]
        public void DisposeTest()
        {
            var traceHandler = new TestTraceHandler();
#pragma warning disable CA2000
            var innerCommand = new TestCommand();
#pragma warning restore CA2000
            var tracingCommand = new TracingCommand(innerCommand, traceHandler);
            using var cnn = new TestConnection();
            using var tracingConnection = new TracingConnection(cnn, traceHandler);
            Assert.False(innerCommand.IsDisposed);
            tracingCommand.Dispose();
            Assert.True(innerCommand.IsDisposed);
        }

        [Fact]
#if LIBRARY_NET
        public async Task DisposeAsyncTest()
        {
            var traceHandler = new TestTraceHandler();
#pragma warning disable CA2000
            var innerCommand = new TestCommand();
#pragma warning restore CA2000
            var tracingCommand = new TracingCommand(innerCommand, traceHandler);
            await using var cnn = new TestConnection();
            await using var tracingConnection = new TracingConnection(cnn, traceHandler);
            Assert.False(innerCommand.IsDisposed);
            await tracingCommand.DisposeAsync();
            Assert.True(innerCommand.IsDisposed);
        }
#else
        public void DisposeAsyncTest() { }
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
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.Command, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(nameof(TracingCommandTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var innerCommand = new TestCommand();
                var tracingCommand = new TracingCommand(innerCommand, traceHandler);
#pragma warning restore CA2000
                id = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
                using var cnn = new TestConnection();
                using var tracingConnection = new TracingConnection(cnn, traceHandler);
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                tracingCommand.Connection = tracingConnection;
                tracingCommand.ExecuteNonQuery();
                Assert.Equal(0, leakCount);
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }

        [Fact]
        public void Unused()
        {
            Func<DataAccessTraceHandler, TracingConnection> CreateOpenConnection = (traceHandler) =>
            {
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
#pragma warning restore CA2000
                var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                return tracingConnection;
            };

            DbObjectKind kind = DbObjectKind.CommandBuilder;
            int unusedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Equal(kind, info.Kind);
                    Assert.Equal(nameof(TracingCommandTest), info.CreationMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(Unused), info.CreationMethod?.Name);
                    if (info.Kind == DbObjectKind.Command)
                    {
                        var ci = Assert.IsType<CommandInfo>(info);
                        Assert.Equal("Unused Test", ci.CommandText);
                    }
                    unusedCount++;
                },
            };
            {
                var tracingConnection = CreateOpenConnection(traceHandler);
                var trans = tracingConnection.BeginTransaction();
                var tracingCommand = tracingConnection.CreateCommand();
                tracingCommand.Transaction = trans;

                tracingCommand.ExecuteNonQuery();

                Assert.Equal(0, unusedCount);
                tracingCommand.Dispose();
                Assert.Equal(0, unusedCount);
                trans.Dispose();
                Assert.Equal(0, unusedCount);
                tracingConnection.Dispose();
                Assert.Equal(0, unusedCount);
            }
            {
                var tracingConnection = CreateOpenConnection(traceHandler);
                var trans = tracingConnection.BeginTransaction();
                var tracingCommand = tracingConnection.CreateCommand();
                tracingCommand.Transaction = trans;
                tracingCommand.CommandText = "Unused Test";

                Assert.Equal(0, unusedCount);
                kind = DbObjectKind.Command;
                tracingCommand.Dispose();
                Assert.Equal(1, unusedCount);
                kind = DbObjectKind.Transaction;
                trans.Dispose();
                Assert.Equal(2, unusedCount);
                kind = DbObjectKind.Connection;
                tracingConnection.Dispose();
                Assert.Equal(3, unusedCount);
            }
        }

        [Fact]
#if LIBRARY_NET
        public async Task UnusedAsync()
        {
            static async Task<TracingConnection> CreateOpenConnection(DataAccessTraceHandler traceHandler)
            {
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
#pragma warning restore CA2000
                var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                tracingConnection.ConnectionString = "test";
                await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
                return tracingConnection;
            }

            DbObjectKind kind = DbObjectKind.CommandBuilder;
            int unusedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Equal(kind, info.Kind);
                    // トランザクションも、内部の接続の BeginDbTransactionAsync が中断する前に取得した呼び出し元になる。
                    var fullName = info.CreationMethod?.DeclaringType?.FullName;
                    Assert.True(fullName?.Contains(nameof(TracingCommandTest)) ?? false, fullName ?? "(null)");
                    Assert.True(fullName?.Contains(nameof(UnusedAsync)) ?? false, fullName ?? "(null)");
                    unusedCount++;
                },
            };
            {
                var tracingConnection = await CreateOpenConnection(traceHandler);
                var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);
                var tracingCommand = tracingConnection.CreateCommand();
                tracingCommand.Transaction = trans;

                await tracingCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

                Assert.Equal(0, unusedCount);
                await tracingCommand.DisposeAsync();
                Assert.Equal(0, unusedCount);
                await trans.DisposeAsync();
                Assert.Equal(0, unusedCount);
                await tracingConnection.DisposeAsync();
                Assert.Equal(0, unusedCount);
            }
            {
                var tracingConnection = await CreateOpenConnection(traceHandler);
                var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);
                var tracingCommand = tracingConnection.CreateCommand();
                tracingCommand.Transaction = trans;

                Assert.Equal(0, unusedCount);
                kind = DbObjectKind.Command;
                await tracingCommand.DisposeAsync();
                Assert.Equal(1, unusedCount);
                kind = DbObjectKind.Transaction;
                await trans.DisposeAsync();
                Assert.Equal(2, unusedCount);
                kind = DbObjectKind.Connection;
                await tracingConnection.DisposeAsync();
                Assert.Equal(3, unusedCount);
            }
        }
#else
        public void UnusedAsync() { }
#endif

        [Fact]
        public void UnusedWithLoop()
        {
            static TracingConnection CreateOpenConnection(DataAccessTraceHandler traceHandler)
            {
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
#pragma warning restore CA2000
                var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                return tracingConnection;
            }

            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Fail();
                },
            };

            var tracingConnection = CreateOpenConnection(traceHandler);
            var trans = tracingConnection.BeginTransaction();

            var insertCommand = CreateCommandForTest(tracingConnection);
            var updateCommand = CreateCommandForTest(tracingConnection);
            var deleteCommand = CreateCommandForTest(tracingConnection);
            insertCommand.Transaction = trans;
            updateCommand.Transaction = trans;
            deleteCommand.Transaction = trans;

            List<int> updateTargetList = [1];
            foreach (var data in updateTargetList)
            {
                switch (data)
                {
                    case 0:
                        insertCommand.ExecuteNonQuery();
                        Assert.Fail();
                        break;
                    case 1:
                        updateCommand.ExecuteNonQuery();
                        break;
                    case 2:
                        deleteCommand.ExecuteNonQuery();
                        Assert.Fail();
                        break;
                }
            }

            insertCommand.Dispose();
            updateCommand.Dispose();
            deleteCommand.Dispose();
            trans.Dispose();
            tracingConnection.Dispose();
        }

        [Fact]
#if LIBRARY_NET
        public async Task UnusedWithLoopAsync()
        {
            static async Task<TracingConnection> CreateOpenConnection(DataAccessTraceHandler traceHandler)
            {
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
#pragma warning restore CA2000
                var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                tracingConnection.ConnectionString = "test";
                await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
                return tracingConnection;
            }

            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Fail();
                },
            };

            var tracingConnection = await CreateOpenConnection(traceHandler);
            var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);

            var insertCommand = CreateCommandForTest(tracingConnection);
            var updateCommand = CreateCommandForTest(tracingConnection);
            var deleteCommand = CreateCommandForTest(tracingConnection);
            insertCommand.Transaction = trans;
            updateCommand.Transaction = trans;
            deleteCommand.Transaction = trans;

            List<int> updateTargetList = [1];
            foreach (var data in updateTargetList)
            {
                switch (data)
                {
                    case 0:
                        await insertCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                        Assert.Fail();
                        break;
                    case 1:
                        await updateCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                        break;
                    case 2:
                        await deleteCommand.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                        Assert.Fail();
                        break;
                }
            }

            await insertCommand.DisposeAsync();
            await updateCommand.DisposeAsync();
            await deleteCommand.DisposeAsync();
            await trans.DisposeAsync();
            await tracingConnection.DisposeAsync();
        }
#else
        public void UnusedWithLoopAsync() { }
#endif
    }
}
