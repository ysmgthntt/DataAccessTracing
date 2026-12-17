using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class DataAccessTracingOptionsTest
    {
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

            CreateFactory(" E004EBD5B5532A4B ", "e004ebd5b5532a4b:missingincommandtext", "e004ebd5b5532a4b:MixedAndOrWithoutParentheses");
            Assert.Throws<ArgumentException>("options", () => CreateFactory([null!]));
            Assert.Throws<ArgumentException>("options", () => CreateFactory(""));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4bc"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4g"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4b:"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4b:UnknownReason"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("e004ebd5b5532a4b:MissingInCommandText:MixedAndOrWithoutParentheses"));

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

            CreateFactory(" MyApp.Repository.Get ", "MyApp.Repository.Get:missingincommandtext", "MyApp.Repository+<GetAsync>d__3.MoveNext:MixedAndOrWithoutParentheses");
            Assert.Throws<ArgumentException>("options", () => CreateFactory([null!]));
            Assert.Throws<ArgumentException>("options", () => CreateFactory(""));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("Get"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory(".Get"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp.Repository."));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp. Repository.Get"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp.Repository.Get:"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp.Repository.Get:UnknownReason"));
            Assert.Throws<ArgumentException>("options", () => CreateFactory("MyApp.Repository.Get:MissingInCommandText:MixedAndOrWithoutParentheses"));

            var options = new DataAccessTracingOptions();
            var methods = options.ValidationSuppressedCallerMethods;
            Assert.Throws<ArgumentNullException>("value", () => options.ValidationSuppressedCallerMethods = null!);
            Assert.Same(methods, options.ValidationSuppressedCallerMethods);
        }

        [Fact]
        public void ValidationSuppressedReasonsIsEmptyByDefault()
        {
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedParameterReasons);
            Assert.Empty(new DataAccessTracingOptions().ValidationSuppressedParameterReasons);
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedCommandTextReasons);
            Assert.Empty(new DataAccessTracingOptions().ValidationSuppressedCommandTextReasons);
        }

        [Fact]
        public void ValidationSuppressedReasonsIsCopiedWhenFactoryIsCreated()
        {
            var invalid = new List<InvalidParameterDetails>();
            var commandTextIssues = new List<CommandTextIssueDetails>();
            var handler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = _ => { },
                CommandExecuted = _ => { },
                InvalidParameterDetected = invalid.Add,
                CommandTextIssueDetected = commandTextIssues.Add,
            };
            var parameterReasons = new[] { InvalidParameterReason.MissingInCommandText };
            var commandTextReasons = new[] { CommandTextIssue.AlwaysTrueCondition };
            var options = new DataAccessTracingOptions
            {
                TraceHandler = handler,
                IsParameterValidationEnabled = true,
                IsCommandTextValidationEnabled = true,
                ValidationSuppressedParameterReasons = parameterReasons,
                ValidationSuppressedCommandTextReasons = commandTextReasons,
            };
            var copied = new DataAccessTracingOptions(options);
            Assert.Equal(parameterReasons, copied.ValidationSuppressedParameterReasons);
            Assert.Equal(commandTextReasons, copied.ValidationSuppressedCommandTextReasons);

            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            parameterReasons[0] = InvalidParameterReason.DuplicateParameterName;
            commandTextReasons[0] = CommandTextIssue.MixedAndOrWithoutParentheses;
            options.ValidationSuppressedParameterReasons = [];
            options.ValidationSuppressedCommandTextReasons = [];
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT A FROM T WHERE 1 = 1";
            command.Parameters.Add(new TestParameter { ParameterName = "@b", Value = 1, DbType = DbType.Int32 });
            command.ExecuteNonQuery();
            Assert.Empty(invalid);
            Assert.Empty(commandTextIssues);
            // 既定値には影響しない。
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedParameterReasons);
            Assert.Empty(DataAccessTrace.DefaultOptions.ValidationSuppressedCommandTextReasons);
        }

        [Fact]
        public void ValidationSuppressedReasonsAreValidated()
        {
            static TracingProviderFactory CreateFactoryWithParameterReasons(params InvalidParameterReason[] reasons)
                => new(TestProviderFactory.Instance, new DataAccessTracingOptions { ValidationSuppressedParameterReasons = reasons });
            static TracingProviderFactory CreateFactoryWithCommandTextReasons(params CommandTextIssue[] reasons)
                => new(TestProviderFactory.Instance, new DataAccessTracingOptions { ValidationSuppressedCommandTextReasons = reasons });

            CreateFactoryWithParameterReasons(InvalidParameterReason.MissingInCommandText, InvalidParameterReason.DuplicateParameterName);
            CreateFactoryWithCommandTextReasons(CommandTextIssue.AlwaysTrueCondition, CommandTextIssue.MixedAndOrWithoutParentheses);
            Assert.Throws<ArgumentException>("options", () => CreateFactoryWithParameterReasons((InvalidParameterReason)999));
            Assert.Throws<ArgumentException>("options", () => CreateFactoryWithCommandTextReasons((CommandTextIssue)999));

            var options = new DataAccessTracingOptions();
            var parameterReasons = options.ValidationSuppressedParameterReasons;
            Assert.Throws<ArgumentNullException>("value", () => options.ValidationSuppressedParameterReasons = null!);
            Assert.Same(parameterReasons, options.ValidationSuppressedParameterReasons);

            var commandTextReasons = options.ValidationSuppressedCommandTextReasons;
            Assert.Throws<ArgumentNullException>("value", () => options.ValidationSuppressedCommandTextReasons = null!);
            Assert.Same(commandTextReasons, options.ValidationSuppressedCommandTextReasons);
        }
    }
}
