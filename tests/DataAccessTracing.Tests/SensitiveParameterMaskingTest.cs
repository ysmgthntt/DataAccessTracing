using System.Collections;
using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class SensitiveParameterMaskingTest
    {
        private sealed class EmptyTraceHandler : DataAccessTraceHandler { }

        private static CommandExecutionInfo CreateInfo(string commandText, CommandType commandType, TestParameterCollection parameters,
            ParameterBindingMode bindingMode = ParameterBindingMode.Named, SensitiveParameterMasking? masking = null, bool isParameterValidationEnabled = false,
            DataAccessTraceHandler? traceHandler = null)
        {
            var context = new TracingContext(traceHandler ?? new EmptyTraceHandler(), bindingMode, masking, isParameterValidationEnabled);
            return new(new CommandInfo(context), null, null, commandText, commandType, parameters, "Execute", null, context, SystemStopwatch.Factory());
        }

        private sealed class Execution(CommandExecutionInfo info)
        {
            // パラメータは実行後に解放されるため、ハンドラー内で取得しておく。
            public string ExpandedText { get; } = info.GetParameterExpandedCommandText();
            public ParameterInfo[] Parameters { get; } = info.GetParameters().ToArray();
        }

        private static TracingProviderFactory CreateFactory(DataAccessTracingOptions options, List<Execution> executions)
        {
            options.TraceHandler = new TestTraceHandler
            {
                ConnectionOpened = _ => { },
                ConnectionClosed = _ => { },
                CommandExecuting = info => executions.Add(new Execution(info)),
                CommandExecuted = _ => { },
            };
            return new TracingProviderFactory(TestProviderFactory.Instance, options);
        }

        private static void Execute(TracingProviderFactory factory, string commandText, params TestParameter[] parameters)
        {
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = commandText;
            foreach (var parameter in parameters)
                command.Parameters.Add(parameter);
            command.ExecuteNonQuery();
        }

        [Fact]
        public void DefaultKeywordsContainCommonSensitiveNames()
        {
            var keywords = DataAccessTrace.DefaultOptions.SensitiveParameterNameKeywords;
            Assert.NotNull(keywords);
            Assert.Contains("password", keywords);
            Assert.Contains("token", keywords);
            Assert.Contains("secret", keywords);
            Assert.False(DataAccessTrace.DefaultOptions.IsParameterInfoValueMaskingEnabled);

            var options = new DataAccessTracingOptions();
            Assert.Equal(keywords, options.SensitiveParameterNameKeywords);
            Assert.False(options.IsParameterInfoValueMaskingEnabled);
        }

        [Fact]
        public void DefaultKeywordsAreReadOnly()
        {
#pragma warning disable xUnit2032
            var keywords = Assert.IsAssignableFrom<IList<string>>(DataAccessTrace.DefaultOptions.SensitiveParameterNameKeywords);
#pragma warning restore xUnit2032
            Assert.True(keywords.IsReadOnly);
        }

        [Fact]
        public void NamedExpansionMasksSensitiveParameters()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@UserPassword", Value = "p@ss", DbType = DbType.String },
                new TestParameter { ParameterName = "@ApiToken", Value = 12345, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@Name", Value = "taro", DbType = DbType.String },
                new TestParameter { ParameterName = "@Id", Value = 1, DbType = DbType.Int32 },
            ];
            var info = CreateInfo("UPDATE Users SET Password = @UserPassword, Token = @ApiToken, Name = @Name WHERE Id = @Id", CommandType.Text, parameters);

            Assert.Equal("UPDATE Users SET Password = '***', Token = '***', Name = 'taro' WHERE Id = 1", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void KeywordMatchingIsCaseInsensitiveSubstring()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@PASSWORD_HASH", Value = "hash", DbType = DbType.String },
                new TestParameter { ParameterName = "@mySecretValue", Value = "secret", DbType = DbType.String },
                new TestParameter { ParameterName = "@client_SECRET", Value = DBNull.Value, DbType = DbType.String },
            ];
            var info = CreateInfo("SELECT @PASSWORD_HASH, @mySecretValue, @client_SECRET", CommandType.Text, parameters);

            Assert.Equal("SELECT '***', '***', '***'", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void OutputParameterIsNotExpandedEvenIfSensitive()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@NewToken", Value = "old", DbType = DbType.String, Direction = ParameterDirection.Output },
                new TestParameter { ParameterName = "@Password", Value = "pw", DbType = DbType.String, Direction = ParameterDirection.InputOutput },
            ];
            var info = CreateInfo("EXEC Issue @NewToken OUTPUT, @Password", CommandType.Text, parameters);

            Assert.Equal("EXEC Issue @NewToken OUTPUT, '***'", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void PositionalExpansionMasksSensitiveParametersByName()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "pwd", Value = "pw", DbType = DbType.String },
                new TestParameter { ParameterName = "", Value = "unnamed", DbType = DbType.String },
                new TestParameter { ParameterName = "user", Value = "taro", DbType = DbType.String },
            ];
            var info = CreateInfo("SELECT ?, ?, ?", CommandType.Text, parameters, ParameterBindingMode.Positional);

            Assert.Equal("SELECT '***', 'unnamed', 'taro'", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void OraclePositionalExpansionMasksSensitiveParametersByName()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "secret_key", Value = "abc", DbType = DbType.String },
                new TestParameter { ParameterName = "id", Value = 10, DbType = DbType.Int32 },
            ];
            var info = CreateInfo("SELECT * FROM T WHERE K = :k AND ID = :id", CommandType.Text, parameters, ParameterBindingMode.OraclePositional);

            Assert.Equal("SELECT * FROM T WHERE K = '***' AND ID = 10", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void StoredProcedureTextMasksSensitiveParameters()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@UserName", Value = "taro", DbType = DbType.String },
                new TestParameter { ParameterName = "@Password", Value = "pw", DbType = DbType.String },
                new TestParameter { ParameterName = "@AccessToken", Value = "tk", DbType = DbType.String, Direction = ParameterDirection.Output },
            ];
            var info = CreateInfo("dbo.Login", CommandType.StoredProcedure, parameters);

            var nl = Environment.NewLine;
            Assert.Equal($"dbo.Login{nl}@UserName (String): taro{nl}@Password (String): '***'{nl}@AccessToken (String Output): '***'",
                info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void ParameterInfoIsNotMaskedByDefault()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Password", Value = "pw", DbType = DbType.String },
            ];
            var info = CreateInfo("SELECT @Password", CommandType.Text, parameters);

            Assert.Equal("SELECT '***'", info.GetParameterExpandedCommandText());
            var parameter = Assert.Single(info.GetParameters());
            Assert.Equal("pw", parameter.Value);
            Assert.False(parameter.IsValueMasked);
        }

        [Fact]
        public void ParameterInfoIsMaskedWhenEnabled()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Password", Value = "pw", DbType = DbType.String },
                new TestParameter { ParameterName = "@Name", Value = "taro", DbType = DbType.String },
            ];
            var masking = new SensitiveParameterMasking(SensitiveParameterMasking.DefaultKeywords, true);
            var info = CreateInfo("SELECT @Password, @Name", CommandType.Text, parameters, masking: masking);

            var result = info.GetParameters().ToArray();
            Assert.Equal("'***'", result[0].Value);
            Assert.True(result[0].IsValueMasked);
            Assert.Equal(DbType.String, result[0].DbType);
            Assert.Equal("taro", result[1].Value);
            Assert.False(result[1].IsValueMasked);
            Assert.Equal("SELECT '***', 'taro'", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void InvalidParameterDetailsUseMaskedParameterInfo()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Password", Value = "pw", DbType = DbType.String },
            ];
            var masking = new SensitiveParameterMasking(SensitiveParameterMasking.DefaultKeywords, true);
            var info = CreateInfo("SELECT 1", CommandType.Text, parameters, masking: masking, isParameterValidationEnabled: true,
                traceHandler: new DefaultDataAccessTraceHandler());

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            var invalid = Assert.Single(ex.InvalidParameters);
            Assert.Equal("'***'", invalid.Value);
            Assert.True(invalid.IsValueMasked);
        }

        [Fact]
        public void EmptyKeywordsDisableMasking()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Password", Value = "pw", DbType = DbType.String },
            ];
            var info = CreateInfo("SELECT @Password", CommandType.Text, parameters, masking: new SensitiveParameterMasking([], true));

            Assert.Equal("SELECT 'pw'", info.GetParameterExpandedCommandText());
            var parameter = Assert.Single(info.GetParameters());
            Assert.Equal("pw", parameter.Value);
            Assert.False(parameter.IsValueMasked);
        }

        [Fact]
        public void FactoryOptionsUseCustomKeywords()
        {
            var executions = new List<Execution>();
            var factory = CreateFactory(new DataAccessTracingOptions { SensitiveParameterNameKeywords = ["custom", "MyNumber"] }, executions);

            Execute(factory, "SELECT @Password, @CustomField, @mynumber1",
                new TestParameter { ParameterName = "@Password", Value = "pw", DbType = DbType.String },
                new TestParameter { ParameterName = "@CustomField", Value = "c", DbType = DbType.String },
                new TestParameter { ParameterName = "@mynumber1", Value = 1, DbType = DbType.Int32 });

            Assert.Equal("SELECT 'pw', '***', '***'", Assert.Single(executions).ExpandedText);
        }

        [Fact]
        public void FactoryOptionsWithEmptyKeywordsDisableMasking()
        {
            var executions = new List<Execution>();
            var factory = CreateFactory(new DataAccessTracingOptions { SensitiveParameterNameKeywords = [] }, executions);

            Execute(factory, "SELECT @Password", new TestParameter { ParameterName = "@Password", Value = "pw", DbType = DbType.String });

            Assert.Equal("SELECT 'pw'", Assert.Single(executions).ExpandedText);
        }

        [Fact]
        public void FactoryOptionsEnableParameterInfoMasking()
        {
            var executions = new List<Execution>();
            var factory = CreateFactory(new DataAccessTracingOptions { IsParameterInfoValueMaskingEnabled = true }, executions);

            Execute(factory, "SELECT @Token", new TestParameter { ParameterName = "@Token", Value = "tk", DbType = DbType.String });

            var parameter = Assert.Single(Assert.Single(executions).Parameters);
            Assert.Equal("'***'", parameter.Value);
            Assert.True(parameter.IsValueMasked);
        }

        [Fact]
        public void FactoryCopiesKeywordsFromOptions()
        {
            var executions = new List<Execution>();
            var keywords = new List<string> { "custom" };
            var options = new DataAccessTracingOptions { SensitiveParameterNameKeywords = keywords };
            var factory = CreateFactory(options, executions);
            keywords.Clear();
            keywords.Add("other");
            options.SensitiveParameterNameKeywords = [];
            options.IsParameterInfoValueMaskingEnabled = true;

            Execute(factory, "SELECT @Custom, @Other",
                new TestParameter { ParameterName = "@Custom", Value = "c", DbType = DbType.String },
                new TestParameter { ParameterName = "@Other", Value = "o", DbType = DbType.String });

            var info = Assert.Single(executions);
            Assert.Equal("SELECT '***', 'o'", info.ExpandedText);
            foreach (var parameter in info.Parameters)
                Assert.False(parameter.IsValueMasked);
        }

        [Fact]
        public void MaskingIsKeptWhenParameterValidationIsChanged()
        {
            var executions = new List<Execution>();
            var factory = CreateFactory(new DataAccessTracingOptions { SensitiveParameterNameKeywords = ["custom"], IsParameterInfoValueMaskingEnabled = true }, executions);
            factory.IsParameterValidationEnabled = !factory.IsParameterValidationEnabled;

            var masking = factory.ContextStore.Current.SensitiveParameterMasking;
            Assert.Equal(["custom"], masking.Keywords);
            Assert.True(masking.IsParameterInfoValueMaskingEnabled);
        }

        [Fact]
        public void OptionsRejectNullOrEmptyKeywords()
        {
            // 通常のインスタンスでも、設定時に検証する。
            var options = new DataAccessTracingOptions();
            var keywords = options.SensitiveParameterNameKeywords;
            Assert.Throws<ArgumentException>("value", () => options.SensitiveParameterNameKeywords = new string[] { null! });
            Assert.Throws<ArgumentException>("value", () => options.SensitiveParameterNameKeywords = [""]);
            Assert.Same(keywords, options.SensitiveParameterNameKeywords);
        }

        [Fact]
        public void FactoryReusesKeywordsInheritedFromDefaults()
        {
            var defaultMasking = TestHelper.GetDefaultOptionsSensitiveParameterMasking();

            // キーワードもマスキング設定も変更していない場合は、DefaultOptions のマスキングをそのまま使う。
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, new DataAccessTracingOptions());
            Assert.Same(defaultMasking, factory.ContextStore.Current.SensitiveParameterMasking);

            // マスキング設定のみ変更した場合は、キーワードの配列をコピーせずに使う。
            var maskingOptions = new DataAccessTracingOptions { IsParameterInfoValueMaskingEnabled = !defaultMasking.IsParameterInfoValueMaskingEnabled };
            var maskingFactory = new TracingProviderFactory(TestProviderFactory.Instance, maskingOptions);
            var masking = maskingFactory.ContextStore.Current.SensitiveParameterMasking;
            Assert.NotSame(defaultMasking, masking);
            Assert.Same(defaultMasking.Keywords, masking.Keywords);
            Assert.Equal(maskingOptions.IsParameterInfoValueMaskingEnabled, masking.IsParameterInfoValueMaskingEnabled);
        }

        [Fact]
        public void FactoryCopiesKeywordsChangedFromDefaults()
        {
            var defaultMasking = TestHelper.GetDefaultOptionsSensitiveParameterMasking();

            // 同じ内容でも、キーワードを設定し直した場合は設定時にコピーする。
            var options = new DataAccessTracingOptions();
            options.SensitiveParameterNameKeywords = options.SensitiveParameterNameKeywords.ToList();
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, options);
            var masking = factory.ContextStore.Current.SensitiveParameterMasking;
            Assert.NotSame(defaultMasking.Keywords, masking.Keywords);
            Assert.Equal(defaultMasking.Keywords, masking.Keywords);
        }

        [Fact]
        public void FactoryWithoutOptionsUsesGlobalDefaults()
        {
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, new EmptyTraceHandler());
            Assert.Same(TestHelper.GetDefaultOptionsSensitiveParameterMasking(), factory.ContextStore.Current.SensitiveParameterMasking);

            var defaultOptionsFactory = new TracingProviderFactory(TestProviderFactory.Instance, DataAccessTrace.DefaultOptions);
            Assert.Same(TestHelper.GetDefaultOptionsSensitiveParameterMasking(), defaultOptionsFactory.ContextStore.Current.SensitiveParameterMasking);
        }

        private static IDictionary GetCachedResults(SensitiveParameterMasking masking)
            => masking.GetPrivateFieldValue<IDictionary>("_results")!;

        [Fact]
        public void IsSensitiveCachesResultPerName()
        {
            var masking = new SensitiveParameterMasking(["password"], false);

            // 1 回目は判定して結果をキャッシュし、 2 回目はキャッシュから返す。
            Assert.True(masking.IsSensitive("@Password"));
            Assert.True(masking.IsSensitive("@Password"));
            Assert.False(masking.IsSensitive("@UserName"));
            Assert.False(masking.IsSensitive("@UserName"));

            var results = GetCachedResults(masking);
            Assert.Equal(2, results.Count);
            Assert.True(results["@Password"] is true);
            Assert.True(results["@UserName"] is false);
        }

        [Fact]
        public void IsSensitiveJudgesNamesAfterCapacityIsReached()
        {
            var masking = new SensitiveParameterMasking(["password"], false);
            for (int i = 0; i < SensitiveParameterMasking.Capacity; i++)
                masking.IsSensitive($"@p{i}");

            // 上限に達した後の名前はキャッシュせず、毎回判定する。
            Assert.True(masking.IsSensitive("@Password"));
            Assert.True(masking.IsSensitive("@Password"));
            Assert.False(masking.IsSensitive("@UserName"));

            var results = GetCachedResults(masking);
            Assert.Equal(SensitiveParameterMasking.Capacity, results.Count);
            Assert.False(results.Contains("@Password"));
        }

        [Fact]
        public void IsSensitiveDoesNotCacheWithoutKeywords()
        {
            var masking = new SensitiveParameterMasking([], false);

            // キーワードがなければ常に機密ではないため、キャッシュしない。
            Assert.False(masking.IsSensitive("@Password"));
            Assert.Empty(GetCachedResults(masking));
        }
    }
}
