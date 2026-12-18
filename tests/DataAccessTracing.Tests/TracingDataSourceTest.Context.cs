#if LIBRARY_NET
using System.Data;
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class TracingDataSourceTest
    {
        [Fact]
        public async Task ContextIsReusedAcrossDataSourceCreationPaths()
        {
            var handler = new TestTraceHandler { ConnectionOpened = _ => { }, ConnectionClosed = _ => { } };
            var factory = new TracingProviderFactory(new DataSourceProviderFactory(), handler);
            using var factorySource = Assert.IsType<TracingDataSource>(factory.CreateDataSource("test"));
            using var inner = new TestDataSource();
            using var direct = new TracingDataSource(inner, handler);

            foreach (var source in new[] { direct, factorySource })
            {
                using var connection = source.CreateConnection();
                using var opened = source.OpenConnection();
                using var asyncOpened = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
                using var command = source.CreateCommand("SELECT 1");
                using var batch = source.CreateBatch();
                var original = connection.GetPrivateFieldValue<TracingContext>("_context")!;
                Assert.Same(handler, original.TraceHandler);
                Assert.Same(original, opened.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(original, asyncOpened.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(original, command.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(original, batch.GetPrivateFieldValue<TracingContext>("_context"));
                using var child = connection.CreateCommand();
                Assert.Same(original, child.GetPrivateFieldValue<TracingContext>("_context"));

                if (ReferenceEquals(source, factorySource))
                {
                    Assert.Same(original, factory.ContextStore.Current);
                    factory.IsParameterValidationEnabled = !original.IsParameterValidationEnabled;
                }
                else
                {
                    source.IsParameterValidationEnabled = original.IsParameterValidationEnabled;
                    using var unchanged = source.CreateCommand("SELECT 2");
                    Assert.Same(original, unchanged.GetPrivateFieldValue<TracingContext>("_context"));
                    source.IsParameterValidationEnabled = !original.IsParameterValidationEnabled;
                }

                using var updatedCommand = source.CreateCommand("SELECT 3");
                using var updatedBatch = source.CreateBatch();
                using var updatedConnection = source.CreateConnection();
                var updated = updatedCommand.GetPrivateFieldValue<TracingContext>("_context")!;
                Assert.NotSame(original, updated);
                Assert.Equal(!original.IsParameterValidationEnabled, updated.IsParameterValidationEnabled);
                Assert.Equal(original.ParameterBindingMode, updated.ParameterBindingMode);
                Assert.Same(handler, updated.TraceHandler);
                Assert.Same(updated, updatedBatch.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(updated, updatedConnection.GetPrivateFieldValue<TracingContext>("_context"));
                using var laterChild = connection.CreateCommand();
                Assert.Same(original, laterChild.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Equal(ParameterBindingMode.Named, original.ParameterBindingMode);
            }
        }

        [Fact]
        public async Task BindingModeFlowsThroughDataSourceAndBatch()
        {
            var texts = new List<string>();
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => texts.Add(info.GetParameterExpandedCommandText()),
                CommandExecuted = _ => { },
                InvalidParameterDetected = details => invalid.Add(details),
            };
            var options = new DataAccessTracingOptions { TraceHandler = handler, ParameterBindingMode = ParameterBindingMode.Positional };
            var factory = new TracingProviderFactory(new DataSourceProviderFactory(), options);
            using var fromFactory = Assert.IsType<TracingDataSource>(factory.CreateDataSource("test"));
            using var inner = new TestDataSource();
            using var direct = new TracingDataSource(inner, options);
            direct.IsParameterValidationEnabled = true;
            factory.IsParameterValidationEnabled = true;

            foreach (var source in new[] { direct, fromFactory })
            {
                using var created = source.CreateConnection();
                created.ConnectionString = "test";
                created.Open();
                using var opened = source.OpenConnection();
                using var asyncOpened = await source.OpenConnectionAsync(TestContext.Current.CancellationToken);
                foreach (var connection in new[] { created, opened, asyncOpened })
                {
                    var connectionFactory = Assert.IsType<TracingProviderFactory>(DbProviderFactories.GetFactory(connection));
                    Assert.Equal(ParameterBindingMode.Positional, connectionFactory.ContextStore.Current.ParameterBindingMode);
                    using var command = connection.CreateCommand();
                    command.CommandType = CommandType.Text;
                    command.CommandText = "SELECT ?";
                    command.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
                    command.ExecuteNonQuery();
                    using var connectionBatch = connection.CreateBatch();
                    var connectionBatchCommand = connectionBatch.CreateBatchCommand();
                    connectionBatchCommand.CommandText = "SELECT ?";
                    connectionBatchCommand.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
                    connectionBatch.BatchCommands.Add(connectionBatchCommand);
                    connectionBatch.ExecuteNonQuery();
                }
                using var batch = source.CreateBatch();
                var batchCommand = batch.CreateBatchCommand();
                batchCommand.CommandText = "SELECT ?";
                batchCommand.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
                batch.BatchCommands.Add(batchCommand);
                batch.ExecuteNonQuery();
                using var sourceCommand = source.CreateCommand("SELECT ?");
                sourceCommand.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
                Assert.Throws<InvalidOperationException>(() => sourceCommand.ExecuteNonQuery());
            }
            Assert.Equal(16, texts.Count);
            Assert.All(texts, text => Assert.Equal("SELECT 42", text));
            Assert.Empty(invalid);
        }
    }
}
#endif
