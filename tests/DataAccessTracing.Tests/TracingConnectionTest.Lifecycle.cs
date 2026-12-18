using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable IDE0039

namespace DataAccessTracing.Tests
{
    public partial class TracingConnectionTest
    {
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
    }
}
