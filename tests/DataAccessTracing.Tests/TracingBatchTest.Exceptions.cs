#if LIBRARY_NET
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

#pragma warning disable IDE0042

namespace DataAccessTracing.Tests
{
    public partial class TracingBatchTest
    {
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
    }
}
#endif
