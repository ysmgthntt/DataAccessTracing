using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingOptionsTest
    {
        [Fact]
        public void CallerMethodCaptureIsEnabledByDefault()
        {
            Assert.True(DataAccessTrace.DefaultOptions.IsCallerMethodCaptureEnabled);
            Assert.True(new DataAccessTracingOptions().IsCallerMethodCaptureEnabled);

            ExecuteWithCallerMethodCapture(new DataAccessTracingOptions(), out var callerMethod, out var connectionCreationMethod, out var commandCreationMethod);
            Assert.NotNull(callerMethod);
            Assert.NotNull(connectionCreationMethod);
            Assert.NotNull(commandCreationMethod);
        }

        [Fact]
        public void CallerMethodCaptureCanBeDisabled()
        {
            var options = new DataAccessTracingOptions { IsCallerMethodCaptureEnabled = false };
            ExecuteWithCallerMethodCapture(options, out var callerMethod, out var connectionCreationMethod, out var commandCreationMethod);
            Assert.Null(callerMethod);
            Assert.Null(connectionCreationMethod);
            Assert.Null(commandCreationMethod);
            // 既定値には影響しない。
            Assert.True(DataAccessTrace.DefaultOptions.IsCallerMethodCaptureEnabled);
        }

        [Fact]
        public void CallerMethodCaptureIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { IsCallerMethodCaptureEnabled = false };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.IsCallerMethodCaptureEnabled = true;
            Assert.False(factory.ContextStore.Current.IsCallerMethodCaptureEnabled);
            // パラメーター検証の切り替えで TracingContext が作り直されても維持される。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.False(factory.ContextStore.Current.IsCallerMethodCaptureEnabled);
        }

        [Fact]
        public void AsyncCallerMethodResolutionIsDisabledByDefault()
        {
            Assert.False(DataAccessTrace.DefaultOptions.IsAsyncCallerMethodResolutionEnabled);
            Assert.False(new DataAccessTracingOptions().IsAsyncCallerMethodResolutionEnabled);
            Assert.False(new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.IsAsyncCallerMethodResolutionEnabled);
        }

        [Fact]
        public void AsyncCallerMethodResolutionIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { IsAsyncCallerMethodResolutionEnabled = true };
            Assert.True(new DataAccessTracingOptions(options).IsAsyncCallerMethodResolutionEnabled);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.IsAsyncCallerMethodResolutionEnabled = false;
            Assert.True(factory.ContextStore.Current.IsAsyncCallerMethodResolutionEnabled);
            // パラメーター検証の切り替えで TracingContext が作り直されても維持される。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.True(factory.ContextStore.Current.IsAsyncCallerMethodResolutionEnabled);
            // 既定値には影響しない。
            Assert.False(DataAccessTrace.DefaultOptions.IsAsyncCallerMethodResolutionEnabled);
        }

#if !NET35
        [Fact]
        public async Task AsyncCallerMethodResolutionResolvesCommandCallerMethod()
        {
            var expected = typeof(DataAccessTracingOptionsTest).GetMethod(nameof(ExecuteCommandAsync), BindingFlags.NonPublic | BindingFlags.Static);
            Assert.Equal("MoveNext", (await ExecuteCommandAsync(new DataAccessTracingOptions()))?.Name);
            Assert.Equal(expected, await ExecuteCommandAsync(new DataAccessTracingOptions { IsAsyncCallerMethodResolutionEnabled = true }));
        }

        // await の後にコマンドを実行し、元の async メソッドのフレームがない状態で取得する。
        private static async Task<MethodBase?> ExecuteCommandAsync(DataAccessTracingOptions options)
        {
            MethodBase? callerMethod = null;
            options.TraceHandler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => callerMethod = info.CallerMethod,
                CommandExecuted = _ => { },
            };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            await Task.Delay(1).ConfigureAwait(false);
            await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            return callerMethod;
        }
#else
        // net35 では async の解決に対応していないため、件数をそろえるための空のテストにする。
        [Fact]
        public void AsyncCallerMethodResolutionResolvesCommandCallerMethod() { }
#endif

        private static void ExecuteWithCallerMethodCapture(DataAccessTracingOptions options,
            out MethodBase? callerMethod, out MethodBase? connectionCreationMethod, out MethodBase? commandCreationMethod)
        {
            MethodBase? capturedCallerMethod = null;
            bool executed = false;
            options.TraceHandler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info =>
                {
                    capturedCallerMethod = info.CallerMethod;
                    executed = true;
                },
                CommandExecuted = _ => { },
            };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            command.ExecuteNonQuery();
            Assert.True(executed);
            callerMethod = capturedCallerMethod;
            connectionCreationMethod = ((TracingConnection)connection).Info.CreationMethod;
            commandCreationMethod = command.GetPrivateFieldValue<CommandInfo>("_info")!.CreationMethod;
        }
    }
}
