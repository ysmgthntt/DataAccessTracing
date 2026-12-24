using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;

namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
        private static void AssertReason(CommandTextIssue? expected, ParameterBindingMode bindingMode, string[] commandTexts)
        {
            foreach (var commandText in commandTexts)
            {
                var actual = CommandTextValidator.Validate(commandText, bindingMode).Select(reason => (CommandTextIssue?)reason).FirstOrDefault();
                Assert.True(expected == actual, $"{commandText}: expected {expected?.ToString() ?? "null"}, actual {actual?.ToString() ?? "null"}");
            }
        }

        private static void AssertAlwaysTrue(params string[] commandTexts)
            => AssertReason(CommandTextIssue.AlwaysTrueCondition, ParameterBindingMode.Named, commandTexts);

        private static void AssertSelfComparison(params string[] commandTexts)
            => AssertReason(CommandTextIssue.SelfComparison, ParameterBindingMode.Named, commandTexts);

        private static void AssertDuplicateCondition(params string[] commandTexts)
            => AssertReason(CommandTextIssue.DuplicateCondition, ParameterBindingMode.Named, commandTexts);

        private static void AssertContradictoryCondition(params string[] commandTexts)
            => AssertReason(CommandTextIssue.ContradictoryCondition, ParameterBindingMode.Named, commandTexts);

        private static void AssertNotEqualJoinedByOr(params string[] commandTexts)
            => AssertReason(CommandTextIssue.NotEqualJoinedByOr, ParameterBindingMode.Named, commandTexts);

        private static void AssertMixedAndOrWithoutParentheses(params string[] commandTexts)
            => AssertReason(CommandTextIssue.MixedAndOrWithoutParentheses, ParameterBindingMode.Named, commandTexts);

        private static void AssertNullComparison(params string[] commandTexts)
            => AssertReason(CommandTextIssue.NullComparison, ParameterBindingMode.Named, commandTexts);

        private static void AssertMissingWhereClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.MissingWhereClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertAndInSetClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.AndInSetClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertDuplicateColumnInSetClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.DuplicateColumnInSetClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertStringLiteralInOrderOrGroupByClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.StringLiteralInOrderOrGroupByClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertNotDetected(params string[] commandTexts)
            => AssertReason(null, ParameterBindingMode.Named, commandTexts);

        [Fact]
        public void DoesNotValidateCommandTextWithAmbiguousLiterals()
        {
            // バックスラッシュのエスケープや Oracle の q'...' は、方言によってリテラルの終わりが変わる。
            AssertNotDetected(
                @"SELECT A FROM T WHERE A = E'it\'s WHERE 1 = 1 AND x'",
                @"SELECT A FROM T WHERE A = 'it\'s WHERE 1 = 1 AND x'",
                "SELECT A FROM T WHERE A = q'[it's WHERE 1 = 1 AND x]'",
                @"SELECT E'\'' FROM T WHERE 1 = 1");
        }

        [Fact]
        public void DoesNotValidateCommandTextWithNestedComments()
        {
            // 入れ子のコメントは、方言によってコメントの終わりが変わる。
            AssertNotDetected(
                "SELECT A FROM T /* outer /* inner */ WHERE 1 = 1 AND x */",
                "SELECT A FROM T /* /* */ */ WHERE 1 = 1");
        }

        [Fact]
        public void DoesNotValidateCommandTextWithHashComments()
        {
            // 単独の # は、 MySQL では行末までのコメントになる。
            AssertNotDetected(
                "SELECT A FROM T WHERE A = 1 OR B = 2 # AND C = 3",
                "SELECT A FROM T WHERE B = 1 # AND C = NULL",
                "SELECT A FROM T # WHERE 1 = 1");
        }

        [Fact]
        public void ValidatesCommandTextWithTemporaryTables()
        {
            // SQL Server の一時テーブル (#T、 ##T) は、 # のコメントとみなさない。
            AssertAlwaysTrue("SELECT A FROM ##T WHERE 1 = 1");
            AssertMissingWhereClause("DELETE FROM #T");
            AssertMixedAndOrWithoutParentheses("SELECT A FROM #T WHERE A = 1 AND B = 2 OR C = 3");
        }

        [Fact]
        public void DoesNotTreatNamedParametersAsKeywords()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A = :and OR B = 2",
                "SELECT A FROM T WHERE A = :or AND B = 2");
            AssertMixedAndOrWithoutParentheses(
                "SELECT A FROM T WHERE A = :between AND B = 2 OR C = 3",
                "SELECT A FROM T WHERE CASE WHEN D < :end THEN 1 END = 1 AND B = 2 OR C = 3");
            AssertNullComparison("SELECT A FROM T WHERE CASE WHEN D < :end THEN 1 END = 1 AND B = NULL");
            AssertMissingWhereClause("UPDATE T SET A = :where");
            AssertAndInSetClause("UPDATE T SET A = :between AND B = 2 WHERE Id = @id");
        }

        [Fact]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Style", "IDE0300")]
        public void ReturnsAllReasonsInOrder()
        {
            Assert.Equal(
                new[] { CommandTextIssue.DuplicateCondition, CommandTextIssue.ContradictoryCondition },
                CommandTextValidator.Validate("SELECT A FROM T WHERE A = 1 AND A = 1 AND A = 2", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.DuplicateCondition, CommandTextIssue.NotEqualJoinedByOr },
                CommandTextValidator.Validate("SELECT A FROM T WHERE A <> 1 OR A <> 1 OR A <> 2", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.MixedAndOrWithoutParentheses },
                CommandTextValidator.Validate("SELECT A FROM T WHERE A <> 1 OR A <> 2 AND B = 3", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.MixedAndOrWithoutParentheses },
                CommandTextValidator.Validate("SELECT A FROM T WHERE A = 1 AND B = 2 OR A = 1 AND C = 3", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.AlwaysTrueCondition, CommandTextIssue.MixedAndOrWithoutParentheses, CommandTextIssue.NullComparison },
                CommandTextValidator.Validate("SELECT A FROM T WHERE 1 = 1 AND B = NULL OR C = 3", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.AlwaysTrueCondition, CommandTextIssue.SelfComparison },
                CommandTextValidator.Validate("SELECT A FROM T WHERE 1 = 1 AND A = A", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.MissingWhereClause, CommandTextIssue.AndInSetClause },
                CommandTextValidator.Validate("UPDATE T SET A = 1 AND B = 2", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.MissingWhereClause, CommandTextIssue.DuplicateColumnInSetClause },
                CommandTextValidator.Validate("UPDATE T SET A = 1, A = 2", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.AndInSetClause, CommandTextIssue.DuplicateColumnInSetClause },
                CommandTextValidator.Validate("UPDATE T SET A = 1 AND B = 2, A = 3 WHERE Id = @id", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.AlwaysTrueCondition, CommandTextIssue.StringLiteralInOrderOrGroupByClause },
                CommandTextValidator.Validate("SELECT A FROM T WHERE 1 = 1 ORDER BY 'A'", ParameterBindingMode.Named).ToArray());
            Assert.Empty(CommandTextValidator.Validate("SELECT A FROM T WHERE B = @b", ParameterBindingMode.Named));
        }

        [Fact]
        public void DetectsStringLiteralInOrderBy()
        {
            AssertStringLiteralInOrderOrGroupByClause(
                "SELECT A FROM T ORDER BY 'CreatedAt'",
                "select a from t order by 'CreatedAt' desc",
                "SELECT A FROM T ORDER BY 'CreatedAt' ASC NULLS LAST",
                "SELECT A FROM T ORDER BY 'CreatedAt' NULLS FIRST",
                "SELECT A FROM T ORDER BY 'CreatedAt' COLLATE Latin1_General_CS_AS",
                "SELECT A FROM T ORDER BY A, 'CreatedAt' DESC",
                "SELECT A FROM T ORDER BY Rows, 'CreatedAt'",
                "SELECT A FROM T ORDER BY Range, 'CreatedAt'",
                "SELECT A FROM T ORDER BY T.Rows, 'CreatedAt'",
                "SELECT A FROM T ORDER BY ('CreatedAt') DESC",
                "SELECT A FROM T ORDER BY (('CreatedAt'))",
                "SELECT A FROM T ORDER BY 'CreatedAt' LIMIT 10",
                "SELECT A FROM T ORDER BY 'CreatedAt' OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY",
                "SELECT A FROM T ORDER BY F(1, 'a'), 'CreatedAt'",
                "SELECT A FROM T ORDER BY CASE WHEN A = 1 THEN 'a' END, 'CreatedAt'",
                "SELECT A FROM T ORDER BY N'CreatedAt' DESC",
                "SELECT A FROM T ORDER BY N, (n'CreatedAt')");
        }

        [Fact]
        public void DetectsStringLiteralInGroupBy()
        {
            AssertStringLiteralInOrderOrGroupByClause(
                "SELECT A FROM T GROUP BY 'Category'",
                "SELECT A FROM T GROUP BY A, 'Category'",
                "SELECT A FROM T GROUP BY T.Range, 'Category'",
                "SELECT A FROM T GROUP BY ('Category') HAVING COUNT(*) > 1",
                "SELECT A FROM T GROUP BY ALL (('Category'))",
                "SELECT A FROM T GROUP BY DISTINCT 'Category'",
                "SELECT A FROM T GROUP BY ALL N'Category'",
                "SELECT A FROM T GROUP BY 'Category' ORDER BY A",
                "SELECT A FROM T GROUP BY A ORDER BY 'Category';");
        }

        [Fact]
        public void DetectsStringLiteralInNestedOrderBy()
        {
            AssertStringLiteralInOrderOrGroupByClause(
                "SELECT ROW_NUMBER() OVER (ORDER BY 'Id') FROM T",
                "SELECT ROW_NUMBER() OVER (PARTITION BY A ORDER BY 'Id' DESC) FROM T",
                "SELECT ROW_NUMBER() OVER (ORDER BY 'Id' ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) FROM T",
                "SELECT STRING_AGG(A, ',' ORDER BY 'Id') FROM T",
                "SELECT A FROM (SELECT A FROM T ORDER BY 'A') X",
                "SELECT A FROM T GROUP BY A, (SELECT 'B' FROM U ORDER BY 'C')");
        }

        [Fact]
        public void DoesNotDetectNonStandaloneStringLiteralInOrderOrGroupByClause()
        {
            AssertNotDetected(
                "SELECT A FROM T ORDER BY CreatedAt DESC",
                "SELECT A FROM T ORDER BY \"CreatedAt\", [Name], `Id`",
                "SELECT A FROM T ORDER BY 1, 2 DESC",
                "SELECT A FROM T ORDER BY (SELECT NULL)",
                "SELECT A FROM T ORDER BY 'a' || B",
                "SELECT A FROM T ORDER BY 'a' + B",
                "SELECT A FROM T ORDER BY ('a') || B",
                "SELECT A FROM T ORDER BY ('a' || B)",
                "SELECT A FROM T ORDER BY N, N.A, N DESC",
                "SELECT A FROM T ORDER BY N'a' + B",
                "SELECT A FROM T ORDER BY COALESCE(A, 'default')",
                "SELECT A FROM T ORDER BY NULLIF(A, ''), B",
                "SELECT A FROM T ORDER BY CASE WHEN A = 1 THEN 'a' ELSE 'b' END",
                "SELECT A FROM T GROUP BY COALESCE(Category, 'Unknown')",
                "SELECT A FROM T GROUP BY ROLLUP(A, B)",
                "SELECT A FROM T ORDER BY A = 'x'",
                "SELECT A FROM T ORDER BY 'x' = A",
                "SELECT A FROM T ORDER BY 'x' IN (A, B)");
        }

        [Fact]
        public void DoesNotDetectStringLiteralsOutsideOrderOrGroupBy()
        {
            AssertNotDetected(
                "SELECT STRING_AGG(A, ',') FROM T",
                "SELECT ROW_NUMBER() OVER (PARTITION BY 'Category' ORDER BY Id) FROM T",
                "SELECT A FROM T GROUP BY A HAVING MAX(B) = 'x'",
                "SELECT A FROM T ORDER BY A LIMIT 10; SELECT 'x' FROM T",
                "SELECT A FROM T ORDER BY A EXEC P 'a', 'b'",
                "SELECT A FROM T ORDER BY A EXECUTE P 'a', 'b'",
                "SELECT A FROM T WHERE B = :order AND C = :by",
                "SELECT A FROM T ORDER BY A -- 'B'",
                "SELECT 'ORDER BY ''A''' FROM T");
        }
    }
}
