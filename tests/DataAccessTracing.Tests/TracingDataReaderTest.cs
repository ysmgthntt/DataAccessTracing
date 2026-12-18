using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataReaderTest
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

        private static DataTable CreateReaderTable(int rowCount, object value)
        {
            var table = new DataTable();
            table.Columns.Add("colTest");
            for (int i = 0; i < rowCount; i++)
                table.Rows.Add(value);
            return table;
        }

        private static TestTraceHandler CreateReaderHandler(Action<DataReaderInfo> onClosed) => new()
        {
            ConnectionOpened = _ => { },
            ConnectionClosed = _ => { },
            CommandExecuting = _ => { },
            CommandExecuted = _ => { },
            DataReaderClosed = onClosed,
        };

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
    }
}
