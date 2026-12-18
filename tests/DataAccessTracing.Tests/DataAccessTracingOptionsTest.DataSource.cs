#if LIBRARY_NET
using System.Data.Common;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingOptionsTest
    {
        private sealed class SourceFactory : DbProviderFactory
        {
            public override DbDataSource CreateDataSource(string connectionString) => new TestDataSource();
        }

        [Fact]
        public void OptionsTraceHandlerFlowsThroughDirectAndFactoryDataSources()
        {
            var executions = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler { CommandExecuting = executions.Add, CommandExecuted = _ => { } };
            var options = new DataAccessTracingOptions { TraceHandler = handler, IsParameterValidationEnabled = false };
            using var inner = new TestDataSource();
            using var direct = new TracingDataSource(inner, options);
            var factory = new TracingProviderFactory(new SourceFactory(), options);
            using var fromFactory = Assert.IsType<TracingDataSource>(factory.CreateDataSource("test"));
            options.TraceHandler = new TestTraceHandler();
            foreach (var source in new[] { direct, fromFactory })
            {
                using var batch = source.CreateBatch();
                var command = batch.CreateBatchCommand();
                command.CommandText = "SELECT 1";
                batch.BatchCommands.Add(command);
                batch.ExecuteNonQuery();
                Assert.Same(handler, batch.GetPrivateFieldValue<TracingContext>("_context")!.TraceHandler);
            }
            Assert.Equal(2, executions.Count);
            Assert.All(executions, info => Assert.Equal("SELECT 1", info.CommandText));
        }

        [Fact]
        public void DataSourceOptionsConstructorValidatesAndSelectsHandler()
        {
            using var inner = new TestDataSource();
            var options = new DataAccessTracingOptions();
            Assert.Throws<ArgumentNullException>("innerDataSource", () => new TracingDataSource(null!, options));
            Assert.Throws<ArgumentNullException>("options", () => new TracingDataSource(inner, (DataAccessTracingOptions)null!));
            Assert.Throws<ArgumentException>(() => new TracingDataSource(inner, new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = new string[] { null! } }));
            using var defaultSource = new TracingDataSource(inner, options);
            Assert.Same(options.TraceHandler, defaultSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));

            var configuredHandler = new TestTraceHandler();
            options.TraceHandler = configuredHandler;
            using var configuredInner = new TestDataSource();
            using var configuredSource = new TracingDataSource(configuredInner, options);
            Assert.Same(configuredHandler, configuredSource.GetPrivateFieldValue<DataAccessTraceHandler>("_traceHandler"));
        }

        [Fact]
        public void OptionsApplyToDirectAndFactoryDataSourcesAndBatches()
        {
            var executions = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler { CommandExecuting = executions.Add, CommandExecuted = _ => { } };
            var options = new DataAccessTracingOptions
            {
                TraceHandler = handler,
                IsParameterValidationEnabled = true,
                ParameterBindingMode = ParameterBindingMode.Positional,
                StackTraceExcludedNamespacePrefixes = ["System.", "TracingOptionsExcluded."],
            };
            using var inner = new TestDataSource();
            using var direct = TracingOptionsExcluded.Caller.CreateSource(inner, options);
            var factory = new TracingProviderFactory(new SourceFactory(), options);
            using var indirect = (TracingDataSource)TracingOptionsExcluded.Caller.CreateSource(factory);
            Assert.Equal(nameof(OptionsApplyToDirectAndFactoryDataSourcesAndBatches), direct.GetPrivateFieldValue<DataSourceInfo>("_info")!.CreationMethod?.Name);
            Assert.Equal(nameof(OptionsApplyToDirectAndFactoryDataSourcesAndBatches), indirect.GetPrivateFieldValue<DataSourceInfo>("_info")!.CreationMethod?.Name);
            foreach (var source in new[] { direct, indirect })
            {
                Assert.True(source.IsParameterValidationEnabled);
                using var batch = TracingOptionsExcluded.Caller.CreateBatch(source);
                Assert.Equal(ParameterBindingMode.Positional, batch.GetPrivateFieldValue<TracingContext>("_context")!.ParameterBindingMode);
                var batchCommand = batch.CreateBatchCommand();
                batchCommand.CommandText = "SELECT 1";
                batch.BatchCommands.Add(batchCommand);
                TracingOptionsExcluded.Caller.ExecuteBatch(batch);
                Assert.Equal(nameof(OptionsApplyToDirectAndFactoryDataSourcesAndBatches), executions.Last().CommandInfo.CreationMethod?.Name);
                Assert.Equal(nameof(OptionsApplyToDirectAndFactoryDataSourcesAndBatches), executions.Last().CallerMethod?.Name);
            }
            Assert.Throws<InvalidOperationException>(() => indirect.IsParameterValidationEnabled = false);
            factory.IsParameterValidationEnabled = false;
            Assert.False(indirect.IsParameterValidationEnabled);
            Assert.True(direct.IsParameterValidationEnabled);
            using var laterBatch = indirect.CreateBatch();
            Assert.Equal(ParameterBindingMode.Positional, laterBatch.GetPrivateFieldValue<TracingContext>("_context")!.ParameterBindingMode);
        }

        [Fact]
        public void DirectDataSourcesUseIndependentCallerFilters()
        {
            var executions = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler { CommandExecuting = executions.Add, CommandExecuted = _ => { } };
            using var firstInner = new TestDataSource();
            using var secondInner = new TestDataSource();
            using var first = new TracingDataSource(firstInner, new DataAccessTracingOptions
            {
                TraceHandler = handler,
                StackTraceExcludedNamespacePrefixes = ["System.", "TracingOptionsExcluded."],
            });
            using var second = new TracingDataSource(secondInner, new DataAccessTracingOptions
            {
                TraceHandler = handler,
                StackTraceExcludedNamespacePrefixes = ["System."],
            });
            using var firstBatch = TracingOptionsExcluded.Caller.CreateBatch(first);
            using var secondBatch = TracingOptionsExcluded.Caller.CreateBatch(second);
            foreach (var batch in new[] { firstBatch, secondBatch })
            {
                var command = batch.CreateBatchCommand();
                command.CommandText = "SELECT 1";
                batch.BatchCommands.Add(command);
                TracingOptionsExcluded.Caller.ExecuteBatch(batch);
            }
            Assert.Equal(nameof(DirectDataSourcesUseIndependentCallerFilters), executions[0].CallerMethod?.Name);
            Assert.Equal(nameof(TracingOptionsExcluded.Caller.ExecuteBatch), executions[1].CallerMethod?.Name);
            Assert.Equal(nameof(DirectDataSourcesUseIndependentCallerFilters), executions[0].CommandInfo.CreationMethod?.Name);
            Assert.Equal(nameof(TracingOptionsExcluded.Caller.CreateBatch), executions[1].CommandInfo.CreationMethod?.Name);
        }

        [Fact]
        public void DataSourceOptionsAreValidated()
        {
            using var inner = new TestDataSource();
            Assert.Throws<ArgumentNullException>("innerDataSource", () => new TracingDataSource(null!, new DataAccessTracingOptions()));
            Assert.Throws<ArgumentNullException>("options", () => new TracingDataSource(inner, (DataAccessTracingOptions)null!));
            Assert.Throws<ArgumentException>(() => new TracingDataSource(inner, new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = new string[] { null! } }));
        }
    }
}
#endif
