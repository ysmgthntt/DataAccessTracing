using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class TracingDataReaderTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        [Fact]
        public void GetTest()
        {
            using var dt = new DataTable();
            dt.Columns.Add("colObject", typeof(object));
            dt.Columns.Add("colBool", typeof(bool));
            dt.Columns.Add("colByte", typeof(byte));
            dt.Columns.Add("colBytes", typeof(byte[]));
            dt.Columns.Add("colChar", typeof(char));
            dt.Columns.Add("colChars", typeof(char[]));
            dt.Columns.Add("colDateTime", typeof(DateTime));
            dt.Columns.Add("colDecimal", typeof(decimal));
            dt.Columns.Add("colDouble", typeof(double));
            dt.Columns.Add("colFloat", typeof(float));
            dt.Columns.Add("colGuid", typeof(Guid));
#pragma warning disable IDE0049
            dt.Columns.Add("colInt16", typeof(Int16));
            dt.Columns.Add("colInt32", typeof(Int32));
            dt.Columns.Add("colInt64", typeof(Int64));
#pragma warning restore IDE0049
            dt.Columns.Add("colString", typeof(string));
            dt.Columns.Add("colDBNull", typeof(string));

            object obj = new();
            DateTime dtm = DateTime.Now;
            Guid guid = Guid.NewGuid();
            {
                var row = dt.NewRow();
                row["colObject"] = obj;
                row["colBool"] = true;
                row["colByte"] = 123;
                row["colBytes"] = (byte[])[1, 12, 123, 127];
                row["colChar"] = 'X';
                row["colChars"] = (char[])['A', 'あ', 'Z', 'ん'];
                row["colDateTime"] = dtm;
                row["colDecimal"] = 123456789012345m;
                row["colDouble"] = 12345.6789;
                row["colFloat"] = 123.45;
                row["colGuid"] = guid;
                row["colInt16"] = 1616;
                row["colInt32"] = 3232;
                row["colInt64"] = 6464;
                row["colString"] = "TestStringValue";
                dt.Rows.Add(row);
            }
            Guid executionId = default;
            int readerCloseCount = 0;
            var duration = TimeSpan.FromMilliseconds(500);
            var stopwatch = new TestStopwatch();
            var stopwatches = new Queue<IStopwatch>(new IStopwatch[] { new TestStopwatch(), stopwatch });
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (info) =>
                {
                    executionId = info.ExecutionId;
                },
                DataReaderClosed = (info) =>
                {
                    Assert.Equal(DbObjectKind.DataReader, info.Kind);
                    Assert.Equal(executionId, info.ExecutionId);
                    Assert.Null(info.BatchExecutionId);
                    Assert.Equal(1, info.RowCount);

                    Assert.Equal(duration, info.Duration);
                    stopwatch.Advance(TimeSpan.FromMilliseconds(100));
                    Assert.Equal(duration, info.Duration);

                    readerCloseCount++;
                }
            };
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection, stopwatches.Dequeue);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            tracingCommand.Connection = tracingConnection;
            cmd.ExecuteReaderDataTable = dt;
            using (var dr = tracingCommand.ExecuteReader())
            {
                if (!dr.Read())
                    Assert.Fail();

                Assert.Equal('X', dr[4]);
                Assert.Equal("TestStringValue", dr["colString"]);
                Assert.True(dr.GetBoolean(dr.GetOrdinal("colBool")));
                Assert.Equal((byte)123, dr.GetByte(dr.GetOrdinal("colByte")));
                byte[] buffer = new byte[10];
                dr.GetBytes(dr.GetOrdinal("colBytes"), 1, buffer, 0, 2);
                Assert.Equal((byte)12, buffer[0]);
                Assert.Equal((byte)123, buffer[1]);
                Assert.Equal((byte)0, buffer[2]);
                Assert.Equal('X', dr.GetChar(dr.GetOrdinal("colChar")));
                char[] charBuffer = new char[10];
                dr.GetChars(dr.GetOrdinal("colChars"), 1, charBuffer, 0, 2);
                Assert.Equal('あ', charBuffer[0]);
                Assert.Equal('Z', charBuffer[1]);
                Assert.Equal((char)0, charBuffer[2]);
                Assert.Equal(dtm, dr.GetDateTime(dr.GetOrdinal("colDateTime")));
                Assert.Equal(123456789012345m, dr.GetDecimal(dr.GetOrdinal("colDecimal")));
                Assert.Equal((double)12345.6789, dr.GetDouble(dr.GetOrdinal("colDouble")));
                Assert.Equal((float)123.45, dr.GetFloat(dr.GetOrdinal("colFloat")));
                Assert.Equal(guid, dr.GetGuid(dr.GetOrdinal("colGuid")));
                Assert.Equal(1616, dr.GetInt16(dr.GetOrdinal("colInt16")));
                Assert.Equal(3232, dr.GetInt32(dr.GetOrdinal("colInt32")));
                Assert.Equal(6464, dr.GetInt64(dr.GetOrdinal("colInt64")));
                Assert.Equal("TestStringValue", dr.GetString(dr.GetOrdinal("colString")));
                Assert.Equal(obj, dr.GetValue(dr.GetOrdinal("colObject")));
                Assert.True(dr.IsDBNull(dr.GetOrdinal("colDBNull")));

                if (dr.Read())
                    Assert.Fail();

                Assert.Equal(0, readerCloseCount);
                stopwatch.Advance(duration);
            }
            Assert.Equal(1, readerCloseCount);
        }

        [Fact]
        public void RowCount()
        {
            using var dt = new DataTable();
            dt.Columns.Add("colTest");
            for (int i = 0; i < 37; i++)
            {
                var row = dt.NewRow();
                row["colTest"] = "test";
                dt.Rows.Add(row);
            }

            Guid executionId = default;
            int readerCloseCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (info) =>
                {
                    executionId = info.ExecutionId;
                },
                DataReaderClosed = (info) =>
                {
                    Assert.Equal(DbObjectKind.DataReader, info.Kind);
                    Assert.Equal(executionId, info.ExecutionId);
                    Assert.Equal(37, info.RowCount);
                    readerCloseCount++;
                }
            };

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
        public void GetDataReturnsInnerNestedReader()
        {
            using var table = new DataTable();
            table.Columns.Add("value", typeof(int));
            table.Rows.Add(10);
            using var nestedTable = new DataTable();
            nestedTable.Columns.Add("child", typeof(string));
            nestedTable.Rows.Add("a");
            using var nestedReader = nestedTable.CreateDataReader();
            var requestedOrdinals = new List<int>();
            using var innerReader = new TestDataReader(table.CreateDataReader(), null, CommandBehavior.Default)
            {
                NestedReaderFactory = ordinal =>
                {
                    requestedOrdinals.Add(ordinal);
                    return nestedReader;
                },
            };
            var context = new TracingContext(new TestTraceHandler { DataReaderClosed = _ => { } });

            using (var reader = new TracingDataReader(innerReader, context, null, Guid.NewGuid(), null, CommandBehavior.Default, null))
            {
                Assert.True(reader.Read());
                // 入れ子の DataReader はトレースせず、内部の DataReader が返したものをそのまま返す。
                Assert.Same(nestedReader, reader.GetData(0));
                Assert.Same(nestedReader, ((IDataRecord)reader).GetData(0));
            }
            Assert.Equal(new[] { 0, 0 }, requestedOrdinals);
        }

        [Fact]
        public void GetDataThrowsWhenInnerReaderDoesNotSupportNestedReader()
        {
            using var table = new DataTable();
            table.Columns.Add("value", typeof(int));
            table.Rows.Add(10);
            var context = new TracingContext(new TestTraceHandler { DataReaderClosed = _ => { } });
            using var innerReader = new TestDataReader(table.CreateDataReader(), null, CommandBehavior.Default);

            using (var reader = new TracingDataReader(innerReader, context, null, Guid.NewGuid(), null, CommandBehavior.Default, null))
            {
                Assert.True(reader.Read());
                Assert.Throws<NotSupportedException>(() => reader.GetData(0));
            }
        }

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
        public void ForeachCloseConnectionAndEarlyExit()
        {
            foreach (var behavior in new[]
            {
                CommandBehavior.Default,
                CommandBehavior.SingleResult,
                CommandBehavior.CloseConnection,
                CommandBehavior.CloseConnection | CommandBehavior.SingleResult,
            })
            {
                foreach (bool earlyExit in new[] { false, true })
                {
                    using var table = new DataTable();
                    table.Columns.Add("value", typeof(int));
                    table.Rows.Add(10);
                    table.Rows.Add(20);
                    using var connection = new TestConnection(true);
                    var closed = new List<DataReaderInfo>();
                    var unused = new List<DbObjectInfo>();
                    var handler = new TestTraceHandler
                    {
                        DataReaderClosed = info => closed.Add(info),
                        UnusedObjectDetected = info => unused.Add(info),
                    };
                    var context = new TracingContext(handler);
                    using var innerReader = new TestDataReader(table.CreateDataReader(), connection, behavior);
                    bool closesOnCompletion = (behavior & CommandBehavior.CloseConnection) != 0 && !earlyExit;
                    int rowsRead = 0;

                    using (var reader = new TracingDataReader(innerReader, context, null, Guid.NewGuid(), null, behavior, null))
                    {
                        foreach (IDataRecord row in reader)
                        {
                            Assert.Equal(rowsRead == 0 ? 10 : 20, row.GetInt32(0));
                            rowsRead++;
                            if (earlyExit)
                                break;
                        }

                        Assert.Equal(closesOnCompletion, reader.IsClosed);
                        Assert.Equal(closesOnCompletion ? ConnectionState.Closed : ConnectionState.Open, connection.State);
                        Assert.Equal(closesOnCompletion ? 1 : 0, closed.Count);
                        Assert.False(innerReader.IsDisposed);
                    }

                    Assert.Equal(earlyExit ? 1 : 2, rowsRead);
                    Assert.True(innerReader.IsDisposed);
                    var info = Assert.Single(closed);
                    Assert.Equal(rowsRead, info.RowCount);
                    Assert.Empty(unused);
                    Assert.Equal((behavior & CommandBehavior.CloseConnection) != 0 ? ConnectionState.Closed : ConnectionState.Open, connection.State);
                }
            }
        }

        [Fact]
#if !NET35
        public async Task RowCountAsync()
        {
            using var dt = new DataTable();
            dt.Columns.Add("colTest");
            for (int i = 0; i < 42; i++)
            {
                var row = dt.NewRow();
                row["colTest"] = "test";
                dt.Rows.Add(row);
            }

            Guid executionId = default;
            int readerCloseCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (info) =>
                {
                    executionId = info.ExecutionId;
                },
                DataReaderClosed = (info) =>
                {
                    Assert.Equal(DbObjectKind.DataReader, info.Kind);
                    Assert.Equal(executionId, info.ExecutionId);
                    Assert.Null(info.BatchExecutionId);
                    Assert.Equal(42, info.RowCount);
                    readerCloseCount++;
                }
            };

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

        [Fact]
        public void Close()
        {
            using var dt = new DataTable();
            dt.Columns.Add("colTest");
            var row = dt.NewRow();
            row["colTest"] = DBNull.Value;
            dt.Rows.Add(row);
            int readerCloseCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                DataReaderClosed = (info) =>
                {
                    readerCloseCount++;
                }
            };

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
                    ;
                Assert.Equal(0, readerCloseCount);
                dr.Close();
                Assert.Equal(1, readerCloseCount);
            }
            Assert.Equal(1, readerCloseCount);
        }

        [Fact]
#if LIBRARY_NET
        public async Task CloseAsync()
        {
            using var dt = new DataTable();
            dt.Columns.Add("colTest");
            var row = dt.NewRow();
            row["colTest"] = DBNull.Value;
            dt.Rows.Add(row);
            int readerCloseCount = 0;
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                DataReaderClosed = (info) =>
                {
                    readerCloseCount++;
                }
            };

            await using var c = new TestConnection();
            await using var tracingConnection = new TracingConnection(c, traceHandler);
            await using var cmd = new TestCommand();
            await using var tracingCommand = new TracingCommand(cmd, traceHandler, tracingConnection);
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            tracingCommand.Connection = tracingConnection;
            cmd.ExecuteReaderDataTable = dt;
            await using (var dr = await tracingCommand.ExecuteReaderAsync(TestContext.Current.CancellationToken))
            {
                while (await dr.ReadAsync(TestContext.Current.CancellationToken))
                    ;
                Assert.Equal(0, readerCloseCount);
                await dr.CloseAsync();
                Assert.Equal(1, readerCloseCount);
            }
            Assert.Equal(1, readerCloseCount);
        }
#else
        public void CloseAsync() { }
#endif

        [Fact]
        public void DisposeTest()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                DataReaderClosed = (_) => { },
            };
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var tracingCommand = tracingConnection.CreateCommand();
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            var tracingDataReader = tracingCommand.ExecuteReader();
            var innerDataReader = tracingDataReader.GetPrivateFieldValue<TestDataReader>("_innerReader")!;
            Assert.False(innerDataReader.IsDisposed);
            tracingDataReader.Dispose();
            Assert.True(innerDataReader.IsDisposed);
        }

        [Fact]
#if LIBRARY_NET
        public async Task DisposeAsyncTest()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
                DataReaderClosed = (_) => { },
            };
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var tracingCommand = tracingConnection.CreateCommand();
            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            var tracingDataReader = tracingCommand.ExecuteReader();
            var innerDataReader = tracingDataReader.GetPrivateFieldValue<TestDataReader>("_innerReader")!;
            Assert.False(innerDataReader.IsDisposed);
            await tracingDataReader.DisposeAsync();
            Assert.True(innerDataReader.IsDisposed);
        }
#else
        public void DisposeAsyncTest() { }
#endif

        [Fact]
        public void DisposeWithCloseConnection()
        {
            int leakCount = 0;
            void Test(CommandBehavior commandBehavior)
            {
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    CommandExecuting = (_) => { },
                    CommandExecuted = (_) => { },
                    DataReaderClosed = (_) => { },
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.Connection, info.Kind);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var c = new TestConnection();
                var tracingConnection = new TracingConnection(c, traceHandler);
#pragma warning restore CA2000
                using var tracingCommand = tracingConnection.CreateCommand();
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                using var tracingDataReader = tracingCommand.ExecuteReader(commandBehavior);
                Assert.Equal(0, leakCount);
            }
            Test(CommandBehavior.CloseConnection);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);

            Test(CommandBehavior.Default);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);

            leakCount = 0;
            Test(CommandBehavior.CloseConnection | CommandBehavior.SingleResult);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);

            leakCount = 0;
            Test(CommandBehavior.SingleResult | CommandBehavior.SingleRow);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }

        [Fact]
#if LIBRARY_NET
        public async Task DisposeAsyncWithCloseConnection()
        {
            int leakCount = 0;
            async Task Test(CommandBehavior commandBehavior)
            {
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    CommandExecuting = (_) => { },
                    CommandExecuted = (_) => { },
                    DataReaderClosed = (_) => { },
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.Connection, info.Kind);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var c = new TestConnection();
                var tracingConnection = new TracingConnection(c, traceHandler);
#pragma warning restore CA2000
                await using var tracingCommand = tracingConnection.CreateCommand();
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                await using var tracingDataReader = await tracingCommand.ExecuteReaderAsync(commandBehavior);
                Assert.Equal(0, leakCount);
            }
            await Test(CommandBehavior.CloseConnection);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);

            await Test(CommandBehavior.Default);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);

            leakCount = 0;
            await Test(CommandBehavior.CloseConnection | CommandBehavior.SingleResult);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(0, leakCount);

            leakCount = 0;
            await Test(CommandBehavior.SingleResult | CommandBehavior.SingleRow);
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
        }
#else
        public void DisposeAsyncWithCloseConnection() { }
#endif

        [Fact]
        public void DisposeLeak()
        {
            int leakCount = 0;
            void Test()
            {
                Guid id = default;
                var traceHandler = new TestTraceHandler
                {
                    ConnectionOpened = (_) => { },
                    ConnectionClosed = (_) => { },
                    CommandExecuting = (_) => { },
                    CommandExecuted = (_) => { },
                    DataReaderClosed = (_) => { },
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.DataReader, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(nameof(TracingDataReaderTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
                using var innerConnection = new TestConnection();
                using var tracingConnection = new TracingConnection(innerConnection, traceHandler);
                using var tracingCommand = tracingConnection.CreateCommand();
                tracingConnection.ConnectionString = "test";
                tracingConnection.Open();
                var tracingDataReader = tracingCommand.ExecuteReader();
                var info = tracingDataReader.GetPrivateFieldValue<DataReaderInfo>("_info");
                id = info?.Id ?? default;
                tracingDataReader.Close();
                Assert.Equal(0, leakCount);
            }
            Test();
            GC.Collect(2);
            GC.WaitForPendingFinalizers();
            Assert.Equal(1, leakCount);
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

        // 転送の確認用に、既定の実装と区別できる値を返す DataReader。確認しないメンバーは使用しない。
        private sealed class ForwardingTestDataReader : DbDataReader
        {
            public MemoryStream Stream { get; } = new();
            public StringReader TextReader { get; } = new("text");

            public override int Depth => 2;
            public override bool HasRows => true;
            public override int RecordsAffected => 3;
            public override int VisibleFieldCount => 4;
            public override Type GetProviderSpecificFieldType(int ordinal) => typeof(Guid);
            public override object GetProviderSpecificValue(int ordinal) => "specific";
            public override int GetProviderSpecificValues(object[] values) => 5;
#if !NET35
            public CancellationToken IsDBNullCancellationToken { get; private set; }

            public override Stream GetStream(int ordinal) => Stream;
            public override TextReader GetTextReader(int ordinal) => TextReader;
            public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken)
            {
                IsDBNullCancellationToken = cancellationToken;
                return Task.FromResult(true);
            }
#endif

            public override object this[int ordinal] => throw new NotSupportedException();
            public override object this[string name] => throw new NotSupportedException();
            public override int FieldCount => throw new NotSupportedException();
            public override bool IsClosed => false;
            public override void Close() { }
            public override DataTable GetSchemaTable() => throw new NotSupportedException();
            public override bool GetBoolean(int ordinal) => throw new NotSupportedException();
            public override byte GetByte(int ordinal) => throw new NotSupportedException();
            public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
            public override char GetChar(int ordinal) => throw new NotSupportedException();
            public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new NotSupportedException();
            public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();
            public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();
            public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();
            public override double GetDouble(int ordinal) => throw new NotSupportedException();
            public override System.Collections.IEnumerator GetEnumerator() => throw new NotSupportedException();
            public override Type GetFieldType(int ordinal) => throw new NotSupportedException();
            public override float GetFloat(int ordinal) => throw new NotSupportedException();
            public override Guid GetGuid(int ordinal) => throw new NotSupportedException();
            public override short GetInt16(int ordinal) => throw new NotSupportedException();
            public override int GetInt32(int ordinal) => throw new NotSupportedException();
            public override long GetInt64(int ordinal) => throw new NotSupportedException();
            public override string GetName(int ordinal) => throw new NotSupportedException();
            public override int GetOrdinal(string name) => throw new NotSupportedException();
            public override string GetString(int ordinal) => throw new NotSupportedException();
            public override object GetValue(int ordinal) => throw new NotSupportedException();
            public override int GetValues(object[] values) => throw new NotSupportedException();
            public override bool IsDBNull(int ordinal) => throw new NotSupportedException();
            public override bool NextResult() => throw new NotSupportedException();
            public override bool Read() => throw new NotSupportedException();
        }

        private static TracingDataReader CreateForwardingTracingDataReader(ForwardingTestDataReader inner)
        {
            var traceHandler = new TestTraceHandler { DataReaderClosed = (_) => { } };
            return new TracingDataReader(inner, new TracingContext(traceHandler), null, Guid.NewGuid(), null, CommandBehavior.Default, null);
        }

        [Fact]
        public void PropertiesAndOperationsAreForwarded()
        {
            using var inner = new ForwardingTestDataReader();
            using var reader = CreateForwardingTracingDataReader(inner);

            Assert.Equal(2, reader.Depth);
            Assert.True(reader.HasRows);
            Assert.Equal(3, reader.RecordsAffected);
            Assert.Equal(4, reader.VisibleFieldCount);
            Assert.Equal(typeof(Guid), reader.GetProviderSpecificFieldType(0));
            Assert.Equal("specific", reader.GetProviderSpecificValue(0));
            Assert.Equal(5, reader.GetProviderSpecificValues(new object[1]));
#if !NET35
            Assert.Same(inner.Stream, reader.GetStream(0));
            Assert.Same(inner.TextReader, reader.GetTextReader(0));
#endif
        }

        [Fact]
#if !NET35
        public async Task AsyncOperationsAreForwarded()
        {
            using var inner = new ForwardingTestDataReader();
            using var reader = CreateForwardingTracingDataReader(inner);

            Assert.True(await reader.IsDBNullAsync(0, TestContext.Current.CancellationToken));
            Assert.Equal(TestContext.Current.CancellationToken, inner.IsDBNullCancellationToken);
        }
#else
        public void AsyncOperationsAreForwarded() { }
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
