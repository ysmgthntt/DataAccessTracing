using System.Data;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class CommandExecutionInfoTest
    {
        [Fact]
        public void CommandTextHashIsFirst16HexDigitsOfSha256WithLineBreaksNormalized()
        {
            // 期待値は PowerShell で計算した値: [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("SELECT A`nFROM T")))
            foreach (var commandText in new[] { "SELECT A\nFROM T", "SELECT A\r\nFROM T", "SELECT A\rFROM T" })
            {
                var info = CreateCommandExecutionInfo(commandText, CommandType.Text, [],
                    nameof(CommandTextHashIsFirst16HexDigitsOfSha256WithLineBreaksNormalized), s_traceHandler, false);
                Assert.Equal("8b93e1c80cab3b8f", info.CommandTextHash);
            }
        }

        private static string HashOf(string commandText)
            => CreateCommandExecutionInfo(commandText, CommandType.Text, [], nameof(HashOf), s_traceHandler, false).CommandTextHash;

        // @a が重複し、 @b がコマンドテキストにない。
        private static TestParameterCollection CreateDuplicateAndMissingParameters() =>
        [
            new TestParameter { ParameterName = "@a", Value = 1, DbType = DbType.Int32 },
            new TestParameter { ParameterName = "@a", Value = 2, DbType = DbType.Int32 },
            new TestParameter { ParameterName = "@b", Value = 3, DbType = DbType.Int32 },
        ];

        [Fact]
        public void ValidationSuppressedCommandTextHashSuppressesAllReasons()
        {
            var parameterInfo = CreateCommandExecutionInfo("SELECT @a", CommandType.Text, CreateDuplicateAndMissingParameters(),
                nameof(ValidationSuppressedCommandTextHashSuppressesAllReasons), new DefaultDataAccessTraceHandler(), true,
                validationSuppressedCommandTextHashes: [HashOf("SELECT @a")]);
            parameterInfo.Begin();

            // ハッシュは大文字でも指定できる。
            var commandTextInfo = CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 = 1", CommandType.Text, [],
                nameof(ValidationSuppressedCommandTextHashSuppressesAllReasons), new DefaultDataAccessTraceHandler(), false,
                isCommandTextValidationEnabled: true, validationSuppressedCommandTextHashes: [HashOf("SELECT A FROM T WHERE 1 = 1").ToUpperInvariant()]);
            commandTextInfo.Begin();
        }

        [Fact]
        public void ValidationSuppressedCommandTextHashWithReasonSuppressesOnlyThatReason()
        {
            var hash = HashOf("SELECT @a");
            CommandExecutionInfo CreateInfo(params string[] hashes)
                => CreateCommandExecutionInfo("SELECT @a", CommandType.Text, CreateDuplicateAndMissingParameters(),
                    nameof(ValidationSuppressedCommandTextHashWithReasonSuppressesOnlyThatReason), new DefaultDataAccessTraceHandler(), true,
                    validationSuppressedCommandTextHashes: hashes);

            // 重複を通知しない場合は、続けてコマンドテキストにないパラメーターを検証する。
            var ex = Assert.Throws<InvalidParameterException>(() => CreateInfo($"{hash}:DuplicateParameterName").Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            ex = Assert.Throws<InvalidParameterException>(() => CreateInfo($"{hash}:MissingInCommandText").Begin());
            Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
            // 理由の名前は大文字と小文字を区別しない。
            CreateInfo($"{hash}:duplicateparametername", $"{hash}:MISSINGINCOMMANDTEXT").Begin();

            var commandTextHash = HashOf("SELECT A FROM T WHERE 1 = 1");
            CommandExecutionInfo CreateCommandTextInfo(string suppression)
                => CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 = 1", CommandType.Text, [],
                    nameof(ValidationSuppressedCommandTextHashWithReasonSuppressesOnlyThatReason), new DefaultDataAccessTraceHandler(), false,
                    isCommandTextValidationEnabled: true, validationSuppressedCommandTextHashes: [suppression]);
            CreateCommandTextInfo($"{commandTextHash}:AlwaysTrueCondition").Begin();
            Assert.Throws<ProblematicCommandTextException>(() => CreateCommandTextInfo($"{commandTextHash}:MixedAndOr").Begin());
        }

        [Fact]
        public void ValidationSuppressedCommandTextHashWithReasonDoesNotSkipOtherCommandTextReasons()
        {
            // 最初に見つかる AlwaysTrueCondition を抑止しても、後の MixedAndOr は通知する。
            const string sql = "SELECT A FROM T WHERE 1 = 1 AND B = 2 OR C = 3";
            var info = CreateCommandExecutionInfo(sql, CommandType.Text, [],
                nameof(ValidationSuppressedCommandTextHashWithReasonDoesNotSkipOtherCommandTextReasons), new DefaultDataAccessTraceHandler(), false,
                isCommandTextValidationEnabled: true, validationSuppressedCommandTextHashes: [$"{HashOf(sql)}:AlwaysTrueCondition"]);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.MixedAndOr, ex.Reason);
        }

        [Fact]
        public void ValidationSuppressedCommandTextHashDoesNotSuppressOtherCommandTexts()
        {
            var info = CreateCommandExecutionInfo("SELECT @a", CommandType.Text, CreateDuplicateAndMissingParameters(),
                nameof(ValidationSuppressedCommandTextHashDoesNotSuppressOtherCommandTexts), new DefaultDataAccessTraceHandler(), true,
                validationSuppressedCommandTextHashes: [HashOf("SELECT @a ")]);

            Assert.Throws<InvalidParameterException>(() => info.Begin());
        }

        // 呼び出し元のメソッドとして使う。
        private static void Caller() { }
        private static IEnumerable<int> IteratorCaller() { yield return 0; }
#if !NET35
        private static async Task AsyncCaller() => await Task.Yield();
#endif

        private static MethodInfo GetCaller(string name)
            => typeof(CommandExecutionInfoTest).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;

        private static string FullNameOf(string name) => $"{typeof(CommandExecutionInfoTest).FullName}.{name}";

        // ステートマシンの型名は "<元のメソッド名>d__番号" になる。
        private static MethodInfo GetStateMachineMoveNext(string name)
            => typeof(CommandExecutionInfoTest).GetNestedTypes(BindingFlags.NonPublic)
                .Single(type => type.Name.StartsWith($"<{name}>d__", StringComparison.Ordinal))
                .GetMethod("MoveNext", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)!;

        [Fact]
        public void ValidationSuppressedCallerMethodSuppressesAllReasons()
        {
            var parameterInfo = CreateCommandExecutionInfo("SELECT @a", CommandType.Text, CreateDuplicateAndMissingParameters(),
                nameof(ValidationSuppressedCallerMethodSuppressesAllReasons), new DefaultDataAccessTraceHandler(), true,
                validationSuppressedCallerMethods: [FullNameOf(nameof(Caller))], callerMethod: GetCaller(nameof(Caller)));
            parameterInfo.Begin();

            var commandTextInfo = CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 = 1", CommandType.Text, [],
                nameof(ValidationSuppressedCallerMethodSuppressesAllReasons), new DefaultDataAccessTraceHandler(), false,
                isCommandTextValidationEnabled: true, validationSuppressedCallerMethods: [FullNameOf(nameof(Caller))], callerMethod: GetCaller(nameof(Caller)));
            commandTextInfo.Begin();
        }

        [Fact]
        public void ValidationSuppressedCallerMethodWithReasonSuppressesOnlyThatReason()
        {
            var method = FullNameOf(nameof(Caller));
            static CommandExecutionInfo CreateInfo(params string[] methods)
                => CreateCommandExecutionInfo("SELECT @a", CommandType.Text, CreateDuplicateAndMissingParameters(),
                    nameof(ValidationSuppressedCallerMethodWithReasonSuppressesOnlyThatReason), new DefaultDataAccessTraceHandler(), true,
                    validationSuppressedCallerMethods: methods, callerMethod: GetCaller(nameof(Caller)));

            var ex = Assert.Throws<InvalidParameterException>(() => CreateInfo($"{method}:DuplicateParameterName").Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            ex = Assert.Throws<InvalidParameterException>(() => CreateInfo($"{method}:MissingInCommandText").Begin());
            Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
            // 理由の名前は大文字と小文字を区別しない。
            CreateInfo($"{method}:duplicateparametername", $"{method}:MISSINGINCOMMANDTEXT").Begin();
            // ':' の前後の空白は無視する。
            CreateInfo($"{method} : DuplicateParameterName", $" {method}: MissingInCommandText ").Begin();
        }

        [Fact]
        public void ValidationSuppressedCallerMethodDoesNotSuppressOtherCallers()
        {
            static void AssertNotSuppressed(string suppressedMethod, MethodBase? callerMethod)
            {
                var info = CreateCommandExecutionInfo("SELECT @a", CommandType.Text, CreateDuplicateAndMissingParameters(),
                    nameof(ValidationSuppressedCallerMethodDoesNotSuppressOtherCallers), new DefaultDataAccessTraceHandler(), true,
                    validationSuppressedCallerMethods: [suppressedMethod], callerMethod: callerMethod);
                Assert.Throws<InvalidParameterException>(() => info.Begin());
            }

            AssertNotSuppressed(FullNameOf(nameof(IteratorCaller)), GetCaller(nameof(Caller)));
            // メソッド名は大文字と小文字を区別する。
            AssertNotSuppressed(FullNameOf(nameof(Caller)).ToUpperInvariant(), GetCaller(nameof(Caller)));
            // 型名を省いたメソッド名とは一致しない。
            AssertNotSuppressed($"{nameof(CommandExecutionInfoTest)}.{nameof(Caller)}", GetCaller(nameof(Caller)));
            // 呼び出し元を取得していない場合は抑止しない。
            AssertNotSuppressed(FullNameOf(nameof(Caller)), null);
        }

        [Fact]
        public void ValidationSuppressedCallerMethodMatchesOriginalMethodOfStateMachine()
        {
            static void AssertSuppressed(string suppressedMethod, MethodBase callerMethod)
                => CreateCommandExecutionInfo("SELECT @a", CommandType.Text, CreateDuplicateAndMissingParameters(),
                    nameof(ValidationSuppressedCallerMethodMatchesOriginalMethodOfStateMachine), new DefaultDataAccessTraceHandler(), true,
                    validationSuppressedCallerMethods: [suppressedMethod], callerMethod: callerMethod).Begin();

            var moveNext = GetStateMachineMoveNext(nameof(IteratorCaller));
            AssertSuppressed(FullNameOf(nameof(IteratorCaller)), moveNext);
            AssertSuppressed($"{moveNext.DeclaringType!.FullName}.MoveNext", moveNext);
#if !NET35
            AssertSuppressed(FullNameOf(nameof(AsyncCaller)), GetStateMachineMoveNext(nameof(AsyncCaller)));
#endif
        }

        [Fact]
        public void ValidationSuppressedReasonSuppressesOnlyThatReason()
        {
            static CommandExecutionInfo CreateParameterInfo(params InvalidParameterReason[] reasons)
                => CreateCommandExecutionInfo("SELECT @a", CommandType.Text, CreateDuplicateAndMissingParameters(),
                    nameof(ValidationSuppressedReasonSuppressesOnlyThatReason), new DefaultDataAccessTraceHandler(), true,
                    validationSuppressedInvalidParameterReasons: reasons);

            // 重複を抑止しても、続けてコマンドテキストにないパラメーターを検証する。
            var ex = Assert.Throws<InvalidParameterException>(() => CreateParameterInfo(InvalidParameterReason.DuplicateParameterName).Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);

            // コマンドテキストにないパラメーターを抑止しても、重複を検出し、Dispose 後も展開後のテキストとパラメーターを取得できる。
            var missingSuppressed = CreateParameterInfo(InvalidParameterReason.MissingInCommandText);
            ex = Assert.Throws<InvalidParameterException>(() =>
            {
                using (missingSuppressed.GetDisposer())
                    missingSuppressed.Begin();
            });
            Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
            Assert.Equal("SELECT 1", ex.ExecutionInfo.GetParameterExpandedCommandText());
            Assert.Equal(3, ex.ExecutionInfo.GetParameters().Count());

            // 両方抑止すれば通知しない。
            CreateParameterInfo(InvalidParameterReason.DuplicateParameterName, InvalidParameterReason.MissingInCommandText).Begin();

            // コマンドテキスト検証でも、抑止された理由の後の別の理由を引き続き検証する。
            const string sql = "SELECT A FROM T WHERE 1 = 1 AND B = 2 OR C = 3";
            static CommandExecutionInfo CreateCommandTextInfo(params ProblematicCommandTextReason[] reasons)
                => CreateCommandExecutionInfo(sql, CommandType.Text, [],
                    nameof(ValidationSuppressedReasonSuppressesOnlyThatReason), new DefaultDataAccessTraceHandler(), false,
                    isCommandTextValidationEnabled: true, validationSuppressedProblematicCommandTextReasons: reasons);

            var commandTextEx = Assert.Throws<ProblematicCommandTextException>(() => CreateCommandTextInfo(ProblematicCommandTextReason.AlwaysTrueCondition).Begin());
            Assert.Equal(ProblematicCommandTextReason.MixedAndOr, commandTextEx.Reason);
            CreateCommandTextInfo(ProblematicCommandTextReason.AlwaysTrueCondition, ProblematicCommandTextReason.MixedAndOr).Begin();

            // すべてのコマンドテキスト検証理由を抑止しても通知しない。
#pragma warning disable CA2263
            CreateCommandTextInfo((ProblematicCommandTextReason[])Enum.GetValues(typeof(ProblematicCommandTextReason))).Begin();
#pragma warning restore CA2263
        }
    }
}
