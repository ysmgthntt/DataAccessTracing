using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable IDE0017
#pragma warning disable IDE0039

namespace DataAccessTracing.Tests
{
    public class TracingConnectionTest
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

        [Fact]
        public void OpenClose()
        {
            var stopwatch = new TestStopwatch();
            var duration = TimeSpan.Zero;
            int openCount = 0, closeCount = 0;
            Guid id = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    if (openCount > 0)
                    {
                        Assert.Equal(id, info.Id);
                        Assert.NotEqual(connectionId, info.ConnectionId);
                    }
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    id = info.Id;
                    connectionId = info.ConnectionId;
                    openCount++;
                },
                ConnectionClosed = (info) =>
                {
                    Assert.Equal(id, info.Id);
                    Assert.Equal(connectionId, info.ConnectionId);
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    closeCount++;
                },
            };

            using var innerConnection = new TestConnection();
            using var tracingConnection = new TracingConnection(innerConnection, traceHandler, () => stopwatch);
            tracingConnection.ConnectionString = "test";
            Assert.Equal(0, openCount);
            Assert.Equal(0, closeCount);

            for (int i = 0; i < 3; i++)
            {
                duration = TimeSpan.FromMilliseconds(500 + (i * 200));
                tracingConnection.Open();
                Assert.Equal(i + 1, openCount);
                Assert.Equal(i, closeCount);

                stopwatch.Advance(duration);
                Assert.Equal(duration, tracingConnection.Info.Duration);

                tracingConnection.Close();
                Assert.Equal(i + 1, openCount);
                Assert.Equal(i + 1, closeCount);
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
            var stopwatch = new TestStopwatch();
            var duration = TimeSpan.Zero;
            int openCount = 0, closeCount = 0;
            Guid id = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    if (openCount > 0)
                    {
                        Assert.Equal(id, info.Id);
                        Assert.NotEqual(connectionId, info.ConnectionId);
                    }
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    id = info.Id;
                    connectionId = info.ConnectionId;
                    openCount++;
                },
                ConnectionClosed = (info) =>
                {
                    Assert.Equal(id, info.Id);
                    Assert.Equal(connectionId, info.ConnectionId);
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    closeCount++;
                },
            };

            using var innerConnection = new TestConnection();
            using var tracingConnection = new TracingConnection(innerConnection, traceHandler, () => stopwatch);
            tracingConnection.ConnectionString = "test";
            Assert.Equal(0, openCount);
            Assert.Equal(0, closeCount);

            for (int i = 0; i < 3; i++)
            {
                duration = TimeSpan.FromMilliseconds(600 + (i * 200));
                await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
                Assert.Equal(i + 1, openCount);
                Assert.Equal(i, closeCount);

                stopwatch.Advance(duration);
                Assert.Equal(duration, tracingConnection.Info.Duration);

#if LIBRARY_NET
                await tracingConnection.CloseAsync();
#else
                tracingConnection.Close();
#endif
                Assert.Equal(i + 1, openCount);
                Assert.Equal(i + 1, closeCount);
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
            var stopwatch = new TestStopwatch();
            var duration = TimeSpan.FromMilliseconds(1000);
            int openCount = 0, closeCount = 0;
            Guid id = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    id = info.Id;
                    connectionId = info.ConnectionId;
                    openCount++;
                },
                ConnectionClosed = (info) =>
                {
                    Assert.Equal(id, info.Id);
                    Assert.Equal(connectionId, info.ConnectionId);
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    closeCount++;
                },
            };

#pragma warning disable CA2000
            var innerConnection = new TestConnection();
#pragma warning restore CA2000
            var tracingConnection = new TracingConnection(innerConnection, traceHandler, () => stopwatch);
            tracingConnection.ConnectionString = "test";
            Assert.Equal(0, openCount);
            Assert.Equal(0, closeCount);

            tracingConnection.Open();
            Assert.Equal(1, openCount);
            Assert.Equal(0, closeCount);

            stopwatch.Advance(duration);
            Assert.Equal(duration, tracingConnection.Info.Duration);

            Assert.False(innerConnection.IsDisposed);
            tracingConnection.Dispose();
            Assert.Equal(1, openCount);
            Assert.Equal(1, closeCount);
            Assert.True(innerConnection.IsDisposed);
        }

        [Fact]
#if LIBRARY_NET
        public async Task DisposeAsyncTest()
        {
            var stopwatch = new TestStopwatch();
            var duration = TimeSpan.FromMilliseconds(1000);
            int openCount = 0, closeCount = 0;
            Guid id = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) =>
                {
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    id = info.Id;
                    connectionId = info.ConnectionId;
                    openCount++;
                },
                ConnectionClosed = (info) =>
                {
                    Assert.Equal(id, info.Id);
                    Assert.Equal(connectionId, info.ConnectionId);
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    closeCount++;
                },
            };

#pragma warning disable CA2000
            var innerConnection = new TestConnection();
#pragma warning restore CA2000
            var tracingConnection = new TracingConnection(innerConnection, traceHandler, () => stopwatch);
            tracingConnection.ConnectionString = "test";
            Assert.Equal(0, openCount);
            Assert.Equal(0, closeCount);

            await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, openCount);
            Assert.Equal(0, closeCount);

            stopwatch.Advance(duration);
            Assert.Equal(duration, tracingConnection.Info.Duration);

            Assert.False(innerConnection.IsDisposed);
            await tracingConnection.DisposeAsync();
            Assert.Equal(1, openCount);
            Assert.Equal(1, closeCount);
            Assert.True(innerConnection.IsDisposed);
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

        //

        private static TracingConnection CreateLongOpenMonitoredConnection(DbConnection innerConnection, DataAccessTraceHandler traceHandler,
            TimeSpan threshold, TestTimerScheduler scheduler, TestStopwatch? stopwatch = null)
        {
            var sw = stopwatch ?? new TestStopwatch();
            var context = new TracingContext(traceHandler, longOpenConnectionThreshold: threshold, stopwatchFactory: () => sw, timerScheduler: scheduler);
            return new TracingConnection(innerConnection, context, null);
        }

        [Fact]
        public void LongOpenConnectionDetected()
        {
            var stopwatch = new TestStopwatch();
            var scheduler = new TestTimerScheduler();
            Guid connectionId = default;
            int detectedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => connectionId = info.ConnectionId,
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (info) =>
                {
                    Assert.Equal(DbObjectKind.Connection, info.Kind);
                    Assert.Equal(connectionId, info.ConnectionId);
                    Assert.Equal(TimeSpan.FromSeconds(30), info.Duration);
                    detectedCount++;
                },
            };

            using var innerConnection = new TestConnection();
            using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler, stopwatch);
            connection.ConnectionString = "test";
            Assert.Empty(scheduler.Timers);

            connection.Open();
            var timer = Assert.Single(scheduler.Timers);
            Assert.Equal(TimeSpan.FromSeconds(30), timer.DueTime);
            Assert.False(timer.IsDisposed);

            stopwatch.Advance(TimeSpan.FromSeconds(30));
            timer.Fire();
            Assert.Equal(1, detectedCount);
            Assert.True(timer.IsDisposed);

            // 1 回の Open につき通知は 1 回だけ。
            timer.Fire();
            Assert.Equal(1, detectedCount);

            connection.Close();
            Assert.Equal(1, detectedCount);
        }

        [Fact]
        public void LongOpenConnectionMonitorReplacedWhenOpenedAgainWithoutClose()
        {
            var scheduler = new TestTimerScheduler();
            var opened = new List<Guid>();
            var detected = new List<Guid>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => opened.Add(info.ConnectionId),
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (info) => detected.Add(info.ConnectionId),
            };

            using var innerConnection = new TestConnection();
            using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            connection.ConnectionString = "test";
            connection.Open();
            // Close を通知せずに、 Open を再度通知するプロバイダーを再現する。
            innerConnection.RaiseStateChange(ConnectionState.Open, ConnectionState.Open);
            Assert.Equal(2, opened.Count);

            // 前回の監視は停止し、新しい Open の監視に置き換える。
            Assert.Equal(2, scheduler.Timers.Count);
            Assert.True(scheduler.Timers[0].IsDisposed);
            Assert.False(scheduler.Timers[1].IsDisposed);
            scheduler.Timers[0].Fire();
            Assert.Empty(detected);
            scheduler.Timers[1].Fire();
            Assert.Equal(opened[1], Assert.Single(detected));
        }

        [Fact]
        public void LongOpenConnectionNotDetectedWhenClosedBeforeThreshold()
        {
            var scheduler = new TestTimerScheduler();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (_) => Assert.Fail(),
            };

            using var innerConnection = new TestConnection();
            using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            connection.ConnectionString = "test";
            connection.Open();
            connection.Close();

            var timer = Assert.Single(scheduler.Timers);
            Assert.True(timer.IsDisposed);
            // Close と同時にタイマーが発生しても通知しない。
            timer.Fire();
        }

        [Fact]
        public void LongOpenConnectionDetectedPerOpen()
        {
            var scheduler = new TestTimerScheduler();
            var connectionIds = new List<Guid>();
            var detectedIds = new List<Guid>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (info) => connectionIds.Add(info.ConnectionId),
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (info) => detectedIds.Add(info.ConnectionId),
            };

            using var innerConnection = new TestConnection();
            using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            connection.ConnectionString = "test";
            connection.Open();
            connection.Close();
            connection.Open();

            Assert.Equal(2, scheduler.Timers.Count);
            Assert.True(scheduler.Timers[0].IsDisposed);
            Assert.False(scheduler.Timers[1].IsDisposed);

            scheduler.Timers[0].Fire();
            Assert.Empty(detectedIds);

            scheduler.Timers[1].Fire();
            Assert.Equal(connectionIds[1], Assert.Single(detectedIds));
        }

        [Fact]
        public void LongOpenConnectionNotMonitoredWithoutThreshold()
        {
            var scheduler = new TestTimerScheduler();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
            };

            using var innerConnection = new TestConnection();
            using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.Zero, scheduler);
            connection.ConnectionString = "test";
            connection.Open();
            connection.Close();
            Assert.Empty(scheduler.Timers);
        }

        [Fact]
        public void LongOpenConnectionMonitoredForAlreadyOpenedConnection()
        {
            var scheduler = new TestTimerScheduler();
            int detectedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (_) => detectedCount++,
            };

            using var innerConnection = new TestConnection(true);
            using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            Assert.Single(scheduler.Timers).Fire();
            Assert.Equal(1, detectedCount);
        }

        [Fact]
        public void LongOpenConnectionMonitorStoppedOnDispose()
        {
            var scheduler = new TestTimerScheduler();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (_) => Assert.Fail(),
            };

            using var innerConnection = new TestConnection();
            var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            connection.ConnectionString = "test";
            connection.Open();
            connection.Dispose();

            var timer = Assert.Single(scheduler.Timers);
            Assert.True(timer.IsDisposed);
            timer.Fire();
        }

        [Fact]
        public void LongOpenConnectionMonitoredWhenConnectionOpenedThrows()
        {
            var scheduler = new TestTimerScheduler();
            var stopwatch = new TestStopwatch();
            int detectedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => throw new InvalidOperationException(),
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (_) => detectedCount++,
            };

            using var innerConnection = new TestConnection();
            using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler, stopwatch);
            connection.ConnectionString = "test";
            Assert.Throws<InvalidOperationException>(() => connection.Open());
            Assert.Equal(ConnectionState.Open, connection.State);

            // OnConnectionOpened で例外が発生しても、接続は開いたままのため計測と監視が開始される。
            stopwatch.Advance(TimeSpan.FromMilliseconds(100));
            Assert.Equal(TimeSpan.FromMilliseconds(100), connection.Info.Duration);
            Assert.Single(scheduler.Timers).Fire();
            Assert.Equal(1, detectedCount);
        }

        [Fact]
        public void LongOpenConnectionNotMonitoredWhenClosedInConnectionOpened()
        {
            foreach (var throwsException in new[] { false, true })
            {
                var scheduler = new TestTimerScheduler();
                var stopwatch = new TestStopwatch();
                var traceHandler = new TestTraceHandler
                {
                    ConnectionClosed = (_) => { },
                    LongOpenConnectionDetected = (_) => Assert.Fail(),
                };

                using var innerConnection = new TestConnection();
                using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler, stopwatch);
                connection.ConnectionString = "test";
                traceHandler.ConnectionOpened = (_) =>
                {
                    connection.Close();
                    if (throwsException)
                        throw new InvalidOperationException();
                };
                if (throwsException)
                    Assert.Throws<InvalidOperationException>(() => connection.Open());
                else
                    connection.Open();
                Assert.Equal(ConnectionState.Closed, connection.State);

                // OnConnectionOpened の中で閉じられた接続は、計測も監視も開始されない。
                stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                Assert.Equal(TimeSpan.Zero, connection.Info.Duration);
                Assert.Empty(scheduler.Timers);
            }
        }

        [Fact]
        public void LongOpenConnectionMonitorNotReplacedWhenReopenedInConnectionOpened()
        {
            var scheduler = new TestTimerScheduler();
            int detectedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (_) => detectedCount++,
            };

            using var innerConnection = new TestConnection();
            using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            connection.ConnectionString = "test";
            int openedCount = 0;
            traceHandler.ConnectionOpened = (_) =>
            {
                // 最初の Open の通知の中で、閉じて開き直す。
                if (openedCount++ == 0)
                {
                    connection.Close();
                    connection.Open();
                }
            };
            connection.Open();
            Assert.Equal(ConnectionState.Open, connection.State);

            // 開き直したときに開始した監視が、最初の Open の後で置き換えられない。
            var timer = Assert.Single(scheduler.Timers);
            Assert.False(timer.IsDisposed);
            timer.Fire();
            Assert.Equal(1, detectedCount);
        }

        [Fact]
        public void LongOpenConnectionMonitorStoppedOnDisposeWithoutStateChange()
        {
            var scheduler = new TestTimerScheduler();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                LongOpenConnectionDetected = (_) => Assert.Fail(),
            };

            using var innerConnection = new TestConnection { RaisesStateChangeOnDispose = false };
            var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            connection.ConnectionString = "test";
            connection.Open();
            connection.Dispose();

            var timer = Assert.Single(scheduler.Timers);
            Assert.True(timer.IsDisposed);
            timer.Fire();
        }

        [Fact]
        public void LongOpenConnectionHandlerExceptionIsIgnored()
        {
            var scheduler = new TestTimerScheduler();
            int detectedCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (_) =>
                {
                    detectedCount++;
                    throw new InvalidOperationException();
                },
            };

            using var innerConnection = new TestConnection();
            using var connection = CreateLongOpenMonitoredConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            connection.ConnectionString = "test";
            connection.Open();
            Assert.Single(scheduler.Timers).Fire();
            Assert.Equal(1, detectedCount);
        }

        [Fact]
        public void LongOpenConnectionDetectedWithSystemTimer()
        {
            using var detected = new ManualResetEvent(false);
            ConnectionInfo? detectedInfo = null;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                LongOpenConnectionDetected = (info) =>
                {
                    detectedInfo = info;
                    detected.Set();
                },
            };

            var context = new TracingContext(traceHandler, longOpenConnectionThreshold: TimeSpan.FromMilliseconds(50));
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, context, null);
            connection.ConnectionString = "test";
            connection.Open();

            Assert.True(detected.WaitOne(10000, false));
            Assert.Same(connection.Info, detectedInfo);
            Assert.True(detectedInfo!.Duration > TimeSpan.Zero);
            Assert.Equal(ConnectionState.Open, connection.State);
        }

        //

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

        //

        private static TestTraceHandler CreateOpenCountTraceHandler(Action<ConnectionInfo, int> detected)
            => new()
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                TooManyOpenConnectionsDetected = detected,
            };

        private static TracingConnection CreateOpenCountedConnection(TestConnection innerConnection, TracingContext context)
            => new(innerConnection, context, null) { ConnectionString = "test" };

        private static int GetOpenConnectionCount(TracingContext context)
            => Assert.IsType<OpenConnectionCounter>(context.OpenConnectionCounter).GetPrivateFieldValue<int>("_count");

        [Fact]
        public void TooManyOpenConnectionsDetected()
        {
            var events = new List<string>();
            var detectedInfos = new List<ConnectionInfo>();
            var detectedCounts = new List<int>();
            var traceHandler = CreateOpenCountTraceHandler((info, count) =>
            {
                events.Add("TooMany");
                detectedInfos.Add(info);
                detectedCounts.Add(count);
            });
            traceHandler.ConnectionOpened = (_) => events.Add("Opened");
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(3));

            using var inner1 = new TestConnection();
            using var inner2 = new TestConnection();
            using var inner3 = new TestConnection();
            using var connection1 = CreateOpenCountedConnection(inner1, context);
            using var connection2 = CreateOpenCountedConnection(inner2, context);
            using var connection3 = CreateOpenCountedConnection(inner3, context);

            connection1.Open();
            connection2.Open();
            Assert.Empty(detectedInfos);

            connection3.Open();
            Assert.Same(connection3.Info, Assert.Single(detectedInfos));
            Assert.Equal(3, Assert.Single(detectedCounts));
            // Open の通知の後に通知される。
            Assert.Equal(new[] { "Opened", "Opened", "Opened", "TooMany" }, events);
        }

        [Fact]
        public void TooManyOpenConnectionsDetectedAgainAfterDroppingToHalf()
        {
            var detected = new List<int>();
            var traceHandler = CreateOpenCountTraceHandler((_, count) => detected.Add(count));
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(4));

            var innerConnections = new TestConnection[5];
            var connections = new TracingConnection[5];
            for (int i = 0; i < connections.Length; i++)
            {
                innerConnections[i] = new TestConnection();
                connections[i] = CreateOpenCountedConnection(innerConnections[i], context);
            }
            try
            {
                for (int i = 0; i < 4; i++)
                    connections[i].Open();
                Assert.Equal(new[] { 4 }, detected);

                // 閾値を超えても、閾値付近で増減しても、再度は通知されない。
                connections[4].Open();
                connections[4].Close();
                connections[3].Close();
                connections[3].Open();
                Assert.Equal(new[] { 4 }, detected);

                // 閾値の半分 (2) まで減った後に閾値に達すると、再度通知される。
                connections[3].Close();
                connections[2].Close();
                Assert.Equal(2, GetOpenConnectionCount(context));
                connections[2].Open();
                connections[3].Open();
                Assert.Equal(new[] { 4, 4 }, detected);
            }
            finally
            {
                for (int i = 0; i < connections.Length; i++)
                {
                    connections[i].Dispose();
                    innerConnections[i].Dispose();
                }
            }
        }

        [Fact]
        public void TooManyOpenConnectionsDetectedAfterConnectionOpenedThrows()
        {
            var detected = new List<int>();
            var traceHandler = CreateOpenCountTraceHandler((_, count) => detected.Add(count));
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(2));

            using var inner1 = new TestConnection();
            using var inner2 = new TestConnection();
            using var inner3 = new TestConnection();
            using var connection1 = CreateOpenCountedConnection(inner1, context);
            using var connection2 = CreateOpenCountedConnection(inner2, context);
            using var connection3 = CreateOpenCountedConnection(inner3, context);

            connection1.Open();
            // 閾値に達した Open で OnConnectionOpened が例外を発生させると、接続数の通知は行われない。
            traceHandler.ConnectionOpened = (_) => throw new InvalidOperationException();
            Assert.Throws<InvalidOperationException>(() => connection2.Open());
            Assert.Equal(2, GetOpenConnectionCount(context));
            Assert.Empty(detected);

            // 通知済みにはなっていないため、次の Open で通知される。
            traceHandler.ConnectionOpened = (_) => { };
            connection3.Open();
            Assert.Equal(new[] { 3 }, detected);
        }

        [Fact]
        public void CanceledNotificationDoesNotClearNewerNotification()
        {
            var detectedInfos = new List<ConnectionInfo>();
            var detectedCounts = new List<int>();
            var traceHandler = CreateOpenCountTraceHandler((info, count) =>
            {
                detectedInfos.Add(info);
                detectedCounts.Add(count);
            });
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(4));

            var innerConnections = new TestConnection[5];
            var connections = new TracingConnection[5];
            for (int i = 0; i < connections.Length; i++)
            {
                innerConnections[i] = new TestConnection();
                connections[i] = CreateOpenCountedConnection(innerConnections[i], context);
            }
            try
            {
                for (int i = 0; i < 3; i++)
                    connections[i].Open();

                // connections[3] が閾値に達して通知待ちの間に、半分 (2) まで減ってから connections[1] で再び閾値に達して通知され、
                // その後 connections[3] の OnConnectionOpened が例外を発生させる。
                bool handled = false;
                traceHandler.ConnectionOpened = (info) =>
                {
                    if (handled || info != connections[3].Info)
                        return;
                    handled = true;
                    connections[0].Close();
                    connections[1].Close();
                    connections[0].Open();
                    connections[1].Open();
                    throw new InvalidOperationException();
                };
                Assert.Throws<InvalidOperationException>(() => connections[3].Open());
                Assert.Same(connections[1].Info, Assert.Single(detectedInfos));
                Assert.Equal(4, Assert.Single(detectedCounts));

                // 取り消しで新しい通知の通知済みが解除されないため、半分以下に減っていない間は再度通知されない。
                connections[4].Open();
                Assert.Equal(5, GetOpenConnectionCount(context));
                Assert.Single(detectedInfos);
            }
            finally
            {
                for (int i = 0; i < connections.Length; i++)
                {
                    connections[i].Dispose();
                    innerConnections[i].Dispose();
                }
            }
        }

        [Fact]
        public void TooManyOpenConnectionsDetectedWhenAnotherConnectionClosesDuringOpenedNotification()
        {
            var detectedInfos = new List<ConnectionInfo>();
            var detectedCounts = new List<int>();
            var traceHandler = CreateOpenCountTraceHandler((info, count) =>
            {
                detectedInfos.Add(info);
                detectedCounts.Add(count);
            });
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(2));

            using var inner1 = new TestConnection();
            using var inner2 = new TestConnection();
            using var connection1 = CreateOpenCountedConnection(inner1, context);
            using var connection2 = CreateOpenCountedConnection(inner2, context);

            connection1.Open();
            // 閾値に達した接続の OnConnectionOpened の間に別の接続が閉じ、閾値未満に戻っても、閾値に達した時点の判定で通知される。
            traceHandler.ConnectionOpened = (info) =>
            {
                if (info == connection2.Info)
                    connection1.Close();
            };
            connection2.Open();
            Assert.Equal(1, GetOpenConnectionCount(context));
            Assert.Same(connection2.Info, Assert.Single(detectedInfos));
            Assert.Equal(2, Assert.Single(detectedCounts));
        }

        [Fact]
        public void TooManyOpenConnectionsDetectedForConnectionThatReachedThreshold()
        {
            var detectedInfos = new List<ConnectionInfo>();
            var traceHandler = CreateOpenCountTraceHandler((info, _) =>
            {
                lock (detectedInfos)
                    detectedInfos.Add(info);
            });
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(2));

            using var innerA = new TestConnection();
            using var innerB = new TestConnection();
            using var connectionA = CreateOpenCountedConnection(innerA, context);
            using var connectionB = CreateOpenCountedConnection(innerB, context);
            using var aInHandler = new ManualResetEvent(false);
            using var aProceed = new ManualResetEvent(false);
            using var bInHandler = new ManualResetEvent(false);
            using var bProceed = new ManualResetEvent(false);
            traceHandler.ConnectionOpened = (info) =>
            {
                if (info == connectionA.Info)
                {
                    aInHandler.Set();
                    aProceed.WaitOne(10000, false);
                }
                else if (info == connectionB.Info)
                {
                    bInHandler.Set();
                    bProceed.WaitOne(10000, false);
                }
            };

            Exception? error = null;
            Thread StartOpen(TracingConnection connection)
            {
                var thread = new Thread(() =>
                {
                    try
                    {
                        connection.Open();
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                });
                thread.Start();
                return thread;
            }

            // 閾値未満で開いた A の OnConnectionOpened の間に、B が開いて閾値に達する。
            var threadA = StartOpen(connectionA);
            Assert.True(aInHandler.WaitOne(10000, false));
            var threadB = StartOpen(connectionB);
            Assert.True(bInHandler.WaitOne(10000, false));
            Assert.Equal(2, GetOpenConnectionCount(context));

            // A の OnConnectionOpened が先に終わっても、閾値に達した B の情報で通知される。
            aProceed.Set();
            Assert.True(threadA.Join(10000));
            bProceed.Set();
            Assert.True(threadB.Join(10000));
            Assert.Null(error);
            Assert.Same(connectionB.Info, Assert.Single(detectedInfos));
        }

        [Fact]
        public void OpenConnectionCountIsDecrementedWhenClosedOrDisposed()
        {
            var traceHandler = CreateOpenCountTraceHandler((_, _) => Assert.Fail());
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(2));

            using var inner1 = new TestConnection();
            using var inner2 = new TestConnection();
            using var connection1 = CreateOpenCountedConnection(inner1, context);
            using var connection2 = CreateOpenCountedConnection(inner2, context);

            // 同じ接続の Open / Close の繰り返しは、同時に開いている接続として数えない。
            for (int i = 0; i < 3; i++)
            {
                connection1.Open();
                Assert.Equal(1, GetOpenConnectionCount(context));
                connection1.Close();
                Assert.Equal(0, GetOpenConnectionCount(context));
            }

            connection2.Open();
            connection2.Dispose();
            Assert.Equal(0, GetOpenConnectionCount(context));
        }

        [Fact]
        public void OpenConnectionCountIsDecrementedWhenDisposedWithoutStateChange()
        {
            var traceHandler = CreateOpenCountTraceHandler((_, _) => Assert.Fail());
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(2));

            using var innerConnection = new TestConnection { RaisesStateChangeOnDispose = false };
            var connection = CreateOpenCountedConnection(innerConnection, context);
            connection.Open();
            Assert.Equal(1, GetOpenConnectionCount(context));
            connection.Dispose();
            Assert.Equal(0, GetOpenConnectionCount(context));
        }

#if LIBRARY_NET
        [Fact]
        public async Task OpenConnectionCountIsDecrementedWhenDisposedAsyncWithoutStateChange()
        {
            var traceHandler = CreateOpenCountTraceHandler((_, _) => Assert.Fail());
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(2));

            await using var innerConnection = new TestConnection { RaisesStateChangeOnDispose = false };
            var connection = CreateOpenCountedConnection(innerConnection, context);
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, GetOpenConnectionCount(context));
            await connection.DisposeAsync();
            Assert.Equal(0, GetOpenConnectionCount(context));
        }
#endif

        [Fact]
        public void OpenConnectionCountIsDecrementedWhenFinalized()
        {
            var traceHandler = CreateOpenCountTraceHandler((_, _) => Assert.Fail());
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(2));

            int leakCount = 0;
            traceHandler.DisposeLeakDetected = (_) => leakCount++;
            void Test()
            {
#pragma warning disable CA2000
                var innerConnection = new TestConnection();
                var connection = CreateOpenCountedConnection(innerConnection, context);
#pragma warning restore CA2000
                connection.Open();
                Assert.Equal(1, GetOpenConnectionCount(context));
            }
            // 開いたまま回収させる。
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
            Assert.Equal(0, GetOpenConnectionCount(context));
        }

        [Fact]
        public void DisposeLeakIsNotDetectedWhenConstructorFails()
        {
            // 接続数を数えた後の通知で例外を発生させる。
            var traceHandler = CreateOpenCountTraceHandler((_, _) => throw new InvalidOperationException());
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(1));

            int leakCount = 0;
            traceHandler.DisposeLeakDetected = (_) => leakCount++;
            using var innerConnection = new TestConnection() { ConnectionString = "test" };
            innerConnection.Open();
            void Test()
            {
#pragma warning disable CA2000
                Assert.Throws<InvalidOperationException>(() => new TracingConnection(innerConnection, context, null));
#pragma warning restore CA2000
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);
            Assert.Equal(0, GetOpenConnectionCount(context));
        }

        [Fact]
        public void OpenConnectionCountIsNotCountedWhenWrapped()
        {
            var traceHandler = CreateOpenCountTraceHandler((_, _) => Assert.Fail());
            var context = new TracingContext(traceHandler, openConnectionCounter: new OpenConnectionCounter(1));

            using var innerConnection = new TestConnection() { ConnectionString = "test" };
            innerConnection.Open();
            var connection = TracingConnection.Wrap(innerConnection, context);

            Assert.Null(connection.GetPrivateFieldValue<OpenConnectionCounter>("_openConnectionCounter"));
            Assert.Equal(0, GetOpenConnectionCount(context));
        }

        [Fact]
        public void OpenConnectionCountIsNotMonitoredWithoutThreshold()
        {
            var traceHandler = CreateOpenCountTraceHandler((_, _) => Assert.Fail());
            var context = new TracingContext(traceHandler);

            using var innerConnection = new TestConnection();
            using var connection = CreateOpenCountedConnection(innerConnection, context);
            connection.Open();

            Assert.Null(connection.GetPrivateFieldValue<OpenConnectionCounter>("_openConnectionCounter"));
        }

        [Fact]
        public void OpenConnectionCountIsSharedPerFactory()
        {
            var detected = new List<int>();
            var traceHandler = CreateOpenCountTraceHandler((_, count) => detected.Add(count));
            var options = new DataAccessTracingOptions { TraceHandler = traceHandler, OpenConnectionCountThreshold = 2 };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            var otherFactory = new TracingProviderFactory(TestProviderFactory.Instance, options);

            using var connection1 = Assert.IsType<TracingConnection>(factory.CreateConnection());
            using var otherConnection = Assert.IsType<TracingConnection>(otherFactory.CreateConnection());
            connection1.ConnectionString = "test";
            otherConnection.ConnectionString = "test";
            connection1.Open();
            // 別のファクトリーの接続は合算しない。
            otherConnection.Open();
            Assert.Empty(detected);

            // パラメーター検証の切り替えで TracingContext が作り直されても、同じカウンターで数える。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            using var connection2 = Assert.IsType<TracingConnection>(factory.CreateConnection());
            connection2.ConnectionString = "test";
            connection2.Open();
            Assert.Equal(new[] { 2 }, detected);
        }
    }
}
