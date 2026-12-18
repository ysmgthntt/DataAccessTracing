using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingConnectionTest
    {
        [Fact]
        public void CreateCommand()
        {
            var traceHandler = new TestTraceHandler();
            using var c = new TestConnection();
            using var tracingConnection = new TracingConnection(c, traceHandler);
            using var command = tracingConnection.CreateCommand();
            var tracingCommand = Assert.IsType<TracingCommand>(command);
            var innerCommand = tracingCommand.GetInnerCommand();
            Assert.IsType<TestCommand>(innerCommand);
            Assert.Equal(c, innerCommand?.Connection);
            var info = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info");
            Assert.Equal(nameof(TracingConnectionTest), info?.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateCommand), info?.CreationMethod?.Name);
        }

#if LIBRARY_NET
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CreateBatch(bool validationEnabled)
        {
            var executing = new List<CommandExecutionInfo>();
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => executing.Add(info),
                CommandExecuted = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            using var innerConnection = new TestConnection();
            using var connection = new TracingConnection(innerConnection, new TracingContext(handler, isParameterValidationEnabled: validationEnabled), null);

            Assert.True(connection.CanCreateBatch);
            using var batch = Assert.IsType<TracingBatch>(connection.CreateBatch());
            using var secondBatch = Assert.IsType<TracingBatch>(connection.CreateBatch());
            Assert.Equal(2, innerConnection.CreateBatchCount);
            Assert.Same(connection, batch.Connection);
            var innerBatch = Assert.IsType<TestBatch>(batch.GetPrivateFieldValue<DbBatch>("_innerBatch"));
            Assert.Same(innerConnection, innerBatch.Connection);
            Assert.NotSame(innerBatch, secondBatch.GetPrivateFieldValue<DbBatch>("_innerBatch"));

            var command = batch.CreateBatchCommand();
            command.CommandText = "SELECT 1";
            command.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
            batch.BatchCommands.Add(command);
            batch.ExecuteNonQuery();
            var execution = Assert.Single(executing);
            Assert.True(execution.IsInBatch);
            Assert.Same(connection.Info, execution.ConnectionInfo);
            Assert.Equal(1, innerBatch.ExecutionCount);
            if (validationEnabled)
                Assert.Same(execution, Assert.Single(invalid).ExecutionInfo);
            else
                Assert.Empty(invalid);
        }

        [Fact]
        public void NpgsqlConnectionCreatesBatch()
        {
            using var inner = new Npgsql.NpgsqlConnection("Host=localhost;Database=test");
            using var connection = new TracingConnection(inner, new TestTraceHandler());
            Assert.True(connection.CanCreateBatch);
            using var batch = Assert.IsType<TracingBatch>(connection.CreateBatch());
            Assert.Same(connection, batch.Connection);
            Assert.IsType<Npgsql.NpgsqlBatchCommand>(batch.CreateBatchCommand());
        }
#endif
    }
}
