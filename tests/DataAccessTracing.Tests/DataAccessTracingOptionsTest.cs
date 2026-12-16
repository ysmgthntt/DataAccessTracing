using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Runtime.CompilerServices;
using DataAccessTracing;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class DataAccessTracingOptionsTest
#if !NET35
#pragma warning disable CS9113
        (CallerMethodFixture fixture) : IClassFixture<CallerMethodFixture>
#pragma warning restore CS9113
#endif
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
        public void DefaultOptionsIsReadOnlySingleInstance()
        {
            Assert.Same(DataAccessTrace.DefaultOptions, DataAccessTrace.DefaultOptions);
            Assert.Null(typeof(DataAccessTrace).GetProperty(nameof(DataAccessTrace.DefaultOptions))!.GetSetMethod(true));
            Assert.True(typeof(DataAccessTracingOptions).IsSealed);
            Assert.NotSame(DataAccessTrace.DefaultOptions, new DataAccessTracingOptions());
        }

        [Fact]
        public void NewOptionsCopyDefaultOptions()
        {
            // 他のテストが変更しない項目で確認する。
            var defaults = DataAccessTrace.DefaultOptions;
            var options = new DataAccessTracingOptions();
            Assert.Equal(defaults.ParameterBindingMode, options.ParameterBindingMode);
            Assert.Same(defaults.SensitiveParameterNameKeywords, options.SensitiveParameterNameKeywords);
            Assert.Equal(defaults.IsParameterInfoValueMaskingEnabled, options.IsParameterInfoValueMaskingEnabled);

            // 通常のオプションの変更は既定値に影響しない。キーワードはファクトリー作成時に検証する。
            options.ParameterBindingMode = ParameterBindingMode.OraclePositional;
            options.SensitiveParameterNameKeywords = [""];
            options.IsParameterInfoValueMaskingEnabled = !options.IsParameterInfoValueMaskingEnabled;
            Assert.Equal(ParameterBindingMode.Named, defaults.ParameterBindingMode);
            Assert.NotEqual(options.IsParameterInfoValueMaskingEnabled, defaults.IsParameterInfoValueMaskingEnabled);
        }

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
        public void CommandTextValidationIsDisabledByDefault()
        {
            Assert.False(DataAccessTrace.DefaultOptions.IsCommandTextValidationEnabled);
            Assert.False(new DataAccessTracingOptions().IsCommandTextValidationEnabled);
            Assert.False(new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.IsCommandTextValidationEnabled);
        }

        [Fact]
        public void CommandTextValidationIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { IsCommandTextValidationEnabled = true };
            Assert.True(new DataAccessTracingOptions(options).IsCommandTextValidationEnabled);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.IsCommandTextValidationEnabled = false;
            Assert.True(factory.ContextStore.Current.IsCommandTextValidationEnabled);
            // パラメーター検証の切り替えで TracingContext が作り直されても維持される。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.True(factory.ContextStore.Current.IsCommandTextValidationEnabled);
            // 既定値には影響しない。
            Assert.False(DataAccessTrace.DefaultOptions.IsCommandTextValidationEnabled);
        }

        [Fact]
        public void ValidationSuppressedCommandTextHashesIsEmptyByDefault()
        {
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedCommandTextHashes);
            Assert.Empty(new DataAccessTracingOptions().ValidationSuppressedCommandTextHashes);
        }

        [Fact]
        public void ValidationSuppressedCommandTextHashesIsCopiedWhenFactoryIsCreated()
        {
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                InvalidParameterDetected = invalid.Add,
            };
            // "SELECT 1" のハッシュ
            var hashes = new[] { "e004ebd5b5532a4b" };
            var options = new DataAccessTracingOptions { TraceHandler = handler, IsParameterValidationEnabled = true, ValidationSuppressedCommandTextHashes = hashes };
            Assert.Equal(hashes, new DataAccessTracingOptions(options).ValidationSuppressedCommandTextHashes);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            hashes[0] = "0000000000000000";
            options.ValidationSuppressedCommandTextHashes = [];
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            command.Parameters.Add(new TestParameter { ParameterName = "@b", Value = 1, DbType = DbType.Int32 });
            command.ExecuteNonQuery();
            Assert.Empty(invalid);
            // 既定値には影響しない。
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedCommandTextHashes);
        }

        [Fact]
        public void ValidationSuppressedCommandTextHashesAreValidated()
        {
            static TracingProviderFactory CreateFactory(params string[] hashes)
                => new(TestProviderFactory.Instance, new DataAccessTracingOptions { ValidationSuppressedCommandTextHashes = hashes });

            CreateFactory(" E004EBD5B5532A4B ", "e004ebd5b5532a4b:missingincommandtext", "e004ebd5b5532a4b:MixedAndOr");
            Assert.Throws<ArgumentException>("options", () => CreateFactory([null!]));
            Assert.Throws<ArgumentException>("options", () => CreateFactory(""));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4bc"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4g"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4b:"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4b:UnknownReason"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4b:MissingInCommandText:MixedAndOr"));

            var options = new DataAccessTracingOptions();
            var hashes = options.ValidationSuppressedCommandTextHashes;
            Assert.Throws<ArgumentNullException>("value", () => options.ValidationSuppressedCommandTextHashes = null!);
            Assert.Same(hashes, options.ValidationSuppressedCommandTextHashes);
        }

        [Fact]
        public void ValidationSuppressedCallerMethodsIsEmptyByDefault()
        {
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedCallerMethods);
            Assert.Empty(new DataAccessTracingOptions().ValidationSuppressedCallerMethods);
        }

        [Fact]
        public void ValidationSuppressedCallerMethodsIsCopiedWhenFactoryIsCreated()
        {
            var invalid = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                InvalidParameterDetected = invalid.Add,
            };
            // コマンドを実行するこのメソッドが呼び出し元になる。
            var methods = new[] { $"{typeof(DataAccessTracingOptionsTest).FullName}.{nameof(ValidationSuppressedCallerMethodsIsCopiedWhenFactoryIsCreated)}" };
            var options = new DataAccessTracingOptions { TraceHandler = handler, IsParameterValidationEnabled = true, ValidationSuppressedCallerMethods = methods };
            Assert.Equal(methods, new DataAccessTracingOptions(options).ValidationSuppressedCallerMethods);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            methods[0] = "MyApp.Other.Method";
            options.ValidationSuppressedCallerMethods = [];
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT 1";
            command.Parameters.Add(new TestParameter { ParameterName = "@b", Value = 1, DbType = DbType.Int32 });
            command.ExecuteNonQuery();
            Assert.Empty(invalid);
            // 既定値には影響しない。
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedCallerMethods);
        }

        [Fact]
        public void ValidationSuppressedCallerMethodsAreValidated()
        {
            static TracingProviderFactory CreateFactory(params string[] methods)
                => new(TestProviderFactory.Instance, new DataAccessTracingOptions { ValidationSuppressedCallerMethods = methods });

            CreateFactory(" MyApp.Repository.Get ", "MyApp.Repository.Get:missingincommandtext", "MyApp.Repository+<GetAsync>d__3.MoveNext:MixedAndOr");
            Assert.Throws<ArgumentException>("options", () => CreateFactory([null!]));
            Assert.Throws<ArgumentException>("options", () => CreateFactory(""));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("Get"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory(".Get"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp.Repository."));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp. Repository.Get"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp.Repository.Get:"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp.Repository.Get:UnknownReason"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp.Repository.Get:MissingInCommandText:MixedAndOr"));

            var options = new DataAccessTracingOptions();
            var methods = options.ValidationSuppressedCallerMethods;
            Assert.Throws<ArgumentNullException>("value", () => options.ValidationSuppressedCallerMethods = null!);
            Assert.Same(methods, options.ValidationSuppressedCallerMethods);
        }

        [Fact]
        public void ValidationSuppressedReasonsIsEmptyByDefault()
        {
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedInvalidParameterReasons);
            Assert.Empty(new DataAccessTracingOptions().ValidationSuppressedInvalidParameterReasons);
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedProblematicCommandTextReasons);
            Assert.Empty(new DataAccessTracingOptions().ValidationSuppressedProblematicCommandTextReasons);
        }

        [Fact]
        public void ValidationSuppressedReasonsIsCopiedWhenFactoryIsCreated()
        {
            var invalid = new List<InvalidParameterDetails>();
            var problematic = new List<ProblematicCommandTextDetails>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                InvalidParameterDetected = invalid.Add,
                ProblematicCommandTextDetected = problematic.Add,
            };
            var parameterReasons = new[] { InvalidParameterReason.MissingInCommandText };
            var commandTextReasons = new[] { ProblematicCommandTextReason.AlwaysTrueCondition };
            var options = new DataAccessTracingOptions
            {
                TraceHandler = handler,
                IsParameterValidationEnabled = true,
                IsCommandTextValidationEnabled = true,
                ValidationSuppressedInvalidParameterReasons = parameterReasons,
                ValidationSuppressedProblematicCommandTextReasons = commandTextReasons,
            };
            var copied = new DataAccessTracingOptions(options);
            Assert.Equal(parameterReasons, copied.ValidationSuppressedInvalidParameterReasons);
            Assert.Equal(commandTextReasons, copied.ValidationSuppressedProblematicCommandTextReasons);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            parameterReasons[0] = InvalidParameterReason.DuplicateParameterName;
            commandTextReasons[0] = ProblematicCommandTextReason.MixedAndOr;
            options.ValidationSuppressedInvalidParameterReasons = [];
            options.ValidationSuppressedProblematicCommandTextReasons = [];
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT A FROM T WHERE 1 = 1";
            command.Parameters.Add(new TestParameter { ParameterName = "@b", Value = 1, DbType = DbType.Int32 });
            command.ExecuteNonQuery();
            Assert.Empty(invalid);
            Assert.Empty(problematic);
            // 既定値には影響しない。
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedInvalidParameterReasons);
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedProblematicCommandTextReasons);
        }

        [Fact]
        public void ValidationSuppressedReasonsAreValidated()
        {
            static TracingProviderFactory CreateFactoryWithParameterReasons(params InvalidParameterReason[] reasons)
                => new(TestProviderFactory.Instance, new DataAccessTracingOptions { ValidationSuppressedInvalidParameterReasons = reasons });
            static TracingProviderFactory CreateFactoryWithCommandTextReasons(params ProblematicCommandTextReason[] reasons)
                => new(TestProviderFactory.Instance, new DataAccessTracingOptions { ValidationSuppressedProblematicCommandTextReasons = reasons });

            CreateFactoryWithParameterReasons(InvalidParameterReason.MissingInCommandText, InvalidParameterReason.DuplicateParameterName);
            CreateFactoryWithCommandTextReasons(ProblematicCommandTextReason.AlwaysTrueCondition, ProblematicCommandTextReason.MixedAndOr);
            Assert.Throws<ArgumentException>("options", () => CreateFactoryWithParameterReasons((InvalidParameterReason)999));
            Assert.Throws<ArgumentException>("options", () => CreateFactoryWithCommandTextReasons((ProblematicCommandTextReason)999));

            var options = new DataAccessTracingOptions();
            var parameterReasons = options.ValidationSuppressedInvalidParameterReasons;
            Assert.Throws<ArgumentNullException>("value", () => options.ValidationSuppressedInvalidParameterReasons = null!);
            Assert.Same(parameterReasons, options.ValidationSuppressedInvalidParameterReasons);

            var commandTextReasons = options.ValidationSuppressedProblematicCommandTextReasons;
            Assert.Throws<ArgumentNullException>("value", () => options.ValidationSuppressedProblematicCommandTextReasons = null!);
            Assert.Same(commandTextReasons, options.ValidationSuppressedProblematicCommandTextReasons);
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

        [Fact]
        public void LongOpenConnectionThresholdIsDisabledByDefault()
        {
            Assert.Equal(TimeSpan.Zero, DataAccessTrace.DefaultOptions.LongOpenConnectionThreshold);
            Assert.Equal(TimeSpan.Zero, new DataAccessTracingOptions().LongOpenConnectionThreshold);
            Assert.Equal(TimeSpan.Zero, new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.LongOpenConnectionThreshold);
        }

        [Fact]
        public void LongOpenConnectionThresholdIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { LongOpenConnectionThreshold = TimeSpan.FromSeconds(30) };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongOpenConnectionThreshold = TimeSpan.FromTicks(-1));
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongOpenConnectionThreshold = TimeSpan.FromSeconds(-1));
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongOpenConnectionThreshold = TimeSpan.FromMilliseconds(int.MaxValue + 1.0));
            Assert.Equal(TimeSpan.FromSeconds(30), options.LongOpenConnectionThreshold);

            options.LongOpenConnectionThreshold = TimeSpan.FromMilliseconds(int.MaxValue);
            Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), options.LongOpenConnectionThreshold);
            options.LongOpenConnectionThreshold = TimeSpan.Zero;
            Assert.Equal(TimeSpan.Zero, options.LongOpenConnectionThreshold);

            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.LongOpenConnectionThreshold = TimeSpan.FromSeconds(-1));
            Assert.Equal(TimeSpan.Zero, DataAccessTrace.DefaultOptions.LongOpenConnectionThreshold);
        }

        [Fact]
        public void LongOpenConnectionThresholdIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { LongOpenConnectionThreshold = TimeSpan.FromSeconds(30) };
            var copied = new DataAccessTracingOptions(options);
            Assert.Equal(TimeSpan.FromSeconds(30), copied.LongOpenConnectionThreshold);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.LongOpenConnectionThreshold = TimeSpan.Zero;
            Assert.Equal(TimeSpan.FromSeconds(30), factory.ContextStore.Current.LongOpenConnectionThreshold);
            // パラメーター検証の切り替えで TracingContext が作り直されても維持される。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Equal(TimeSpan.FromSeconds(30), factory.ContextStore.Current.LongOpenConnectionThreshold);
        }

        [Fact]
        public void LongRunningTransactionThresholdIsDisabledByDefault()
        {
            Assert.Equal(TimeSpan.Zero, DataAccessTrace.DefaultOptions.LongRunningTransactionThreshold);
            Assert.Equal(TimeSpan.Zero, new DataAccessTracingOptions().LongRunningTransactionThreshold);
            Assert.Equal(TimeSpan.Zero, new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.LongRunningTransactionThreshold);
        }

        [Fact]
        public void LongRunningTransactionThresholdIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { LongRunningTransactionThreshold = TimeSpan.FromSeconds(30) };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongRunningTransactionThreshold = TimeSpan.FromTicks(-1));
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.LongRunningTransactionThreshold = TimeSpan.FromMilliseconds(int.MaxValue + 1.0));
            Assert.Equal(TimeSpan.FromSeconds(30), options.LongRunningTransactionThreshold);

            options.LongRunningTransactionThreshold = TimeSpan.FromMilliseconds(int.MaxValue);
            Assert.Equal(TimeSpan.FromMilliseconds(int.MaxValue), options.LongRunningTransactionThreshold);
            options.LongRunningTransactionThreshold = TimeSpan.Zero;
            Assert.Equal(TimeSpan.Zero, options.LongRunningTransactionThreshold);

            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.LongRunningTransactionThreshold = TimeSpan.FromSeconds(-1));
            Assert.Equal(TimeSpan.Zero, DataAccessTrace.DefaultOptions.LongRunningTransactionThreshold);
        }

        [Fact]
        public void LongRunningTransactionThresholdIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { LongRunningTransactionThreshold = TimeSpan.FromSeconds(30) };
            var copied = new DataAccessTracingOptions(options);
            Assert.Equal(TimeSpan.FromSeconds(30), copied.LongRunningTransactionThreshold);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.LongRunningTransactionThreshold = TimeSpan.Zero;
            Assert.Equal(TimeSpan.FromSeconds(30), factory.ContextStore.Current.LongRunningTransactionThreshold);
            // パラメーター検証の切り替えで TracingContext が作り直されても維持される。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Equal(TimeSpan.FromSeconds(30), factory.ContextStore.Current.LongRunningTransactionThreshold);
        }

        [Fact]
        public void OpenConnectionCountThresholdIsDisabledByDefault()
        {
            Assert.Equal(0, DataAccessTrace.DefaultOptions.OpenConnectionCountThreshold);
            Assert.Equal(0, new DataAccessTracingOptions().OpenConnectionCountThreshold);
            Assert.Null(new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.OpenConnectionCounter);
        }

        [Fact]
        public void OpenConnectionCountThresholdIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { OpenConnectionCountThreshold = 50 };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.OpenConnectionCountThreshold = -1);
            Assert.Equal(50, options.OpenConnectionCountThreshold);

            options.OpenConnectionCountThreshold = int.MaxValue;
            Assert.Equal(int.MaxValue, options.OpenConnectionCountThreshold);
            options.OpenConnectionCountThreshold = 0;
            Assert.Equal(0, options.OpenConnectionCountThreshold);

            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.OpenConnectionCountThreshold = -1);
            Assert.Equal(0, DataAccessTrace.DefaultOptions.OpenConnectionCountThreshold);
        }

        [Fact]
        public void OpenConnectionCountThresholdIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { OpenConnectionCountThreshold = 50 };
            var copied = new DataAccessTracingOptions(options);
            Assert.Equal(50, copied.OpenConnectionCountThreshold);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.OpenConnectionCountThreshold = 0;
            var counter = Assert.IsType<OpenConnectionCounter>(factory.ContextStore.Current.OpenConnectionCounter);
            // 作成後にオプションを変更しても、作成時の閾値 50 で判定される。
            for (int i = 1; i < 50; i++)
                Assert.False(counter.Increment(out _, out _));
            Assert.True(counter.Increment(out int count, out _));
            Assert.Equal(50, count);
            // パラメーター検証の切り替えで TracingContext が作り直されても、同じカウンターが引き継がれる。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Same(counter, factory.ContextStore.Current.OpenConnectionCounter);
        }

        [Fact]
        public void RepeatedCommandThresholdIsDisabledByDefault()
        {
            Assert.Equal(0, DataAccessTrace.DefaultOptions.RepeatedCommandThreshold);
            Assert.Equal(0, new DataAccessTracingOptions().RepeatedCommandThreshold);
            Assert.Equal(0, new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.RepeatedCommandThreshold);
        }

        [Fact]
        public void RepeatedCommandThresholdIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { RepeatedCommandThreshold = 10 };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.RepeatedCommandThreshold = -1);
            Assert.Equal(10, options.RepeatedCommandThreshold);

            options.RepeatedCommandThreshold = int.MaxValue;
            Assert.Equal(int.MaxValue, options.RepeatedCommandThreshold);
            options.RepeatedCommandThreshold = 0;
            Assert.Equal(0, options.RepeatedCommandThreshold);

            Assert.Throws<ArgumentOutOfRangeException>("value", () => DataAccessTrace.DefaultOptions.RepeatedCommandThreshold = -1);
            Assert.Equal(0, DataAccessTrace.DefaultOptions.RepeatedCommandThreshold);
        }

        [Fact]
        public void RepeatedCommandThresholdIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { RepeatedCommandThreshold = 10 };
            Assert.Equal(10, new DataAccessTracingOptions(options).RepeatedCommandThreshold);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.RepeatedCommandThreshold = 0;
            Assert.Equal(10, factory.ContextStore.Current.RepeatedCommandThreshold);
            // パラメーター検証の切り替えで TracingContext が作り直されても維持される。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Equal(10, factory.ContextStore.Current.RepeatedCommandThreshold);
            // 既定値には影響しない。
            Assert.Equal(0, DataAccessTrace.DefaultOptions.RepeatedCommandThreshold);
        }

        [Fact]
        public void LiteralInsteadOfParameterDetectionIsDisabledByDefault()
        {
            Assert.False(DataAccessTrace.DefaultOptions.IsLiteralInsteadOfParameterDetectionEnabled);
            Assert.False(new DataAccessTracingOptions().IsLiteralInsteadOfParameterDetectionEnabled);
            Assert.Null(new TracingProviderFactory(TestProviderFactory.Instance).ContextStore.Current.LiteralVariationTracker);
        }

        [Fact]
        public void LiteralInsteadOfParameterDetectionIsCopiedWhenFactoryIsCreated()
        {
            var options = new DataAccessTracingOptions { IsLiteralInsteadOfParameterDetectionEnabled = true };
            Assert.True(new DataAccessTracingOptions(options).IsLiteralInsteadOfParameterDetectionEnabled);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            options.IsLiteralInsteadOfParameterDetectionEnabled = false;
            var tracker = Assert.IsType<LiteralVariationTracker>(factory.ContextStore.Current.LiteralVariationTracker);
            // パラメーター検証の切り替えで TracingContext が作り直されても、同じトラッカーが引き継がれる。
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;
            Assert.Same(tracker, factory.ContextStore.Current.LiteralVariationTracker);
            // 既定値には影響しない。
            Assert.False(DataAccessTrace.DefaultOptions.IsLiteralInsteadOfParameterDetectionEnabled);
        }

        [Fact]
        public void ParameterBindingModeIsValidatedWhenSet()
        {
            var options = new DataAccessTracingOptions { ParameterBindingMode = ParameterBindingMode.Positional };
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.ParameterBindingMode = (ParameterBindingMode)999);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.ParameterBindingMode = (ParameterBindingMode)(-1));
            Assert.Equal(ParameterBindingMode.Positional, options.ParameterBindingMode);

            options.ParameterBindingMode = ParameterBindingMode.NamedCaseSensitive;
            Assert.Equal(ParameterBindingMode.NamedCaseSensitive, options.ParameterBindingMode);
        }

        [Fact]
        public void SensitiveParameterNameKeywordsRejectsNull()
        {
            var options = new DataAccessTracingOptions();
            var keywords = options.SensitiveParameterNameKeywords;
            Assert.Throws<ArgumentNullException>("value", () => options.SensitiveParameterNameKeywords = null!);
            Assert.Same(keywords, options.SensitiveParameterNameKeywords);
        }

        [Fact]
        public void StackTraceExcludedNamespacePrefixesRejectsNull()
        {
            var options = new DataAccessTracingOptions();
            var prefixes = options.StackTraceExcludedNamespacePrefixes;
            Assert.Throws<ArgumentNullException>("value", () => options.StackTraceExcludedNamespacePrefixes = null!);
            Assert.Same(prefixes, options.StackTraceExcludedNamespacePrefixes);
        }

        [Fact]
        public void DefaultOptionsValidateValuesWithoutChangingThem()
        {
            var defaults = DataAccessTrace.DefaultOptions;
            var keywords = defaults.SensitiveParameterNameKeywords;
            Assert.Throws<ArgumentNullException>("value", () => defaults.TraceHandler = null!);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => defaults.ParameterBindingMode = (ParameterBindingMode)999);
            Assert.Throws<ArgumentNullException>("value", () => defaults.SensitiveParameterNameKeywords = null!);
            Assert.Throws<ArgumentException>("value", () => defaults.SensitiveParameterNameKeywords = new string[] { null! });
            Assert.Throws<ArgumentException>("value", () => defaults.SensitiveParameterNameKeywords = [""]);
            Assert.Throws<ArgumentNullException>("value", () => defaults.ValidationSuppressedCommandTextHashes = null!);
            Assert.Throws<ArgumentException>("value", () => defaults.ValidationSuppressedCommandTextHashes = ["e004ebd5b5532a4b:UnknownReason"]);
            Assert.Throws<ArgumentNullException>("value", () => defaults.ValidationSuppressedCallerMethods = null!);
            Assert.Throws<ArgumentException>("value", () => defaults.ValidationSuppressedCallerMethods = ["Get"]);
            Assert.NotNull(defaults.TraceHandler);
            Assert.Equal(ParameterBindingMode.Named, defaults.ParameterBindingMode);
            Assert.Same(keywords, defaults.SensitiveParameterNameKeywords);
            Assert.Empty(defaults.ValidationSuppressedCommandTextHashes);
            Assert.Empty(defaults.ValidationSuppressedCallerMethods);
        }

        [Fact]
        public void HandlerAndOptionsConstructorIsNotPublic()
        {
            Assert.Null(typeof(TracingProviderFactory).GetConstructor([typeof(DbProviderFactory), typeof(DataAccessTraceHandler), typeof(DataAccessTracingOptions)]));
#if LIBRARY_NET
            Assert.Null(typeof(TracingDataSource).GetConstructor([typeof(DbDataSource), typeof(DataAccessTraceHandler), typeof(DataAccessTracingOptions)]));
#endif
        }

        [Fact]
        public void BindingModeIsOnlyExposedThroughOptions()
        {
            Assert.Null(typeof(TracingProviderFactory).GetProperty(nameof(DataAccessTracingOptions.ParameterBindingMode)));
#if LIBRARY_NET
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

#if LIBRARY_NET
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
#if LIBRARY_NET
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static TracingDataSource CreateSource(DbDataSource inner, DataAccessTracingOptions options) => new(inner, options);
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbDataSource CreateSource(TracingProviderFactory factory) => factory.CreateDataSource("test");
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static DbBatch CreateBatch(TracingDataSource source) => source.CreateBatch();
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ExecuteBatch(DbBatch batch) => batch.ExecuteNonQuery();
#endif
    }
}
