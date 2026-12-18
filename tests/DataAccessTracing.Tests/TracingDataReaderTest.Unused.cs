using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataReaderTest
    {
        [Fact]
        public void ForeachMarksReaderAsUsed()
        {
            var unusedCounts = new List<int>();
            foreach (bool hasRows in new[] { false, true })
            {
                using var table = new DataTable();
                table.Columns.Add("value", typeof(int));
                if (hasRows)
                    table.Rows.Add(10);
                var unused = new List<DbObjectInfo>();
                var handler = new TestTraceHandler
                {
                    DataReaderClosed = _ => { },
                    UnusedObjectDetected = info => unused.Add(info),
                };
                var context = new TracingContext(handler);
                int rowsRead = 0;

                using (var reader = new TracingDataReader(table.CreateDataReader(), context, null, Guid.NewGuid(), null, CommandBehavior.Default, null))
                {
                    foreach (IDataRecord row in reader)
                        rowsRead++;
                }

                Assert.Equal(hasRows ? 1 : 0, rowsRead);
                unusedCounts.Add(unused.Count);
            }
            Assert.Equal(new[] { 0, 0 }, unusedCounts);
        }

        [Fact]
        public void Unused()
        {
            int unusedCount = 0;
            Guid id = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                DataReaderClosed = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Equal(DbObjectKind.DataReader, info.Kind);
                    Assert.Equal(id, info.Id);
                    Assert.Equal(nameof(TracingDataReaderTest), info.CreationMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(Unused), info.CreationMethod?.Name);
                    unusedCount++;
                },
            };
            using var innerConnection = new TestConnection();
            using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            tracingCommand.Connection = tracingConnection;
            cmd.ExecuteReaderDataTable = new DataTable();
            {
                var tracingDataReader = tracingCommand.ExecuteReader();
                var info = tracingDataReader.GetPrivateFieldValue<DataReaderInfo>("_info");
                id = info?.Id ?? default;

                tracingDataReader.Read();
                tracingDataReader.Close();

                Assert.Equal(0, unusedCount);
                tracingDataReader.Dispose();
                Assert.Equal(0, unusedCount);
            }
            {
                var tracingDataReader = tracingCommand.ExecuteReader();
                var info = tracingDataReader.GetPrivateFieldValue<DataReaderInfo>("_info");
                id = info?.Id ?? default;

                tracingDataReader.Close();

                Assert.Equal(0, unusedCount);
                tracingDataReader.Dispose();
                Assert.Equal(1, unusedCount);
            }
        }

        [Fact]
#if LIBRARY_NET
        public async Task UnusedAsync()
        {
            int unusedCount = 0;
            Guid id = default;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                DataReaderClosed = (_) => { },
                UnusedObjectDetected = (info) =>
                {
                    Assert.Equal(DbObjectKind.DataReader, info.Kind);
                    Assert.Equal(id, info.Id);
                    var fullName = info.CreationMethod?.DeclaringType?.FullName;
                    Assert.True(fullName?.Contains(nameof(TracingDataReaderTest)) ?? false);
                    Assert.True(fullName?.Contains(nameof(UnusedAsync)) ?? false);
                    unusedCount++;
                },
            };
            await using var innerConnection = new TestConnection();
            await using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
            await using var cmd = new TestCommand();
            await using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            tracingCommand.Connection = tracingConnection;
            cmd.ExecuteReaderDataTable = new DataTable();
            {
                var tracingDataReader = await tracingCommand.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                var info = tracingDataReader.GetPrivateFieldValue<DataReaderInfo>("_info");
                id = info?.Id ?? default;

                await tracingDataReader.ReadAsync(TestContext.Current.CancellationToken);
                await tracingDataReader.CloseAsync();

                Assert.Equal(0, unusedCount);
                await tracingDataReader.DisposeAsync();
                Assert.Equal(0, unusedCount);
            }
            {
                var tracingDataReader = await tracingCommand.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                var info = tracingDataReader.GetPrivateFieldValue<DataReaderInfo>("_info");
                id = info?.Id ?? default;

                await tracingDataReader.CloseAsync();

                Assert.Equal(0, unusedCount);
                await tracingDataReader.DisposeAsync();
                Assert.Equal(1, unusedCount);
            }
        }
#else
        public void UnusedAsync() { }
#endif

        private static TracingDataReader CreateReaderForUsedTest(List<DbObjectInfo> unused)
        {
            var traceHandler = new TestTraceHandler
            {
                DataReaderClosed = (_) => { },
                UnusedObjectDetected = unused.Add,
            };
#pragma warning disable CA2000
            return new TracingDataReader(new DataTableReader(new DataTable()), new TracingContext(traceHandler), null, Guid.NewGuid(), null, CommandBehavior.Default, null);
#pragma warning restore CA2000
        }

        // DbDataAdapter は Read を呼ばずに GetSchemaTable や NextResult だけを呼ぶことがあるため、それらの呼び出しでも使用済みとする。
        [Fact]
        public void SchemaAndNextResultMarkReaderAsUsed()
        {
            var unused = new List<DbObjectInfo>();
            using (var reader = CreateReaderForUsedTest(unused))
                reader.GetSchemaTable();
            using (var reader = CreateReaderForUsedTest(unused))
                reader.NextResult();
#if !NETFRAMEWORK
            using (var reader = CreateReaderForUsedTest(unused))
                reader.GetColumnSchema();
#endif
            Assert.Empty(unused);

            // 何も呼ばずに Dispose した場合は、未使用として検出される。
            using (CreateReaderForUsedTest(unused))
            {
            }
            Assert.Single(unused);
        }

        [Fact]
#if !NET35
        public async Task SchemaAndNextResultAsyncMarkReaderAsUsed()
        {
            var unused = new List<DbObjectInfo>();
            using (var reader = CreateReaderForUsedTest(unused))
                await reader.NextResultAsync(TestContext.Current.CancellationToken);
#if LIBRARY_NET
            using (var reader = CreateReaderForUsedTest(unused))
                await reader.GetSchemaTableAsync(TestContext.Current.CancellationToken);
            using (var reader = CreateReaderForUsedTest(unused))
                await reader.GetColumnSchemaAsync(TestContext.Current.CancellationToken);
#endif
            Assert.Empty(unused);
        }
#else
        public void SchemaAndNextResultAsyncMarkReaderAsUsed() { }
#endif
    }
}
