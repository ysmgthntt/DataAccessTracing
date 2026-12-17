#if LIBRARY_NET
using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable IDE0042

namespace DataAccessTracing.Tests
{
    public partial class TracingBatchTest
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task ReaderReportsBatchExecutionId(bool asyncExecution, bool empty)
        {
            var executions = new List<BatchExecutionInfo>();
            var readers = new List<DataReaderInfo>();
            var handler = new BatchTraceHandler
            {
                Executed = info => executions.Add(info),
                ReaderClosed = info => readers.Add(info),
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            if (!empty)
                AddCommands(batch);

            for (int i = 0; i < 2; i++)
            {
                var reader = asyncExecution
                    ? await batch.ExecuteReaderAsync(TestContext.Current.CancellationToken)
                    : batch.ExecuteReader();
                reader.Dispose();
            }

            Assert.Equal(2, executions.Count);
            Assert.Equal(2, readers.Count);
            Assert.NotEqual(executions[0].BatchExecutionId, executions[1].BatchExecutionId);
            for (int i = 0; i < executions.Count; i++)
            {
                Assert.Equal(executions[i].BatchExecutionId, readers[i].BatchExecutionId);
                if (empty)
                    Assert.NotEqual(Guid.Empty, readers[i].ExecutionId);
                else
                    Assert.Equal(executions[i].CommandExecutions[0].ExecutionId, readers[i].ExecutionId);
            }
        }

        [Fact]
        public async Task InnerReaderIsDisposedWhenBatchExecutedHandlerThrows()
        {
            var handlerError = new InvalidOperationException("handler failure");
            var handler = new BatchTraceHandler { Executed = _ => throw handlerError };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            AddCommands(batch);

            // DataReader は呼び出し元に返らないため、内部の DataReader が破棄される。
            Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => batch.ExecuteReader()));
            var firstReader = inner.LastReader;
            Assert.True(firstReader?.IsClosed);

            Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(() => batch.ExecuteReaderAsync(TestContext.Current.CancellationToken)));
            Assert.NotSame(firstReader, inner.LastReader);
            Assert.True(inner.LastReader?.IsClosed);
        }

        [Fact]
        public async Task HandlerExceptionIsKeptWhenInnerReaderDisposeThrows()
        {
            var handlerError = new InvalidOperationException("handler failure");
            var handler = new BatchTraceHandler { Executed = _ => throw handlerError };
            using var inner = new TestBatch { ReaderDisposeException = new NotSupportedException("dispose failure") };
            using var batch = new TracingBatch(inner, handler);
            AddCommands(batch);

            // 破棄時の例外は無視され、きっかけとなったハンドラーの例外が throw される。
            Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => batch.ExecuteReader()));
            Assert.True(Assert.IsType<TestDataReader>(inner.LastReader).IsDisposed);

            Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(() => batch.ExecuteReaderAsync(TestContext.Current.CancellationToken)));
            Assert.True(Assert.IsType<TestDataReader>(inner.LastReader).IsDisposed);
        }

        [Fact]
        public async Task ReaderUsesConnectionFromExecutionWhenConnectionChanges()
        {
            var leaks = new List<Guid>();
            var handlerError = new InvalidOperationException("handler failure");

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            async Task<Guid> Execute(bool handlerThrows, bool asyncExecution)
            {
                var handler = new TestTraceHandler
                {
                    ConnectionOpened = _ => { },
                    ConnectionClosed = _ => { },
                    CommandExecuting = _ => { },
                    DataReaderClosed = _ => { },
                    DisposeLeakDetected = info => { if (info.Kind == DbObjectKind.Connection) leaks.Add(info.Id); },
                };
                using var originalInner = new TestConnection(true);
                using var replacementInner = new TestConnection(true);
#pragma warning disable CA2000
                var original = new TracingConnection(originalInner, handler);
                var replacement = new TracingConnection(replacementInner, handler);
#pragma warning restore CA2000
                using var inner = new TestBatch { Connection = originalInner };
                using var batch = new TracingBatch(inner, handler, original);
                AddCommands(batch);
                inner.ExecuteAction = () =>
                {
                    batch.Connection = replacement;
                    inner.Connection = originalInner;
                };
                handler.CommandExecuted = _ =>
                {
                    batch.Connection = replacement;
                    if (handlerThrows)
                        throw handlerError;
                };

                if (handlerThrows)
                {
                    if (asyncExecution)
                        Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(() => batch.ExecuteReaderAsync(CommandBehavior.CloseConnection, TestContext.Current.CancellationToken)));
                    else
                        Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => batch.ExecuteReader(CommandBehavior.CloseConnection)));
                }
                else
                {
                    using var reader = asyncExecution
                        ? await batch.ExecuteReaderAsync(CommandBehavior.CloseConnection, TestContext.Current.CancellationToken)
                        : batch.ExecuteReader(CommandBehavior.CloseConnection);
                    Assert.Same(original, reader.GetPrivateFieldValue<TracingConnection>("_connection"));
                }
                Assert.Equal(ConnectionState.Closed, originalInner.State);
                Assert.Equal(ConnectionState.Open, replacementInner.State);
                return replacement.Info.Id;
            }

            foreach (bool asyncExecution in new[] { false, true })
            {
                foreach (bool handlerThrows in new[] { false, true })
                {
                    leaks.Clear();
                    var replacementId = await Execute(handlerThrows, asyncExecution);
                    GC.Collect(2);
                    GC.WaitForPendingFinalizers();
                    Assert.Equal(replacementId, Assert.Single(leaks));
                }
            }
        }

        [Fact]
        public async Task ReaderHandlerFailureWithCloseConnectionDoesNotReportConnectionLeak()
        {
            int leakCount = 0;
            var handlerError = new InvalidOperationException("handler failure");
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => throw handlerError,
                DisposeLeakDetected = info => { if (info.Kind == DbObjectKind.Connection) leakCount++; },
            };

            [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
            async Task Execute(CommandBehavior behavior, bool disposeThrows, bool asyncExecution)
            {
                var innerConnection = new TestConnection(true);
#pragma warning disable CA2000
                var connection = new TracingConnection(innerConnection, handler);
#pragma warning restore CA2000
                using var inner = new TestBatch
                {
                    Connection = innerConnection,
                    ReaderDisposeException = disposeThrows ? new NotSupportedException("dispose failure") : null,
                };
                using var batch = new TracingBatch(inner, handler, connection);
                AddCommands(batch);
                if (asyncExecution)
                    Assert.Same(handlerError, await Assert.ThrowsAsync<InvalidOperationException>(() => batch.ExecuteReaderAsync(behavior, TestContext.Current.CancellationToken)));
                else
                    Assert.Same(handlerError, Assert.Throws<InvalidOperationException>(() => batch.ExecuteReader(behavior)));
                Assert.True(Assert.IsType<TestDataReader>(inner.LastReader).IsDisposed);
                Assert.Equal((behavior & CommandBehavior.CloseConnection) != 0 ? ConnectionState.Closed : ConnectionState.Open, innerConnection.State);
            }

            foreach (bool asyncExecution in new[] { false, true })
            {
                foreach (var behavior in new[] { CommandBehavior.CloseConnection, CommandBehavior.CloseConnection | CommandBehavior.SingleResult, CommandBehavior.Default })
                {
                    foreach (bool disposeThrows in new[] { false, true })
                    {
                        leakCount = 0;
                        await Execute(behavior, disposeThrows, asyncExecution);
                        GC.Collect(2);
                        GC.WaitForPendingFinalizers();
                        Assert.Equal(!disposeThrows && (behavior & CommandBehavior.CloseConnection) != 0 ? 0 : 1, leakCount);
                    }
                }
            }
        }

        [Fact]
        public async Task ExecuteReaderAsyncCapturesCreationMethodBeforeAwait()
        {
            // 内部のバッチの ExecuteReaderAsync が中断しても、await の前に取得した呼び出し元になる。
            DataReaderInfo? readerInfo = null;
            var handler = new TestTraceHandler
            {
                DataReaderClosed = info => readerInfo = info,
            };
            using var inner = new TestBatch { DelaysExecuteReaderAsync = true };
            using var batch = new TracingBatch(inner, handler);
            using (var reader = await batch.ExecuteReaderAsync(TestContext.Current.CancellationToken))
                reader.Close();
            var fullName = readerInfo?.CreationMethod?.DeclaringType?.FullName;
            Assert.True(fullName?.Contains(nameof(TracingBatchTest)) ?? false, fullName ?? "(null)");
            Assert.True(fullName?.Contains(nameof(ExecuteReaderAsyncCapturesCreationMethodBeforeAwait)) ?? false, fullName ?? "(null)");
        }
    }
}
#endif
