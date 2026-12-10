using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class TracingCommandBuilderTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        [Fact]
        public void GetUpdateCommand()
        {
            var traceHandler = new TestTraceHandler
            {
                ConnectionOpened = (_) => { },
                ConnectionClosed = (_) => { },
                BeginTransaction = (_) => { },
                CommandExecuting = (_) => { },
                CommandExecuted = (_) => { },
            };
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler);
            using var da = new TestDataAdapter();
            using var tracingDataAdapter = new TracingDataAdapter(da, new TracingContext(traceHandler));
            using var cb = new TestCommandBuilder();
            using var tracingCommandBuilder = new TracingCommandBuilder(cb, new TracingContext(traceHandler));

            var dt = new DataTable();
            dt.Columns.Add("Id", typeof(int));
            dt.Columns.Add("Value", typeof(string));
            dt.TableName = "TestTable";
            dt.PrimaryKey = [dt.Columns[0]];
            cmd.ExecuteReaderDataTable = dt;

            tracingConnection.ConnectionString = "test";
            tracingConnection.Open();
            using var tracingTransaction = tracingConnection.BeginTransaction();
            tracingCommand.Connection = tracingConnection;
            tracingCommand.Transaction = tracingTransaction;
            tracingCommand.CommandText = "SELECT Id, Value FROM TestTable";

            tracingDataAdapter.SelectCommand = tracingCommand;
            tracingCommandBuilder.DataAdapter = tracingDataAdapter;

            var updateCommand = tracingCommandBuilder.GetUpdateCommand();
            Assert.NotEmpty(updateCommand.CommandText);
            // 内部のビルダーが作成したコマンドはトレースの対象にし、
            // 接続とトランザクションには Wrap で別のラッパーを作らず、 SelectCommand のラッパーを使う。
            Assert.IsType<TracingCommand>(updateCommand);
            Assert.Same(tracingConnection, updateCommand.Connection);
            Assert.Same(tracingTransaction, updateCommand.Transaction);
        }

        [Fact]
        public void PropertiesAreForwarded()
        {
            using var inner = new TestCommandBuilder();
            using var builder = new TracingCommandBuilder(inner, new TracingContext(new TestTraceHandler()));

            builder.CatalogLocation = CatalogLocation.End;
            Assert.Equal(CatalogLocation.End, inner.CatalogLocation);
            inner.CatalogLocation = CatalogLocation.Start;
            Assert.Equal(CatalogLocation.Start, builder.CatalogLocation);
            builder.CatalogSeparator = ":";
            Assert.Equal(":", inner.CatalogSeparator);
            inner.CatalogSeparator = "/";
            Assert.Equal("/", builder.CatalogSeparator);
            builder.SchemaSeparator = ":";
            Assert.Equal(":", inner.SchemaSeparator);
            inner.SchemaSeparator = "/";
            Assert.Equal("/", builder.SchemaSeparator);
            builder.QuotePrefix = "[";
            Assert.Equal("[", inner.QuotePrefix);
            inner.QuotePrefix = "\"";
            Assert.Equal("\"", builder.QuotePrefix);
            builder.QuoteSuffix = "]";
            Assert.Equal("]", inner.QuoteSuffix);
            inner.QuoteSuffix = "\"";
            Assert.Equal("\"", builder.QuoteSuffix);
            builder.ConflictOption = ConflictOption.OverwriteChanges;
            Assert.Equal(ConflictOption.OverwriteChanges, inner.ConflictOption);
            inner.ConflictOption = ConflictOption.CompareRowVersion;
            Assert.Equal(ConflictOption.CompareRowVersion, builder.ConflictOption);
        }

        [Fact]
        public void DisposeTest()
        {
            var traceHandler = new TestTraceHandler();
#pragma warning disable CA2000
            var cb = new TestCommandBuilder();
#pragma warning restore CA2000
            var tracingCommandBuilder = new TracingCommandBuilder(cb, new TracingContext(traceHandler));
            Assert.False(cb.IsDisposed);
            tracingCommandBuilder.Dispose();
            Assert.True(cb.IsDisposed);
        }

        [Fact]
        public void DisposeLeak()
        {
            int leakCount = 0;
            void Test()
            {
                Guid id = default;
                var traceHandler = new TestTraceHandler
                {
                    DisposeLeakDetected = (info) =>
                    {
                        Assert.Equal(DbObjectKind.CommandBuilder, info.Kind);
                        Assert.Equal(id, info.Id);
                        Assert.Equal(nameof(TracingCommandBuilderTest), info.CreationMethod?.DeclaringType?.Name);
                        Assert.Equal(nameof(DisposeLeak), info.CreationMethod?.Name);
                        leakCount++;
                    },
                };
#pragma warning disable CA2000
                var cb = new TestCommandBuilder();
                var tracingCommandBuilder = new TracingCommandBuilder(cb, new TracingContext(traceHandler));
#pragma warning restore CA2000
                var info = tracingCommandBuilder.GetPrivateFieldValue<CommandBuilderInfo>("_info");
                id = info?.Id ?? default;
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
                UnusedObjectDetected = (info) =>
                {
                    Assert.Equal(DbObjectKind.CommandBuilder, info.Kind);
                    Assert.Equal(id, info.Id);
                    Assert.Equal(nameof(TracingCommandBuilderTest), info.CreationMethod?.DeclaringType?.Name);
                    Assert.Equal(nameof(Unused), info.CreationMethod?.Name);
                    unusedCount++;
                },
            };
#pragma warning disable CA2000
            TracingCommandBuilder CreateTracingCommandBuilder() => new(new TestCommandBuilder(), new TracingContext(traceHandler));
#pragma warning restore CA2000
            using (var tracingCommandBuilder = CreateTracingCommandBuilder())
            {
                var info = tracingCommandBuilder.GetPrivateFieldValue<CommandBuilderInfo>("_info");
                id = info?.Id ?? default;
                Assert.Equal(0, unusedCount);
            }
            // no unused check
            Assert.Equal(0, unusedCount);
        }
    }
}
