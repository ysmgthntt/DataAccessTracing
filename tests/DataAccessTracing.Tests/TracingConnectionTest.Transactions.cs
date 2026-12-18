using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingConnectionTest
    {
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
    }
}
