#if LIBRARY_NET
using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataSourceTest
    {
        private sealed class DataSourceProviderFactory : DbProviderFactory
        {
            public TestDataSource? LastDataSource { get; private set; }
            public string? ConnectionString { get; private set; }

            public override DbDataSource CreateDataSource(string connectionString)
            {
                ConnectionString = connectionString;
                return LastDataSource = new TestDataSource();
            }
        }

        [Fact]
        public void PublicConstructorValidatesArguments()
        {
            Assert.True(typeof(TracingDataSource).IsPublic);
            using var inner = new TestDataSource();
            var handler = new TestTraceHandler();
            Assert.Throws<ArgumentNullException>("innerDataSource", () => new TracingDataSource(null!));
            Assert.Throws<ArgumentNullException>("innerDataSource", () => new TracingDataSource(null!, handler));
            Assert.Throws<ArgumentNullException>("traceHandler", () => new TracingDataSource(inner, (DataAccessTraceHandler)null!));
            using var source = new TracingDataSource(inner, handler);
            Assert.Equal(DataAccessTrace.IsParameterValidationEnabledDefault, source.IsParameterValidationEnabled);
        }

        [Fact]
        public void PublicConstructorRejectsTracingDataSource()
        {
            int leakCount = 0;
            var handler = new TestTraceHandler { DisposeLeakDetected = _ => leakCount++ };
            using var inner = new TestDataSource();
            using var tracing = new TracingDataSource(inner, handler);
            void Test()
            {
                Assert.Throws<ArgumentException>("innerDataSource", () => new TracingDataSource(tracing));
                Assert.Throws<ArgumentException>("innerDataSource", () => new TracingDataSource(tracing, handler));
                Assert.Throws<ArgumentException>("innerDataSource", () => new TracingDataSource(tracing, new DataAccessTracingOptions { TraceHandler = handler }));
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);
        }

        [Fact]
        public void DisposeLeakIsNotDetectedWhenConstructorFails()
        {
            int leakCount = 0;
            var handler = new TestTraceHandler { DisposeLeakDetected = _ => leakCount++ };
            using var innerOfInner = new TestDataSource();
            using var inner = new TracingDataSource(innerOfInner);
            void Test()
            {
                var options = new DataAccessTracingOptions { TraceHandler = handler };
                Assert.Throws<ArgumentException>("innerDataSource", () => new TracingDataSource(inner, options));
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);
        }

        [Fact]
        public async Task DefaultDataSourceTest()
        {
            int openCount = 0, closeCount = 0, executingCount = 0, executedCount = 0, dataReaderClosedCount = 0;
            string? sql = null;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) =>
                {
                    openCount++;
                },
                ConnectionClosed = (_) =>
                {
                    closeCount++;
                },
                CommandExecuting = (info) =>
                {
                    Assert.Equal(sql, info.CommandText);
                    executingCount++;
                },
                CommandExecuted = (info) =>
                {
                    Assert.Equal(sql, info.CommandText);
                    executedCount++;
                },
                DataReaderClosed = (info) =>
                {
                    Assert.Equal(1, info.RowCount);
                    dataReaderClosedCount++;
                },
            };
            var testData = new DataTable();
            testData.Columns.Add("Id", typeof(int));
            testData.Columns.Add("Value", typeof(string));
            var row1 = testData.NewRow();
            row1["Id"] = 1;
            row1["Value"] = "Val1";
            testData.Rows.Add(row1);
            var factory = new TracingProviderFactory(new TestProviderFactory() { ExecuteReaderDataTable = testData }, traceHandler);
            using var dataSource = factory.CreateDataSource("ConnectionString");
            using (var connection = dataSource.CreateConnection())
            {
                Assert.Equal(0, openCount);
                connection.Open();
                Assert.Equal(1, openCount);
                Assert.Equal(0, closeCount);
            }
            Assert.Equal(1, closeCount);
            Assert.Equal(1, openCount);
            using (var connection = dataSource.OpenConnection())
            {
                Assert.Equal(2, openCount);
                Assert.Equal(1, closeCount);
            }
            Assert.Equal(2, closeCount);
            using (var command = dataSource.CreateCommand())
            {
                sql = "SELECT * FROM TestTable WHERE ID = 1";
                command.CommandText = sql;
                Assert.Equal(2, openCount);
                Assert.Equal(2, closeCount);
                Assert.Equal(0, executingCount);
                Assert.Equal(0, executedCount);
                command.ExecuteScalar();
                Assert.Equal(3, openCount);
                Assert.Equal(3, closeCount);
                Assert.Equal(1, executingCount);
                Assert.Equal(1, executedCount);
                command.ExecuteNonQuery();
                Assert.Equal(4, openCount);
                Assert.Equal(4, closeCount);
                Assert.Equal(2, executingCount);
                Assert.Equal(2, executedCount);
                using (var dr = command.ExecuteReader(CommandBehavior.CloseConnection))
                {
                    Assert.Equal(5, openCount);
                    Assert.Equal(4, closeCount);
                    Assert.Equal(3, executingCount);
                    Assert.Equal(3, executedCount);
                    Assert.Equal(0, dataReaderClosedCount);
                    if (dr.Read())
                    {
                        Assert.Equal(1, dr.GetInt32(dr.GetOrdinal("Id")));
                        Assert.Equal("Val1", dr.GetString(dr.GetOrdinal("Value")));
                    }
                }
                Assert.Equal(5, closeCount);
                Assert.Equal(1, dataReaderClosedCount);
            }
            using (var command = dataSource.CreateCommand())
            {
                sql = "SELECT * FROM TestTable WHERE ID = 2";
                command.CommandText = sql;
                Assert.Equal(5, openCount);
                Assert.Equal(5, closeCount);
                Assert.Equal(3, executingCount);
                Assert.Equal(3, executedCount);
                await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
                Assert.Equal(6, openCount);
                Assert.Equal(6, closeCount);
                Assert.Equal(4, executingCount);
                Assert.Equal(4, executedCount);
                await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
                Assert.Equal(7, openCount);
                Assert.Equal(7, closeCount);
                Assert.Equal(5, executingCount);
                Assert.Equal(5, executedCount);
                await using (var dr = await command.ExecuteReaderAsync(CommandBehavior.CloseConnection, TestContext.Current.CancellationToken))
                {
                    Assert.Equal(8, openCount);
                    Assert.Equal(7, closeCount);
                    Assert.Equal(6, executingCount);
                    Assert.Equal(6, executedCount);
                    Assert.Equal(1, dataReaderClosedCount);
                    if (await dr.ReadAsync(TestContext.Current.CancellationToken))
                    {
                        Assert.Equal(1, await dr.GetFieldValueAsync<int>(dr.GetOrdinal("Id"), TestContext.Current.CancellationToken));
                        Assert.Equal("Val1", await dr.GetFieldValueAsync<string>(dr.GetOrdinal("Value"), TestContext.Current.CancellationToken));
                    }
                }
                Assert.Equal(8, closeCount);
                Assert.Equal(2, dataReaderClosedCount);
            }
            Assert.Equal(8, openCount);
            Assert.Equal(8, closeCount);
            Assert.Equal(6, executingCount);
            Assert.Equal(6, executedCount);
            Assert.Equal(2, dataReaderClosedCount);
        }
    }
}
#endif
