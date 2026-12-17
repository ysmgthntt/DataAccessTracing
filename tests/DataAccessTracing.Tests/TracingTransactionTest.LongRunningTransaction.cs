using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingTransactionTest
    {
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
    }
}
