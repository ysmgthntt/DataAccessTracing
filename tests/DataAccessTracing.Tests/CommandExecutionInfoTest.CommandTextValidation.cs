using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class CommandExecutionInfoTest
    {
        [Fact]
        public void CommandTextValidationNotifiesAlwaysTrueCondition()
        {
            var notifications = new List<CommandTextIssueDetails>();
            var handler = new TestTraceHandler { CommandTextIssueDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 = 1 AND B = 2", CommandType.Text, [],
                nameof(CommandTextValidationNotifiesAlwaysTrueCondition), handler, false, isCommandTextValidationEnabled: true);

            info.Begin();

            var notification = Assert.Single(notifications);
            Assert.Equal(CommandTextIssue.AlwaysTrueCondition, notification.Reason);
            Assert.Same(info, notification.ExecutionInfo);
        }

        [Fact]
        public void CommandTextValidationNotifiesSelfComparison()
        {
            var notifications = new List<CommandTextIssueDetails>();
            var handler = new TestTraceHandler { CommandTextIssueDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE A = A", CommandType.Text, [],
                nameof(CommandTextValidationNotifiesSelfComparison), handler, false, isCommandTextValidationEnabled: true);

            info.Begin();

            var notification = Assert.Single(notifications);
            Assert.Equal(CommandTextIssue.SelfComparison, notification.Reason);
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
            var notifications = new List<CommandTextIssueDetails>();
            var handler = new TestTraceHandler { CommandTextIssueDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE :p = :p", CommandType.Text, parameters,
                nameof(CommandTextValidationUsesParameterBindingMode), handler, false, ParameterBindingMode.OraclePositional, isCommandTextValidationEnabled: true);

            info.Begin();

            Assert.Empty(notifications);
        }

        [Fact]
        public void CommandTextValidationDoesNotNotifyWhenDisabled()
        {
            var notifications = new List<CommandTextIssueDetails>();
            var handler = new TestTraceHandler { CommandTextIssueDetected = notifications.Add };
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 = 1", CommandType.Text, [],
                nameof(CommandTextValidationDoesNotNotifyWhenDisabled), handler, true);

            info.Begin();

            Assert.Empty(notifications);
        }

        [Fact]
        public void CommandTextValidationDoesNotCheckStoredProcedure()
        {
            var notifications = new List<CommandTextIssueDetails>();
            var handler = new TestTraceHandler { CommandTextIssueDetected = notifications.Add };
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
            var notifications = new List<CommandTextIssueDetails>();
            var handler = new TestTraceHandler { CommandTextIssueDetected = notifications.Add };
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
                CommandTextIssueDetected = details => notifications.Add(details.Reason.ToString()),
            };
            TestParameterCollection parameters = [new TestParameter { ParameterName = "@missing", Value = 1, DbType = DbType.Int32 }];
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 = 1", CommandType.Text, parameters,
                nameof(CommandTextValidationRunsAfterParameterValidation), handler, true, isCommandTextValidationEnabled: true);

            info.Begin();

            Assert.Equal(new[] { nameof(InvalidParameterReason.MissingInCommandText), nameof(CommandTextIssue.AlwaysTrueCondition) }, notifications);
        }

        [Fact]
        public void DefaultHandlerThrowsCommandTextIssueException()
        {
            var info = CreateCommandExecutionInfo("SELECT 'command-text' FROM T WHERE 1 = 1", CommandType.Text, [],
                nameof(DefaultHandlerThrowsCommandTextIssueException), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.AlwaysTrueCondition, ex.Reason);
            Assert.Same(info, ex.ExecutionInfo);
            Assert.Equal($"A condition is always true. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForSelfComparison()
        {
            var info = CreateCommandExecutionInfo("SELECT 'command-text' FROM T WHERE A = A", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForSelfComparison), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.SelfComparison, ex.Reason);
            Assert.Equal($"A condition compares the same column or parameter. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForNullComparison()
        {
            var info = CreateCommandExecutionInfo("SELECT 'command-text' FROM T WHERE A = NULL", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForNullComparison), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.NullComparison, ex.Reason);
            Assert.Equal($"A condition compares a value with NULL using a comparison operator, IN / NOT IN, or CASE ... WHEN NULL. Use IS NULL or IS NOT NULL instead. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForMissingWhereClause()
        {
            var info = CreateCommandExecutionInfo("DELETE FROM T", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForMissingWhereClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.MissingWhereClause, ex.Reason);
            Assert.Equal($"An UPDATE or DELETE statement has no WHERE clause. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForMixedAndOrWithoutParentheses()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE A = 1 AND B = 2 OR C = 3", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForMixedAndOrWithoutParentheses), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.MixedAndOrWithoutParentheses, ex.Reason);
            Assert.Equal($"A condition mixes AND and OR without parentheses. Add parentheses to make the order of evaluation clear. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForAndInSetClause()
        {
            var info = CreateCommandExecutionInfo("UPDATE T SET A = 1 AND B = 2 WHERE Id = @id", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForAndInSetClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.AndInSetClause, ex.Reason);
            Assert.Equal($"A SET clause of an UPDATE statement contains AND outside parentheses. Use a comma to separate assignments, or wrap a boolean expression in parentheses. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForDuplicateColumnInSetClause()
        {
            var info = CreateCommandExecutionInfo("UPDATE T SET A = 1, A = 2 WHERE Id = @id", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForDuplicateColumnInSetClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.DuplicateColumnInSetClause, ex.Reason);
            Assert.Equal($"A SET clause of an UPDATE statement assigns the same column more than once. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForSelfAssignmentInSetClause()
        {
            var info = CreateCommandExecutionInfo("UPDATE T SET Name = Name WHERE Id = @id", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForSelfAssignmentInSetClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.SelfAssignmentInSetClause, ex.Reason);
            Assert.Equal($"A SET clause of an UPDATE statement assigns a column to itself, such as Name = Name, which does not change the value. Check whether the prefix of a parameter (such as @) is missing. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForStringLiteralInOrderOrGroupByClause()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T ORDER BY 'CreatedAt'", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForStringLiteralInOrderOrGroupByClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.StringLiteralInOrderOrGroupByClause, ex.Reason);
            Assert.Equal($"An ORDER BY or GROUP BY clause contains a standalone string literal. Use a column name instead of a single-quoted string. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForDuplicateCondition()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE A = @a AND A = @a", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForDuplicateCondition), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.DuplicateCondition, ex.Reason);
            Assert.Equal($"A condition is repeated, such as A = 1 AND A = 1. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForContradictoryCondition()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE Status = 1 AND Status = 2", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForContradictoryCondition), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.ContradictoryCondition, ex.Reason);
            Assert.Equal($"Conditions joined by AND contradict each other, such as A = 1 AND A = 2. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForNotEqualJoinedByOr()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE Status <> 1 OR Status <> 2", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForNotEqualJoinedByOr), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.NotEqualJoinedByOr, ex.Reason);
            Assert.Equal($"Conditions joined by OR compare the same column or parameter with different values using <>, such as A <> 1 OR A <> 2, and are true for any value except NULL. Use AND or NOT IN instead. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForLiteralUsedAsCondition()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE A = 1 OR 2", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForLiteralUsedAsCondition), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.LiteralUsedAsCondition, ex.Reason);
            Assert.Equal($"A literal is used alone as a condition after AND or OR, such as A = 1 OR 2, so it is not compared with the column. Use IN, or compare the column with each value. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForChainedComparison()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE 1 < A < 10", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForChainedComparison), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.ChainedComparison, ex.Reason);
            Assert.Equal($"Comparisons are chained, such as 1 < A < 10, so the result of the first comparison is compared with the last value. Join two comparisons with AND instead. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForMissingCommaInList()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE N IN ('a' 'b', 'c')", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForMissingCommaInList), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.MissingCommaInList, ex.Reason);
            Assert.Equal($"String literals in an IN list are not separated by a comma, such as IN ('a' 'b'), and some databases join them into one value. Add the missing comma. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForJoinConditionWithoutJoinedTable()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T JOIN U ON T.Id = U.TId JOIN V ON T.Id = U.TId", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForJoinConditionWithoutJoinedTable), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.JoinConditionWithoutJoinedTable, ex.Reason);
            Assert.Equal($"The ON clause of a join does not refer to the joined table, such as JOIN V ON T.Id = U.TId. Check the table names and aliases in the condition. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForUnreachableWhenClause()
        {
            var info = CreateCommandExecutionInfo("SELECT CASE WHEN A >= 60 THEN 1 WHEN A >= 80 THEN 2 END FROM T", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForUnreachableWhenClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.UnreachableWhenClause, ex.Reason);
            Assert.Equal($"A WHEN clause of a CASE expression is never reached because an earlier WHEN clause always matches first, such as WHEN A >= 60 followed by WHEN A >= 80. Check the conditions and their order. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForParameterInOrderOrGroupByClause()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T ORDER BY @sort DESC", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForParameterInOrderOrGroupByClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.ParameterInOrderOrGroupByClause, ex.Reason);
            Assert.Equal($"An ORDER BY or GROUP BY clause contains a standalone parameter, which is treated as a value, not as a column name. Write the column name in the command text instead. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForOffsetWithoutOrderByClause()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T LIMIT 10 OFFSET 20", CommandType.Text, [],
                nameof(CommandTextIssueExceptionMessageForOffsetWithoutOrderByClause), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.OffsetWithoutOrderByClause, ex.Reason);
            Assert.Equal($"A query skips rows with OFFSET but has no ORDER BY clause, so the order of the rows is not determined and pages may overlap or miss rows. Add an ORDER BY clause. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForParameterInStringLiteral()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T WHERE N LIKE '%@name%'", CommandType.Text, [new TestParameter { ParameterName = "@name", Value = "abc" }],
                nameof(CommandTextIssueExceptionMessageForParameterInStringLiteral), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.ParameterInStringLiteral, ex.Reason);
            Assert.Equal($"A parameter name appears only inside a string literal, such as '@name' or '%@name%', so the value of the parameter is not used. Move the parameter outside the quotes. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        [Fact]
        public void CommandTextIssueExceptionMessageForParameterInComment()
        {
            var info = CreateCommandExecutionInfo("SELECT A FROM T -- all rows WHERE Id = @id", CommandType.Text, [new TestParameter { ParameterName = "@id", Value = 1 }],
                nameof(CommandTextIssueExceptionMessageForParameterInComment), new DefaultDataAccessTraceHandler(), false, isCommandTextValidationEnabled: true);

            var ex = Assert.Throws<CommandTextIssueException>(() => info.Begin());
            Assert.Equal(CommandTextIssue.ParameterInComment, ex.Reason);
            Assert.Equal($"A parameter name appears only inside a comment, such as FROM T -- all rows WHERE Id = @id, so the clause or condition after -- is ignored and the value of the parameter is not used. Check whether a line break is missing after the comment. (CommandText hash: {info.CommandTextHash})", ex.Message);
        }

        private static CommandTextIssue[] GetNotifiedIssues(string commandText, string[] parameterNames, ParameterBindingMode bindingMode = ParameterBindingMode.Named,
            CommandType commandType = CommandType.Text, CommandTextIssue[]? suppressedIssues = null)
        {
            var parameters = new TestParameterCollection();
            foreach (var name in parameterNames)
                parameters.Add(new TestParameter { ParameterName = name, Value = "abc" });
            var notifications = new List<CommandTextIssue>();
            var handler = new TestTraceHandler { CommandTextIssueDetected = details => notifications.Add(details.Reason) };
            CreateCommandExecutionInfo(commandText, commandType, parameters, nameof(GetNotifiedIssues), handler, false, bindingMode,
                isCommandTextValidationEnabled: true, validationSuppressedCommandTextIssues: suppressedIssues).Begin();
            return notifications.ToArray();
        }

        private static void AssertParameterInStringLiteral(bool expected, string parameterName, params string[] commandTexts)
        {
            foreach (var commandText in commandTexts)
            {
                CommandTextIssue[] expectedIssues = expected ? [CommandTextIssue.ParameterInStringLiteral] : [];
                Assert.True(expectedIssues.SequenceEqual(GetNotifiedIssues(commandText, [parameterName])), $"{parameterName}: {commandText}");
            }
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInStringLiteral()
        {
            AssertParameterInStringLiteral(true, "@name",
                "SELECT A FROM T WHERE N = '@name'",
                "SELECT A FROM T WHERE N LIKE '%@name%'",
                "SELECT A FROM T WHERE N LIKE N'@name%'",
                // PostgreSQL の E'...' の中も、置き換えられない。
                "SELECT A FROM T WHERE N LIKE E'%@name%'",
                "SELECT A FROM T WHERE N = '@NAME'",
                "SELECT A FROM T WHERE N = 'it''s @name'",
                "INSERT INTO T (N) VALUES ('@name')",
                "UPDATE T SET N = '@name' WHERE Id = 1",
                // コメントの中の名前は、参照とみなさない。
                "SELECT A FROM T WHERE N = '@name' -- @name",
                "/* @name */ SELECT A FROM T WHERE N = '@name'",
                // 列名や、名前の一部だけが同じもの。
                "SELECT name FROM T WHERE name = '@name'",
                "SELECT A FROM T WHERE N = '@name' AND M = @name2");
            AssertParameterInStringLiteral(true, ":name", "SELECT A FROM T WHERE N = ':name'");
            AssertParameterInStringLiteral(true, "$name", "SELECT A FROM T WHERE N = '$name'");
            AssertParameterInStringLiteral(true, "?name", "SELECT A FROM T WHERE N = '?name'");
            // 記号を付けずに登録した名前 (Dapper など)。
            AssertParameterInStringLiteral(true, "name",
                "SELECT A FROM T WHERE N = '@name'",
                "SELECT A FROM T WHERE N = ':name'");
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInStringLiteralWhenOtherParametersAreReferenced()
        {
            CommandTextIssue[] issues = GetNotifiedIssues("SELECT A FROM T WHERE Id = @id AND N LIKE '%@name%' AND M = '@other'", ["@id", "@name"]);

            Assert.Equal(new[] { CommandTextIssue.ParameterInStringLiteral }, issues);
        }

        [Fact]
        public void CommandTextValidationDoesNotNotifyParameterReferencedOutsideStringLiteral()
        {
            AssertParameterInStringLiteral(false, "@name",
                "SELECT A FROM T WHERE N = @name",
                "SELECT A FROM T WHERE N = @name AND M = '@name'",
                "SELECT '@name' AS Label FROM T WHERE N = @NAME",
                "SELECT A FROM T WHERE N LIKE '%' + @name + '%'",
                "SELECT A FROM T WHERE M = '@name' AND N ='x'+@name",
                "EXEC sp_executesql N'SELECT A FROM T WHERE N = @name', N'@name nvarchar(10)', @name",
                // 同じ名前に別の記号を付けて参照できるプロバイダーがある。
                "SELECT A FROM T WHERE N = :name AND M = '@name'",
                "SELECT A FROM T WHERE N = ?name AND M = '@name'",
                // 引用符付きの識別子は、文字列リテラルの外とみなす。
                "SELECT A FROM T WHERE N = \"@name\" AND M = '@name'");
        }

        [Fact]
        public void CommandTextValidationDoesNotNotifyParameterReferencedInDollarQuotedString()
        {
            // PostgreSQL のドル引用は、文字列リテラルの外とみなす。引用の記号の $ は、名前に含めない。
            AssertParameterInStringLiteral(false, "@name",
                "SELECT '@name', $$ @name $$",
                "SELECT '@name', $$@name$$",
                "SELECT '@name', $tag$@name$tag$",
                "SELECT $$@name$$, '@name'");
            AssertParameterInStringLiteral(true, "@name",
                "SELECT '@name', $$name$$",
                "SELECT '@name', $$$$",
                "SELECT '@name', $name$x$name$");
        }

        [Fact]
        public void CommandTextValidationDistinguishesCaseOfParameterInStringLiteralInNamedCaseSensitiveMode()
        {
            const string commandText = "SELECT '@name', @NAME";

            Assert.Equal(new[] { CommandTextIssue.ParameterInStringLiteral }, GetNotifiedIssues(commandText, ["@name", "@NAME"], ParameterBindingMode.NamedCaseSensitive));
            Assert.Empty(GetNotifiedIssues(commandText, ["@NAME"], ParameterBindingMode.NamedCaseSensitive));
            Assert.Empty(GetNotifiedIssues(commandText, ["@name"], ParameterBindingMode.Named));
        }

        [Fact]
        public void CommandTextValidationDoesNotNotifyStringLiteralWithoutParameterName()
        {
            AssertParameterInStringLiteral(false, "@name",
                "SELECT A FROM T WHERE N LIKE '%@gmail%'",
                "SELECT A FROM T WHERE N = '@names'",
                "SELECT A FROM T WHERE N = '@@name'",
                "SELECT A FROM T WHERE N = 'name'",
                "SELECT A FROM T WHERE N = ''",
                "SELECT A FROM T WHERE N = '@'",
                "SELECT A FROM T WHERE N = @ OR N = '",
                // コメントの中だけにある名前は、条件を一時的に外しただけのことが多い。
                "SELECT A FROM T -- WHERE N = @name",
                "SELECT A FROM T -- WHERE N = '@name'",
                "SELECT A FROM T /* WHERE N = '@name' */",
                // バックスラッシュのエスケープは、方言によってリテラルの終わりが変わる。
                "SELECT A FROM T WHERE N = 'a\\'@name'");
            Assert.Empty(GetNotifiedIssues("SELECT A FROM T WHERE N = '@name'", []));
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInStringLiteralOnlyInNamedMode()
        {
            const string commandText = "SELECT A FROM T WHERE N = ':name'";

            Assert.Equal(new[] { CommandTextIssue.ParameterInStringLiteral }, GetNotifiedIssues(commandText, [":name"], ParameterBindingMode.NamedCaseSensitive));
            Assert.Empty(GetNotifiedIssues(commandText, [":NAME"], ParameterBindingMode.NamedCaseSensitive));
            Assert.Empty(GetNotifiedIssues(commandText, [":name"], ParameterBindingMode.Positional));
            Assert.Empty(GetNotifiedIssues(commandText, [":name"], ParameterBindingMode.OraclePositional));
            Assert.Empty(GetNotifiedIssues(commandText, [":name"], commandType: CommandType.StoredProcedure));
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInStringLiteralAfterOtherIssues()
        {
            const string commandText = "SELECT A FROM T WHERE N = '@name' AND 1 = 1";

            Assert.Equal(new[] { CommandTextIssue.AlwaysTrueCondition }, GetNotifiedIssues(commandText, ["@name"]));
            Assert.Equal(new[] { CommandTextIssue.ParameterInStringLiteral },
                GetNotifiedIssues(commandText, ["@name"], suppressedIssues: [CommandTextIssue.AlwaysTrueCondition]));
            Assert.Empty(GetNotifiedIssues(commandText, ["@name"],
                suppressedIssues: [CommandTextIssue.AlwaysTrueCondition, CommandTextIssue.ParameterInStringLiteral]));
        }

        [Fact]
        public void CommandTextIssueExceptionThrowsWhenDetailsIsNull()
        {
            Assert.Throws<ArgumentNullException>("details", () => new CommandTextIssueException(null!));
        }
    }
}
