using System.Data;
using System.Data.Common;
using System.Text;
using System.Text.RegularExpressions;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class BindingModeOraclePositionalTest
    {
        private static CommandExecutionInfo CreateInfo(string text, TestParameterCollection parameters, bool validation = true, CommandType type = CommandType.Text)
            => new(new CommandInfo(), null, null, text, type, parameters, nameof(BindingModeOraclePositionalTest), null,
                new TracingContext(new DefaultDataAccessTraceHandler(), validation, ParameterBindingMode.OraclePositional), SystemStopwatch.Factory());

        private static TestParameter Parameter(string name, object? value, ParameterDirection direction = ParameterDirection.Input)
            => new() { ParameterName = name, Value = value, DbType = DbType.Int32, Direction = direction };

        [Fact]
        public void MatchesOccurrencesInOrderIncludingDuplicateAndJapaneseNames()
        {
            TestParameterCollection parameters =
            [
                Parameter("different", 10), Parameter("different", 20), Parameter("", 30), Parameter("other", 40),
            ];
            var info = CreateInfo("SELECT :顧客番号, :顧客番号, :名前_2, :1 FROM dual", parameters);
            Assert.Equal("SELECT 10, 20, 30, 40 FROM dual", info.GetParameterExpandedCommandText());
            info.Begin();
        }

        [Fact]
        public void RecognizesSupportedUnicodeAndSpecialCharacters()
        {
            TestParameterCollection parameters = [Parameter("a", 1), Parameter("b", 2), Parameter("c", 3)];
            var info = CreateInfo("SELECT :日本語_2$#, :cafe\u0301, :123 FROM dual", parameters);
            Assert.Equal("SELECT 1, 2, 3 FROM dual", info.GetParameterExpandedCommandText());
            info.Begin();
        }

        [Fact]
        public void PlaceholderMatchingAgreesWithPreviousRegexForEveryUtf16CodeUnit()
        {
            var text = new StringBuilder();
            for (int i = char.MinValue; i <= char.MaxValue; i++)
                text.Append(':').Append((char)i).Append('|');
            text.Append(":\U00010400|:a\U00010400|::name|:|:a:b|");

            string sql = text.ToString();
#pragma warning disable SYSLIB1045
            var regex = new Regex(@":[\p{L}\p{M}\p{Nd}_$#]+", RegexOptions.CultureInvariant);
#pragma warning restore SYSLIB1045
            var parameters = new TestParameterCollection();
            foreach (Match _ in regex.Matches(sql))
                parameters.Add(Parameter("", 7));
            string expected = regex.Replace(sql, "7");

            var info = CreateInfo(sql, parameters);
            Assert.Equal(expected, info.GetParameterExpandedCommandText());
            info.Begin();
        }

        [Fact]
        public void DoesNotRescanInsertedValues()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "one", DbType = DbType.String, Value = ":next" },
                Parameter("two", 7),
            ];
            var info = CreateInfo("SELECT :first, :next FROM dual", parameters);
            Assert.Equal("SELECT ':next', 7 FROM dual", info.GetParameterExpandedCommandText());
            info.Begin();
        }

        [Fact]
        public void OutputAndReturnValuesConsumePositionsWithoutReplacement()
        {
            TestParameterCollection parameters =
            [
                Parameter("a", 1, ParameterDirection.Output), Parameter("b", 2, ParameterDirection.InputOutput),
                Parameter("c", 3, ParameterDirection.ReturnValue), Parameter("d", 4),
            ];
            var info = CreateInfo("SELECT :out, :inout, :return, :input FROM dual", parameters);
            Assert.Equal("SELECT :out, 2, :return, 4 FROM dual", info.GetParameterExpandedCommandText());
            info.Begin();
        }

        [Fact]
        public void UnmatchedPlaceholdersRemainAndBareColonsDoNotConsumeParameters()
        {
            TestParameterCollection parameters = [Parameter("a", 5)];
            var info = CreateInfo("SELECT :, :first, :second FROM dual", parameters);
            Assert.Equal("SELECT :, 5, :second FROM dual", info.GetParameterExpandedCommandText());
            info.Begin();
            var empty = CreateInfo("SELECT :first FROM dual", []);
            Assert.Equal("SELECT :first FROM dual", empty.GetParameterExpandedCommandText());
            empty.Begin();
        }

        [Fact]
        public void ExcessParametersAreReportedOnlyWhenValidationIsEnabled()
        {
            foreach (bool expandFirst in new[] { false, true })
            {
                TestParameterCollection parameters = [Parameter("same", 1), Parameter("same", 2), Parameter("extra", 3)];
                var info = CreateInfo("SELECT :a FROM dual", parameters);
                if (expandFirst)
                    Assert.Equal("SELECT 1 FROM dual", info.GetParameterExpandedCommandText());
                var error = Assert.Throws<InvalidParameterException>(() => info.Begin());
                Assert.Equal(InvalidParameterReason.MissingInCommandText, error.Reason);
                Assert.Equal(new[] { "same", "extra" }, error.InvalidParameters.Select(p => p.ParameterName));
                Assert.Equal("SELECT 1 FROM dual", info.GetParameterExpandedCommandText());
            }
            TestParameterCollection disabledParameters = [Parameter("a", 1), Parameter("b", 2)];
            var disabled = CreateInfo("SELECT :a FROM dual", disabledParameters, false);
            disabled.Begin();
            Assert.Equal("SELECT 1 FROM dual", disabled.GetParameterExpandedCommandText());
        }

        [Fact]
        public void MatchesInsideLiteralsAndCommentsWithoutParsingSql()
        {
            TestParameterCollection parameters = [Parameter("a", 1), Parameter("b", 2), Parameter("c", 3)];
            var info = CreateInfo("SELECT ':literal', :real FROM dual -- :comment", parameters);
            Assert.Equal("SELECT '1', 2 FROM dual -- 3", info.GetParameterExpandedCommandText());
            info.Begin();
        }

        [Fact]
        public void StoredProcedureKeepsExistingDisplayAndDuplicateValidation()
        {
            TestParameterCollection parameters = [Parameter("same", 1), Parameter("same", 2)];
            var info = CreateInfo("my_proc", parameters, true, CommandType.StoredProcedure);
            Assert.Equal("my_proc" + Environment.NewLine + "same (Int32): 1" + Environment.NewLine + "same (Int32): 2", info.GetParameterExpandedCommandText());
            var error = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal(InvalidParameterReason.DuplicateParameterName, error.Reason);
        }

        [Fact]
        public void FactorySharesSettingsAndPreservesSnapshots()
        {
            var texts = new List<string>();
            var handler = new TestTraceHandler { CommandExecuting = info => texts.Add(info.GetParameterExpandedCommandText()), CommandExecuted = _ => { }, ConnectionOpened = _ => { }, ConnectionClosed = _ => { } };
            var factory = new TracingProviderFactory(TestProviderFactory.Instance, handler);
            Assert.Equal(ParameterBindingMode.Named, factory.ParameterBindingMode);
            Assert.Throws<ArgumentOutOfRangeException>(() => factory.ParameterBindingMode = (ParameterBindingMode)999);
            factory.ParameterBindingMode = ParameterBindingMode.OraclePositional;
            factory.IsParameterValidationEnabled = true;
            using var connection = factory.CreateConnection()!;
            connection.ConnectionString = "test";
            connection.Open();
            using var direct = factory.CreateCommand()!;
            direct.Connection = connection;
            factory.ParameterBindingMode = ParameterBindingMode.Named;
            using var child = connection.CreateCommand();
            foreach (var command in new[] { direct, child })
            {
                command.CommandText = "SELECT :x, :x";
                command.Parameters.Add(Parameter("same", 11));
                command.Parameters.Add(Parameter("same", 22));
                command.ExecuteNonQuery();
            }
            Assert.Equal(new[] { "SELECT 11, 22", "SELECT 11, 22" }, texts);
            using var later = factory.CreateCommand()!;
            Assert.Equal(ParameterBindingMode.Named, later.GetPrivateFieldValue<TracingContext>("_context")!.ParameterBindingMode);
        }

#if NET
        private sealed class DataSourceFactory : DbProviderFactory
        {
            public override DbDataSource CreateDataSource(string connectionString) => new TestDataSource();
            public override DbBatch CreateBatch() => new TestBatch();
            public override bool CanCreateBatch => true;
        }

        [Fact]
        public void DataSourcesAndBatchesUseCurrentModeAtCreation()
        {
            var handler = new TestTraceHandler();
            var factory = new TracingProviderFactory(new DataSourceFactory(), handler);
            using var source = Assert.IsType<TracingDataSource>(factory.CreateDataSource("test"));
            using var inner = new TestDataSource();
            using var direct = new TracingDataSource(inner, handler);
            Assert.Equal(ParameterBindingMode.Named, source.ParameterBindingMode);
            Assert.Throws<InvalidOperationException>(() => source.ParameterBindingMode = ParameterBindingMode.OraclePositional);
            Assert.Throws<ArgumentOutOfRangeException>(() => direct.ParameterBindingMode = (ParameterBindingMode)999);
            factory.ParameterBindingMode = ParameterBindingMode.OraclePositional;
            direct.ParameterBindingMode = ParameterBindingMode.OraclePositional;
            Assert.Equal(ParameterBindingMode.OraclePositional, source.ParameterBindingMode);
            using var factoryBatch = factory.CreateBatch();
            foreach (var dataSource in new[] { source, direct })
            {
                using var connection = dataSource.CreateConnection();
                using var command = dataSource.CreateCommand("SELECT :x");
                using var batch = dataSource.CreateBatch();
                var context = connection.GetPrivateFieldValue<TracingContext>("_context")!;
                Assert.Equal(ParameterBindingMode.OraclePositional, context.ParameterBindingMode);
                Assert.Same(context, command.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(context, batch.GetPrivateFieldValue<TracingContext>("_context"));
                using var child = connection.CreateCommand();
                using var childBatch = connection.CreateBatch();
                Assert.Same(context, child.GetPrivateFieldValue<TracingContext>("_context"));
                Assert.Same(context, childBatch.GetPrivateFieldValue<TracingContext>("_context"));
            }
            Assert.Equal(ParameterBindingMode.OraclePositional, factoryBatch.GetPrivateFieldValue<TracingContext>("_context")!.ParameterBindingMode);
        }
#endif
    }
}
