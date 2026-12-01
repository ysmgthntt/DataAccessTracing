using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using DataAccessTracing;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class DataAccessTracingOptionsTest
    {
        [Fact]
        public void BindingModeIsOnlyExposedThroughOptions()
        {
            Assert.Null(typeof(TracingProviderFactory).GetProperty(nameof(DataAccessTracingOptions.ParameterBindingMode)));
#if NET
            Assert.Null(typeof(TracingDataSource).GetProperty(nameof(DataAccessTracingOptions.ParameterBindingMode)));
#endif
            Assert.NotNull(typeof(TracingProviderFactory).GetProperty(nameof(TracingProviderFactory.IsParameterValidationEnabled)));
        }

        [Fact]
        public void FactoryCopiesOptionsAndIsolatesCallerFiltering()
        {
            var executions = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = executions.Add,
                CommandExecuted = _ => { },
                InvalidParameterDetected = _ => { },
            };
            var prefixes = new List<string> { "System.", "TracingOptionsExcluded." };
            var options = new DataAccessTracingOptions
            {
                IsParameterValidationEnabled = true,
                ParameterBindingMode = ParameterBindingMode.Positional,
                StackTraceExcludedNamespacePrefixes = prefixes,
            };
            var excluded = new TracingProviderFactory(TestProviderFactory.Instance, handler, options);
            var included = new TracingProviderFactory(TestProviderFactory.Instance, handler, new DataAccessTracingOptions
            {
                StackTraceExcludedNamespacePrefixes = ["System."],
            });
            prefixes.Clear();
            options.IsParameterValidationEnabled = false;
            options.ParameterBindingMode = ParameterBindingMode.Named;
            options.StackTraceExcludedNamespacePrefixes = null;

            Assert.True(excluded.IsParameterValidationEnabled);
            Assert.Equal(ParameterBindingMode.Positional, excluded.ContextStore.Current.ParameterBindingMode);
            using var excludedConnection = TracingOptionsExcluded.Caller.CreateConnection(excluded);
            using var includedConnection = TracingOptionsExcluded.Caller.CreateConnection(included);
            Assert.Equal(nameof(FactoryCopiesOptionsAndIsolatesCallerFiltering), ((TracingConnection)excludedConnection).Info.CreationMethod?.Name);
            Assert.Equal(nameof(TracingOptionsExcluded.Caller.CreateConnection), ((TracingConnection)includedConnection).Info.CreationMethod?.Name);
            excludedConnection.ConnectionString = "test";
            includedConnection.ConnectionString = "test";
            excludedConnection.Open();
            includedConnection.Open();
            using var excludedCommand = TracingOptionsExcluded.Caller.CreateCommand(excludedConnection);
            using var includedCommand = TracingOptionsExcluded.Caller.CreateCommand(includedConnection);
            Assert.Equal(nameof(FactoryCopiesOptionsAndIsolatesCallerFiltering), ((TracingCommand)excludedCommand).GetPrivateFieldValue<CommandInfo>("_info")!.CreationMethod?.Name);
            Assert.Equal(nameof(TracingOptionsExcluded.Caller.CreateCommand), ((TracingCommand)includedCommand).GetPrivateFieldValue<CommandInfo>("_info")!.CreationMethod?.Name);
            TracingOptionsExcluded.Caller.Execute(excludedCommand);
            TracingOptionsExcluded.Caller.Execute(includedCommand);
            Assert.Equal(nameof(FactoryCopiesOptionsAndIsolatesCallerFiltering), executions[0].CallerMethod?.Name);
            Assert.Equal(nameof(TracingOptionsExcluded.Caller.Execute), executions[1].CallerMethod?.Name);
            excluded.IsParameterValidationEnabled = false;
            using var later = TracingOptionsExcluded.Caller.CreateConnection(excluded);
            Assert.Equal(ParameterBindingMode.Positional, later?.GetPrivateFieldValue<TracingContext>("_context")?.ParameterBindingMode);
            Assert.Equal(nameof(FactoryCopiesOptionsAndIsolatesCallerFiltering), ((TracingConnection?)later)?.Info?.CreationMethod?.Name);
        }

        [Fact]
        public void FactoryOptionsControlBindingAndValidationDuringExecution()
        {
            var texts = new List<string>();
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => texts.Add(info.GetParameterExpandedCommandText()),
                CommandExecuted = _ => { },
                InvalidParameterDetected = invalid.Add,
            };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler, new DataAccessTracingOptions
            {
                IsParameterValidationEnabled = true,
                ParameterBindingMode = ParameterBindingMode.Positional,
            });
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT ?";
            command.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
            command.Parameters.Add(new TestParameter { ParameterName = "", Value = 7, DbType = DbType.Int32 });
            command.ExecuteNonQuery();
            Assert.Equal("SELECT 42", Assert.Single(texts));
            Assert.NotEmpty(invalid);
        }

        [Fact]
        public void FactoryOptionsAreValidated()
        {
            Assert.Throws<ArgumentNullException>("options", () => new TracingProviderFactory(TestProviderFactory.Instance, null, null!));
            Assert.Throws<ArgumentNullException>("innerFactory", () => new TracingProviderFactory(null!, null, new DataAccessTracingOptions()));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TracingProviderFactory(TestProviderFactory.Instance, null, new DataAccessTracingOptions { ParameterBindingMode = (ParameterBindingMode)999 }));
            Assert.Throws<ArgumentException>(() => new TracingProviderFactory(TestProviderFactory.Instance, null, new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = new string[] { null! } }));
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, null, new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = null });
            using var connection = TracingOptionsExcluded.Caller.CreateConnection(factory);
            Assert.Equal(nameof(TracingOptionsExcluded.Caller.CreateConnection), ((TracingConnection)connection).Info.CreationMethod?.Name);
        }

        [Fact]
        public void FactoryOptionsApplyToBuilderAdapterTransactionAndReader()
        {
            var readerInfos = new List<DataReaderInfo>();
            var transactions = new List<TransactionInfo>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                DataReaderClosed = readerInfos.Add,
                BeginTransaction = transactions.Add,
            };
            var options = new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = ["System.", "TracingOptionsExcluded."] };
            var inner = new TestProviderFactory();
            var factory = new TracingProviderFactory(inner, handler, options);
            using var adapter = TracingOptionsExcluded.Caller.CreateAdapter(factory);
            using var builder = TracingOptionsExcluded.Caller.CreateBuilder(factory);
            Assert.Equal(nameof(FactoryOptionsApplyToBuilderAdapterTransactionAndReader), adapter.GetPrivateFieldValue<DataAdapterInfo>("_info")!.CreationMethod?.Name);
            Assert.Equal(nameof(FactoryOptionsApplyToBuilderAdapterTransactionAndReader), builder.GetPrivateFieldValue<CommandBuilderInfo>("_info")!.CreationMethod?.Name);
            inner.WithDeriveParameters = true;
            var genericFactory = new TracingProviderFactory(inner, handler, options);
            using var genericBuilder = TracingOptionsExcluded.Caller.CreateBuilder(genericFactory);
            var infoField = typeof(TracingCommandBuilder).GetField("_info", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            var genericInfo = (CommandBuilderInfo)infoField.GetValue(genericBuilder)!;
            Assert.Equal(nameof(FactoryOptionsApplyToBuilderAdapterTransactionAndReader), genericInfo.CreationMethod?.Name);
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var transaction = TracingOptionsExcluded.Caller.BeginTransaction(connection);
            Assert.Equal(nameof(FactoryOptionsApplyToBuilderAdapterTransactionAndReader), Assert.Single(transactions).CreationMethod?.Name);
            using var command = connection.CreateCommand();
            using var reader = TracingOptionsExcluded.Caller.ExecuteReader(command);
            reader.Close();
            Assert.Equal(nameof(FactoryOptionsApplyToBuilderAdapterTransactionAndReader), Assert.Single(readerInfos).CreationMethod?.Name);
        }

#if NET
        private sealed class SourceFactory : DbProviderFactory
        {
            public override DbDataSource CreateDataSource(string connectionString) => new TestDataSource();
        }

        [Fact]
        public void OptionsApplyToDirectAndFactoryDataSourcesAndBatches()
        {
            var executions = new List<CommandExecutionInfo>();
            var handler = new TestTraceHandler { CommandExecuting = executions.Add, CommandExecuted = _ => { } };
            var options = new DataAccessTracingOptions
            {
                IsParameterValidationEnabled = true,
                ParameterBindingMode = ParameterBindingMode.Positional,
                StackTraceExcludedNamespacePrefixes = ["System.", "TracingOptionsExcluded."],
            };
            using var inner = new TestDataSource();
            using var direct = TracingOptionsExcluded.Caller.CreateSource(inner, handler, options);
            var factory = new TracingProviderFactory(new SourceFactory(), handler, options);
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
            using var first = new TracingDataSource(firstInner, handler, new DataAccessTracingOptions
            {
                StackTraceExcludedNamespacePrefixes = ["System.", "TracingOptionsExcluded."],
            });
            using var second = new TracingDataSource(secondInner, handler, new DataAccessTracingOptions
            {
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
            Assert.Throws<ArgumentNullException>("innerDataSource", () => new TracingDataSource(null!, null, new DataAccessTracingOptions()));
            Assert.Throws<ArgumentNullException>("options", () => new TracingDataSource(inner, null, (DataAccessTracingOptions)null!));
            Assert.Throws<ArgumentOutOfRangeException>(() => new TracingDataSource(inner, null, new DataAccessTracingOptions { ParameterBindingMode = (ParameterBindingMode)999 }));
            Assert.Throws<ArgumentException>(() => new TracingDataSource(inner, null, new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = new string[] { null! } }));
        }
#endif
    }
}

#pragma warning disable IDE0130
namespace TracingOptionsExcluded
{
    internal static class Caller
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbConnection CreateConnection(TracingProviderFactory factory) => factory.CreateConnection()!;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbCommand CreateCommand(DbConnection connection) => connection.CreateCommand();
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Execute(DbCommand command) => command.ExecuteNonQuery();
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbDataAdapter CreateAdapter(TracingProviderFactory factory) => factory.CreateDataAdapter()!;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbCommandBuilder CreateBuilder(TracingProviderFactory factory) => factory.CreateCommandBuilder()!;
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbTransaction BeginTransaction(DbConnection connection) => connection.BeginTransaction();
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbDataReader ExecuteReader(DbCommand command) => command.ExecuteReader();
#if NET
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TracingDataSource CreateSource(DbDataSource inner, DataAccessTraceHandler handler, DataAccessTracingOptions options) => new(inner, handler, options);
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbDataSource CreateSource(TracingProviderFactory factory) => factory.CreateDataSource("test");
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbBatch CreateBatch(TracingDataSource source) => source.CreateBatch();
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ExecuteBatch(DbBatch batch) => batch.ExecuteNonQuery();
#endif
    }
}
