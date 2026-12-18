#if LIBRARY_NET
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataSourceTest
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DirectCreationPropagatesValidationAndHandler(bool validationEnabled)
        {
            var invalid = new List<InvalidParameterDetails>();
            var executing = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => executing.Add(info),
                CommandExecuted = _ => { },
                CommandException = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            using var inner = new TestDataSource();
            using var source = new TracingDataSource(inner, handler) { IsParameterValidationEnabled = validationEnabled };
            using var connection = source.OpenConnection();
            var connectionFactory = Assert.IsType<TracingProviderFactory>(DbProviderFactories.GetFactory(connection));
            Assert.Equal(validationEnabled, connectionFactory.IsParameterValidationEnabled);
            using var connectionCommand = connection.CreateCommand();
            connectionCommand.CommandText = "SELECT 1";
            connectionCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
            connectionCommand.ExecuteNonQuery();
            using var command = source.CreateCommand("SELECT 2");
            command.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 2 });
            Assert.Throws<InvalidOperationException>(() => command.ExecuteNonQuery());
            using var batch = source.CreateBatch();
            var batchCommand = batch.CreateBatchCommand();
            batchCommand.CommandText = "SELECT 3";
            batchCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 3 });
            batch.BatchCommands.Add(batchCommand);
            batch.ExecuteNonQuery();

            Assert.Equal(new[] { "SELECT 1", "SELECT 2", "SELECT 3" }, executing.Select(info => info.CommandText));
            Assert.Equal(validationEnabled ? 3 : 0, invalid.Count);
            if (validationEnabled)
                Assert.Equal(executing, invalid.Select(details => details.ExecutionInfo));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task FactoryDataSourceUsesCurrentFactoryValidationSetting(bool initialValue)
        {
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                CommandException = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            var factory = new TracingProviderFactory(new DataSourceProviderFactory(), handler)
            {
                IsParameterValidationEnabled = initialValue,
            };
            using var source = Assert.IsType<TracingDataSource>(factory.CreateDataSource("input"));
            Assert.Equal(initialValue, source.IsParameterValidationEnabled);
            Assert.Throws<InvalidOperationException>(() => source.IsParameterValidationEnabled = initialValue);
            Assert.Throws<InvalidOperationException>(() => source.IsParameterValidationEnabled = !initialValue);
            Assert.Equal(initialValue, factory.IsParameterValidationEnabled);
            Assert.Equal(initialValue, source.IsParameterValidationEnabled);

            foreach (var enabled in new[] { initialValue, !initialValue, initialValue })
            {
                factory.IsParameterValidationEnabled = enabled;
                Assert.Equal(enabled, source.IsParameterValidationEnabled);
                invalid.Clear();

                using var command = source.CreateCommand("SELECT 1");
                command.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
                Assert.Throws<InvalidOperationException>(() => command.ExecuteNonQuery());

                using var batch = source.CreateBatch();
                var batchCommand = batch.CreateBatchCommand();
                batchCommand.CommandText = "SELECT 2";
                batchCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 2 });
                batch.BatchCommands.Add(batchCommand);
                batch.ExecuteNonQuery();

                using var createdConnection = source.CreateConnection();
                createdConnection.ConnectionString = "test";
                createdConnection.Open();
                using var openedConnection = source.OpenConnection();
                using var asyncConnection = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
                foreach (var connection in new[] { createdConnection, openedConnection, asyncConnection })
                {
                    Assert.Same(factory, DbProviderFactories.GetFactory(connection));
                    using var connectionCommand = connection.CreateCommand();
                    connectionCommand.CommandText = "SELECT 3";
                    connectionCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 3 });
                    connectionCommand.ExecuteNonQuery();
                }

                Assert.Equal(enabled ? 5 : 0, invalid.Count);
                if (enabled)
                    Assert.Equal(new[] { "SELECT 1", "SELECT 2", "SELECT 3", "SELECT 3", "SELECT 3" }, invalid.Select(details => details.ExecutionInfo.CommandText));
            }
        }

        [Fact]
        public void DirectDataSourceValidationCanBeChanged()
        {
            using var inner = new TestDataSource();
            using var source = new TracingDataSource(inner, new TestTraceHandler());
            source.IsParameterValidationEnabled = true;
            Assert.True(source.IsParameterValidationEnabled);
            source.IsParameterValidationEnabled = false;
            Assert.False(source.IsParameterValidationEnabled);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CommandsAndBatchesUseHandlerAndValidationSetting(bool validationEnabled)
        {
            var executing = new List<CommandExecutionInfo>();
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => executing.Add(info),
                CommandExecuted = _ => { },
                CommandException = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            var innerFactory = new DataSourceProviderFactory();
            var factory = new TracingProviderFactory(innerFactory, handler) { IsParameterValidationEnabled = validationEnabled };
            using var source = factory.CreateDataSource("input");
            var inner = Assert.IsType<TestDataSource>(innerFactory.LastDataSource);
            using var command = Assert.IsType<TracingCommand>(source.CreateCommand("SELECT 1"));
            Assert.Equal("SELECT 1", inner.CommandText);
            Assert.Equal("SELECT 1", command.CommandText);
            command.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
            Assert.Throws<InvalidOperationException>(() => command.ExecuteNonQuery());

            using var batch = Assert.IsType<TracingBatch>(source.CreateBatch());
            var batchCommand = batch.CreateBatchCommand();
            batchCommand.CommandText = "SELECT 2";
            batchCommand.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 2 });
            batch.BatchCommands.Add(batchCommand);
            batch.ExecuteNonQuery();
            Assert.Equal(1, inner.CreateCommandCount);
            Assert.Equal(1, inner.CreateBatchCount);
            Assert.Equal(2, executing.Count);
            Assert.False(executing[0].IsInBatch);
            Assert.True(executing[1].IsInBatch);
            Assert.Equal(validationEnabled ? 2 : 0, invalid.Count);
            if (validationEnabled)
            {
                Assert.Same(executing[0], invalid[0].ExecutionInfo);
                Assert.Same(executing[1], invalid[1].ExecutionInfo);
            }
        }
    }
}
#endif
