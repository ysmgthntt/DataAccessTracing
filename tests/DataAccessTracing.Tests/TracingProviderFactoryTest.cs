using System.Data;
using System.Data.Common;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class TracingProviderFactoryTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
    {
        [Fact]
        public void ContextIsReusedUntilFactorySettingsChange()
        {
            var handler = new TestTraceHandler();
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            using var connection = factory.CreateConnection()!;
            using var command = factory.CreateCommand()!;
            var original = connection.GetPrivateFieldValue<TracingContext>("_context")!;
            Assert.Same(original, command.GetPrivateFieldValue<TracingContext>("_context"));
            Assert.Same(handler, original.TraceHandler);

            factory.IsParameterValidationEnabled = original.IsParameterValidationEnabled;
            using var unchanged = factory.CreateCommand()!;
            Assert.Same(original, unchanged.GetPrivateFieldValue<TracingContext>("_context"));

            factory.IsParameterValidationEnabled = !original.IsParameterValidationEnabled;
            using var validationChanged = factory.CreateCommand()!;
            var validationContext = validationChanged.GetPrivateFieldValue<TracingContext>("_context")!;
            Assert.NotSame(original, validationContext);
            Assert.Equal(!original.IsParameterValidationEnabled, validationContext.IsParameterValidationEnabled);
            Assert.Equal(original.ParameterBindingMode, validationContext.ParameterBindingMode);
            Assert.Same(handler, validationContext.TraceHandler);

            using var oldChild = connection.CreateCommand();
            Assert.Same(original, oldChild.GetPrivateFieldValue<TracingContext>("_context"));
            Assert.Same(original, command.GetPrivateFieldValue<TracingContext>("_context"));
        }

        [Fact]
        public void BindingModeFlowsThroughFactoryAndConnection()
        {
            var texts = new List<string>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => texts.Add(info.GetParameterExpandedCommandText()),
                CommandExecuted = _ => { },
            };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions
            {
                TraceHandler = handler,
                ParameterBindingMode = ParameterBindingMode.Positional,
                IsParameterValidationEnabled = true,
            });
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var direct = factory.CreateCommand()!;
            direct.Connection = connection;
            using var throughConnection = connection.CreateCommand();
            var connectionContext = connection.GetPrivateFieldValue<TracingContext>("_context")!;
            var childContext = throughConnection.GetPrivateFieldValue<TracingContext>("_context")!;
            Assert.Same(connectionContext, childContext);
            Assert.Same(handler, connectionContext.TraceHandler);
            Assert.True(connectionContext.IsParameterValidationEnabled);
            Assert.Equal(ParameterBindingMode.Positional, connectionContext.ParameterBindingMode);
            factory.IsParameterValidationEnabled = false;
            using var newDirect = factory.CreateCommand()!;
            newDirect.Connection = connection;
            var newContext = newDirect.GetPrivateFieldValue<TracingContext>("_context")!;
            Assert.NotSame(connectionContext, newContext);
            Assert.Same(handler, newContext.TraceHandler);
            Assert.False(newContext.IsParameterValidationEnabled);
            Assert.Equal(ParameterBindingMode.Positional, newContext.ParameterBindingMode);
            using var laterChild = connection.CreateCommand();
            Assert.Same(connectionContext, laterChild.GetPrivateFieldValue<TracingContext>("_context"));
            foreach (var command in new[] { direct, throughConnection, laterChild })
            {
                command.CommandType = System.Data.CommandType.Text;
                command.CommandText = "SELECT ?";
                command.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = System.Data.DbType.Int32 });
                command.ExecuteNonQuery();
            }
            newDirect.CommandType = System.Data.CommandType.Text;
            newDirect.CommandText = "SELECT ?";
            newDirect.Parameters.Add(new TestParameter { ParameterName = "@p", Value = 13, DbType = System.Data.DbType.Int32 });
            newDirect.ExecuteNonQuery();
            Assert.Equal(new[] { "SELECT 42", "SELECT 42", "SELECT 42", "SELECT 13" }, texts);
        }

        [Fact]
        public void Constructor_ShouldThrowArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>("innerFactory", () => new TracingProviderFactory(null!));
            Assert.Throws<ArgumentNullException>("traceHandler", () => new TracingProviderFactory(TestProviderFactory.Instance, (DataAccessTraceHandler)null!));
        }

        [Fact]
        public void Constructor_ShouldThrowArgumentException_WhenInnerFactoryIsTracingProviderFactory()
        {
            var tracingFactory = new TracingProviderFactory(TestProviderFactory.Instance);
            Assert.Throws<ArgumentException>("innerFactory", () => new TracingProviderFactory(tracingFactory, new TestTraceHandler()));
        }

        // DbProviderFactory の既定の実装は、作成メソッドで null を返す。
        private sealed class EmptyProviderFactory : DbProviderFactory
        {
        }

        private sealed class TestDataSourceEnumerator : DbDataSourceEnumerator
        {
            public override DataTable GetDataSources() => new();
        }

        // 転送の確認用に、作成するオブジェクトを保持して返すファクトリー。
        // Can* は作成メソッドが null を返しても true を返し、作成を試して判定する既定の実装と区別できるようにする。
        private sealed class ForwardingProviderFactory : DbProviderFactory
        {
            public DbConnectionStringBuilder ConnectionStringBuilder { get; } = new();
            public TestDataSourceEnumerator DataSourceEnumerator { get; } = new();
            public TestParameter Parameter { get; } = new();

            public override bool CanCreateDataSourceEnumerator => true;
            public override DbConnectionStringBuilder CreateConnectionStringBuilder() => ConnectionStringBuilder;
            public override DbDataSourceEnumerator CreateDataSourceEnumerator() => DataSourceEnumerator;
            public override DbParameter CreateParameter() => Parameter;
#if !NETFRAMEWORK
            public override bool CanCreateCommandBuilder => true;
            public override bool CanCreateDataAdapter => true;
#endif
#if LIBRARY_NET
            public TestBatchCommand BatchCommand { get; } = new();
            public override DbBatchCommand CreateBatchCommand() => BatchCommand;
#endif
        }

        [Fact]
        public void MembersAreForwardedToInnerFactory()
        {
            var inner = new ForwardingProviderFactory();
            var factory = new TracingProviderFactory(inner, new TestTraceHandler());

            Assert.Equal($"{typeof(TracingProviderFactory).FullName}, InnerFactory: {inner}", factory.ToString());
            Assert.True(factory.CanCreateDataSourceEnumerator);
            Assert.Same(inner.ConnectionStringBuilder, factory.CreateConnectionStringBuilder());
            Assert.Same(inner.DataSourceEnumerator, factory.CreateDataSourceEnumerator());
            Assert.Same(inner.Parameter, factory.CreateParameter());
#if !NETFRAMEWORK
            Assert.True(factory.CanCreateCommandBuilder);
            Assert.True(factory.CanCreateDataAdapter);
#endif
#if LIBRARY_NET
            Assert.Same(inner.BatchCommand, factory.CreateBatchCommand());
#endif
        }

        [Fact]
        public void CreateMethodsReturnNullWhenInnerFactoryReturnsNull()
        {
            var factory = new TracingProviderFactory(new EmptyProviderFactory());
            Assert.Null(factory.CreateConnection());
            Assert.Null(factory.CreateCommand());
            Assert.Null(factory.CreateDataAdapter());
            Assert.Null(factory.CreateCommandBuilder());
        }

        [Fact]
        public void CreateConnection()
        {
            foreach (var validationEnabled in new[] { false, true })
            {
                var factory = new TracingProviderFactory(TestProviderFactory.Instance)
                {
                    IsParameterValidationEnabled = validationEnabled,
                };
                var connection = factory.CreateConnection();
                var tracingConnection = Assert.IsType<TracingConnection>(connection);
                Assert.IsType<TestConnection>(tracingConnection.InnerConnection);
                Assert.Equal(validationEnabled, tracingConnection.GetPrivateFieldValue<TracingContext>("_context")!.IsParameterValidationEnabled);
                var info = tracingConnection.Info;
                Assert.Equal(nameof(TracingProviderFactoryTest), info?.CreationMethod?.DeclaringType?.Name);
                Assert.Equal(nameof(CreateConnection), info?.CreationMethod?.Name);
            }
        }

        [Fact]
        public void CreateCommand()
        {
            foreach (var validationEnabled in new[] { false, true })
            {
                var factory = new TracingProviderFactory(TestProviderFactory.Instance)
                {
                    IsParameterValidationEnabled = validationEnabled,
                };
                var command = factory.CreateCommand();
                var tracingCommand = Assert.IsType<TracingCommand>(command);
                Assert.IsType<TestCommand>(tracingCommand.GetInnerCommand());
                Assert.Equal(validationEnabled, tracingCommand.GetPrivateFieldValue<TracingContext>("_context")!.IsParameterValidationEnabled);
                var info = tracingCommand.GetPrivateFieldValue<CommandInfo>("_info");
                Assert.Equal(nameof(TracingProviderFactoryTest), info?.CreationMethod?.DeclaringType?.Name);
                Assert.Equal(nameof(CreateCommand), info?.CreationMethod?.Name);
            }
        }

#if LIBRARY_NET
        private sealed class BatchProviderFactory : DbProviderFactory
        {
            public override bool CanCreateBatch => true;
            public override DbBatch CreateBatch() => new TestBatch();
        }

        [Fact]
        public void FactoryBatchReusesContextUntilSettingsChange()
        {
            var factory = new TracingProviderFactory(new BatchProviderFactory());
            using var first = factory.CreateBatch();
            using var second = factory.CreateBatch();
            var original = first.GetPrivateFieldValue<TracingContext>("_context")!;
            Assert.Same(original, second.GetPrivateFieldValue<TracingContext>("_context"));
            factory.IsParameterValidationEnabled = !original.IsParameterValidationEnabled;
            using var later = factory.CreateBatch();
            var updated = later.GetPrivateFieldValue<TracingContext>("_context")!;
            Assert.NotSame(original, updated);
            Assert.Equal(!original.IsParameterValidationEnabled, updated.IsParameterValidationEnabled);
            Assert.Equal(original.ParameterBindingMode, updated.ParameterBindingMode);
        }

        [Fact]
        public void BindingModeFlowsToFactoryBatch()
        {
            var texts = new List<string>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => texts.Add(info.GetParameterExpandedCommandText()),
                CommandExecuted = _ => { },
            };
            var factory = new TracingProviderFactory(new BatchProviderFactory(), new DataAccessTracingOptions
            {
                TraceHandler = handler,
                ParameterBindingMode = ParameterBindingMode.Positional,
                IsParameterValidationEnabled = true,
            });
            using var batch = factory.CreateBatch();
            var batchCommand = batch.CreateBatchCommand();
            batchCommand.CommandText = "SELECT ?";
            batchCommand.Parameters.Add(new TestParameter { ParameterName = "", Value = 42, DbType = System.Data.DbType.Int32 });
            batch.BatchCommands.Add(batchCommand);
            factory.IsParameterValidationEnabled = false;
            batch.ExecuteNonQuery();
            Assert.Equal(new[] { "SELECT 42" }, texts);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CreateBatch(bool validationEnabled)
        {
            var executing = new List<CommandExecutionInfo>();
            var executed = new List<CommandExecutionInfo>();
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                CommandExecuting = info => executing.Add(info),
                CommandExecuted = info => executed.Add(info),
                InvalidParameterDetected = details => invalid.Add(details),
            };
            var factory = new TracingProviderFactory(new BatchProviderFactory(), handler)
            {
                IsParameterValidationEnabled = validationEnabled,
            };

            Assert.True(factory.CanCreateBatch);
            using var batch = Assert.IsType<TracingBatch>(factory.CreateBatch());
            Assert.Null(batch.Connection);
            var inner = Assert.IsType<TestBatch>(batch.GetPrivateFieldValue<DbBatch>("_innerBatch"));
            var info = batch.GetPrivateFieldValue<CommandInfo>("_info");
            Assert.NotNull(info);
            Assert.Equal(DbObjectKind.Batch, info.Kind);
            Assert.Equal(nameof(TracingProviderFactoryTest), info.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateBatch), info.CreationMethod?.Name);

            var command = batch.CreateBatchCommand();
            command.CommandText = "SELECT 1";
            command.Parameters.Add(new TestParameter { ParameterName = "@missing", Value = 1 });
            batch.BatchCommands.Add(command);
            batch.ExecuteNonQuery();

            var executingInfo = Assert.Single(executing);
            Assert.True(executingInfo.IsInBatch);
            Assert.Same(info, executingInfo.CommandInfo);
            Assert.Same(executingInfo, Assert.Single(executed));
            Assert.Equal(1, inner.ExecutionCount);
            if (validationEnabled)
            {
                var details = Assert.Single(invalid);
                Assert.Same(executingInfo, details.ExecutionInfo);
                Assert.Equal(InvalidParameterReason.MissingInCommandText, details.Reason);
            }
            else
                Assert.Empty(invalid);
        }

        [Fact]
        public void CreateBatchWhenProviderDoesNotSupportBatch()
        {
            var factory = new TracingProviderFactory(TestProviderFactory.Instance);
            Assert.False(factory.CanCreateBatch);
            Assert.Throws<NotSupportedException>(() => factory.CreateBatch());
        }
#endif

        [Fact]
        public void CreateDataAdapter()
        {
            var factory = new TracingProviderFactory(TestProviderFactory.Instance);
            var dataAdapter = factory.CreateDataAdapter();
            var tracingDataAdapter = Assert.IsType<TracingDataAdapter>(dataAdapter);
            Assert.IsType<TestDataAdapter>(tracingDataAdapter.GetInnerDataAdapter());
            var info = tracingDataAdapter.GetPrivateFieldValue<DataAdapterInfo>("_info");
            Assert.Equal(nameof(TracingProviderFactoryTest), info?.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateDataAdapter), info?.CreationMethod?.Name);
        }

        [Fact]
        public void CreateCommandBuilder()
        {
            var fiBuilder = typeof(TracingCommandBuilder).GetField("_innerBuilder", BindingFlags.NonPublic | BindingFlags.Instance);
            var fiInfo = typeof(TracingCommandBuilder).GetField("_info", BindingFlags.NonPublic | BindingFlags.Instance);

            var testFactory = new TestProviderFactory();
            var factory = new TracingProviderFactory(testFactory);
            var commandBuilder = factory.CreateCommandBuilder();
            Assert.IsType<TracingCommandBuilder>(commandBuilder);
            var innerBuilder = fiBuilder?.GetValue(commandBuilder);
            Assert.IsType<TestCommandBuilder>(innerBuilder);
            CommandBuilderInfo? info = (CommandBuilderInfo?)fiInfo?.GetValue(commandBuilder);
            Assert.Equal(nameof(TracingProviderFactoryTest), info?.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateCommandBuilder), info?.CreationMethod?.Name);

            // cached
            testFactory.WithDeriveParameters = true;
            commandBuilder = factory.CreateCommandBuilder();
            Assert.IsType<TracingCommandBuilder>(commandBuilder);
            innerBuilder = fiBuilder?.GetValue(commandBuilder);
            Assert.IsType<TestCommandBuilderWithDeriveParameters>(innerBuilder);
            info = (CommandBuilderInfo?)fiInfo?.GetValue(commandBuilder);
            Assert.Equal(nameof(TracingProviderFactoryTest), info?.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateCommandBuilder), info?.CreationMethod?.Name);

            factory = new TracingProviderFactory(testFactory);
            commandBuilder = factory.CreateCommandBuilder();
            Assert.IsType<TracingCommandBuilder<TestProviderFactory>>(commandBuilder);
            innerBuilder = fiBuilder?.GetValue(commandBuilder);
            Assert.IsType<TestCommandBuilderWithDeriveParameters>(innerBuilder);
            info = (CommandBuilderInfo?)fiInfo?.GetValue(commandBuilder);
            Assert.Equal(nameof(TracingProviderFactoryTest), info?.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateCommandBuilder), info?.CreationMethod?.Name);

            // cached
            var secondCommandBuilder = factory.CreateCommandBuilder();
            Assert.IsType<TracingCommandBuilder<TestProviderFactory>>(secondCommandBuilder);
            Assert.NotSame(commandBuilder, secondCommandBuilder);
            innerBuilder = fiBuilder?.GetValue(secondCommandBuilder);
            Assert.IsType<TestCommandBuilderWithDeriveParameters>(innerBuilder);
            info = (CommandBuilderInfo?)fiInfo?.GetValue(secondCommandBuilder);
            Assert.Equal(nameof(TracingProviderFactoryTest), info?.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateCommandBuilder), info?.CreationMethod?.Name);
        }

        private sealed class NoInstanceFieldProviderFactory : DbProviderFactory
        {
            public override DbCommandBuilder CreateCommandBuilder() => new TestCommandBuilderWithDeriveParameters();
        }

        [Fact]
        public void CreateCommandBuilderWithoutInstanceField()
        {
            var factory = new TracingProviderFactory(new NoInstanceFieldProviderFactory());
            var commandBuilder = Assert.IsType<TracingCommandBuilder>(factory.CreateCommandBuilder());
            Assert.IsType<TestCommandBuilderWithDeriveParameters>(commandBuilder.GetPrivateFieldValue<DbCommandBuilder>("_innerBuilder"));
        }

        private static readonly object s_genericFactoryLock = new();

        [Fact]
        public void CreateCommandBuilderGeneric()
        {
            var fiBuilder = typeof(TracingCommandBuilder).GetField("_innerBuilder", BindingFlags.NonPublic | BindingFlags.Instance);
            var fiInfo = typeof(TracingCommandBuilder).GetField("_info", BindingFlags.NonPublic | BindingFlags.Instance);

            var factory = TracingProviderFactory<TestProviderFactory>.Instance;
            DbCommandBuilder? commandBuilder;
            lock (s_genericFactoryLock)
            {
                SetGenericTestProviderFactoryWithDeriveParameters(false);
                commandBuilder = factory.CreateCommandBuilder();
            }
            Assert.IsType<TracingCommandBuilder<TestProviderFactory>>(commandBuilder);
            var innerBuilder = fiBuilder?.GetValue(commandBuilder);
            Assert.IsType<TestCommandBuilder>(innerBuilder);
            CommandBuilderInfo? info = (CommandBuilderInfo?)fiInfo?.GetValue(commandBuilder);
            Assert.Equal(nameof(TracingProviderFactoryTest), info?.CreationMethod?.DeclaringType?.Name);
            Assert.Equal(nameof(CreateCommandBuilderGeneric), info?.CreationMethod?.Name);
        }

        [Fact]
        public void DeriveParameters()
        {
            var traceHandler = new TestTraceHandler();
            using var cmd = new TestCommand();
            using var tracingCommand = new TracingCommand(cmd, traceHandler);
            tracingCommand.CommandText = "test";
            lock (s_genericFactoryLock)
            {
                SetGenericTestProviderFactoryWithDeriveParameters(true);
                TracingCommandBuilder<TestProviderFactory>.DeriveParameters(tracingCommand);
            }
            Assert.Equal("DeriveParametersTest", tracingCommand.CommandText);
            TracingCommandBuilder<TestProviderFactory>.DeriveParameters(tracingCommand);
            Assert.Equal("DeriveParametersTest", tracingCommand.CommandText);
        }

        [Fact]
        public void DeriveParametersThrowsWhenCommandIsNull()
        {
            Assert.Throws<ArgumentNullException>("command", () => TracingCommandBuilder<TestProviderFactory>.DeriveParameters(null!));
        }

        // DeriveParameters に対応していないビルダーを作成するファクトリー。
        // TracingCommandBuilder<T> は対応可否を型ごとに static にキャッシュするため、 TestProviderFactory とは別の型にする。
        private sealed class NoDeriveParametersProviderFactory : DbProviderFactory
        {
            public static readonly NoDeriveParametersProviderFactory Instance = new();

            public override DbCommandBuilder CreateCommandBuilder() => new TestCommandBuilder();
        }

        [Fact]
        public void DeriveParametersThrowsWhenProviderDoesNotSupportIt()
        {
            using var command = new TestCommand();
            using var tracingCommand = new TracingCommand(command, new TestTraceHandler());
            var ex = Assert.Throws<NotSupportedException>(() => TracingCommandBuilder<NoDeriveParametersProviderFactory>.DeriveParameters(tracingCommand));
            Assert.Contains(nameof(NoDeriveParametersProviderFactory), ex.Message);
        }

        private static void SetGenericTestProviderFactoryWithDeriveParameters(bool enableDeriveParameters)
        {
            var factory = TracingProviderFactory<TestProviderFactory>.Instance;
            var innerFactory = (TestProviderFactory)factory.InnerFactory;
            innerFactory.WithDeriveParameters = enableDeriveParameters;
        }
    }
}
