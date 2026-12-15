using System.Data;
using System.Globalization;
using System.Reflection;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public class CommandExecutionInfoTest
    {
        private static readonly DataAccessTraceHandler s_traceHandler = new EmptyTraceHandler();
        private sealed class EmptyTraceHandler : DataAccessTraceHandler { }

        private static CommandExecutionInfo CreateCommandExecutionInfo(string commandText, CommandType commandType, TestParameterCollection parameters,
            string executionMethodName, DataAccessTraceHandler traceHandler, bool isParameterValidationEnabled, ParameterBindingMode bindingMode = ParameterBindingMode.Named,
            bool isCommandTextValidationEnabled = false, string[]? validationSuppressedCommandTextHashes = null,
            string[]? validationSuppressedCallerMethods = null, InvalidParameterReason[]? validationSuppressedInvalidParameterReasons = null,
            ProblematicCommandTextReason[]? validationSuppressedProblematicCommandTextReasons = null, MethodBase? callerMethod = null)
        {
            var suppression = new ValidationSuppression(
                ValidationSuppression.CreateCommandTextHashes(validationSuppressedCommandTextHashes ?? [], "hashes"),
                ValidationSuppression.CreateCallerMethods(validationSuppressedCallerMethods ?? [], "methods"),
                ValidationSuppression.CreateInvalidParameterReasons(validationSuppressedInvalidParameterReasons ?? [], "invalidParameterReasons"),
                ValidationSuppression.CreateProblematicCommandTextReasons(validationSuppressedProblematicCommandTextReasons ?? [], "problematicCommandTextReasons"));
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
        public void ParameterValidationMatchesOutputNamesWithoutExpandingThem()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@long", Value = "unused", Direction = ParameterDirection.Output },
                new TestParameter { ParameterName = "@p", Value = "value", DbType = DbType.String, Direction = ParameterDirection.InputOutput },
            ];
            var info = CreateCommandExecutionInfo("SELECT @long, @p", CommandType.Text, parameters,
                nameof(ParameterValidationMatchesOutputNamesWithoutExpandingThem), new DefaultDataAccessTraceHandler(), true);
            info.Begin();
            Assert.Equal("SELECT @long, 'value'", info.GetParameterExpandedCommandText());

            var missing = CreateCommandExecutionInfo("SELECT @p", CommandType.Text, parameters,
                nameof(ParameterValidationMatchesOutputNamesWithoutExpandingThem), new DefaultDataAccessTraceHandler(), true);
            var ex = Assert.Throws<InvalidParameterException>(() => missing.Begin());
            Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
            var invalidParameter = Assert.Single(ex.InvalidParameters);
            Assert.Equal("@long", invalidParameter.ParameterName);
        }

        [Fact]
        public void InvalidParameterExceptionMessageContainsMissingParameterNames()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@a", Value = "secret-a", DbType = DbType.String },
                new TestParameter { ParameterName = "@b", Value = "secret-b", DbType = DbType.String },
            ];
            var info = CreateCommandExecutionInfo("SELECT 'command-text'", CommandType.Text, parameters,
                nameof(InvalidParameterExceptionMessageContainsMissingParameterNames), new DefaultDataAccessTraceHandler(), true);

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal($"Parameters are not referenced in the command text: @a, @b (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void InvalidParameterExceptionMessageContainsDuplicateParameterNamesOnce()
        {
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@a", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@a", Value = 2, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@b", Value = 3, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "@b", Value = 4, DbType = DbType.Int32 },
            ];
            var info = CreateCommandExecutionInfo("SELECT @a, @b", CommandType.Text, parameters,
                nameof(InvalidParameterExceptionMessageContainsDuplicateParameterNamesOnce), new DefaultDataAccessTraceHandler(), true);

            var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
            Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
            Assert.Equal(4, ex.InvalidParameters.Length);
            Assert.Equal($"Duplicate parameter names were detected: @a, @b (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void InvalidParameterExceptionThrowsWhenDetailsIsNull()
        {
            Assert.Throws<ArgumentNullException>("details", () => new InvalidParameterException(null!));
        }

        [Fact]
        public void CommandTextValidationNotifiesAlwaysTrueCondition()
        {
            var notifications = new List<ProblematicCommandTextDetails>();
            var handler = new TestTraceHandler { ProblematicCommandTextDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 = 1 AND B = 2", CommandType.Text, [],
                nameof(CommandTextValidationNotifiesAlwaysTrueCondition), handler, false, isCommandTextValidationEnabled: true);

            info.Begin();

            var notification = Assert.Single(notifications);
            Assert.Equal(ProblematicCommandTextReason.AlwaysTrueCondition, notification.Reason);
            Assert.Same(info, notification.ExecutionInfo);
        }

        [Fact]
        public void CommandTextValidationNotifiesSelfComparison()
        {
            var notifications = new List<ProblematicCommandTextDetails>();
            var handler = new TestTraceHandler { ProblematicCommandTextDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE A = A", CommandType.Text, [],
                nameof(CommandTextValidationNotifiesSelfComparison), handler, false, isCommandTextValidationEnabled: true);

            info.Begin();

            var notification = Assert.Single(notifications);
            Assert.Equal(ProblematicCommandTextReason.SelfComparison, notification.Reason);
            Assert.Same(info, notification.ExecutionInfo);
        }

        [Fact]
        public void CommandTextValidationUsesParameterBindingMode()
        {
            // OraclePositional では、同じ名前のプレースホルダーにも別々の値が割り当てられる。
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "p", Value = 1, DbType = DbType.Int32 },
                new TestParameter { ParameterName = "p", Value = 2, DbType = DbType.Int32 },
            ];
            var notifications = new List<ProblematicCommandTextDetails>();
            var handler = new TestTraceHandler { ProblematicCommandTextDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE :p = :p", CommandType.Text, parameters,
                nameof(CommandTextValidationUsesParameterBindingMode), handler, false, ParameterBindingMode.OraclePositional, isCommandTextValidationEnabled: true);

            info.Begin();

            Assert.Empty(notifications);
        }

        [Fact]
        public void CommandTextValidationDoesNotNotifyWhenDisabled()
        {
            var notifications = new List<ProblematicCommandTextDetails>();
            var handler = new TestTraceHandler { ProblematicCommandTextDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 = 1", CommandType.Text, [],
                nameof(CommandTextValidationDoesNotNotifyWhenDisabled), handler, true);

            info.Begin();

            Assert.Empty(notifications);
        }

        [Fact]
        public void CommandTextValidationDoesNotCheckStoredProcedure()
        {
            var notifications = new List<ProblematicCommandTextDetails>();
            var handler = new TestTraceHandler { ProblematicCommandTextDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("WHERE 1 = 1", CommandType.StoredProcedure, [],
                nameof(CommandTextValidationDoesNotCheckStoredProcedure), handler, false, isCommandTextValidationEnabled: true);

            info.Begin();

            Assert.Empty(notifications);
        }

        [Fact]
        public void CommandTextValidationUsesCommandTextBeforeParameterExpansion()
        {
            // 展開後は WHERE 1 = 1 になるが、パラメーターの値によって結果が変わる条件のため検出しない。
            TestParameterCollection parameters = [new TestParameter { ParameterName = "@flag", Value = 1, DbType = DbType.Int32 }];
            var notifications = new List<ProblematicCommandTextDetails>();
            var handler = new TestTraceHandler { ProblematicCommandTextDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE @flag = 1", CommandType.Text, parameters,
                nameof(CommandTextValidationUsesCommandTextBeforeParameterExpansion), handler, false, isCommandTextValidationEnabled: true);

            info.Begin();

            Assert.Equal("SELECT A FROM T WHERE 1 = 1", info.GetParameterExpandedCommandText());
            Assert.Empty(notifications);
        }

        [Fact]
        public void CommandTextValidationRunsAfterParameterValidation()
        {
            var notifications = new List<string>();
            var handler = new TestTraceHandler
            {
                InvalidParameterDetected = details => notifications.Add(details.Reason.ToString()),
                ProblematicCommandTextDetected = details => notifications.Add(details.Reason.ToString()),
            };
            TestParameterCollection parameters = [new TestParameter { ParameterName = "@missing", Value = 1, DbType = DbType.Int32 }];
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 = 1", CommandType.Text, parameters,
                nameof(CommandTextValidationRunsAfterParameterValidation), handler, true, isCommandTextValidationEnabled: true);

            info.Begin();

            Assert.Equal(new[] { nameof(InvalidParameterReason.MissingInCommandText), nameof(ProblematicCommandTextReason.AlwaysTrueCondition) }, notifications);
        }

        [Fact]
        public void DefaultHandlerThrowsProblematicCommandTextException()
        {
            var info = CreateCommandExecutionInfo("SELECT 'command-text' FROM T WHERE 1 = 1", CommandType.Text, [],
                nameof(DefaultHandlerThrowsProblematicCommandTextException), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.AlwaysTrueCondition, ex.Reason);
            Assert.Same(info, ex.ExecutionInfo);
            Assert.Equal($"A condition is always true. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void ProblematicCommandTextExceptionMessageForSelfComparison()
        {
            var info = CreateCommandExecutionInfo("SELECT 'command-text' FROM T WHERE A = A", CommandType.Text, [],
                nameof(ProblematicCommandTextExceptionMessageForSelfComparison), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.SelfComparison, ex.Reason);
            Assert.Equal($"A condition compares the same column or parameter. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void ProblematicCommandTextExceptionMessageForNullComparison()
        {
            var info = CreateCommandExecutionInfo("SELECT 'command-text' FROM T WHERE A = NULL", CommandType.Text, [],
                nameof(ProblematicCommandTextExceptionMessageForNullComparison), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.NullComparison, ex.Reason);
            Assert.Equal($"A condition compares a value with NULL using a comparison operator, IN / NOT IN, or CASE ... WHEN NULL. Use IS NULL or IS NOT NULL instead. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void ProblematicCommandTextExceptionMessageForMissingWhereClause()
        {
            var info = CreateCommandExecutionInfo("DELETE FROM T", CommandType.Text, [],
                nameof(ProblematicCommandTextExceptionMessageForMissingWhereClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.MissingWhereClause, ex.Reason);
            Assert.Equal($"An UPDATE or DELETE statement has no WHERE clause. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void ProblematicCommandTextExceptionMessageForMixedAndOr()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE A = 1 AND B = 2 OR C = 3", CommandType.Text, [],
                nameof(ProblematicCommandTextExceptionMessageForMixedAndOr), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.MixedAndOr, ex.Reason);
            Assert.Equal($"A condition mixes AND and OR without parentheses. Add parentheses to make the order of evaluation clear. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void ProblematicCommandTextExceptionMessageForAndInSetClause()
        {
            var info = CreateCommandExecutionInfo("UPDATE T SET A = 1 AND B = 2 WHERE Id = @id", CommandType.Text, [],
                nameof(ProblematicCommandTextExceptionMessageForAndInSetClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.AndInSetClause, ex.Reason);
            Assert.Equal($"A SET clause of an UPDATE statement contains AND outside parentheses. Use a comma to separate assignments, or wrap a boolean expression in parentheses. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void ProblematicCommandTextExceptionMessageForDuplicateColumnInSetClause()
        {
            var info = CreateCommandExecutionInfo("UPDATE T SET A = 1, A = 2 WHERE Id = @id", CommandType.Text, [],
                nameof(ProblematicCommandTextExceptionMessageForDuplicateColumnInSetClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.DuplicateColumnInSetClause, ex.Reason);
            Assert.Equal($"A SET clause of an UPDATE statement assigns the same column more than once. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void ProblematicCommandTextExceptionMessageForStringLiteralInOrderOrGroupBy()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T ORDER BY 'CreatedAt'", CommandType.Text, [],
                nameof(ProblematicCommandTextExceptionMessageForStringLiteralInOrderOrGroupBy), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.StringLiteralInOrderOrGroupBy, ex.Reason);
            Assert.Equal($"An ORDER BY or GROUP BY clause contains a standalone string literal. Use a column name instead of a single-quoted string. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void ProblematicCommandTextExceptionMessageForDuplicateCondition()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE A = @a AND A = @a", CommandType.Text, [],
                nameof(ProblematicCommandTextExceptionMessageForDuplicateCondition), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.DuplicateCondition, ex.Reason);
            Assert.Equal($"A condition is repeated, such as A = 1 AND A = 1. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void ProblematicCommandTextExceptionMessageForContradictoryCondition()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE Status = 1 AND Status = 2", CommandType.Text, [],
                nameof(ProblematicCommandTextExceptionMessageForContradictoryCondition), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<ProblematicCommandTextException>(() => info.Begin());
            Assert.Equal(ProblematicCommandTextReason.ContradictoryCondition, ex.Reason);
            Assert.Equal($"Conditions joined by AND contradict each other, such as A = 1 AND A = 2, and are never true. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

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

        [Fact]
        public void ProblematicCommandTextExceptionThrowsWhenDetailsIsNull()
        {
            Assert.Throws<ArgumentNullException>("details", () => new ProblematicCommandTextException(null!));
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

        [Fact]
        public void EmptyParameterNameIsReportedDuringValidation()
        {
            foreach (bool expandFirst in new[] { false, true })
            {
                foreach (string? name in new string?[] { null, "" })
                {
                    TestParameterCollection parameters =
                    [
                        new TestParameter { ParameterName = name, Value = 1 },
                        new TestParameter { ParameterName = "@P", Value = 42, DbType = DbType.Int32 },
                    ];
                    var info = CreateCommandExecutionInfo("SELECT ?, @P", CommandType.Text, parameters,
                        nameof(EmptyParameterNameIsReportedDuringValidation), new DefaultDataAccessTraceHandler(), true);

                    if (expandFirst)
                        Assert.Equal("SELECT ?, 42", info.GetParameterExpandedCommandText());

                    var ex = Assert.Throws<InvalidParameterException>(() => info.Begin());
                    Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
                    Assert.Same(info, ex.ExecutionInfo);
                    var invalidParameter = Assert.Single(ex.InvalidParameters);
                    Assert.Equal(name, invalidParameter.ParameterName);
                    // 名前のないパラメーターは、メッセージでは (unnamed) と表示する。
                    Assert.Equal($"Parameters are not referenced in the command text: (unnamed) (CommandText hash: {info.CommandTextHash})", ex.Message);
                    Assert.Equal("SELECT ?, 42", info.GetParameterExpandedCommandText());
                }
            }
        }

        [Fact]
        public void EmptyParameterNameNotifiesCustomValidationHandler()
        {
            TestParameterCollection parameters = [new TestParameter { ParameterName = "", Value = 1 }];
            var notifications = new List<InvalidParameterDetails>();
            var handler = new TestTraceHandler { InvalidParameterDetected = details => notifications.Add(details) };
            var info = CreateCommandExecutionInfo("", CommandType.Text, parameters,
                nameof(EmptyParameterNameNotifiesCustomValidationHandler), handler, true);

            info.Begin();

            Assert.Equal("", info.GetParameterExpandedCommandText());
            var notification = Assert.Single(notifications);
            Assert.Equal(InvalidParameterReason.MissingInCommandText, notification.Reason);
            Assert.Same(info, notification.ExecutionInfo);
            var invalidParameter = Assert.Single(notification.InvalidParameters);
            Assert.Equal("", invalidParameter.ParameterName);
        }

        [Fact]
        public void ParameterValidationMissingInCommandText()
        {
            var defaultTraceHandler = new DefaultDataAccessTraceHandler();
            const string sql = "SELECT @P, @PPP, @P, @PPP";
            TestParameterCollection validParams =
            [
                new TestParameter { ParameterName = "@P", Value = "VALUE1" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3" },
            ];
            CreateCommandExecutionInfo(sql, CommandType.Text, validParams, nameof(ParameterValidationMissingInCommandText), defaultTraceHandler, true)
                .Begin();

            TestParameterCollection invalidParams =
            [
                new TestParameter { ParameterName = "@P", Value = "VALUE1" },
                new TestParameter { ParameterName = "@PP", Value = "VALUE2" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3" },
                new TestParameter { ParameterName = "@PPPP", Value = "VALUE4" },
            ];
            {
                int invalidCount = 0;
                CommandExecutionInfo? invalidInfo = null;
                var traceHandler = new TestTraceHandler
                {
                    InvalidParameterDetected = (info) =>
                    {
                        Assert.Equal(InvalidParameterReason.MissingInCommandText, info.Reason);
                        Assert.Equal(invalidInfo, info.ExecutionInfo);
                        Assert.Equal(sql, info.ExecutionInfo.CommandText);
                        Assert.Equal(2, info.InvalidParameters.Length);
                        Assert.Single(info.InvalidParameters, p => p.ParameterName == "@PP");
                        Assert.Single(info.InvalidParameters, p => p.ParameterName == "@PPPP");
                        invalidCount++;
                    },
                };
                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.Text, invalidParams, nameof(ParameterValidationMissingInCommandText), traceHandler, true);
                Assert.Equal(0, invalidCount);
                invalidInfo.Begin();
                Assert.Equal(1, invalidCount);

                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.Text, invalidParams, nameof(ParameterValidationMissingInCommandText), defaultTraceHandler, true);
                var ex = Assert.Throws<InvalidParameterException>(() => invalidInfo.Begin());
                Assert.Equal(InvalidParameterReason.MissingInCommandText, ex.Reason);
                Assert.Equal(invalidInfo, ex.ExecutionInfo);
                Assert.Equal(sql, ex.ExecutionInfo.CommandText);
                Assert.Equal(2, ex.InvalidParameters.Length);
                Assert.Single(ex.InvalidParameters, p => p.ParameterName == "@PP");
                Assert.Single(ex.InvalidParameters, p => p.ParameterName == "@PPPP");
                Assert.Equal(1, invalidCount);
            }

            const string storedProc = "TestProc";
            CreateCommandExecutionInfo(storedProc, CommandType.StoredProcedure, invalidParams, nameof(ParameterValidationMissingInCommandText), defaultTraceHandler, true)
                .Begin();
        }

        [Fact]
        public void ParameterValidationDuplicateParameterName()
        {
            var defaultTraceHandler = new DefaultDataAccessTraceHandler();
            string sql = "SELECT @P, @PP, @PPP";
            TestParameterCollection validParams =
            [
                new TestParameter { ParameterName = "@P", Value = "VALUE1" },
                new TestParameter { ParameterName = "@PP", Value = "VALUE2" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3" },
            ];
            CreateCommandExecutionInfo(sql, CommandType.Text, validParams, nameof(ParameterValidationDuplicateParameterName), defaultTraceHandler, true)
                .Begin();

            TestParameterCollection invalidParams =
            [
                new TestParameter { ParameterName = "@P", Value = "VALUE1" },
                new TestParameter { ParameterName = "@PP", Value = "VALUE2" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE3" },
                new TestParameter { ParameterName = "@P", Value = "VALUE4" },
                new TestParameter { ParameterName = "@PPP", Value = "VALUE5" },
                new TestParameter { ParameterName = "@P", Value = "VALUE6" },
            ];

            int invalidCount = 0;
            CommandExecutionInfo? invalidInfo = null;
            var traceHandler = new TestTraceHandler
            {
                InvalidParameterDetected = (info) =>
                {
                    Assert.Equal(InvalidParameterReason.DuplicateParameterName, info.Reason);
                    Assert.Equal(invalidInfo, info.ExecutionInfo);
                    Assert.Equal(sql, info.ExecutionInfo.CommandText);
                    Assert.Equal(5, info.InvalidParameters.Length);
                    Assert.Equal(3, info.InvalidParameters.Count(p => p.ParameterName == "@P"));
                    Assert.Equal(2, info.InvalidParameters.Count(p => p.ParameterName == "@PPP"));
                    invalidCount++;
                },
            };
            {
                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.Text, invalidParams, nameof(ParameterValidationDuplicateParameterName), traceHandler, true);
                Assert.Equal(0, invalidCount);
                invalidInfo.Begin();
                Assert.Equal(1, invalidCount);

                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.Text, invalidParams, nameof(ParameterValidationDuplicateParameterName), defaultTraceHandler, true);
                var ex = Assert.Throws<InvalidParameterException>(() => invalidInfo.Begin());
                Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
                Assert.Equal(invalidInfo, ex.ExecutionInfo);
                Assert.Equal(sql, ex.ExecutionInfo.CommandText);
                Assert.Equal(5, ex.InvalidParameters.Length);
                Assert.Equal(3, ex.InvalidParameters.Count(p => p.ParameterName == "@P"));
                Assert.Equal(2, ex.InvalidParameters.Count(p => p.ParameterName == "@PPP"));
                Assert.Equal(1, invalidCount);
            }
            {
                sql = "TestProc";
                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.StoredProcedure, invalidParams, nameof(ParameterValidationDuplicateParameterName), traceHandler, true);
                Assert.Equal(1, invalidCount);
                invalidInfo.Begin();
                Assert.Equal(2, invalidCount);

                invalidInfo = CreateCommandExecutionInfo(sql, CommandType.StoredProcedure, invalidParams, nameof(ParameterValidationDuplicateParameterName), defaultTraceHandler, true);
                var ex = Assert.Throws<InvalidParameterException>(() => invalidInfo.Begin());
                Assert.Equal(InvalidParameterReason.DuplicateParameterName, ex.Reason);
                Assert.Equal(invalidInfo, ex.ExecutionInfo);
                Assert.Equal(sql, ex.ExecutionInfo.CommandText);
                Assert.Equal(5, ex.InvalidParameters.Length);
                Assert.Equal(3, ex.InvalidParameters.Count(p => p.ParameterName == "@P"));
                Assert.Equal(2, ex.InvalidParameters.Count(p => p.ParameterName == "@PPP"));
                Assert.Equal(2, invalidCount);
            }
        }

        [Theory]
        [InlineData(DbType.AnsiString, true)]
        [InlineData(DbType.Binary, false)]
        [InlineData(DbType.Byte, false)]
        [InlineData(DbType.Boolean, false)]
        [InlineData(DbType.Currency, false)]
        [InlineData(DbType.Date, true)]
        [InlineData(DbType.DateTime, true)]
        [InlineData(DbType.Decimal, false)]
        [InlineData(DbType.Double, false)]
        [InlineData(DbType.Guid, true)]
        [InlineData(DbType.Int16, false)]
        [InlineData(DbType.Int32, false)]
        [InlineData(DbType.Int64, false)]
        [InlineData(DbType.Object, false)]
        [InlineData(DbType.SByte, false)]
        [InlineData(DbType.Single, false)]
        [InlineData(DbType.String, true)]
        [InlineData(DbType.Time, true)]
        [InlineData(DbType.UInt16, false)]
        [InlineData(DbType.UInt32, false)]
        [InlineData(DbType.UInt64, false)]
        [InlineData(DbType.VarNumeric, false)]
        [InlineData(DbType.AnsiStringFixedLength, true)]
        [InlineData(DbType.StringFixedLength, true)]
        [InlineData(DbType.Xml, false)]
        [InlineData(DbType.DateTime2, true)]
        [InlineData(DbType.DateTimeOffset, true)]
        public void DbTypeTest(DbType dbType, bool quote)
        {
            const string sql = "SELECT @P ";
            TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = "value", DbType = dbType }];
            var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(DbTypeTest), s_traceHandler, false);
            string expected = $"SELECT {(quote ? "'value'" : "value")} ";
            Assert.Equal(expected, info.GetParameterExpandedCommandText());
        }

        [Theory]
        [InlineData(ParameterDirection.Input, true)]
        [InlineData(ParameterDirection.InputOutput, true)]
        [InlineData(ParameterDirection.Output, false)]
        [InlineData(ParameterDirection.ReturnValue, false)]
        public void ParameterDirectionTest(ParameterDirection direction, bool expand)
        {
            const string sql = "SELECT @P ";
            TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = "value", Direction = direction }];
            var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(ParameterDirectionTest), s_traceHandler, false);
            string expected = expand ? "SELECT 'value' " : sql;
            Assert.Equal(expected, info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void ParameterValueTest()
        {
            static void Test(string expected, object? value, DbType dbType = DbType.AnsiString)
            {
                const string sql = "SELECT @P ";
                TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = value, DbType = dbType }];
                var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(ParameterValueTest), s_traceHandler, false);
                Assert.Equal(expected, info.GetParameterExpandedCommandText());
            }
            Test("SELECT NULL ", null);
            Test("SELECT NULL ", DBNull.Value);
            Test("SELECT '1234' ", 1234);
            Test("SELECT 1234 ", 1234, DbType.Int32);
            Test("SELECT 'Saturday' ", DayOfWeek.Saturday);
            Test("SELECT 6/*Saturday*/ ", DayOfWeek.Saturday, DbType.Int32);
            Test("SELECT 6/*Saturday*/ ", DayOfWeek.Saturday, DbType.Decimal);
        }

        private enum LongEnum : long { Max = long.MaxValue, Min = long.MinValue }
        private enum UIntEnum : uint { Max = uint.MaxValue }
        private enum ULongEnum : ulong { Max = ulong.MaxValue }
        private enum SByteEnum : sbyte { Minus = -1 }

        [Fact]
        public void EnumParameterValueOutOfInt32RangeTest()
        {
            static void Test(string expected, object value)
            {
                const string sql = "SELECT @P ";
                TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = value, DbType = DbType.Int64 }];
                var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(EnumParameterValueOutOfInt32RangeTest), s_traceHandler, false);
                Assert.Equal(expected, info.GetParameterExpandedCommandText());
            }
            Test("SELECT 9223372036854775807/*Max*/ ", LongEnum.Max);
            Test("SELECT -9223372036854775808/*Min*/ ", LongEnum.Min);
            Test("SELECT 4294967295/*Max*/ ", UIntEnum.Max);
            Test("SELECT 18446744073709551615/*Max*/ ", ULongEnum.Max);
            Test("SELECT -1/*Minus*/ ", SByteEnum.Minus);
        }

        private static void RunWithCulture(string cultureName, Action action)
        {
            var thread = Thread.CurrentThread;
            var original = thread.CurrentCulture;
            thread.CurrentCulture = new CultureInfo(cultureName);
            try
            {
                action();
            }
            finally
            {
                thread.CurrentCulture = original;
            }
        }

        [Fact]
        public void ParameterValueIsCultureInvariantTest()
        {
            static void Test(string expected, object value, DbType dbType)
            {
                const string sql = "SELECT @P ";
                TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = value, DbType = dbType }];
                var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(ParameterValueIsCultureInvariantTest), s_traceHandler, false);
                Assert.Equal(expected, info.GetParameterExpandedCommandText());
            }

            foreach (var cultureName in new[] { "de-DE", "ja-JP", "en-US" })
            {
                RunWithCulture(cultureName, () =>
                {
                    Test("SELECT 1.5 ", 1.5m, DbType.Decimal);
                    Test("SELECT -1.5 ", -1.5d, DbType.Double);
                    Test("SELECT 1234567 ", 1234567, DbType.Int32);
                    Test("SELECT '2026-12-04 10:20:30' ", new DateTime(2026, 12, 4, 10, 20, 30), DbType.DateTime);
                    Test("SELECT '2026-12-04 10:20:30.123' ", new DateTime(2026, 12, 4, 10, 20, 30, 123), DbType.DateTime2);
                    Test("SELECT '2026-12-04' ", new DateTime(2026, 12, 4), DbType.Date);
                    Test("SELECT '10:20:30' ", new DateTime(2026, 12, 4, 10, 20, 30), DbType.Time);
                    Test("SELECT '2026-12-04 10:20:30 +09:00' ", new DateTimeOffset(2026, 12, 4, 10, 20, 30, TimeSpan.FromHours(9)), DbType.DateTimeOffset);
                    Test("SELECT '01:02:03' ", new TimeSpan(1, 2, 3), DbType.Time);
#if LIBRARY_NET
                    Test("SELECT '2026-12-04' ", new DateOnly(2026, 12, 4), DbType.Date);
                    Test("SELECT '10:20:30.5' ", new TimeOnly(10, 20, 30, 500), DbType.Time);
#endif
                });
            }
        }

        [Fact]
        public void QuotedParameterValueIsEscapedTest()
        {
            const string sql = "SELECT @P ";
            TestParameterCollection parameters = [new TestParameter { ParameterName = "@P", Value = "O'Reilly", DbType = DbType.String }];
            var info = CreateCommandExecutionInfo(sql, CommandType.Text, parameters, nameof(QuotedParameterValueIsEscapedTest), s_traceHandler, false);
            Assert.Equal("SELECT 'O''Reilly' ", info.GetParameterExpandedCommandText());
        }

        [Fact]
        public void BinaryParameterValueTest()
        {
            var exact = new byte[32];
            for (int i = 0; i < exact.Length; i++)
                exact[i] = (byte)i;
            var tooLong = new byte[33];
            Array.Copy(exact, tooLong, exact.Length);
            tooLong[32] = 0xFF;
            const string exactHex = "0x000102030405060708090A0B0C0D0E0F101112131415161718191A1B1C1D1E1F";

            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Empty", Value = new byte[0], DbType = DbType.Binary },
                new TestParameter { ParameterName = "@Short", Value = new byte[] { 0x01, 0xAB, 0xFF }, DbType = DbType.Binary },
                new TestParameter { ParameterName = "@Exact", Value = exact, DbType = DbType.Binary },
                new TestParameter { ParameterName = "@TooLong", Value = tooLong, DbType = DbType.Binary },
                // DbType が文字列でも引用符で囲まない。
#pragma warning disable IDE0230
                new TestParameter { ParameterName = "@AsString", Value = new byte[] { 0x0A }, DbType = DbType.String },
#pragma warning restore IDE0230
            ];
            var info = CreateCommandExecutionInfo("SELECT @Empty, @Short, @Exact, @TooLong, @AsString", CommandType.Text, parameters, nameof(BinaryParameterValueTest), s_traceHandler, false);
            Assert.Equal($"SELECT 0x, 0x01ABFF, {exactHex}, {exactHex}.../*33 bytes*/, 0x0A", info.GetParameterExpandedCommandText());

            var storedProcInfo = CreateCommandExecutionInfo("TestProc", CommandType.StoredProcedure, parameters, nameof(BinaryParameterValueTest), s_traceHandler, false);
            var nl = Environment.NewLine;
            Assert.Equal("TestProc"
                + nl + "@Empty (Binary): 0x"
                + nl + "@Short (Binary): 0x01ABFF"
                + nl + $"@Exact (Binary): {exactHex}"
                + nl + $"@TooLong (Binary): {exactHex}.../*33 bytes*/"
                + nl + "@AsString (String): 0x0A"
                , storedProcInfo.GetParameterExpandedCommandText());
        }

        // 配列は PostgreSQL の配列の書き方にし、要素は要素の型から引用符で囲むかを決める。byte[] は配列ではなくバイナリとして扱う。
        // 日時や Guid の配列は、text[] にならないよう配列全体を型変換する。入れ子の配列は外側だけを型変換する。
        // 空やすべての要素が null の配列は文字列の形にし、宣言された要素の型で型変換する (要素の型が object の場合は型変換しない)。
        // UTC の日時には +00 を付ける。
        [Fact]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0300")]
        public void ArrayParameterValueTest()
        {
            var guid = new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Ints", Value = new[] { 1, 3 }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Texts", Value = new List<string?> { "a", "it's", null }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Dates", Value = new DateTime?[] { null, new DateTime(2024, 1, 2, 3, 4, 5) }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@UtcDates", Value = new[] { new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc) }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Offsets", Value = new[] { new DateTimeOffset(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(9)) }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Guids", Value = new[] { guid }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Spans", Value = new[] { new TimeSpan(1, 2, 3), new TimeSpan(1, 2, 3, 4, 500), -new TimeSpan(1, 2, 3, 4) }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Nested", Value = new[] { new[] { 1, 2 }, new[] { 3 } }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@NestedGuids", Value = new[] { new[] { guid } }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@Empty", Value = new int[0], DbType = DbType.Object },
                new TestParameter { ParameterName = "@Nulls", Value = new Guid?[] { null, null }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@NestedNulls", Value = new[] { new int?[] { null }, new int?[] { null } }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@EmptyTexts", Value = new List<string>(), DbType = DbType.Object },
                new TestParameter { ParameterName = "@NullDates", Value = new DateTime?[] { null }, DbType = DbType.Object },
                new TestParameter { ParameterName = "@EmptyObjects", Value = new object[0], DbType = DbType.Object },
                new TestParameter { ParameterName = "@Bytes", Value = new byte[] { 0x01 }, DbType = DbType.Binary },
            ];
            var info = CreateCommandExecutionInfo("SELECT @Ints, @Texts, @Dates, @UtcDates, @Offsets, @Guids, @Spans, @Nested, @NestedGuids, @Empty, @NestedNulls, @Nulls, @EmptyTexts, @NullDates, @EmptyObjects, @Bytes", CommandType.Text, parameters, nameof(ArrayParameterValueTest), s_traceHandler, false);
            Assert.Equal("SELECT ARRAY[1, 3], ARRAY['a', 'it''s', NULL], ARRAY[NULL, '2024-01-02 03:04:05']::timestamp[], "
                + "ARRAY['2024-01-02 03:04:05+00']::timestamptz[], ARRAY['2024-01-02 03:04:05 +09:00']::timestamptz[], "
                + "ARRAY['3f2504e0-4f89-11d3-9a0c-0305e82c3301']::uuid[], ARRAY['01:02:03', '1 02:03:04.5', '-1 -02:03:04']::interval[], "
                + "ARRAY[ARRAY[1, 2], ARRAY[3]], ARRAY[ARRAY['3f2504e0-4f89-11d3-9a0c-0305e82c3301']]::uuid[], "
                + "'{}'::integer[], '{{NULL}, {NULL}}'::integer[], '{NULL, NULL}'::uuid[], '{}'::text[], '{NULL}'::timestamp[], '{}', 0x01", info.GetParameterExpandedCommandText());
            var nl = Environment.NewLine;

            // 整形しても、配列の要素の区切りでは改行しない。
            var selectInfo = CreateCommandExecutionInfo("SELECT @Ints AS a, b FROM T", CommandType.Text, parameters, nameof(ArrayParameterValueTest), s_traceHandler, false);
            Assert.Equal("SELECT ARRAY[1, 3] AS a" + nl + "     , b" + nl + "  FROM T", selectInfo.GetFormattedExpandedCommandText());

            var storedProcInfo = CreateCommandExecutionInfo("TestProc", CommandType.StoredProcedure, parameters, nameof(ArrayParameterValueTest), s_traceHandler, false);
            Assert.Equal("TestProc"
                + nl + "@Ints (Object): ARRAY[1, 3]"
                + nl + "@Texts (Object): ARRAY[a, it's, NULL]"
                + nl + "@Dates (Object): ARRAY[NULL, 2024-01-02 03:04:05]"
                + nl + "@UtcDates (Object): ARRAY[2024-01-02 03:04:05+00]"
                + nl + "@Offsets (Object): ARRAY[2024-01-02 03:04:05 +09:00]"
                + nl + "@Guids (Object): ARRAY[3f2504e0-4f89-11d3-9a0c-0305e82c3301]"
                + nl + "@Spans (Object): ARRAY[01:02:03, 1 02:03:04.5, -1 -02:03:04]"
                + nl + "@Nested (Object): ARRAY[ARRAY[1, 2], ARRAY[3]]"
                + nl + "@NestedGuids (Object): ARRAY[ARRAY[3f2504e0-4f89-11d3-9a0c-0305e82c3301]]"
                + nl + "@Empty (Object): {}"
                + nl + "@Nulls (Object): {NULL, NULL}"
                + nl + "@NestedNulls (Object): {{NULL}, {NULL}}"
                + nl + "@EmptyTexts (Object): {}"
                + nl + "@NullDates (Object): {NULL}"
                + nl + "@EmptyObjects (Object): {}"
                + nl + "@Bytes (Binary): 0x01"
                , storedProcInfo.GetParameterExpandedCommandText());
        }

        [Fact]
        public void GuidParameterValueTest()
        {
            var guid = new Guid("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Guid", Value = guid, DbType = DbType.Guid },
                // DbType が Guid 以外でも値が Guid なら引用符で囲む。
                new TestParameter { ParameterName = "@Object", Value = guid, DbType = DbType.Object },
                // 値が文字列でも DbType が Guid なら引用符で囲む。
                new TestParameter { ParameterName = "@Text", Value = "3f2504e0-4f89-11d3-9a0c-0305e82c3301", DbType = DbType.Guid },
            ];
            var info = CreateCommandExecutionInfo("SELECT @Guid, @Object, @Text", CommandType.Text, parameters, nameof(GuidParameterValueTest), s_traceHandler, false);
            Assert.Equal("SELECT '3f2504e0-4f89-11d3-9a0c-0305e82c3301', '3f2504e0-4f89-11d3-9a0c-0305e82c3301', '3f2504e0-4f89-11d3-9a0c-0305e82c3301'", info.GetParameterExpandedCommandText());

            var storedProcInfo = CreateCommandExecutionInfo("TestProc", CommandType.StoredProcedure, parameters, nameof(GuidParameterValueTest), s_traceHandler, false);
            var nl = Environment.NewLine;
            Assert.Equal("TestProc"
                + nl + "@Guid (Guid): 3f2504e0-4f89-11d3-9a0c-0305e82c3301"
                + nl + "@Object (Object): 3f2504e0-4f89-11d3-9a0c-0305e82c3301"
                + nl + "@Text (Guid): 3f2504e0-4f89-11d3-9a0c-0305e82c3301"
                , storedProcInfo.GetParameterExpandedCommandText());
        }

        [Fact]
        public void StoredProcParameterValueIsCultureInvariantTest()
        {
            RunWithCulture("de-DE", () =>
            {
                TestParameterCollection parameters =
                [
                    new TestParameter { ParameterName = "@Amount", Value = 1.5m, DbType = DbType.Decimal },
                    new TestParameter { ParameterName = "@At", Value = new DateTime(2026, 12, 4, 10, 20, 30), DbType = DbType.DateTime },
                    new TestParameter { ParameterName = "@Name", Value = "O'Reilly", DbType = DbType.String },
                    new TestParameter { ParameterName = "@Empty", Value = "", DbType = DbType.String },
                    new TestParameter { ParameterName = "@Null", Value = DBNull.Value, DbType = DbType.String },
                    new TestParameter { ParameterName = "@Day", Value = DayOfWeek.Saturday, DbType = DbType.Int32 },
                    new TestParameter { ParameterName = "@DayName", Value = DayOfWeek.Saturday, DbType = DbType.String },
                ];
                var info = CreateCommandExecutionInfo("TestProc", CommandType.StoredProcedure, parameters, nameof(StoredProcParameterValueIsCultureInvariantTest), s_traceHandler, false);
                var nl = Environment.NewLine;
                Assert.Equal("TestProc"
                    + nl + "@Amount (Decimal): 1.5"
                    + nl + "@At (DateTime): 2026-12-04 10:20:30"
                    + nl + "@Name (String): O'Reilly"
                    + nl + "@Empty (String): "
                    + nl + "@Null (String): NULL"
                    + nl + "@Day (Int32): 6/*Saturday*/"
                    + nl + "@DayName (String): Saturday"
                    , info.GetParameterExpandedCommandText());
            });
        }

        [Fact]
        public void GetStoredProcCommandTextTest()
        {
            const string sql = "TestProc";
            TestParameterCollection parameters =
            [
                new TestParameter { ParameterName = "@Param1", Value = "VALUE1", DbType = DbType.AnsiString, Direction = ParameterDirection.Input },
                new TestParameter { ParameterName = "@Param2", Value = "VALUE2", DbType = DbType.Decimal, Direction = ParameterDirection.Output },
                new TestParameter { ParameterName = "@Param3", Value = "VALUE3", DbType = DbType.Object, Direction = ParameterDirection.InputOutput },
                new TestParameter { ParameterName = "@Param4", Value = "VALUE4", DbType = DbType.Boolean, Direction = ParameterDirection.ReturnValue },
            ];
            var info = CreateCommandExecutionInfo(sql, CommandType.StoredProcedure, parameters, nameof(GetStoredProcCommandTextTest), s_traceHandler, false);
            var extendedCommandText = info.GetParameterExpandedCommandText();
            var nl = Environment.NewLine;
            Assert.Equal("TestProc"
                + nl + "@Param1 (AnsiString): VALUE1"
                + nl + "@Param2 (Decimal Output): VALUE2"
                + nl + "@Param3 (Object InputOutput): VALUE3"
                + nl + "@Param4 (Boolean ReturnValue): VALUE4"
                , extendedCommandText);
        }
    }
}
