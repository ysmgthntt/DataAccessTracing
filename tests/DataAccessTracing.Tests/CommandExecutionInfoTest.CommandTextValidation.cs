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
        public void ProblematicCommandTextExceptionThrowsWhenDetailsIsNull()
        {
            Assert.Throws<ArgumentNullException>("details", () => new ProblematicCommandTextException(null!));
        }
    }
}
