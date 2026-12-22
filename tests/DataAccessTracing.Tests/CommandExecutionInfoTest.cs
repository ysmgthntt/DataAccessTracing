using System.Data;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class CommandExecutionInfoTest
    {
        private static readonly DataAccessTraceHandler s_traceHandler = new EmptyTraceHandler();
        private sealed class EmptyTraceHandler : DataAccessTraceHandler { }

        private static CommandExecutionInfo CreateCommandExecutionInfo(string commandText, CommandType commandType, TestParameterCollection parameters,
            string executionMethodName, DataAccessTraceHandler traceHandler, bool isParameterValidationEnabled, ParameterBindingMode bindingMode = ParameterBindingMode.Named,
            bool isCommandTextValidationEnabled = false, string[]? validationSuppressedCommandTextHashes = null,
            string[]? validationSuppressedCallerMethods = null, InvalidParameterReason[]? validationSuppressedParameterReasons = null,
            CommandTextIssue[]? validationSuppressedCommandTextIssues = null, MethodBase? callerMethod = null)
        {
            var suppression = new ValidationSuppression(
                ValidationSuppression.CreateCommandTextHashes(validationSuppressedCommandTextHashes ?? [], "hashes"),
                ValidationSuppression.CreateCallerMethods(validationSuppressedCallerMethods ?? [], "methods"),
                ValidationSuppression.CreateParameterReasons(validationSuppressedParameterReasons ?? [], "invalidParameterReasons"),
                ValidationSuppression.CreateCommandTextIssues(validationSuppressedCommandTextIssues ?? [], "commandTextIssues"));
            var context = new TracingContext(traceHandler, bindingMode, isParameterValidationEnabled: isParameterValidationEnabled,
                isCommandTextValidationEnabled: isCommandTextValidationEnabled, validationSuppression: suppression);
            return new(new CommandInfo(context), null, null, commandText, commandType, parameters, executionMethodName, callerMethod, context, SystemStopwatch.Factory());
        }

        [Fact]
        public void GetParameterExpandedCommandText()
        {
            const string sql = "SELECT @P, @PPP, @PP, @日本, @日本語, @日本語コード, @C1, @C1, @C1000, @C10, @C100";
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@PP", Value = "VALUE1", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@P", Value = "VALUE2", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@日本語", Value = "VALUE4", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@日本語コード", Value = "VALUE5", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@日本", Value = "VALUE6", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@C1", Value = "VALUE7", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@C100", Value = "VALUE8", DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@C10", Value = "VALUE9", DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(GetParameterExpandedCommandText), s_traceHandler, false);
            var extendedCommandText = info.GetParameterExpandedCommandText();
            Assert.Equal("SELECT VALUE2, VALUE3, VALUE1, VALUE6, VALUE4, VALUE5, VALUE7, VALUE7, @C1000, VALUE9, VALUE8", extendedCommandText);
        }

        [Fact]
        public void GetFormattedExpandedCommandText()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@a", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@b", Value = "x FROM y, z", DbType = DbType.String },
            ];
            var info = CreateCommandExecutionInfo("SELECT A, B FROM T WHERE A = @a AND B = @b", CommandType.Text, parameters,
                nameof(GetFormattedExpandedCommandText), s_traceHandler, false);

            var nl = Environment.NewLine;
            Assert.Equal($"SELECT A{nl}     , B{nl}  FROM T{nl} WHERE A = 1{nl}   AND B = 'x FROM y, z'", info.GetFormattedExpandedCommandText());
            Assert.Equal("SELECT A, B FROM T WHERE A = 1 AND B = 'x FROM y, z'", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void GetFormattedExpandedCommandTextDoesNotFormatStoredProc()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@a", Value = 1, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT_FROM_WHERE", CommandType.StoredProcedure, parameters,
                nameof(GetFormattedExpandedCommandTextDoesNotFormatStoredProc), s_traceHandler, false);

            Assert.Equal(info.GetParameterExpandedCommandText(), info.GetFormattedExpandedCommandText());
        }

        [Fact]
        public void ParameterNameDoesNotMatchPartOfLongerName()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@id", Value = 5, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @idx, @id_2, @id$, @id#, @id, @id)", CommandType.Text, parameters,
                nameof(ParameterNameDoesNotMatchPartOfLongerName), s_traceHandler, false);
            Assert.Equal("SELECT @idx, @id_2, @id$, @id#, 5, 5)", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void ParameterNameDoesNotMatchEndOfLongerName()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@rowcount", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@id", Value = 5, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @@ROWCOUNT, @rowcount, @id", CommandType.Text, parameters,
                nameof(ParameterNameDoesNotMatchEndOfLongerName), s_traceHandler, false);
            Assert.Equal("SELECT @@ROWCOUNT, 1, 5", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void PrefixedParameterNameMatchesAfterKeywordWithoutSpace()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@id", Value = 5, DbType = DbType.Int32 },
                new TestParameter { ParameterName = ":name", Value = "a", DbType = DbType.String },
            ];
            var info = CreateCommandExecutionInfo("SELECT@id, X FROM T WHERE Y IN(SELECT:name)", CommandType.Text, parameters,
                nameof(PrefixedParameterNameMatchesAfterKeywordWithoutSpace), new DefaultDataAccessTraceHandler(), true);

            info.Begin();
            Assert.Equal("SELECT5, X FROM T WHERE Y IN(SELECT'a')", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void ParameterNameWithoutPrefixDoesNotMatchEndOfWord()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "id", Value = 5, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT paid, valid FROM T WHERE Id = :id", CommandType.Text, parameters,
                nameof(ParameterNameWithoutPrefixDoesNotMatchEndOfWord), s_traceHandler, false);
            Assert.Equal("SELECT paid, valid FROM T WHERE Id = 5", info.GetParameterExpandedCommandText());
        }

        // 記号を付けずに登録した名前 (Dapper など) は、@ か : を付けたプレースホルダーに記号ごと一致する。
        [Fact]
        public void ParameterNameWithoutPrefixMatchesPlaceholderWithPrefix()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "id", Value = 5, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "name", Value = "a", DbType = DbType.String },
            ];
            var info = CreateCommandExecutionInfo("SELECT@id AS id, :name AS Name FROM T WHERE id = @ID", CommandType.Text, parameters,
                nameof(ParameterNameWithoutPrefixMatchesPlaceholderWithPrefix), new DefaultDataAccessTraceHandler(), true);

            info.Begin();
            Assert.Equal("SELECT5 AS id, 'a' AS Name FROM T WHERE id = 5", info.GetParameterExpandedCommandText());
        }

        // 記号が重なる場合 (@@ROWCOUNT や PostgreSQL のキャスト x::int) は、プレースホルダーとみなさない。
        [Fact]
        public void ParameterNameWithoutPrefixDoesNotMatchAfterDoubledPrefix()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "rowcount", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "int", Value = 2, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @@ROWCOUNT, x::int, @rowcount, :int", CommandType.Text, parameters,
                nameof(ParameterNameWithoutPrefixDoesNotMatchAfterDoubledPrefix), s_traceHandler, false);
            Assert.Equal("SELECT @@ROWCOUNT, x::int, 1, 2", info.GetParameterExpandedCommandText());
        }

        // 記号を付けない語はプレースホルダーではないため、検証で使われているとみなさない。
        [Fact]
        public void ParameterValidationDoesNotFindNameWithoutPrefixInPlainWord()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "id", Value = 5, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT id FROM T", CommandType.Text, parameters,
                nameof(ParameterValidationDoesNotFindNameWithoutPrefixInPlainWord), new DefaultDataAccessTraceHandler(), true);

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            var invalidParameter = Assert.Single(ex.InvalidParameters);
            Assert.Equal("id", invalidParameter.ParameterName);
            Assert.Equal("SELECT id FROM T", info.GetParameterExpandedCommandText());
        }

        // $ で始まる名前 (SQLite) は、記号で始まる名前として扱う。$ は識別子の文字でもあるため、識別子の途中 (total$id) には一致しない。
        [Fact]
        public void ParameterNameStartingWithDollarMatchesAsPrefixedName()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "$id", Value = 5, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT $id, $$id, total$id", CommandType.Text, parameters,
                nameof(ParameterNameStartingWithDollarMatchesAsPrefixedName), s_traceHandler, false);
            Assert.Equal("SELECT 5, $$id, total$id", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void DollarParameterMatchesAfterUnmatchedColon()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "$id", Value = 5, DbType = DbType.Int32 },
                new TestParameter { ParameterName = ":p", Value = 10, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT :$id, :p", CommandType.Text, parameters,
                nameof(DollarParameterMatchesAfterUnmatchedColon), s_traceHandler, false);

            Assert.Equal("SELECT :5, 10", info.GetParameterExpandedCommandText());
        }

        // @ : $ 以外の記号 (MySQL の ? など) も、記号で始まる名前として扱う。空の名前が混ざっていても、ほかの名前は置き換える。
        [Fact]
        public void ParameterNamesWithOtherPrefixMatchAlongsideEmptyName()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "?id", Value = 5, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "", Value = 6, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "?idx", Value = 7, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "name", Value = 8, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT ?ID, ?idx, ?idy, @name, ?name", CommandType.Text, parameters,
                nameof(ParameterNamesWithOtherPrefixMatchAlongsideEmptyName), s_traceHandler, false);

            Assert.Equal("SELECT 5, 7, ?idy, 8, ?name", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void MissingParametersAreReportedByDescendingNameLength()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@a", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@long", Value = 2, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT 1", CommandType.Text, parameters,
                nameof(MissingParametersAreReportedByDescendingNameLength), new DefaultDataAccessTraceHandler(), true);

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            Assert.Equal(new[] { "@long", "@a" }, ex.InvalidParameters.Select(p => p.ParameterName).ToArray());
        }

        [Fact]
        public void ParameterValidationDoesNotFindNameInPartOfLongerName()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@id", Value = 5, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @idx", CommandType.Text, parameters,
                nameof(ParameterValidationDoesNotFindNameInPartOfLongerName), new DefaultDataAccessTraceHandler(), true);

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            var invalidParameter = Assert.Single(ex.InvalidParameters);
            Assert.Equal("@id", invalidParameter.ParameterName);
            Assert.Equal("SELECT @idx", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void NamedModeIgnoresParameterNameCase()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@id", Value = 5, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@Name", Value = "a", DbType = DbType.String },
            ];
            var info = CreateCommandExecutionInfo("SELECT @ID, @NAME, @name", CommandType.Text, parameters,
                nameof(NamedModeIgnoresParameterNameCase), new DefaultDataAccessTraceHandler(), true);

            info.Begin();
            Assert.Equal("SELECT 5, 'a', 'a'", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void NamedCaseSensitiveModeDistinguishesParameterNameCase()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@id", Value = 5, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @ID", CommandType.Text, parameters,
                nameof(NamedCaseSensitiveModeDistinguishesParameterNameCase), new DefaultDataAccessTraceHandler(), true, ParameterBindingMode.NamedCaseSensitive);

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            var invalidParameter = Assert.Single(ex.InvalidParameters);
            Assert.Equal("@id", invalidParameter.ParameterName);
            Assert.Equal("SELECT @ID", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void NamedModeDetectsDuplicateParameterNamesIgnoringCase()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@id", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@ID", Value = 2, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @id", CommandType.Text, parameters,
                nameof(NamedModeDetectsDuplicateParameterNamesIgnoringCase), new DefaultDataAccessTraceHandler(), true);

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
            Assert.Equal(2, ex.InvalidParameters.Length);
            Assert.Equal($"Duplicate parameter names were detected: @id (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void NamedCaseSensitiveModeDoesNotTreatDifferentCaseAsDuplicate()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@id", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@ID", Value = 2, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @id, @ID", CommandType.Text, parameters,
                nameof(NamedCaseSensitiveModeDoesNotTreatDifferentCaseAsDuplicate), new DefaultDataAccessTraceHandler(), true, ParameterBindingMode.NamedCaseSensitive);

            info.Begin();
            Assert.Equal("SELECT 1, 2", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void GetParametersReturnsCurrentValuesAfterExpansion()
        {
            var output = new TestParameter { ParameterName = "@out", Value = "before", DbType = DbType.String, Direction = ParameterDirection.Output };
            TestParameterCollection parameters = [output];
            var info = CreateCommandExecutionInfo("SELECT @out", CommandType.Text, parameters,
                nameof(GetParametersReturnsCurrentValuesAfterExpansion), s_traceHandler, false);

            info.GetParameterExpandedCommandText();
            output.Value = "after";
            Assert.Equal("after", Assert.Single(info.GetParameters()).Value);
        }

        [Fact]
        public void GetParametersResultDoesNotChangeAfterCall()
        {
            var parameter = new TestParameter { ParameterName = "@p", Value = "before", DbType = DbType.String };
            TestParameterCollection parameters = [parameter];
            var info = CreateCommandExecutionInfo("SELECT @p", CommandType.Text, parameters,
                nameof(GetParametersResultDoesNotChangeAfterCall), s_traceHandler, false);

            var result = info.GetParameters();
            parameter.Value = "after";
            Assert.Equal("before", Assert.Single(result).Value);
        }

        [Fact]
        public void GetParametersReturnsExpansionValuesAfterExecutionCompletes()
        {
            var parameter = new TestParameter { ParameterName = "@p", Value = 1, DbType = DbType.Int32 };
            TestParameterCollection parameters = [parameter];
            var info = CreateCommandExecutionInfo("SELECT @p", CommandType.Text, parameters,
                nameof(GetParametersReturnsExpansionValuesAfterExecutionCompletes), s_traceHandler, false);

            Assert.Equal("SELECT 1", info.GetParameterExpandedCommandText());
            parameter.Value = 2;
            info.Dispose();
            Assert.Equal(1, Assert.Single(info.GetParameters()).Value);
        }

        private sealed class ThrowingToStringValue
        {
            public override string ToString() => throw new InvalidOperationException();
        }

        [Fact]
        public void GetParametersReturnsExpansionValuesAfterExecutionCompletesWhenExpansionThrows()
        {
            var value = new ThrowingToStringValue();
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@p", Value = value, DbType = DbType.Object },
            ];
            var info = CreateCommandExecutionInfo("SELECT @p", CommandType.Text, parameters,
                nameof(GetParametersReturnsExpansionValuesAfterExecutionCompletesWhenExpansionThrows), s_traceHandler, false);

            Assert.Throws<InvalidOperationException>(() => info.GetParameterExpandedCommandText());
            info.Dispose();
            Assert.Same(value, Assert.Single(info.GetParameters()).Value);
            // 再展開でも保存した一覧を使うため、展開されていないコマンドテキストを返さずに同じ例外になる。
            Assert.Throws<InvalidOperationException>(() => info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void GetParametersReturnsEmptyAfterExecutionCompletesWithoutExpansion()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@p", Value = 1, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @p", CommandType.Text, parameters,
                nameof(GetParametersReturnsEmptyAfterExecutionCompletesWithoutExpansion), s_traceHandler, false);

            info.Dispose();
            Assert.Empty(info.GetParameters());
        }

        [Fact]
        public void ExpandedValuesAreNotReplaced()
        {
            foreach (bool validationEnabled in new[] { false, true })
            {
                TestParameterCollection parameters =
                [
                    new TestParameter { ParameterName = "@long", Value = "@p @long", DbType = DbType.String },
                    new TestParameter { ParameterName = "@p", Value = "@long", DbType = DbType.String },
                ];
                var info = CreateCommandExecutionInfo("SELECT @long, @p, @long", CommandType.Text, parameters,
                    nameof(ExpandedValuesAreNotReplaced), new DefaultDataAccessTraceHandler(), validationEnabled);

                Assert.Equal("SELECT '@p @long', '@long', '@p @long'", info.GetParameterExpandedCommandText());
                info.Begin();
            }
        }

        [Fact]
        public void ParameterValidationIgnoresExpandedValues()
        {
            foreach (bool expandBeforeValidation in new[] { false, true })
            {
                TestParameterCollection parameters =
                [
                    new TestParameter { ParameterName = "@long", Value = "@p", DbType = DbType.String },
                    new TestParameter { ParameterName = "@p", Value = "other", DbType = DbType.String },
                ];
                var info = CreateCommandExecutionInfo("SELECT @long", CommandType.Text, parameters,
                    nameof(ParameterValidationIgnoresExpandedValues), new DefaultDataAccessTraceHandler(), true);

                if (expandBeforeValidation)
                    Assert.Equal("SELECT '@p'", info.GetParameterExpandedCommandText());

                var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
                Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
                var invalidParameter = Assert.Single(ex.InvalidParameters);
                Assert.Equal("@p", invalidParameter.ParameterName);
                Assert.Equal("SELECT '@p'", info.GetParameterExpandedCommandText());
            }
        }

        [Fact]
        public void LongerOutputNameTakesPrecedenceOverShorterInputName()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@P", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@PPP", Direction = ParameterDirection.Output },
            ];
            var info = CreateCommandExecutionInfo("SELECT @PPP, @P", CommandType.Text, parameters,
                nameof(LongerOutputNameTakesPrecedenceOverShorterInputName), new DefaultDataAccessTraceHandler(), true);
            info.Begin();
            Assert.Equal("SELECT @PPP, 1", info.GetParameterExpandedCommandText());

            var missing = CreateCommandExecutionInfo("SELECT @PPP", CommandType.Text, parameters,
                nameof(LongerOutputNameTakesPrecedenceOverShorterInputName), new DefaultDataAccessTraceHandler(), true);
            var ex = Assert.Throws<InvalidParameterException>(() => missing.Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            var invalidParameter = Assert.Single(ex.InvalidParameters);
            Assert.Equal("@P", invalidParameter.ParameterName);
        }

        [Fact]
        public void EmptyParameterNameDoesNotPreventExpansion()
        {
            foreach (bool validationEnabled in new[] { false, true })
            {
                foreach (string? name in new string?[] { null, "" })
                {
                    TestParameterCollection parameters =
                    [
                        new TestParameter { ParameterName = name, Value = 1 },
                        new TestParameter { ParameterName = "@P", Value = 42, DbType = DbType.Int32 },
                    ];
                    var info = CreateCommandExecutionInfo("SELECT ?, @P", CommandType.Text, parameters,
                        nameof(EmptyParameterNameDoesNotPreventExpansion), s_traceHandler, validationEnabled);
                    Assert.Equal("SELECT ?, 42", info.GetParameterExpandedCommandText());
                    Assert.Equal("SELECT ?, 42", info.GetParameterExpandedCommandText());
                }
            }
        }
    }
}
