#if LIBRARY_NET
using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable IDE0042

namespace DataAccessTracing.Tests
{
    public partial class TracingBatchTest
    {
        [Fact]
        public async Task PropertiesConnectionTransactionAndOperationsAreForwarded()
        {
            var handler = new TestTraceHandler { BeginTransaction = _ => { } };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, handler);
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var tracingTransaction = new TracingTransaction(transaction, new TracingContext(handler), null, tracingConnection);
            batch.Timeout = 42;
            Assert.Equal(42, inner.Timeout);
            inner.Timeout = 17;
            Assert.Equal(17, batch.Timeout);
            batch.Connection = tracingConnection;
            Assert.Same(tracingConnection, batch.Connection);
            Assert.Same(connection, inner.Connection);
            batch.Transaction = tracingTransaction;
            Assert.Same(tracingTransaction, batch.Transaction);
            Assert.Same(transaction, inner.Transaction);
            batch.Transaction = null;
            Assert.Null(inner.Transaction);
            batch.Connection = null;
            Assert.Null(inner.Connection);
            batch.Cancel();
            batch.Prepare();
            await batch.PrepareAsync(TestContext.Current.CancellationToken);
            Assert.Equal(1, inner.CancelCount);
            Assert.Equal(2, inner.PrepareCount);
            Assert.Equal(TestContext.Current.CancellationToken, inner.CancellationToken);
        }

        [Fact]
        public void RejectedConnectionAndTransactionPreservePreviousValues()
        {
            var handler = new TestTraceHandler { BeginTransaction = _ => { } };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            using var connection = new TestConnection();
            using var otherConnection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, handler);
            using var otherTracingConnection = new TracingConnection(otherConnection, handler);
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var otherTransaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var tracingTransaction = new TracingTransaction(transaction, new TracingContext(handler), null, tracingConnection);
            using var otherTracingTransaction = new TracingTransaction(otherTransaction, new TracingContext(handler), null, tracingConnection);
            batch.Connection = tracingConnection;
            batch.Transaction = tracingTransaction;

            var error = new InvalidOperationException("rejected");
            inner.SettingConnection = _ => throw error;
            foreach (var candidate in new System.Data.Common.DbConnection?[] { otherTracingConnection, otherConnection, null })
            {
                Assert.Same(error, Assert.Throws<InvalidOperationException>(() => batch.Connection = candidate));
                Assert.Same(tracingConnection, batch.Connection);
                Assert.Same(connection, inner.Connection);
            }
            inner.SettingConnection = null;

            inner.SettingTransaction = _ => throw error;
            foreach (var candidate in new System.Data.Common.DbTransaction?[] { otherTracingTransaction, otherTransaction, null })
            {
                Assert.Same(error, Assert.Throws<InvalidOperationException>(() => batch.Transaction = candidate));
                Assert.Same(tracingTransaction, batch.Transaction);
                Assert.Same(transaction, inner.Transaction);
            }
            inner.SettingTransaction = null;
        }

        [Fact]
        public void WrapperPreparationFailurePreservesPreviousValues()
        {
            var error = new InvalidOperationException("preparation failure");
            var handler = new TestTraceHandler { BeginTransaction = _ => { }, ConnectionOpened = _ => throw error };
            using var inner = new TestBatch();
            int stopwatchCalls = 0;
            using var batch = new TracingBatch(inner, handler, stopwatchFactory: () =>
            {
                if (stopwatchCalls++ == 0)
                    return SystemStopwatch.Factory();
                throw error;
            });
            using var connection = new TestConnection();
            using var otherConnection = new TestConnection(true);
            using var tracingConnection = new TracingConnection(connection, handler);
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var otherTransaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var tracingTransaction = new TracingTransaction(transaction, new TracingContext(handler), null, tracingConnection);
            batch.Connection = tracingConnection;
            batch.Transaction = tracingTransaction;

            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => batch.Connection = otherConnection));
            Assert.Same(tracingConnection, batch.Connection);
            Assert.Same(connection, inner.Connection);
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => batch.Transaction = otherTransaction));
            Assert.Same(tracingTransaction, batch.Transaction);
            Assert.Same(transaction, inner.Transaction);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DisposingRawConnectionDoesNotReportWrappedConnectionLeak(bool throughTransaction)
        {
            int connectionLeaks = 0;
            var handler = new TestTraceHandler
            {
                DisposeLeakDetected = info =>
                {
                    if (info.Kind == DbObjectKind.Connection)
                        Interlocked.Increment(ref connectionLeaks);
                },
            };
            var wrapper = CreateReleasedConnectionWrapper(handler, throughTransaction);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(wrapper.IsAlive);
            Assert.Equal(0, connectionLeaks);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference CreateReleasedConnectionWrapper(TestTraceHandler handler, bool throughTransaction)
        {
            using var connection = new TestConnection();
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var innerBatch = new TestBatch();
            using var batch = new TracingBatch(innerBatch, handler);
            TracingConnection wrapper;
            if (throughTransaction)
            {
                batch.Transaction = transaction;
                var tracingTransaction = Assert.IsType<TracingTransaction>(batch.Transaction);
                wrapper = Assert.IsType<TracingConnection>(tracingTransaction.Connection);
                batch.Transaction = null;
            }
            else
            {
                batch.Connection = connection;
                wrapper = Assert.IsType<TracingConnection>(batch.Connection);
                batch.Connection = null;
            }
            Assert.Same(connection, wrapper.InnerConnection);
            connection.Dispose();
            Assert.True(connection.IsDisposed);
            return new WeakReference(wrapper);
        }

        [Fact]
        public void SetUnwrappedTransaction()
        {
            int beginCount = 0;
            var handler = new TestTraceHandler { BeginTransaction = _ => beginCount++ };
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, handler);
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler, tracingConnection);
            var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);

            batch.Transaction = transaction;
            var tracingTransaction = Assert.IsType<TracingTransaction>(batch.Transaction);
            Assert.Same(transaction, tracingTransaction.InnerTransaction);
            Assert.Same(transaction, inner.Transaction);
            Assert.Equal(0, beginCount);

            batch.Transaction = null;
            Assert.Null(batch.Transaction);
            Assert.Null(inner.Transaction);
            tracingTransaction.Dispose();
        }

        [Fact]
        public void DisposingRawTransactionDoesNotReportWrappedTransactionLeak()
        {
            int transactionLeaks = 0;
            var handler = new TestTraceHandler
            {
                DisposeLeakDetected = info =>
                {
                    if (info.Kind == DbObjectKind.Transaction)
                        Interlocked.Increment(ref transactionLeaks);
                },
            };
            var wrapper = CreateReleasedTransactionWrapper(handler);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(wrapper.IsAlive);
            Assert.Equal(0, transactionLeaks);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static WeakReference CreateReleasedTransactionWrapper(TestTraceHandler handler)
        {
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, handler);
            using var innerBatch = new TestBatch();
            using var batch = new TracingBatch(innerBatch, handler, tracingConnection);
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            batch.Connection = tracingConnection;
            batch.Transaction = transaction;
            var wrapper = Assert.IsType<TracingTransaction>(batch.Transaction);
            Assert.Same(transaction, innerBatch.Transaction);
            batch.Transaction = null;
            return new WeakReference(wrapper);
        }

        [Fact]
        public void SetTransactionWithoutConnection()
        {
            TransactionInfo? begun = null;
            var handler = new TestTraceHandler { BeginTransaction = info => begun = info };
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, handler);
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler, tracingConnection);
            batch.Connection = tracingConnection;
            using var transaction = new DetachedTestTransaction(connection);

            batch.Transaction = transaction;
            using var wrapped = Assert.IsType<TracingTransaction>(batch.Transaction);
            Assert.Same(transaction, wrapped.InnerTransaction);
            Assert.Same(transaction, inner.Transaction);
            Assert.Null(wrapped.Connection);
            //Assert.Null(wrapped.Info.ConnectionInfo);
            Assert.Null(begun);
            Assert.Same(tracingConnection, batch.Connection);
            Assert.Same(connection, inner.Connection);
        }

        [Fact]
        public void ExecutionMarksAssociatedObjectsUsed()
        {
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                BeginTransaction = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
            };
            // トランザクションは、開始時の接続が Open のままの場合だけ実行に使われる。
            using var innerConnection = new TestConnection(true);
            using var connection = new TracingConnection(innerConnection, handler);
            using var innerTransaction = new TestTransaction(innerConnection, IsolationLevel.ReadCommitted);
            using var transaction = new TracingTransaction(innerTransaction, new TracingContext(handler), null, connection);
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler, connection);
            batch.Transaction = transaction;
            CommandExecutionInfo? seen = null;
            handler.CommandExecuting = info => seen = info;
            AddCommands(batch);
            {
                batch.ExecuteNonQuery();
                Assert.NotNull(seen);
                Assert.Same(connection.Info, seen.ConnectionInfo);
                Assert.Same(transaction.Info, seen.TransactionInfo);
            }
            Assert.True(connection.Info.IsUsed);
            Assert.True(transaction.Info.IsUsed);
            Assert.True(batch.GetPrivateFieldValue<CommandInfo>("_info")!.IsUsed);
        }

        [Fact]
        public void CompletedTransactionIsNotUsedForExecution()
        {
            var transactionInfos = new List<TransactionInfo?>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                BeginTransaction = _ => { },
                CommitTransaction = _ => { },
                CommandExecuting = info => transactionInfos.Add(info.TransactionInfo),
                CommandExecuted = _ => { },
            };
            using var innerConnection = new TestConnection(true);
            using var connection = new TracingConnection(innerConnection, handler);
            using var innerTransaction = new TestTransaction(innerConnection, IsolationLevel.ReadCommitted);
            using var transaction = new TracingTransaction(innerTransaction, new TracingContext(handler), null, connection);
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler, connection);
            batch.Transaction = transaction;
            inner.BatchCommands.Add(inner.CreateBatchCommand());
            batch.ExecuteNonQuery();
            transaction.Commit();

            // Npgsql のように、完了したトランザクションが内部のバッチに残る場合も、実行には使われない。
            Assert.Same(transaction, batch.Transaction);
            batch.ExecuteNonQuery();

            // 内部のバッチが完了したトランザクションを null に戻した場合は、ラッパーも null を返す。
            inner.Transaction = null;
            Assert.Null(batch.Transaction);
            batch.ExecuteNonQuery();

            Assert.Equal(new TransactionInfo?[] { transaction.Info, null, null }, transactionInfos);
        }

        [Fact]
        public void RawConnectionAndTransactionFollowCommandBehavior()
        {
            var handler = new TestTraceHandler();
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            using var connection = new TestConnection();
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            batch.Connection = connection;
            using var wrapped = Assert.IsType<TracingConnection>(batch.Connection);
            Assert.Same(connection, wrapped.InnerConnection);
            Assert.Same(connection, inner.Connection);
            batch.Transaction = transaction;
            using var wrappedTransaction = Assert.IsType<TracingTransaction>(batch.Transaction);
            Assert.Same(transaction, wrappedTransaction.InnerTransaction);
            Assert.Same(transaction, inner.Transaction);
        }
    }
}
#endif
