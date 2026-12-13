#if LIBRARY_NET
using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable CA1861
#pragma warning disable IDE0042
#pragma warning disable IDE0305

namespace DataAccessTracing.Tests
{
#pragma warning disable CS9113
    public class TracingBatchTest(CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
    {
        [Fact]
        public void BatchCommandsUseProviderInstancesAndCollection()
        {
            var handler = new TestTraceHandler();
            using var innerBatch = new TestBatch();
            using var batch = new TracingBatch(innerBatch, handler);
            var command = Assert.IsType<TestBatchCommand>(batch.CreateBatchCommand());
            command.CommandText = "SELECT 1";

            Assert.Same(innerBatch.BatchCommands, batch.BatchCommands);
            batch.BatchCommands.Add(command);
            Assert.Same(command, batch.BatchCommands[0]);
            Assert.Same(command, innerBatch.BatchCommands[0]);

            var anotherCommand = new TestBatchCommand { CommandText = "SELECT 2" };
            innerBatch.BatchCommands.Add(anotherCommand);
            Assert.Same(anotherCommand, batch.BatchCommands[1]);
            batch.BatchCommands.Remove(command);
            var item = Assert.Single(innerBatch.BatchCommands);
            Assert.Same(anotherCommand, item);
        }

        private static void AddCommands(TracingBatch batch)
        {
            var first = new TestBatchCommand { CommandText = "SELECT @p", AffectedRows = 2 };
            first.Parameters.Add(new TestParameter { ParameterName = "@p", Value = "first" });
            var second = new TestBatchCommand { CommandText = "SELECT @p", AffectedRows = 3 };
            second.Parameters.Add(new TestParameter { ParameterName = "@p", Value = "second" });
            batch.BatchCommands.Add(first);
            batch.BatchCommands.Add(second);
        }

        private static async Task<object?> Execute(TracingBatch batch, int method, CancellationToken token)
        {
            return method switch
            {
                0 => batch.ExecuteNonQuery(),
                1 => batch.ExecuteScalar(),
                2 => batch.ExecuteReader(CommandBehavior.SingleResult),
                3 => await batch.ExecuteNonQueryAsync(token),
                4 => await batch.ExecuteScalarAsync(token),
                5 => await batch.ExecuteReaderAsync(CommandBehavior.SingleResult, token),
                _ => throw new ArgumentOutOfRangeException(nameof(method)),
            };
        }

        private sealed class BatchTraceHandler : DataAccessTraceHandler
        {
            public Action<BatchExecutionInfo>? Executing { get; set; }
            public Action<BatchExecutionInfo>? Executed { get; set; }
            public Action<BatchExecutionInfo>? Exception { get; set; }
            public Action<DataReaderInfo>? ReaderClosed { get; set; }

            protected override void OnBatchExecuting(BatchExecutionInfo info) => Executing?.Invoke(info);
            protected override void OnBatchExecuted(BatchExecutionInfo info) => Executed?.Invoke(info);
            protected override void OnBatchException(BatchExecutionInfo info) => Exception?.Invoke(info);
            protected internal override void OnDataReaderClosed(DataReaderInfo info) => ReaderClosed?.Invoke(info);
        }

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
        public void CommandExecutionsCannotBeModified()
        {
            CommandExecutionInfo[]? observed = null;
            var handler = new BatchTraceHandler
            {
                Executing = info =>
                {
                    var executions = info.CommandExecutions;
                    observed = executions.ToArray();
                    Assert.Equal(2, executions.Count);
                    Assert.False(executions is CommandExecutionInfo[]);
#pragma warning disable xUnit2032 // Type assertions based on 'assignable from' are confusingly named
                    var list = Assert.IsAssignableFrom<IList<CommandExecutionInfo>>(executions);
#pragma warning restore xUnit2032 // Type assertions based on 'assignable from' are confusingly named
                    Assert.True(list.IsReadOnly);
                    Assert.Throws<NotSupportedException>(() => list[0] = list[1]);
                    Assert.Throws<NotSupportedException>(() => list.Clear());
                    Assert.Same(observed[0], executions[0]);
                    Assert.Same(observed[1], executions[1]);
                },
                Executed = info =>
                {
                    Assert.NotNull(observed);
                    Assert.Equal(observed, info.CommandExecutions);
                },
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            AddCommands(batch);

            batch.ExecuteNonQuery();

            Assert.NotNull(observed);
            Assert.All(observed, info => Assert.Null(info.GetPrivateFieldValue<object>("_parameterCollection")));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public async Task ExecuteReportsOneBatch(int method)
        {
            var events = new List<string>();
            var duration = TimeSpan.FromMilliseconds(500);
            var stopwatch = new TestStopwatch();
            var readerStopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>([stopwatch, readerStopwatch]);
            BatchExecutionInfo? executing = null;
            var handler = new BatchTraceHandler
            {
                Executing = info =>
                {
                    events.Add("executing");
                    executing = info;
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    Assert.Equal(2, info.CommandExecutions.Count);
                    Assert.All(info.CommandExecutions, executionInfo => Assert.Equal(TimeSpan.Zero, executionInfo.Duration));
                },
                Executed = info =>
                {
                    events.Add("executed");
                    Assert.Same(executing, info);
                    Assert.Null(info.Exception);
                    Assert.Equal(duration, info.Duration);
                    Assert.All(info.CommandExecutions, executionInfo => Assert.Equal(duration, executionInfo.Duration));
                    Assert.Equal(method is 0 or 3 ? 5 : 0, info.RecordsAffected);
                    Assert.Equal(method is 0 or 3 ? [2, 3] : [0, 0], info.CommandExecutions.Select(executionInfo => executionInfo.RecordsAffected));
                },
                Exception = _ => Assert.Fail("Unexpected exception notification"),
            };
            using var inner = new TestBatch { NonQueryResult = 5, ExecuteAction = () => stopwatch.Advance(duration) };
            using var batch = new TracingBatch(inner, handler, stopwatchFactory: stopwatches.Dequeue);
            AddCommands(batch);

            var result = await Execute(batch, method, TestContext.Current.CancellationToken);
            Assert.Equal(new[] { "executing", "executed" }, events);
            Assert.NotNull(executing);
            Assert.All(executing.CommandExecutions, executionInfo => Assert.Null(executionInfo.GetPrivateFieldValue<object>("_parameterCollection")));
            Assert.Equal(method is 2 or 5 ? 0 : 1, stopwatches.Count);
            if (result is IDisposable reader)
                reader.Dispose();
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(3, false)]
        [InlineData(4, false)]
        [InlineData(5, false)]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        [InlineData(4, true)]
        [InlineData(5, true)]
        public async Task ExecuteReportsOneBatchException(int method, bool empty)
        {
            var events = new List<string>();
            var error = new InvalidOperationException("batch failure");
            var duration = TimeSpan.FromMilliseconds(500);
            var stopwatch = new TestStopwatch();
            int stopwatchCount = 0;
            BatchExecutionInfo? executing = null;
            var handler = new BatchTraceHandler
            {
                Executing = info => { events.Add("executing"); executing = info; },
                Executed = _ => Assert.Fail("Unexpected success notification"),
                Exception = info =>
                {
                    events.Add("exception");
                    Assert.Same(executing, info);
                    Assert.Same(error, info.Exception);
                    Assert.NotEqual(Guid.Empty, info.BatchExecutionId);
                    Assert.Equal(duration, info.Duration);
                    Assert.Equal(empty ? 0 : 2, info.CommandExecutions.Count);
                    Assert.All(info.CommandExecutions, executionInfo =>
                    {
                        Assert.Equal(info.BatchExecutionId, executionInfo.BatchExecutionId);
                        Assert.Equal(duration, executionInfo.Duration);
                    });
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                },
            };
            using var inner = new TestBatch { Exception = error, ExecuteAction = () => stopwatch.Advance(duration) };
            using var batch = new TracingBatch(inner, handler, stopwatchFactory: () => { stopwatchCount++; return stopwatch; });
            if (!empty)
                AddCommands(batch);

            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(batch, method, TestContext.Current.CancellationToken));
            Assert.Same(error, thrown);
            Assert.Equal(new[] { "executing", "exception" }, events);
            Assert.Equal(1, stopwatchCount);
            Assert.NotNull(executing);
            Assert.Null(executing.Exception);
            Assert.All(executing.CommandExecutions, executionInfo => Assert.Null(executionInfo.GetPrivateFieldValue<object>("_parameterCollection")));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OriginalExceptionIsThrownWhenBatchExceptionHandlerThrows(bool empty)
        {
            var executionError = new InvalidOperationException("batch failure");
            var handlerError = new InvalidOperationException("handler failure");
            BatchExecutionInfo? seen = null;
            var handler = new BatchTraceHandler
            {
                Exception = info =>
                {
                    seen = info;
                    Assert.Same(executionError, info.Exception);
                    throw handlerError;
                },
            };
            using var inner = new TestBatch { Exception = executionError };
            using var batch = new TracingBatch(inner, handler);
            if (!empty)
                AddCommands(batch);

            // ハンドラーの例外は無視され、元の例外が throw される。
            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(batch, 3, TestContext.Current.CancellationToken));
            Assert.Same(executionError, thrown);
            Assert.Same(executionError, Assert.Throws<InvalidOperationException>(() => batch.ExecuteNonQuery()));
            Assert.NotNull(seen);
            Assert.Null(seen.Exception);
            Assert.All(seen.CommandExecutions, executionInfo => Assert.Null(executionInfo.GetPrivateFieldValue<object>("_parameterCollection")));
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

        [Theory]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(3, false)]
        [InlineData(4, false)]
        [InlineData(5, false)]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(2, true)]
        [InlineData(3, true)]
        [InlineData(4, true)]
        [InlineData(5, true)]
        public async Task BatchExecutionIdIdentifiesEachExecution(int method, bool empty)
        {
            var executions = new List<BatchExecutionInfo>();
            var completedIds = new List<Guid>();
            var handler = new BatchTraceHandler
            {
                Executing = info =>
                {
                    Assert.NotEqual(Guid.Empty, info.BatchExecutionId);
                    Assert.All(info.CommandExecutions, command =>
                    {
                        Assert.True(command.IsInBatch);
                        Assert.Equal(info.BatchExecutionId, command.BatchExecutionId);
                        Assert.NotEqual(info.BatchExecutionId, command.ExecutionId);
                    });
                    executions.Add(info);
                },
                Executed = info => completedIds.Add(info.BatchExecutionId),
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            if (!empty)
                AddCommands(batch);

            for (int i = 0; i < 2; i++)
            {
                var result = await Execute(batch, method, TestContext.Current.CancellationToken);
                if (result is IDisposable reader)
                    reader.Dispose();
            }

            Assert.Equal(2, executions.Count);
            Assert.Same(executions[0].CommandInfo, executions[1].CommandInfo);
            Assert.NotEqual(executions[0].BatchExecutionId, executions[1].BatchExecutionId);
            Assert.Equal(executions.Select(info => info.BatchExecutionId), completedIds);
            Assert.All(executions, info =>
            {
                Assert.Equal(empty ? 0 : 2, info.CommandExecutions.Count);
                Assert.All(info.CommandExecutions, command => Assert.Equal(info.BatchExecutionId, command.BatchExecutionId));
            });
        }

        [Theory]
        [InlineData(0, "ExecuteNonQuery")]
        [InlineData(1, "ExecuteScalar")]
        [InlineData(2, "ExecuteDbDataReader")]
        [InlineData(3, "ExecuteNonQueryAsync")]
        [InlineData(4, "ExecuteScalarAsync")]
        [InlineData(5, "ExecuteDbDataReaderAsync")]
        public async Task ExecuteReportsBatchMetadata(int method, string methodName)
        {
            foreach (bool empty in new[] { false, true })
            {
                foreach (bool attached in new[] { false, true })
                {
                    BatchExecutionInfo? seen = null;
                    var handler = new BatchTraceHandler { Executing = info => seen = info };
                    // トランザクションは、開始時の接続が Open のままの場合だけ実行に使われる。
                    using var innerConnection = new TestConnection(true);
                    using var connection = new TracingConnection(innerConnection, handler);
                    using var innerTransaction = new TestTransaction(innerConnection, IsolationLevel.ReadCommitted);
                    using var transaction = new TracingTransaction(innerTransaction, new TracingContext(handler), null, connection);
                    using var inner = new TestBatch();
                    using var batch = new TracingBatch(inner, handler, attached ? connection : null);
                    if (attached)
                        batch.Transaction = transaction;
                    if (!empty)
                        AddCommands(batch);

                    var result = await Execute(batch, method, TestContext.Current.CancellationToken);
                    Assert.NotNull(seen);
                    Assert.Same(attached ? connection.Info : null, seen.ConnectionInfo);
                    Assert.Same(attached ? transaction.Info : null, seen.TransactionInfo);
                    Assert.Equal(methodName, seen.ExecutionMethodName);
                    Assert.Equal(empty ? 0 : 2, seen.CommandExecutions.Count);
                    var fullName = seen.CallerMethod?.DeclaringType?.FullName;
                    Assert.True(fullName?.Contains(nameof(TracingBatchTest)) ?? false, fullName ?? "(null)");
                    Assert.True(fullName?.Contains(nameof(Execute)) ?? false, fullName ?? "(null)");
                    Assert.All(seen.CommandExecutions, executionInfo =>
                    {
                        Assert.Same(seen.ConnectionInfo, executionInfo.ConnectionInfo);
                        Assert.Same(seen.TransactionInfo, executionInfo.TransactionInfo);
                        Assert.Equal(seen.ExecutionMethodName, executionInfo.ExecutionMethodName);
                        Assert.Equal(seen.CallerMethod, executionInfo.CallerMethod);
                    });
                    if (result is IDisposable reader)
                        reader.Dispose();
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ExecuteReportsCallerForEmptyAndNonEmptyBatches(bool empty)
        {
            BatchExecutionInfo? seen = null;
            var handler = new BatchTraceHandler { Executing = info => seen = info };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            if (!empty)
                AddCommands(batch);

            batch.ExecuteNonQuery();

            Assert.NotNull(seen);
            Assert.Equal(nameof(TracingBatchTest), seen.CallerMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(ExecuteReportsCallerForEmptyAndNonEmptyBatches), seen.CallerMethod?.Name);
            Assert.All(seen.CommandExecutions, executionInfo => Assert.Equal(seen.CallerMethod, executionInfo.CallerMethod));
        }

        [Theory]
        [InlineData(0, "ExecuteNonQuery")]
        [InlineData(1, "ExecuteScalar")]
        [InlineData(2, "ExecuteDbDataReader")]
        [InlineData(3, "ExecuteNonQueryAsync")]
        [InlineData(4, "ExecuteScalarAsync")]
        [InlineData(5, "ExecuteDbDataReaderAsync")]
        public async Task ExecuteReportsEachCommand(int method, string methodName)
        {
            var events = new List<string>();
            var executing = new List<CommandExecutionInfo>();
            var executed = new List<(Guid Id, string Expanded, int Affected)>();
            var duration = TimeSpan.FromMilliseconds(500);
            var readerDuration = TimeSpan.FromMilliseconds(300);
            var batchStopwatch = new TestStopwatch();
            var readerStopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>([batchStopwatch, readerStopwatch]);
            DataReaderInfo? readerInfo = null;
            var handler = new TestTraceHandler
            {
                CommandExecuting = info =>
                {
                    events.Add("executing");
                    Assert.True(info.IsInBatch);
                    Assert.Equal(DbObjectKind.Batch, info.CommandInfo.Kind);
                    Assert.Equal(methodName, info.ExecutionMethodName);
                    Assert.Equal(CommandType.Text, info.CommandType);
                    Assert.Equal("SELECT @p", info.CommandText);
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    batchStopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    Assert.Null(info.Exception);
                    executing.Add(info);
                },
                CommandExecuted = info =>
                {
                    events.Add("executed");
                    Assert.True(info.IsInBatch);
                    Assert.Equal(DbObjectKind.Batch, info.CommandInfo.Kind);
                    Assert.Null(info.Exception);
                    Assert.Equal(duration, info.Duration);
                    batchStopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    executed.Add((info.ExecutionId, info.GetParameterExpandedCommandText(), info.RecordsAffected));
                },
                CommandException = _ => Assert.Fail("Unexpected exception notification"),
                DataReaderClosed = info =>
                {
                    Assert.Equal(readerDuration, info.Duration);
                    readerStopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(readerDuration, info.Duration);
                    readerInfo = info;
                },
            };
            using var inner = new TestBatch
            {
                NonQueryResult = 5,
                ScalarResult = "result",
                ExecuteAction = () => batchStopwatch.Advance(duration),
            };
            using var batch = new TracingBatch(inner, handler, stopwatchFactory: stopwatches.Dequeue);
            AddCommands(batch);
            var token = TestContext.Current.CancellationToken;

            var result = await Execute(batch, method, token);
            Assert.Equal(1, inner.ExecutionCount);
            Assert.Equal(new[] { "executing", "executing", "executed", "executed" }, events);
            Assert.Equal(2, executing.Count);
            Assert.Equal(2, executed.Count);
            Assert.NotEqual(executing[0].ExecutionId, executing[1].ExecutionId);
            Assert.Equal(executing.Select(i => i.ExecutionId), executed.Select(i => i.Id));
            Assert.Equal(new[] { "SELECT 'first'", "SELECT 'second'" }, executed.Select(i => i.Expanded));
            Assert.Equal(method is 0 or 3 ? [2, 3] : [0, 0], executed.Select(i => i.Affected));
            Assert.All(executing, info => Assert.Null(info.GetPrivateFieldValue<object>("_parameterCollection")));
            if (method >= 3)
                Assert.Equal(token, inner.CancellationToken);
            if (method is 0 or 3)
                Assert.Equal(5, result);
            else if (method is 1 or 4)
                Assert.Equal("result", result);
            else
            {
                var reader = Assert.IsType<TracingDataReader>(result);
                Assert.Equal(CommandBehavior.SingleResult, inner.ReaderBehavior);
                readerStopwatch.Advance(readerDuration);
                reader.Close();
                Assert.NotNull(readerInfo);
                Assert.Equal(executing[0].ExecutionId, readerInfo.ExecutionId);
                reader.Dispose();
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public async Task ExecuteReportsExceptionForFirstCommand(int method)
        {
            var error = new InvalidOperationException("batch failure");
            var executing = new List<CommandExecutionInfo>();
            var exceptions = new List<(Guid Id, Exception? Error, string Expanded)>();
            var duration = TimeSpan.FromMilliseconds(500);
            var batchStopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>([batchStopwatch]);
            var handler = new TestTraceHandler
            {
                CommandExecuting = info =>
                {
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    batchStopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    executing.Add(info);
                },
                CommandExecuted = _ => Assert.Fail("Unexpected success notification"),
                CommandException = info =>
                {
                    Assert.True(info.IsInBatch);
                    Assert.Equal(DbObjectKind.Batch, info.CommandInfo.Kind);
                    Assert.Equal(duration, info.Duration);
                    batchStopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    exceptions.Add((info.ExecutionId, info.Exception, info.GetParameterExpandedCommandText()));
                },
            };
            using var inner = new TestBatch
            {
                Exception = error,
                ExecuteAction = () => batchStopwatch.Advance(duration),
            };
            using var batch = new TracingBatch(inner, handler, stopwatchFactory: stopwatches.Dequeue);
            AddCommands(batch);

            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(batch, method, TestContext.Current.CancellationToken));
            Assert.Same(error, thrown);
            Assert.Equal(1, inner.ExecutionCount);
            Assert.Equal(2, executing.Count);
            var exception = Assert.Single(exceptions);
            Assert.Equal(executing[0].ExecutionId, exception.Id);
            Assert.Same(error, exception.Error);
            Assert.Equal("SELECT 'first'", exception.Expanded);
            Assert.All(executing, info =>
            {
                Assert.True(info.IsInBatch);
                Assert.Null(info.Exception);
                Assert.Null(info.GetPrivateFieldValue<object>("_parameterCollection"));
            });
        }

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        public async Task CancelledExecutionReportsException(int method)
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var errors = new List<Exception?>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = _ => { },
                CommandException = info => errors.Add(info.Exception),
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            AddCommands(batch);
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute(batch, method, cancellation.Token));
            Assert.Equal(cancellation.Token, inner.CancellationToken);
            Assert.Same(error, Assert.Single(errors));
        }

        [Fact]
        public void ExceptionInExecutingDisposesAllExecutionInfos()
        {
            var seen = new List<CommandExecutionInfo>();
            var error = new InvalidOperationException("handler failure");
            var handler = new TestTraceHandler
            {
                CommandExecuting = info =>
                {
                    seen.Add(info);
                    if (seen.Count == 2)
                        throw error;
                },
                CommandException = _ => Assert.Fail("Unexpected exception notification"),
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler);
            AddCommands(batch);
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => batch.ExecuteNonQuery()));
            Assert.Equal(0, inner.ExecutionCount);
            Assert.Equal(2, seen.Count);
            Assert.All(seen, info => Assert.Null(info.GetPrivateFieldValue<object>("_parameterCollection")));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ParameterValidationIsScopedToEachCommand(bool enabled)
        {
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, new TracingContext(handler, isParameterValidationEnabled: enabled), null);
            AddCommands(batch);
            batch.BatchCommands[1].Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
            batch.ExecuteNonQuery();
            if (enabled)
            {
                var details = Assert.Single(invalid);
                Assert.True(details.ExecutionInfo.IsInBatch);
                Assert.Equal(InvalidParameterReason.MissingInCommandText, details.Reason);
                Assert.Equal("@missing", Assert.Single(details.InvalidParameters).ParameterName);
            }
            else
                Assert.Empty(invalid);
        }

        [Fact]
        public void CommandTextValidationIsScopedToEachCommand()
        {
            var invalid = new List<ProblematicCommandTextDetails>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                ProblematicCommandTextDetected = invalid.Add,
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, new TracingContext(handler, isCommandTextValidationEnabled: true), null);
            AddCommands(batch);
            batch.BatchCommands[1].CommandText = "SELECT @p FROM T WHERE 1 = 1";
            batch.ExecuteNonQuery();

            var details = Assert.Single(invalid);
            Assert.True(details.ExecutionInfo.IsInBatch);
            Assert.Equal("SELECT @p FROM T WHERE 1 = 1", details.ExecutionInfo.CommandText);
            Assert.Equal(ProblematicCommandTextReason.AlwaysTrueCondition, details.Reason);
        }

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

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task EmptyBatchExecutesWithoutCommandNotifications(bool readerExecution)
        {
            int notificationCount = 0;
            DataReaderInfo? readerInfo = null;
            var handler = new TestTraceHandler
            {
                CommandExecuting = _ => notificationCount++,
                CommandExecuted = _ => notificationCount++,
                DataReaderClosed = info => readerInfo = info,
            };
            using var inner = new TestBatch { NonQueryResult = 7 };
            using var batch = new TracingBatch(inner, handler);
            if (readerExecution)
            {
                using var reader = await batch.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                reader.Close();
                Assert.NotNull(readerInfo);
                Assert.NotEqual(Guid.Empty, readerInfo.ExecutionId);
            }
            else
                Assert.Equal(7, batch.ExecuteNonQuery());
            Assert.Equal(1, inner.ExecutionCount);
            Assert.Equal(0, notificationCount);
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

        [Fact]
        public void ValidationExceptionPreventsExecutionAndDisposesInfos()
        {
            var seen = new List<CommandExecutionInfo>();
            var error = new InvalidOperationException("invalid parameter");
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => seen.Add(info),
                InvalidParameterDetected = _ => throw error,
                CommandException = _ => Assert.Fail("Unexpected execution exception notification"),
            };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, new TracingContext(handler, isParameterValidationEnabled: true), null);
            AddCommands(batch);
            batch.BatchCommands[1].Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
            Assert.Same(error, Assert.Throws<InvalidOperationException>(() => batch.ExecuteNonQuery()));
            Assert.Equal(0, inner.ExecutionCount);
            Assert.Equal(2, seen.Count);
            Assert.All(seen, info => Assert.Null(info.GetPrivateFieldValue<object>("_parameterCollection")));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task DisposeDetectsUnusedBatch(bool asyncDispose, bool hasParameter)
        {
            var unused = new List<CommandInfo>();
            var handler = new TestTraceHandler { UnusedObjectDetected = info => unused.Add(Assert.IsType<CommandInfo>(info)) };
            using var inner = new TestBatch();
            var batch = new TracingBatch(inner, handler);
            var command = new TestBatchCommand { CommandText = "SELECT @p" };
            if (hasParameter)
                command.Parameters.Add(new TestParameter { ParameterName = "@p", Value = 1 });
            batch.BatchCommands.Add(command);
            if (asyncDispose)
                await batch.DisposeAsync();
            else
                batch.Dispose();
            Assert.Equal(!asyncDispose, inner.IsDisposed);
            Assert.Equal(asyncDispose, inner.IsDisposedAsync);
            // TracingBatch はパラメータがあっても Unused とする。
            {
                var info = Assert.Single(unused);
                Assert.Equal(DbObjectKind.Batch, info.Kind);
                Assert.Equal("SELECT @p", info.CommandText);
            }
        }

        [Fact]
        public void DisposeLeak()
        {
            int leakCount = 0;
            void Test()
            {
                Guid id = default;
                var handler = new TestTraceHandler
                {
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.Batch, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(nameof(TracingBatchTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var batch = new TracingBatch(new TestBatch(), handler);
#pragma warning restore CA2000
                id = batch.GetPrivateFieldValue<CommandInfo>("_info")?.Id ?? default;
                Assert.Equal(0, leakCount);
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }
    }
}
#endif
