using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingTransactionTest
    {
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
