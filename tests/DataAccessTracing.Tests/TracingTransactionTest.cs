using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class TracingTransactionTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        [Fact]
#if NETFRAMEWORK
        public void Constructor()
        {
            var traceHandler = new TestTraceHandler
            {
                BeginTransaction = (_) => { },
            };
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, traceHandler);
            using var oracleTrans = new System.Data.OracleClient.OracleTransaction(connection, IsolationLevel.Unspecified);
            using var tracingTrans = new TracingTransaction(oracleTrans, new TracingContext(traceHandler), null, tracingConnection);
            Assert.Equal(IsolationLevel.ReadCommitted, tracingTrans.Info.IsolationLevel);
        }
#else
        public void Constructor() { }
#endif

        [Fact]
        public void WrapPreservesTransactionConnection()
        {
            int beginCount = 0;
            var handler = new TestTraceHandler { BeginTransaction = _ => beginCount++ };
            using var connection = new TestConnection();
            using var otherConnection = new TestConnection();
            using var existing = new TracingConnection(connection, handler);
            var context = new TracingContext(handler);
            using var matchingTransaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var matching = TracingTransaction.Wrap(matchingTransaction, context, existing);
            Assert.Same(existing, matching.Connection);
            Assert.Same(existing.Info, matching.Info.ConnectionInfo);

            using var otherTransaction = new TestTransaction(otherConnection, IsolationLevel.ReadCommitted);
            using var other = TracingTransaction.Wrap(otherTransaction, context, existing);
            using var otherTracingConnection = Assert.IsType<TracingConnection>(other.Connection);
            Assert.NotSame(existing, otherTracingConnection);
            Assert.Same(otherConnection, otherTracingConnection.InnerConnection);
            Assert.Same(otherTracingConnection.Info, other.Info.ConnectionInfo);

            using var detached = new DetachedTestTransaction(connection);
            using var wrappedDetached = TracingTransaction.Wrap(detached, context, null);
            Assert.Null(wrappedDetached.Connection);
            //Assert.Null(wrappedDetached.Info.ConnectionInfo);
            Assert.Equal(0, beginCount);
        }

        [Fact]
        public void ConnectionIsNullWhenInnerTransactionReleasesConnection()
        {
            var handler = new TestTraceHandler { BeginTransaction = _ => { }, CommitTransaction = _ => { } };
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, handler);
            using var inner = new TestTransaction(connection, IsolationLevel.ReadCommitted) { ReleasesConnectionOnCompletion = true };
            using var transaction = new TracingTransaction(inner, new TracingContext(handler), null, tracingConnection);
            Assert.Same(tracingConnection, transaction.Connection);

            // SqlClient のように、完了したトランザクションの Connection が null になる場合は、ラッパーも null を返す。
            transaction.Commit();
            Assert.Null(transaction.Connection);
        }

        [Fact]
        public void WrapDetachedTransactionDoesNotShareStopwatchWithConnectionInfo()
        {
            var stopwatches = new List<TestStopwatch>();
            var context = new TracingContext(new TestTraceHandler(), stopwatchFactory: () =>
            {
                var stopwatch = new TestStopwatch();
                stopwatches.Add(stopwatch);
                return stopwatch;
            });
            using var connection = new TestConnection();
            using var detached = new DetachedTestTransaction(connection);
            using var wrapped = TracingTransaction.Wrap(detached, context, null);

            var duration = TimeSpan.FromMilliseconds(100);
            foreach (var stopwatch in stopwatches)
                stopwatch.Advance(duration);

            Assert.Equal(duration, wrapped.Info.Duration);
            Assert.Equal(TimeSpan.Zero, wrapped.Info.ConnectionInfo.Duration);
        }

        [Fact]
        public void Commit()
        {
            var stopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), stopwatch });
            var duration = TimeSpan.FromMilliseconds(500);
            int beginTransCount = 0, commitCount = 0;
            Guid id = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (info) =>
                {
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    id = info.Id;
                    beginTransCount++;
                },
                CommitTransaction = (info) =>
                {
                    Assert.Equal(id, info.Id);
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    commitCount++;
                },
            };
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler, stopwatches.Dequeue);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            Assert.Equal(0, beginTransCount);
            Assert.Equal(0, commitCount);
            connectionId = tracingConnection.Info.ConnectionId;
            using var trans = tracingConnection.BeginTransaction();
            Assert.Equal(1, beginTransCount);
            Assert.Equal(0, commitCount);
            stopwatch.Advance(duration);
            Assert.Equal(duration, ((TracingTransaction)trans).Info.Duration);
            trans.Commit();
            Assert.Equal(1, beginTransCount);
            Assert.Equal(1, commitCount);
        }

        [Fact]
#if LIBRARY_NET
        public async Task CommitAsync()
        {
            var stopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), stopwatch });
            var duration = TimeSpan.FromMilliseconds(600);
            int beginTransCount = 0, commitCount = 0;
            Guid id = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (info) =>
                {
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    id = info.Id;
                    beginTransCount++;
                },
                CommitTransaction = (info) =>
                {
                    Assert.Equal(id, info.Id);
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    commitCount++;
                },
            };
            await using var c = new TestConnection();
            await using var tracingConnection = new TracingConnection(c, traceHandler, stopwatches.Dequeue);
            tracingConnection.ConnectionString = "test";
            await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, beginTransCount);
            Assert.Equal(0, commitCount);
            connectionId = tracingConnection.Info.ConnectionId;
            await using var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, beginTransCount);
            Assert.Equal(0, commitCount);
            stopwatch.Advance(duration);
            Assert.Equal(duration, ((TracingTransaction)trans).Info.Duration);
            await trans.CommitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, beginTransCount);
            Assert.Equal(1, commitCount);
        }
#else
        public void CommitAsync() { }
#endif

        [Fact]
        public void Rollback()
        {
            var stopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), stopwatch });
            var duration = TimeSpan.FromMilliseconds(700);
            int beginTransCount = 0, rollbackCount = 0;
            Guid id = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (info) =>
                {
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    id = info.Id;
                    beginTransCount++;
                },
                RollbackTransaction = (info) =>
                {
                    Assert.Equal(id, info.Id);
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    rollbackCount++;
                },
            };
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler, stopwatches.Dequeue);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            Assert.Equal(0, beginTransCount);
            Assert.Equal(0, rollbackCount);
            connectionId = tracingConnection.Info.ConnectionId;
            using var trans = tracingConnection.BeginTransaction();
            Assert.Equal(1, beginTransCount);
            Assert.Equal(0, rollbackCount);
            stopwatch.Advance(duration);
            Assert.Equal(duration, ((TracingTransaction)trans).Info.Duration);
            trans.Rollback();
            Assert.Equal(1, beginTransCount);
            Assert.Equal(1, rollbackCount);
        }

        [Fact]
#if LIBRARY_NET
        public async Task RollbackAsync()
        {
            var stopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), stopwatch });
            var duration = TimeSpan.FromMilliseconds(800);
            int beginTransCount = 0, rollbackCount = 0;
            Guid id = default, connectionId = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (info) =>
                {
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    id = info.Id;
                    beginTransCount++;
                },
                RollbackTransaction = (info) =>
                {
                    Assert.Equal(id, info.Id);
                    Assert.Equal(connectionId, info.ConnectionInfo.ConnectionId);
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    rollbackCount++;
                },
            };
            await using var c = new TestConnection();
            await using var tracingConnection = new TracingConnection(c, traceHandler, stopwatches.Dequeue);
            tracingConnection.ConnectionString = "test";
            await tracingConnection.OpenAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, beginTransCount);
            Assert.Equal(0, rollbackCount);
            connectionId = tracingConnection.Info.ConnectionId;
            await using var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, beginTransCount);
            Assert.Equal(0, rollbackCount);
            stopwatch.Advance(duration);
            Assert.Equal(duration, ((TracingTransaction)trans).Info.Duration);
            await trans.RollbackAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, beginTransCount);
            Assert.Equal(1, rollbackCount);
        }
#else
        public void RollbackAsync() { }
#endif

        [Fact]
        public void DisposeTest()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
            };
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            var trans = tracingConnection.BeginTransaction();
            var innerTrans = (TestTransaction)((TracingTransaction)trans).InnerTransaction;
            Assert.False(innerTrans.IsDisposed);
            trans.Dispose();
            Assert.True(innerTrans.IsDisposed);
        }

        [Fact]
        public void DisposeStopsDuration()
        {
            var stopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), stopwatch });
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
            };
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, traceHandler, stopwatches.Dequeue);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();

            var transaction = Assert.IsType<TracingTransaction>(tracingConnection.BeginTransaction());
            var info = transaction.Info;
            var duration = TimeSpan.FromMilliseconds(500);
            stopwatch.Advance(duration);
            Assert.Equal(duration, info.Duration);

            transaction.Dispose();
            Assert.Equal(duration, info.Duration);
            stopwatch.Advance(TimeSpan.FromMilliseconds(100));
            Assert.Equal(duration, info.Duration);
        }

        [Fact]
#if LIBRARY_NET
        public async Task DisposeAsyncTest()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
            };
            await using var c = new TestConnection();
            await using var tracingConnection = new TracingConnection(c, traceHandler);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            var trans = await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            var innerTrans = (TestTransaction)((TracingTransaction)trans).InnerTransaction;
            Assert.False(innerTrans.IsDisposed);
            await trans.DisposeAsync();
            Assert.True(innerTrans.IsDisposed);
        }
#else
        public void DisposeAsyncTest() { }
#endif

#if LIBRARY_NET
        [Fact]
        public async Task DisposeAsyncStopsDuration()
        {
            var stopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), stopwatch });
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
            };
            await using var connection = new TestConnection();
            await using var tracingConnection = new TracingConnection(connection, traceHandler, stopwatches.Dequeue);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();

            var transaction = Assert.IsType<TracingTransaction>(await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken));
            var info = transaction.Info;
            var duration = TimeSpan.FromMilliseconds(500);
            stopwatch.Advance(duration);
            Assert.Equal(duration, info.Duration);

            await transaction.DisposeAsync();
            Assert.Equal(duration, info.Duration);
            stopwatch.Advance(TimeSpan.FromMilliseconds(100));
            Assert.Equal(duration, info.Duration);
        }
#endif

        [Fact]
        public void DisposeLeak()
        {
            int leakCount = 0;
            void Test()
            {
                Guid id = default, connectionId = default;
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    BeginTransaction = (_) => { },
                    RollbackTransaction = (_) => { },
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.Transaction, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(connectionId, ((TransactionInfo)info).ConnectionInfo.Id);
                        Assert.Equal(nameof(TracingTransactionTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
                using var innerConnection = new TestConnection();
                using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                connectionId = tracingConnection.Info.Id;
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
#pragma warning disable CA2000
                var trans = tracingConnection.BeginTransaction();
#pragma warning restore CA2000
                id = ((TracingTransaction)trans).Info.Id;
                trans.Rollback();
                tracingConnection.Close();
                Assert.Equal(0, leakCount);
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }

        [Fact]
        public void DisposeLeakIsNotDetectedWhenConstructorFails()
        {
            int leakCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => throw new InvalidOperationException(),
                DisposeLeakDetected = (_) => leakCount++,
            };
            void Test()
            {
                using var innerConnection = new TestConnection();
                using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                Assert.Throws<InvalidOperationException>(() => tracingConnection.BeginTransaction());
                tracingConnection.Close();
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);
        }

        [Fact]
        public void InnerTransactionIsDisposedWhenWrappingFails()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => throw new InvalidOperationException(),
            };
            using var innerConnection = new TestConnection() { ConnectionString = "test" };
            using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
            tracingConnection.Open();
            Assert.Throws<InvalidOperationException>(() => tracingConnection.BeginTransaction());
            Assert.True(innerConnection.LastTransaction!.IsDisposed);
        }

#if LIBRARY_NET
        [Fact]
        public async Task InnerTransactionIsDisposedWhenWrappingFailsAsync()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => throw new InvalidOperationException(),
            };
            using var innerConnection = new TestConnection() { ConnectionString = "test" };
            using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
            tracingConnection.Open();
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken));
            Assert.True(innerConnection.LastTransaction!.IsDisposed);
        }
#endif

        [Fact]
#if LIBRARY_NET
        public async Task HandlerExceptionIsKeptWhenInnerTransactionDisposeThrows()
#else
        public void HandlerExceptionIsKeptWhenInnerTransactionDisposeThrows()
#endif
        {
            var handlerError = new InvalidOperationException("handler failure");
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => throw handlerError,
            };
            using var innerConnection = new TestConnection() { ConnectionString = "test", TransactionDisposeException = new NotSupportedException("dispose failure") };
            using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
            tracingConnection.Open();

            // 破棄時の例外は無視され、きっかけとなったハンドラーの例外が throw される。
            Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => tracingConnection.BeginTransaction()));
            Assert.True(innerConnection.LastTransaction!.IsDisposed);
#if LIBRARY_NET
            Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(async () => await tracingConnection.BeginTransactionAsync(TestContext.Current.CancellationToken)));
            Assert.True(innerConnection.LastTransaction!.IsDisposed);
#endif
        }

        //

        private static TestTraceHandler CreateLongRunningTraceHandler(Action<TransactionInfo> detected)
            => new()
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommitTransaction = (_) => { },
                RollbackTransaction = (_) => { },
                LongRunningTransactionDetected = detected,
            };

        // 接続の長時間 Open の監視は無効のため、スケジューラーに登録されるのはトランザクションのタイマーだけになる。
        private static TracingConnection CreateOpenedConnection(TestConnection innerConnection, DataAccessTraceHandler traceHandler,
            TimeSpan threshold, ITimerScheduler scheduler)
        {
            var context = new TracingContext(traceHandler, longRunningTransactionThreshold: threshold, timerScheduler: scheduler);
            var connection = new TracingConnection(innerConnection, context, null);
            connection.ConnectionString = "test";
            connection.Open();
            return connection;
        }

        [Fact]
        public void LongRunningTransactionDetected()
        {
            var scheduler = new TestTimerScheduler();
            var detected = new List<TransactionInfo>();
            var traceHandler = CreateLongRunningTraceHandler(detected.Add);

            using var innerConnection = new TestConnection();
            using var connection = CreateOpenedConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            using var transaction = (TracingTransaction)connection.BeginTransaction();

            var timer = Assert.Single(scheduler.Timers);
            Assert.Equal(TimeSpan.FromSeconds(30), timer.DueTime);
            timer.Fire();
            Assert.Same(transaction.Info, Assert.Single(detected));
            Assert.True(timer.IsDisposed);

            // 1 つのトランザクションにつき通知は 1 回だけ。
            timer.Fire();
            Assert.Single(detected);
        }

        [Fact]
        public void LongRunningTransactionNotDetectedAfterCompletion()
        {
            var scheduler = new TestTimerScheduler();
            var traceHandler = CreateLongRunningTraceHandler((_) => Assert.Fail());

            using var innerConnection = new TestConnection();
            using var connection = CreateOpenedConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);

            using (var committed = connection.BeginTransaction())
                committed.Commit();
            using (var rolledBack = connection.BeginTransaction())
                rolledBack.Rollback();
            using (connection.BeginTransaction())
            {
                // Commit / Rollback せずに Dispose する。
            }

            Assert.Equal(3, scheduler.Timers.Count);
            foreach (var timer in scheduler.Timers)
            {
                Assert.True(timer.IsDisposed);
                // 終了と同時にタイマーが発生しても通知しない。
                timer.Fire();
            }
        }

        [Fact]
        public void LongRunningTransactionNotDetectedAfterConnectionClosed()
        {
            var scheduler = new TestTimerScheduler();
            var traceHandler = CreateLongRunningTraceHandler((_) => Assert.Fail());

            using var innerConnection = new TestConnection();
            using var connection = CreateOpenedConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);

            // 終了しないまま接続を Close すると、トランザクションはロールバックされる。
            using var closed = connection.BeginTransaction();
            connection.Close();
            Assert.Single(scheduler.Timers).Fire();

            // Close 後に Open し直しても、開始時とは別の接続として扱う。
            connection.Open();
            using var reopened = connection.BeginTransaction();
            connection.Close();
            connection.Open();
            scheduler.Timers[1].Fire();
        }

        [Fact]
        public void LongRunningTransactionNotMonitoredWithoutThreshold()
        {
            var scheduler = new TestTimerScheduler();
            var traceHandler = CreateLongRunningTraceHandler((_) => Assert.Fail());

            using var innerConnection = new TestConnection();
            using var connection = CreateOpenedConnection(innerConnection, traceHandler, TimeSpan.Zero, scheduler);
            using var transaction = connection.BeginTransaction();
            Assert.Empty(scheduler.Timers);
        }

        [Fact]
        public void LongRunningTransactionNotMonitoredWhenWrapped()
        {
            var traceHandler = CreateLongRunningTraceHandler((_) => Assert.Fail());
            var context = new TracingContext(traceHandler, longRunningTransactionThreshold: TimeSpan.FromSeconds(30));
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, context, null);
            using var innerTransaction = new TestTransaction(innerConnection, IsolationLevel.ReadCommitted);
            using var wrapped = TracingTransaction.Wrap(innerTransaction, context, connection);
            Assert.Null(wrapped.GetPrivateFieldValue<ThresholdWatch<TransactionInfo>>("_longRunningWatch"));
        }

        [Fact]
        public void LongRunningTransactionMonitorStoppedWhenFinalized()
        {
            var scheduler = new TestTimerScheduler();
            int leakCount = 0;
            // Dispose 漏れとして通知するため、長時間トランザクションとしては通知しない。
            var traceHandler = CreateLongRunningTraceHandler((_) => Assert.Fail());
            traceHandler.DisposeLeakDetected = (_) => leakCount++;

            using var innerConnection = new TestConnection();
            using var connection = CreateOpenedConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            void BeginWithoutDispose()
            {
#pragma warning disable CA2000
                connection.BeginTransaction();
#pragma warning restore CA2000
            }
            BeginWithoutDispose();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();

            Assert.Equal(1, leakCount);
            Assert.True(Assert.Single(scheduler.Timers).IsDisposed);
        }

        [Fact]
        public void LongRunningTransactionHandlerExceptionIsIgnored()
        {
            var scheduler = new TestTimerScheduler();
            int detectedCount = 0;
            var traceHandler = CreateLongRunningTraceHandler((_) =>
            {
                detectedCount++;
                throw new InvalidOperationException();
            });

            using var innerConnection = new TestConnection();
            using var connection = CreateOpenedConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            using var transaction = connection.BeginTransaction();
            Assert.Single(scheduler.Timers).Fire();
            Assert.Equal(1, detectedCount);
        }

        [Fact]
#if LIBRARY_NET
        public async Task LongRunningTransactionDetectedWithBeginTransactionAsync()
        {
            var scheduler = new TestTimerScheduler();
            var detected = new List<TransactionInfo>();
            var traceHandler = CreateLongRunningTraceHandler(detected.Add);

            using var innerConnection = new TestConnection();
            using var connection = CreateOpenedConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            await using var transaction = (TracingTransaction)await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            Assert.Single(scheduler.Timers).Fire();
            Assert.Same(transaction.Info, Assert.Single(detected));
        }
#else
        public void LongRunningTransactionDetectedWithBeginTransactionAsync() { }
#endif

#if LIBRARY_NET
        [Fact]
        public async Task SavepointsAreForwardedWithoutEndingTransaction()
        {
            var scheduler = new TestTimerScheduler();
            var detected = new List<TransactionInfo>();
            var traceHandler = CreateLongRunningTraceHandler(detected.Add);
            // セーブポイントへのロールバックでは、トランザクションのロールバックとして通知しない。
            traceHandler.RollbackTransaction = (_) => Assert.Fail();

            using var innerConnection = new TestConnection();
            using var connection = CreateOpenedConnection(innerConnection, traceHandler, TimeSpan.FromSeconds(30), scheduler);
            await using var transaction = (TracingTransaction)await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);

            Assert.True(transaction.SupportsSavepoints);
            transaction.Save("s1");
            transaction.Rollback("s1");
            transaction.Release("s1");
            var cancellationToken = TestContext.Current.CancellationToken;
            await transaction.SaveAsync("s2", cancellationToken);
            await transaction.RollbackAsync("s2", cancellationToken);
            await transaction.ReleaseAsync("s2", cancellationToken);
            var innerTransaction = innerConnection.LastTransaction!;
            Assert.Equal(["Save s1", "Rollback s1", "Release s1", "SaveAsync s2", "RollbackAsync s2", "ReleaseAsync s2"], innerTransaction.SavepointOperations);
            Assert.Equal([cancellationToken, cancellationToken, cancellationToken], innerTransaction.SavepointCancellationTokens);

            // トランザクションは終了していないため、長時間トランザクションの監視は続いている。
            var timer = Assert.Single(scheduler.Timers);
            Assert.False(timer.IsDisposed);
            timer.Fire();
            Assert.Same(transaction.Info, Assert.Single(detected));
        }
#endif

        [Fact]
        public void LongRunningTransactionDetectedWithSystemTimer()
        {
            using var detectedEvent = new ManualResetEvent(false);
            TransactionInfo? detectedInfo = null;
            var traceHandler = CreateLongRunningTraceHandler((info) =>
            {
                detectedInfo = info;
                detectedEvent.Set();
            });

            var context = new TracingContext(traceHandler, longRunningTransactionThreshold: TimeSpan.FromMilliseconds(50));
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, context, null);
            connection.ConnectionString = "test";
            connection.Open();
            using var transaction = (TracingTransaction)connection.BeginTransaction();

            Assert.True(detectedEvent.WaitOne(10000, false));
            Assert.Same(transaction.Info, detectedInfo);
            Assert.True(detectedInfo!.Duration > TimeSpan.Zero);
        }

        //

        [Fact]
        public void UncompletedTransactionDetectedOnDispose()
        {
            var stopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), stopwatch });
            var duration = TimeSpan.FromMilliseconds(400);
            var detected = new List<TransactionInfo>();
            var unused = new List<DbObjectInfo>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                UncompletedTransactionDetected = (info) =>
                {
                    // Duration は Dispose 時点で確定し、以降は進まない。
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    detected.Add(info);
                },
                UnusedObjectDetected = unused.Add,
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler, stopwatches.Dequeue);
            connection.ConnectionString = "test";
            connection.Open();
            var transaction = (TracingTransaction)connection.BeginTransaction();
            stopwatch.Advance(duration);

            transaction.Dispose();
            var info = Assert.Single(detected);
            Assert.Same(transaction.Info, info);
            Assert.Equal(connection.Info.ConnectionId, info.ConnectionInfo.ConnectionId);
            Assert.Equal(nameof(TracingTransactionTest), info.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(UncompletedTransactionDetectedOnDispose), info.CreationMethod?.Name);
            // 未使用のトランザクションが未完了で Dispose された場合は、両方通知される。
            Assert.Contains(info, unused);

            // 複数回 Dispose されても未完了の通知は 1 回のみ。
            transaction.Dispose();
            Assert.Single(detected);
        }

#if LIBRARY_NET
        [Fact]
        public async Task UncompletedTransactionDetectedOnDisposeAsync()
        {
            var stopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), stopwatch });
            var duration = TimeSpan.FromMilliseconds(450);
            var detected = new List<TransactionInfo>();
            var unused = new List<DbObjectInfo>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                UncompletedTransactionDetected = (info) =>
                {
                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    detected.Add(info);
                },
                UnusedObjectDetected = unused.Add,
            };

            await using var innerConnection = new TestConnection();
            await using var connection = new TracingConnection(innerConnection, traceHandler, stopwatches.Dequeue);
            connection.ConnectionString = "test";
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            var transaction = (TracingTransaction)await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            stopwatch.Advance(duration);

            await transaction.DisposeAsync();
            var info = Assert.Single(detected);
            Assert.Same(transaction.Info, info);
            Assert.Contains(info, unused);

            // 複数回 DisposeAsync されても未完了の通知は 1 回のみ。
            await transaction.DisposeAsync();
            Assert.Single(detected);
        }
#endif

        [Fact]
        public void UncompletedTransactionNotDetectedAfterCommitOrRollback()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommitTransaction = (_) => { },
                RollbackTransaction = (_) => { },
                UncompletedTransactionDetected = (_) => Assert.Fail(),
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            connection.Open();

            using (var committed = connection.BeginTransaction())
                committed.Commit();
            using (var rolledBack = connection.BeginTransaction())
                rolledBack.Rollback();
        }

#if LIBRARY_NET
        [Fact]
        public async Task UncompletedTransactionNotDetectedAfterCommitOrRollbackAsync()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommitTransaction = (_) => { },
                RollbackTransaction = (_) => { },
                UncompletedTransactionDetected = (_) => Assert.Fail(),
            };

            await using var innerConnection = new TestConnection();
            await using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            await connection.OpenAsync(TestContext.Current.CancellationToken);

            await using (var committed = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken))
                await committed.CommitAsync(TestContext.Current.CancellationToken);
            await using (var rolledBack = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken))
                await rolledBack.RollbackAsync(TestContext.Current.CancellationToken);
        }
#endif

        [Fact]
        public void UncompletedTransactionNotDetectedWhenCommitOrRollbackThrows()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                UncompletedTransactionDetected = (_) => Assert.Fail(),
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            connection.Open();

            using (var commitFailed = connection.BeginTransaction())
            {
                innerConnection.LastTransaction!.CommitException = new InvalidOperationException("commit failed");
                Assert.Throws<InvalidOperationException>(() => commitFailed.Commit());
            }

            using (var rollbackFailed = connection.BeginTransaction())
            {
                innerConnection.LastTransaction!.RollbackException = new InvalidOperationException("rollback failed");
                Assert.Throws<InvalidOperationException>(() => rollbackFailed.Rollback());
            }
        }

#if LIBRARY_NET
        [Fact]
        public async Task UncompletedTransactionNotDetectedWhenCommitOrRollbackAsyncThrows()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                UncompletedTransactionDetected = (_) => Assert.Fail(),
            };

            await using var innerConnection = new TestConnection();
            await using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            await connection.OpenAsync(TestContext.Current.CancellationToken);

            await using (var commitFailed = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                innerConnection.LastTransaction!.CommitException = new InvalidOperationException("commit failed");
                await Assert.ThrowsAsync<InvalidOperationException>(() => commitFailed.CommitAsync(TestContext.Current.CancellationToken));
            }

            await using (var rollbackFailed = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken))
            {
                innerConnection.LastTransaction!.RollbackException = new InvalidOperationException("rollback failed");
                await Assert.ThrowsAsync<InvalidOperationException>(() => rollbackFailed.RollbackAsync(TestContext.Current.CancellationToken));
            }
        }
#endif

        [Fact]
        public void UncompletedTransactionNotDetectedWhenWrapped()
        {
            var traceHandler = new TestTraceHandler
            {
                UncompletedTransactionDetected = (_) => Assert.Fail(),
            };
            var context = new TracingContext(traceHandler);
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, context, null);
            using var innerTransaction = new TestTransaction(innerConnection, IsolationLevel.ReadCommitted);
            using var wrapped = TracingTransaction.Wrap(innerTransaction, context, connection);
        }

        [Fact]
        public void UncompletedTransactionDetectedAfterConnectionClosed()
        {
            var detected = new List<TransactionInfo>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                UncompletedTransactionDetected = detected.Add,
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            connection.Open();

            var transaction = (TracingTransaction)connection.BeginTransaction();
            connection.Close();
            Assert.Empty(detected);

            transaction.Dispose();
            Assert.Same(transaction.Info, Assert.Single(detected));
        }

        [Fact]
        public void UncompletedTransactionNotDetectedWhenFinalized()
        {
            int leakCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                DisposeLeakDetected = (_) => leakCount++,
                UncompletedTransactionDetected = (_) => Assert.Fail(),
            };

            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            connection.Open();

            void BeginWithoutDispose()
            {
#pragma warning disable CA2000
                connection.BeginTransaction();
#pragma warning restore CA2000
            }
            BeginWithoutDispose();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();

            Assert.Equal(1, leakCount);
        }

#if LIBRARY_NET
        [Fact]
        public async Task UncompletedTransactionDetectedAfterSavepointRollback()
        {
            var detected = new List<TransactionInfo>();
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                UncompletedTransactionDetected = detected.Add,
            };

            await using var innerConnection = new TestConnection();
            await using var connection = new TracingConnection(innerConnection, traceHandler);
            connection.ConnectionString = "test";
            await connection.OpenAsync(TestContext.Current.CancellationToken);

            var transaction = (TracingTransaction)await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            transaction.Save("s1");
            transaction.Rollback("s1");
            await transaction.SaveAsync("s2", TestContext.Current.CancellationToken);
            await transaction.RollbackAsync("s2", TestContext.Current.CancellationToken);
            await transaction.DisposeAsync();

            Assert.Same(transaction.Info, Assert.Single(detected));
        }
#endif
    }
}
