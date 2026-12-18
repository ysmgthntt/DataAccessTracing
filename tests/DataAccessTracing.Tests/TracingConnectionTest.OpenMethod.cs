using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingConnectionTest
    {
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
