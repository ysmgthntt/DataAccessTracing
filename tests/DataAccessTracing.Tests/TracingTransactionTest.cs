using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingTransactionTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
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

        private sealed class TransactionTrace(int milliseconds)
        {
            private readonly TestStopwatch _stopwatch = new();
            private readonly TimeSpan _duration = TimeSpan.FromMilliseconds(milliseconds);
            private Guid _connectionId;
            private Guid _transactionId;
            private int _beginCount;
            private int _completionCount;

            public TracingConnection CreateConnection(TestConnection inner, bool commit)
            {
                var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), _stopwatch });
                var handler = new TestTraceHandler
                {
                    ConnectionOpened = _ => { },
                    ConnectionClosed = _ => { },
                    BeginTransaction = OnBegin,
                };
                if (commit)
                    handler.CommitTransaction = OnCompleted;
                else
                    handler.RollbackTransaction = OnCompleted;

                return new TracingConnection(inner, handler, stopwatches.Dequeue) { ConnectionString = "test" };
            }

            private void OnBegin(TransactionInfo info)
            {
                Assert.Equal(_connectionId, info.ConnectionInfo.ConnectionId);
                Assert.Equal(TimeSpan.Zero, info.Duration);
                _stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                Assert.Equal(TimeSpan.Zero, info.Duration);
                _transactionId = info.Id;
                _beginCount++;
            }

            private void OnCompleted(TransactionInfo info)
            {
                Assert.Equal(_transactionId, info.Id);
                Assert.Equal(_connectionId, info.ConnectionInfo.ConnectionId);
                Assert.Equal(_duration, info.Duration);
                _stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                Assert.Equal(_duration, info.Duration);
                _completionCount++;
            }

            public void Opened(TracingConnection connection)
            {
                Assert.Equal(0, _beginCount);
                Assert.Equal(0, _completionCount);
                _connectionId = connection.Info.ConnectionId;
            }

            public void AdvanceActive(TracingTransaction transaction)
            {
                Assert.Equal(1, _beginCount);
                Assert.Equal(0, _completionCount);
                _stopwatch.Advance(_duration);
                Assert.Equal(_duration, transaction.Info.Duration);
            }

            public void CheckCompleted()
            {
                Assert.Equal(1, _beginCount);
                Assert.Equal(1, _completionCount);
            }
        }

        [Fact]
        public void Commit()
        {
            var trace = new TransactionTrace(500);
            using var inner = new TestConnection();
            using TracingConnection connection = trace.CreateConnection(inner, commit: true);
            connection.Open();
            trace.Opened(connection);

            using var transaction = (TracingTransaction)connection.BeginTransaction();
            trace.AdvanceActive(transaction);
            transaction.Commit();
            trace.CheckCompleted();
        }

        [Fact]
#if LIBRARY_NET
        public async Task CommitAsync()
        {
            var trace = new TransactionTrace(600);
            await using var inner = new TestConnection();
            await using TracingConnection connection = trace.CreateConnection(inner, commit: true);
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            trace.Opened(connection);

            await using var transaction = (TracingTransaction)await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            trace.AdvanceActive(transaction);
            await transaction.CommitAsync(TestContext.Current.CancellationToken);
            trace.CheckCompleted();
        }
#else
        public void CommitAsync() { }
#endif

        [Fact]
        public void Rollback()
        {
            var trace = new TransactionTrace(700);
            using var inner = new TestConnection();
            using TracingConnection connection = trace.CreateConnection(inner, commit: false);
            connection.Open();
            trace.Opened(connection);

            using var transaction = (TracingTransaction)connection.BeginTransaction();
            trace.AdvanceActive(transaction);
            transaction.Rollback();
            trace.CheckCompleted();
        }

        [Fact]
#if LIBRARY_NET
        public async Task RollbackAsync()
        {
            var trace = new TransactionTrace(800);
            await using var inner = new TestConnection();
            await using TracingConnection connection = trace.CreateConnection(inner, commit: false);
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            trace.Opened(connection);

            await using var transaction = (TracingTransaction)await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
            trace.AdvanceActive(transaction);
            await transaction.RollbackAsync(TestContext.Current.CancellationToken);
            trace.CheckCompleted();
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
    }
}
