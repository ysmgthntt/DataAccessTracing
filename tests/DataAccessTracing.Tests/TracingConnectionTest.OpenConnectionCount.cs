using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingConnectionTest
    {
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
