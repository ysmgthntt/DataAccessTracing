using System.Data;
using DataAccessTracing.Diagnostics;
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
            using var tracingTrans = new TracingTransaction(oracleTrans, traceHandler, tracingConnection, SystemStopwatch.Factory());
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
            var context = new TracingContext(handler, false);
            using var matchingTransaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var matching = TracingTransaction.Wrap(matchingTransaction, context, existing, SystemStopwatch.Factory);
            Assert.Same(existing, matching.Connection);
            Assert.Same(existing.Info, matching.Info.ConnectionInfo);

            using var otherTransaction = new TestTransaction(otherConnection, IsolationLevel.ReadCommitted);
            using var other = TracingTransaction.Wrap(otherTransaction, context, existing, SystemStopwatch.Factory);
            using var otherTracingConnection = Assert.IsType<TracingConnection>(other.Connection);
            Assert.NotSame(existing, otherTracingConnection);
            Assert.Same(otherConnection, otherTracingConnection.InnerConnection);
            Assert.Same(otherTracingConnection.Info, other.Info.ConnectionInfo);

            using var detached = new DetachedTestTransaction(connection);
            using var wrappedDetached = TracingTransaction.Wrap(detached, context, null, SystemStopwatch.Factory);
            Assert.Null(wrappedDetached.Connection);
            //Assert.Null(wrappedDetached.Info.ConnectionInfo);
            Assert.Equal(0, beginCount);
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
#if NET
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
#if NET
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
#if NET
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

#if NET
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
    }
}
