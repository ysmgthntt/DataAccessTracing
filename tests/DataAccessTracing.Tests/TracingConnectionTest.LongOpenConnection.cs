using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingConnectionTest
    {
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
    }
}
