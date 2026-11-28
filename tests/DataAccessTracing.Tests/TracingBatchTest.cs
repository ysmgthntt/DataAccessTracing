#if NET
using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable CA1861

namespace DataAccessTracing.Tests
{
    public class TracingBatchTest
    {
        [Fact]
        public void BatchCommandsUseProviderInstancesAndCollection()
        {
            var handler = new TestTraceHandler();
            using var innerBatch = new TestBatch();
            using var batch = new TracingBatch(innerBatch, handler, null, false);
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
            switch (method)
            {
                case 0: return batch.ExecuteNonQuery();
                case 1: return batch.ExecuteScalar();
                case 2: return batch.ExecuteReader(CommandBehavior.SingleResult);
                case 3: return await batch.ExecuteNonQueryAsync(token);
                case 4: return await batch.ExecuteScalarAsync(token);
                case 5: return await batch.ExecuteReaderAsync(CommandBehavior.SingleResult, token);
                default: throw new ArgumentOutOfRangeException(nameof(method));
            }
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
            var commandStopwatches = new[] { new TestStopwatch(), new TestStopwatch() };
            var readerStopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(commandStopwatches.Cast<IStopwatch>().Append(readerStopwatch));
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
                    commandStopwatches[executing.Count].Advance(TimeSpan.FromMilliseconds(100));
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
                    foreach (var stopwatch in commandStopwatches)
                        stopwatch.Advance(TimeSpan.FromMilliseconds(100));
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
                ExecuteAction = () =>
                {
                    foreach (var stopwatch in commandStopwatches)
                        stopwatch.Advance(duration);
                },
            };
            using var batch = new TracingBatch(inner, handler, null, false, stopwatches.Dequeue);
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
            Assert.Equal(method is 0 or 3 ? new[] { 2, 3 } : new[] { 0, 0 }, executed.Select(i => i.Affected));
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
        public async Task ExecuteReportsExceptionForEachCommand(int method)
        {
            var error = new InvalidOperationException("batch failure");
            var executing = new List<CommandExecutionInfo>();
            var exceptions = new List<(Guid Id, Exception? Error, string Expanded)>();
            var duration = TimeSpan.FromMilliseconds(500);
            var commandStopwatches = new[] { new TestStopwatch(), new TestStopwatch() };
            var stopwatches = new Queue<IStopwatch>(commandStopwatches);
            var handler = new TestTraceHandler
            {
                CommandExecuting = info =>
                {
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    commandStopwatches[executing.Count].Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(TimeSpan.Zero, info.Duration);
                    executing.Add(info);
                },
                CommandExecuted = _ => Assert.Fail("Unexpected success notification"),
                CommandException = info =>
                {
                    Assert.True(info.IsInBatch);
                    Assert.Equal(DbObjectKind.Batch, info.CommandInfo.Kind);
                    Assert.Equal(duration, info.Duration);
                    commandStopwatches[exceptions.Count].Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);
                    exceptions.Add((info.ExecutionId, info.Exception, info.GetParameterExpandedCommandText()));
                },
            };
            using var inner = new TestBatch
            {
                Exception = error,
                ExecuteAction = () =>
                {
                    foreach (var stopwatch in commandStopwatches)
                        stopwatch.Advance(duration);
                },
            };
            using var batch = new TracingBatch(inner, handler, null, false, stopwatches.Dequeue);
            AddCommands(batch);

            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(batch, method, TestContext.Current.CancellationToken));
            Assert.Same(error, thrown);
            Assert.Equal(1, inner.ExecutionCount);
            Assert.Equal(2, executing.Count);
            Assert.Equal(executing.Select(i => i.ExecutionId), exceptions.Select(i => i.Id));
            Assert.All(exceptions, e => Assert.Same(error, e.Error));
            Assert.Equal(new[] { "SELECT 'first'", "SELECT 'second'" }, exceptions.Select(e => e.Expanded));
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
            using var batch = new TracingBatch(inner, handler, null, false);
            AddCommands(batch);
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute(batch, method, cancellation.Token));
            Assert.Equal(cancellation.Token, inner.CancellationToken);
            Assert.Equal(2, errors.Count);
            Assert.All(errors, e => Assert.Same(error, e));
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
            using var batch = new TracingBatch(inner, handler, null, false);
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
            using var batch = new TracingBatch(inner, handler, null, enabled);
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
        public async Task PropertiesConnectionTransactionAndOperationsAreForwarded()
        {
            var handler = new TestTraceHandler { BeginTransaction = _ => { } };
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler, null, false);
            using var connection = new TestConnection();
            using var tracingConnection = new TracingConnection(connection, handler, null, false);
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            using var tracingTransaction = new TracingTransaction(transaction, handler, tracingConnection, SystemStopwatch.Factory());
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
        public void ExecutionMarksAssociatedObjectsUsed()
        {
            var handler = new TestTraceHandler
            {
                BeginTransaction = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
            };
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, handler, null, false);
            using var innerTransaction = new TestTransaction(innerConnection, IsolationLevel.ReadCommitted);
            using var transaction = new TracingTransaction(innerTransaction, handler, connection, SystemStopwatch.Factory());
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler, connection, false);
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
        public void RawConnectionAndTransactionFollowCommandBehavior()
        {
            var handler = new TestTraceHandler();
            using var inner = new TestBatch();
            using var batch = new TracingBatch(inner, handler, null, false);
            using var connection = new TestConnection();
            using var transaction = new TestTransaction(connection, IsolationLevel.ReadCommitted);
            batch.Connection = connection;
            using var wrapped = Assert.IsType<TracingConnection>(batch.Connection);
            Assert.Same(connection, wrapped.InnerConnection);
            Assert.Same(connection, inner.Connection);
            batch.Transaction = transaction;
            Assert.Null(batch.Transaction);
            Assert.Null(inner.Transaction);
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
            using var batch = new TracingBatch(inner, handler, null, false);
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
            using var batch = new TracingBatch(inner, handler, null, true);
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
            var batch = new TracingBatch(inner, handler, null, false);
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
    }
}
#endif
