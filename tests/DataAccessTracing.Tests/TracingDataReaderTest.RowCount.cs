using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataReaderTest
    {
        private static TestTraceHandler CreateRowCountHandler(int expected, Action onClosed)
        {
            Guid executionId = default;
            TestTraceHandler handler = CreateReaderHandler(info =>
            {
                Assert.Equal(DbObjectKind.DataReader, info.Kind);
                Assert.Equal(executionId, info.ExecutionId);
                Assert.Null(info.BatchExecutionId);
                Assert.Equal(expected, info.RowCount);
                onClosed();
            });
            handler.CommandExecuted = info => executionId = info.ExecutionId;
            return handler;
        }

        [Fact]
        public void RowCount()
        {
            const int rowCount = 37;
            using DataTable dt = CreateReaderTable(rowCount, "test");
            int readerCloseCount = 0;
            TestTraceHandler traceHandler = CreateRowCountHandler(rowCount, () => readerCloseCount++);

            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            tracingCommand.Connection = tracingConnection;
            cmd.ExecuteReaderDataTable = dt;
            using (var dr = tracingCommand.ExecuteReader())
            {
                while (dr.Read())
#if !NET35
                    dr.GetFieldValue<string>(0);
#else
                    dr.GetValue(0);
#endif
                Assert.Equal(0, readerCloseCount);
            }
            Assert.Equal(1, readerCloseCount);
        }

        [Fact]
        public void ForeachReportsRowsRead()
        {
            using var table = new DataTable();
            table.Columns.Add("value", typeof(int));
            table.Rows.Add(10);
            table.Rows.Add(20);
            table.Rows.Add(30);
            var values = new List<int>();
            var closed = new List<DataReaderInfo>();
            var handler = new TestTraceHandler { DataReaderClosed = info => closed.Add(info) };
            var context = new TracingContext(handler);
            var executionId = Guid.NewGuid();

            using (var reader = new TracingDataReader(table.CreateDataReader(), context, null, executionId, null, CommandBehavior.Default, null))
            {
                foreach (IDataRecord row in reader)
                    values.Add(row.GetInt32(0));
            }

            Assert.Equal(new[] { 10, 20, 30 }, values);
            var info = Assert.Single(closed);
            Assert.Equal(executionId, info.ExecutionId);
            Assert.Equal(3, info.RowCount);
        }

        [Fact]
#if !NET35
        public async Task RowCountAsync()
        {
            const int rowCount = 42;
            using DataTable dt = CreateReaderTable(rowCount, "test");
            int readerCloseCount = 0;
            TestTraceHandler traceHandler = CreateRowCountHandler(rowCount, () => readerCloseCount++);

            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            tracingCommand.Connection = tracingConnection;
            cmd.ExecuteReaderDataTable = dt;
            using (var dr = await tracingCommand.ExecuteReaderAsync(TestContext.Current.CancellationToken))
            {
                while (await dr.ReadAsync(TestContext.Current.CancellationToken))
                    await dr.GetFieldValueAsync<string>(0, TestContext.Current.CancellationToken);
                Assert.Equal(0, readerCloseCount);
            }
            Assert.Equal(1, readerCloseCount);
        }
#else
        public void RowCountAsync() { }
#endif

#if !NET35
        // 未完了の Task を返す ReadAsync を呼び出し、complete で完了させた Task を assert で確認する。
        private static async Task CheckPendingReadAsync(int expectedRowCount, Action<TaskCompletionSource<bool>> complete, Func<Task<bool>, Task> assert)
        {
            using DataTable table = CreateReaderTable(1, "test");
            var closed = new List<DataReaderInfo>();
            var context = new TracingContext(new TestTraceHandler { DataReaderClosed = closed.Add });
            var source = new TaskCompletionSource<bool>();
            using var innerReader = new TestDataReader(table.CreateDataReader(), null, CommandBehavior.Default) { ReadAsyncFactory = () => source.Task };

            using (var reader = new TracingDataReader(innerReader, context, null, Guid.NewGuid(), null, CommandBehavior.Default, null))
            {
                Task<bool> readTask = reader.ReadAsync(TestContext.Current.CancellationToken);
                Assert.False(readTask.IsCompleted);
                complete(source);
                await assert(readTask);
            }

            Assert.Equal(expectedRowCount, Assert.Single(closed).RowCount);
        }
#endif

        [Fact]
#if !NET35
        public Task PendingReadAsyncCountsRow()
            => CheckPendingReadAsync(1, source => source.SetResult(true), async readTask => Assert.True(await readTask));
#else
        public void PendingReadAsyncCountsRow() { }
#endif

        [Fact]
#if !NET35
        public Task PendingReadAsyncDoesNotCountEndOfRows()
            => CheckPendingReadAsync(0, source => source.SetResult(false), async readTask => Assert.False(await readTask));
#else
        public void PendingReadAsyncDoesNotCountEndOfRows() { }
#endif

        [Fact]
#if !NET35
        public Task PendingReadAsyncPropagatesException()
        {
            var exception = new InvalidOperationException("test");
            return CheckPendingReadAsync(0, source => source.SetException(exception),
                async readTask => Assert.Same(exception, await Assert.ThrowsAsync<InvalidOperationException>(() => readTask)));
        }
#else
        public void PendingReadAsyncPropagatesException() { }
#endif

        [Fact]
#if !NET35
        public Task PendingReadAsyncPropagatesCancellation()
            => CheckPendingReadAsync(0, source => source.SetCanceled(), async readTask =>
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => readTask);
                Assert.True(readTask.IsCanceled);
            });
#else
        public void PendingReadAsyncPropagatesCancellation() { }
#endif
    }
}
