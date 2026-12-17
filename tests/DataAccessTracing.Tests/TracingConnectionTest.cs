using System.Data;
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

        private sealed class ConnectionTrace
        {
            private readonly TestStopwatch _stopwatch = new();
            private TimeSpan _duration;
            private Guid _id;
            private Guid _connectionId;
            private int _openCount;
            private int _closeCount;

            public TracingConnection CreateConnection(TestConnection inner)
            {
                var handler = new TestTraceHandler
                {
                    ConnectionOpened = OnOpened,
                    ConnectionClosed = OnClosed,
                };
                var connection = new TracingConnection(inner, handler, () => _stopwatch) { ConnectionString = "test" };
                CheckCounts(0, 0);
                return connection;
            }

            private void OnOpened(ConnectionInfo info)
            {
                if (_openCount > 0)
                {
                    Assert.Equal(_id, info.Id);
                    Assert.NotEqual(_connectionId, info.ConnectionId);
                }
                Assert.Equal(TimeSpan.Zero, info.Duration);
                _stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                Assert.Equal(TimeSpan.Zero, info.Duration);
                _id = info.Id;
                _connectionId = info.ConnectionId;
                _openCount++;
            }

            private void OnClosed(ConnectionInfo info)
            {
                Assert.Equal(_id, info.Id);
                Assert.Equal(_connectionId, info.ConnectionId);
                Assert.Equal(_duration, info.Duration);
                _stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                Assert.Equal(_duration, info.Duration);
                _closeCount++;
            }

            public void CheckCounts(int opened, int closed)
            {
                Assert.Equal(opened, _openCount);
                Assert.Equal(closed, _closeCount);
            }

            public void Advance(TracingConnection connection, int milliseconds)
            {
                _duration = TimeSpan.FromMilliseconds(milliseconds);
                _stopwatch.Advance(_duration);
                Assert.Equal(_duration, connection.Info.Duration);
            }
        }

        [Fact]
        public void OpenClose()
        {
            var trace = new ConnectionTrace();
            using var inner = new TestConnection();
            using TracingConnection connection = trace.CreateConnection(inner);
            for (int i = 0; i < 3; i++)
            {
                connection.Open();
                trace.CheckCounts(i + 1, i);
                trace.Advance(connection, 500 + (i * 200));

                connection.Close();
                trace.CheckCounts(i + 1, i + 1);
            }
        }

        [Fact]
        public void StateChangeSenderIsTracingConnection()
        {
            var events = new List<string>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => events.Add("Opened"),
                ConnectionClosed = (_) => events.Add("Closed"),
            };

            using var innerConnection = new TestConnection();
            var connection = new TracingConnection(innerConnection, traceHandler) { ConnectionString = "test" };
            StateChangeEventHandler handler = (sender, e) =>
            {
                Assert.Same(connection, sender);
                events.Add($"{e.OriginalState}->{e.CurrentState}");
            };
            connection.StateChange += handler;

            // トレースの通知の後に、利用者が登録したハンドラーが呼ばれる。
            connection.Open();
            connection.Close();
            Assert.Equal(new[] { "Opened", "Closed->Open", "Closed", "Open->Closed" }, events);

            // Dispose で発生する Close も通知される。
            events.Clear();
            connection.Open();
            connection.Dispose();
            Assert.Equal(new[] { "Opened", "Closed->Open", "Closed", "Open->Closed" }, events);

            // 登録を解除すると呼ばれない。
            using var innerConnection2 = new TestConnection();
            using var connection2 = new TracingConnection(innerConnection2, traceHandler) { ConnectionString = "test" };
            connection2.StateChange += handler;
            connection2.StateChange -= handler;
            events.Clear();
            connection2.Open();
            Assert.Equal(new[] { "Opened" }, events);
        }

        [Fact]
#if !NET35
        public async Task OpenCloseAsync()
        {
            var trace = new ConnectionTrace();
            using var inner = new TestConnection();
            using TracingConnection connection = trace.CreateConnection(inner);
            for (int i = 0; i < 3; i++)
            {
                await connection.OpenAsync(TestContext.Current.CancellationToken);
                trace.CheckCounts(i + 1, i);
                trace.Advance(connection, 600 + (i * 200));

#if LIBRARY_NET
                await connection.CloseAsync();
#else
                connection.Close();
#endif
                trace.CheckCounts(i + 1, i + 1);
            }
        }
#else
        public void OpenCloseAsync() { }
#endif

        [Fact]
        public void BeginTransaction()
        {
            int beginTransCount = 0;
            Guid connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (info) =>
                {
                    Assert.Equal(DbObjectKind.Transaction, info.Kind);
                    Assert.Equal(nameof(TracingConnectionTest), info.CreationMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(BeginTransaction), info.CreationMethod?.Name);
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    beginTransCount++;
                },
            };
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            Assert.Equal(0, beginTransCount);
            connectionId = tracingConnection.Info.ConnectionId;
            {
                using var trans = tracingConnection.BeginTransaction();
                Assert.Equal(1, beginTransCount);
                var tracingTrans = Assert.IsType<TracingTransaction>(trans);
                Assert.IsType<TestTransaction>(tracingTrans.InnerTransaction);
                Assert.Equal(IsolationLevel.Unspecified, trans.IsolationLevel);
            }
            {
                using var trans = tracingConnection.BeginTransaction(IsolationLevel.Snapshot);
                Assert.Equal(2, beginTransCount);
                Assert.Equal(IsolationLevel.Snapshot, trans.IsolationLevel);
            }
        }

        [Fact]
#if LIBRARY_NET
        public async Task BeginTransactionAsync()
        {
            int beginTransCount = 0;
            Guid connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (info) =>
                {
                    Assert.Equal(DbObjectKind.Transaction, info.Kind);
                    // 内部の接続の BeginDbTransactionAsync が中断しても、await の前に取得した呼び出し元になる。
                    var fullName = info.CreationMethod?.DeclaringType?.FullName;
                    Assert.True(fullName?.Contains(nameof(TracingConnectionTest)) ?? false, fullName ?? "(null)");
                    Assert.True(fullName?.Contains(nameof(BeginTransactionAsync)) ?? false, fullName ?? "(null)");
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    beginTransCount++;
                },
            };
            await using var c = new TestConnection();
            await using var tracingConnection = new TracingConnection(c, traceHandler);
            tracingConnection.ConnectionString = "test";
            await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, beginTransCount);
            connectionId = tracingConnection.Info.ConnectionId;
            {
                await using var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);
                Assert.Equal(1, beginTransCount);
                var tracingTrans = Assert.IsType<TracingTransaction>(trans);
                Assert.IsType<TestTransaction>(tracingTrans.InnerTransaction);
                Assert.Equal(IsolationLevel.Unspecified, trans.IsolationLevel);
            }
            {
                await using var trans = await tracingConnection.BeginTransactionAsync(IsolationLevel.Snapshot, TestContext.Current.CancellationToken);
                Assert.Equal(2, beginTransCount);
                var tracingTrans = Assert.IsType<TracingTransaction>(trans);
                Assert.IsType<TestTransaction>(tracingTrans.InnerTransaction);
                Assert.Equal(IsolationLevel.Snapshot, trans.IsolationLevel);
            }
        }
#else
        public void BeginTransactionAsync() { }
#endif

        [Fact]
        public void CreateCommand()
        {
            var traceHandler = new TestTraceHandler();
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var command = tracingConnection.CreateCommand();
            var tracingCommand = Assert.IsType<TracingCommand>(command);
            var innerCommand = tracingCommand.GetInnerCommand();
            Assert.IsType<TestCommand>(innerCommand);
            Assert.Equal(c, innerCommand?.Connection);
            var info = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info");
            Assert.Equal(nameof(TracingConnectionTest), info?.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateCommand), info?.CreationMethod?.Name);
        }

#if LIBRARY_NET
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CreateBatch(bool validationEnabled)
        {
            var executing = new List<CommandExecutionInfo>();
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => executing.Add(info),
                CommandExecuted = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, new TracingContext(handler, isParameterValidationEnabled: validationEnabled), null);

            Assert.True(connection.CanCreateBatch);
            using var batch = Assert.IsType<TracingBatch>(connection.CreateBatch());
            using var secondBatch = Assert.IsType<TracingBatch>(connection.CreateBatch());
            Assert.Equal(2, innerConnection.CreateBatchCount);
            Assert.Same(connection, batch.Connection);
            var innerBatch = Assert.IsType<TestBatch>(batch.GetPrivateFieldValue<DbBatch>("_innerBatch"));
            Assert.Same(innerConnection, innerBatch.Connection);
            Assert.NotSame(innerBatch, secondBatch.GetPrivateFieldValue<DbBatch>("_innerBatch"));

            var command = batch.CreateBatchCommand();
            command.CommandText = "SELECT 1";
            command.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
            batch.BatchCommands.Add(command);
            batch.ExecuteNonQuery();
            var execution = Assert.Single(executing);
            Assert.True(execution.IsInBatch);
            Assert.Same(connection.Info, execution.ConnectionInfo);
            Assert.Equal(1, innerBatch.ExecutionCount);
            if (validationEnabled)
                Assert.Same(execution, Assert.Single(invalid).ExecutionInfo);
            else
                Assert.Empty(invalid);
        }

        [Fact]
        public void NpgsqlConnectionCreatesBatch()
        {
            using var inner = new Npgsql.NpgsqlConnection("Host=localhost;Database=test");
            using var connection = new TracingConnection(inner, new TestTraceHandler());
            Assert.True(connection.CanCreateBatch);
            using var batch = Assert.IsType<TracingBatch>(connection.CreateBatch());
            Assert.Same(connection, batch.Connection);
            Assert.IsType<Npgsql.NpgsqlBatchCommand>(batch.CreateBatchCommand());
        }
#endif

        [Fact]
        public void DisposeTest()
        {
            var trace = new ConnectionTrace();
#pragma warning disable CA2000
            var inner = new TestConnection();
#pragma warning restore CA2000
            TracingConnection connection = trace.CreateConnection(inner);
            connection.Open();
            trace.CheckCounts(1, 0);
            trace.Advance(connection, 1000);

            Assert.False(inner.IsDisposed);
            connection.Dispose();
            trace.CheckCounts(1, 1);
            Assert.True(inner.IsDisposed);
        }

        [Fact]
#if LIBRARY_NET
        public async Task DisposeAsyncTest()
        {
            var trace = new ConnectionTrace();
#pragma warning disable CA2000
            var inner = new TestConnection();
#pragma warning restore CA2000
            TracingConnection connection = trace.CreateConnection(inner);
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            trace.CheckCounts(1, 0);
            trace.Advance(connection, 1000);

            Assert.False(inner.IsDisposed);
            await connection.DisposeAsync();
            trace.CheckCounts(1, 1);
            Assert.True(inner.IsDisposed);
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
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.Connection, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(nameof(TracingConnectionTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
                var tracingConnection = new TracingConnection(innerConnection, traceHandler);
#pragma warning restore CA2000
                id = tracingConnection.Info.Id;
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                tracingConnection.Close();
                Assert.Equal(0, leakCount);
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }

        [Fact]
        public void OpenMethod()
        {
            var openMethods = new List<System.Reflection.MethodBase?>();
            var closeMethods = new List<System.Reflection.MethodBase?>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => openMethods.Add(info.OpenMethod),
                ConnectionClosed = (info) => closeMethods.Add(info.OpenMethod),
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            connection.Open();
            connection.Close();

            var openMethod = Assert.Single(openMethods);
            Assert.Equal(nameof(TracingConnectionTest), openMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(OpenMethod), openMethod?.Name);
            // Close 後も、どこで Open されたかを参照できる。
            Assert.Same(openMethod, Assert.Single(closeMethods));
            Assert.Same(openMethod, connection.Info.OpenMethod);
        }

        [Fact]
        public void OpenMethodIsNullWhenNotOpenedThroughTracingConnection()
        {
            var openMethods = new List<System.Reflection.MethodBase?>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => openMethods.Add(info.OpenMethod),
                ConnectionClosed = (_) => { },
            };

            // Open 済みの接続をラップした場合。
            using var openedConnection = new TestConnection(true);
            using var c1 = new TracingConnection(openedConnection, traceHandler);
            Assert.Null(Assert.Single(openMethods));

            // TracingConnection 経由で Open した後に、内部の接続を直接 Open し直した場合。
            openMethods.Clear();
            using var innerConnection = new TestConnection();
            using var c2 = new TracingConnection(innerConnection, traceHandler);
            c2.ConnectionString = "test";
            c2.Open();
            innerConnection.Close();
            innerConnection.Open();
            Assert.Equal(2, openMethods.Count);
            Assert.NotNull(openMethods[0]);
            Assert.Null(openMethods[1]);
        }

        [Fact]
        public void OpenMethodIsNotReusedAfterOpenFailure()
        {
            var openMethods = new List<System.Reflection.MethodBase?>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => openMethods.Add(info.OpenMethod),
                ConnectionClosed = (_) => { },
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            // ConnectionString が未設定のため Open に失敗する。
            Assert.Throws<InvalidOperationException>(() => connection.Open());
            Assert.Empty(openMethods);

            innerConnection.ConnectionString = "test";
            innerConnection.Open();
            Assert.Null(Assert.Single(openMethods));
        }

        [Fact]
        public void OpenMethodIsNullWhenCallerMethodCaptureIsDisabled()
        {
            var openMethods = new List<System.Reflection.MethodBase?>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => openMethods.Add(info.OpenMethod),
                ConnectionClosed = (_) => { },
            };

            var context = new TracingContext(traceHandler, isCallerMethodCaptureEnabled: false);
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, context, null);
            connection.ConnectionString = "test";
            connection.Open();
            Assert.Null(Assert.Single(openMethods));
        }

        [Fact]
#if !NET35
        public async Task OpenMethodAsync()
        {
            var openMethods = new List<System.Reflection.MethodBase?>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => openMethods.Add(info.OpenMethod),
                ConnectionClosed = (_) => { },
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            await connection.OpenAsync(TestContext.Current.CancellationToken);

            // 非同期メソッドの場合は、ステートマシンの型のメソッドになる。
            var fullName = Assert.Single(openMethods)?.DeclaringType?.FullName;
            Assert.True(fullName?.StartsWith("DataAccessTracing.Tests.TracingConnectionTest") ?? false);
            Assert.True(fullName?.Contains(nameof(OpenMethodAsync)) ?? false);
        }
#else
        public void OpenMethodAsync() { }
#endif

        [Fact]
#if !NET35
        public async Task OpenMethodIsNotReusedAfterOpenAsyncFailure()
        {
            var openMethods = new List<System.Reflection.MethodBase?>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => openMethods.Add(info.OpenMethod),
                ConnectionClosed = (_) => { },
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            // ConnectionString が未設定のため Open に失敗する。
            await Assert.ThrowsAsync<InvalidOperationException>(() => connection.OpenAsync(TestContext.Current.CancellationToken));
            Assert.Empty(openMethods);

            innerConnection.ConnectionString = "test";
            innerConnection.Open();
            Assert.Null(Assert.Single(openMethods));
        }
#else
        public void OpenMethodIsNotReusedAfterOpenAsyncFailure() { }
#endif
    }
}
