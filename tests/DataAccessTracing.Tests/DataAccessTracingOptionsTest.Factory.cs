using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingOptionsTest
    {
        [Fact]
        public void FactoryUsesOptionsTraceHandlerForCreatedObjects()
        {
            var texts = new List<string>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => texts.Add(info.GetParameterExpandedCommandText()),
                CommandExecuted = _ => { },
            };
            var replacement = new TestTraceHandler();
            var options = new DataAccessTracingOptions
            {
                TraceHandler = handler,
                IsParameterValidationEnabled = false,
                ParameterBindingMode = ParameterBindingMode.Positional,
            };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.TraceHandler = replacement;
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT ?";
            command.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = DbType.Int32 });
            command.ExecuteNonQuery();
            Assert.Equal("SELECT 42", Assert.Single(texts));
            Assert.Same(handler, factory.ContextStore.Current.TraceHandler);
            Assert.Same(handler, connection.GetPrivateFieldValue<TracingContext>("_context")!.TraceHandler);
            factory.IsParameterValidationEnabled = true;
            Assert.Same(handler, factory.ContextStore.Current.TraceHandler);
        }

        [Fact]
        public void FactoryOptionsConstructorValidatesAndSelectsHandler()
        {
            var options = new DataAccessTracingOptions();
            var initialHandler = options.TraceHandler;
            Assert.NotNull(initialHandler);
            Assert.Throws<ArgumentNullException>("value", () => options.TraceHandler = null!);
            Assert.Same(initialHandler, options.TraceHandler);
            Assert.Throws<ArgumentNullException>("innerFactory", () => new TracingProviderFactory(null!, options));
            Assert.Throws<ArgumentNullException>("options", () => new TracingProviderFactory(TestProviderFactory.Instance, (DataAccessTracingOptions)null!));
            Assert.Throws<ArgumentException>("innerFactory", () => new TracingProviderFactory(new TracingProviderFactory(TestProviderFactory.Instance), options));
            Assert.Throws<ArgumentException>(() => new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = new string[] { null! } }));
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            Assert.Same(initialHandler, factory.ContextStore.Current.TraceHandler);

            var configuredHandler = new TestTraceHandler();
            options.TraceHandler = configuredHandler;
            Assert.Same(configuredHandler, new TracingProviderFactory(TestProviderFactory.Instance, options).ContextStore.Current.TraceHandler);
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
                TraceHandler = handler,
                IsParameterValidationEnabled = true,
                ParameterBindingMode = ParameterBindingMode.Positional,
                StackTraceExcludedNamespacePrefixes = prefixes,
            };
            var excluded = new TracingProviderFactory(TestProviderFactory.Instance, options);
            var included = new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions
            {
                TraceHandler = handler,
                StackTraceExcludedNamespacePrefixes = ["System."],
            });
            prefixes.Clear();
            options.IsParameterValidationEnabled = false;
            options.ParameterBindingMode = ParameterBindingMode.Named;
            options.StackTraceExcludedNamespacePrefixes = [];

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
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions
            {
                TraceHandler = handler,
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
            Assert.Throws<ArgumentNullException>("options", () => new TracingProviderFactory(TestProviderFactory.Instance, (DataAccessTracingOptions)null!));
            Assert.Throws<ArgumentNullException>("innerFactory", () => new TracingProviderFactory(null!, new DataAccessTracingOptions()));
            Assert.Throws<ArgumentException>(() => new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = new string[] { null! } }));
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions { StackTraceExcludedNamespacePrefixes = [] });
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
            var options = new DataAccessTracingOptions { TraceHandler = handler, StackTraceExcludedNamespacePrefixes = ["System.", "TracingOptionsExcluded."] };
            var inner = new TestProviderFactory();
            var factory = new TracingProviderFactory(inner, options);
            using var adapter = TracingOptionsExcluded.Caller.CreateAdapter(factory);
            using var builder = TracingOptionsExcluded.Caller.CreateBuilder(factory);
            Assert.Equal(nameof(FactoryOptionsApplyToBuilderAdapterTransactionAndReader), adapter.GetPrivateFieldValue<DataAdapterInfo>("_info")!.CreationMethod?.Name);
            Assert.Equal(nameof(FactoryOptionsApplyToBuilderAdapterTransactionAndReader), builder.GetPrivateFieldValue<CommandBuilderInfo>("_info")!.CreationMethod?.Name);
            inner.WithDeriveParameters = true;
            var genericFactory = new TracingProviderFactory(inner, options);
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
    }
}
