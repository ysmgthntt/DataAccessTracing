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

        private static void AssertJoinConditionWithoutJoinedTable(params string[] commandTexts)
            => AssertReason(CommandTextIssue.JoinConditionWithoutJoinedTable, ParameterBindingMode.Named, commandTexts);

        private static void AssertUnreachableWhenClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.UnreachableWhenClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertMissingWhereClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.MissingWhereClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertAndInSetClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.AndInSetClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertDuplicateColumnInSetClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.DuplicateColumnInSetClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertSelfAssignmentInSetClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.SelfAssignmentInSetClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertStringLiteralInOrderOrGroupByClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.StringLiteralInOrderOrGroupByClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertParameterInOrderOrGroupByClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.ParameterInOrderOrGroupByClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertOffsetWithoutOrderByClause(params string[] commandTexts)
            => AssertReason(CommandTextIssue.OffsetWithoutOrderByClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertNotDetected(params string[] commandTexts)
            => AssertReason(null, ParameterBindingMode.Named, commandTexts);

        [Fact]
        public void TreatsDoubleEqualSignsAsEqualityOperator()
        {
            // SQLite の == は = と同じ意味。
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE 1 == 1",
                "SELECT A FROM T WHERE 'a'=='a' AND A == 1");
            AssertSelfComparison(
                "SELECT A FROM T WHERE A == A",
                "SELECT A FROM T JOIN U ON T.Id == T.Id");
            AssertDuplicateCondition(
                "SELECT A FROM T WHERE A == 1 AND A == 1",
                "SELECT A FROM T WHERE A = @a OR A == @a");
            AssertContradictoryCondition(
                "SELECT A FROM T WHERE A == 1 AND A == 2",
                "SELECT A FROM T WHERE A == 1 AND A = 2",
                "SELECT A FROM T WHERE A == 1 AND A <> 1",
                "SELECT A FROM T WHERE A == -1 AND A > 0",
                "SELECT A FROM T WHERE A == 1 AND A IS NULL");
            AssertNullComparison(
                "SELECT A FROM T WHERE A == NULL",
                "SELECT A FROM T WHERE NULL == A",
                "SELECT A FROM T WHERE A == (NULL)");
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM T JOIN U ON T.UId == U.Id JOIN V ON T.VId == U.Id");
            AssertNotDetected(
                "SELECT A FROM T WHERE A == 1 AND B == @b",
                "SELECT A FROM T WHERE A == 1 OR A == 2",
                "SELECT A FROM T WHERE 1 == 0",
                "SELECT A FROM T JOIN U ON T.UId == U.Id",
                "SELECT A FROM T JOIN U ON 1 == 1");
        }

        [Fact]
        public void DoesNotDetectProblemsCausedByColumnNamedEnd()
        {
            // 列名や別名の End で、括弧や CASE が終わったとみなさない。
            AssertNotDetected(
                "UPDATE T SET A = (SELECT B FROM U WHERE End = 1 AND C = 2) WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN End = 1 AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN B = 1 AND T.End = 2 AND C = 3 THEN End ELSE End END WHERE Id = @id",
                "SELECT A FROM T WHERE A = 1 AND (End = 1 OR B = 2)",
                "SELECT A FROM T WHERE A = 1 OR (T.End = 2 AND B = 2)",
                "SELECT A FROM T ORDER BY COALESCE(End, 'x')",
                "SELECT A FROM T ORDER BY COALESCE(T.End, @x, B)");
        }

        [Fact]
        public void DetectsProblemsAfterColumnNamedEnd()
        {
            AssertSelfAssignmentInSetClause(
                "UPDATE T SET A = (SELECT MAX(End) FROM U), Name = Name WHERE Id = @id",
                "UPDATE T SET A = (SELECT MAX(U.End) FROM U), Name = Name WHERE Id = @id",
                "UPDATE T SET A = (SELECT MAX(B) End FROM U), Name = Name WHERE Id = @id",
                "UPDATE T SET A = CASE End WHEN 1 THEN End ELSE T.End END, Name = Name WHERE Id = @id");
            AssertMixedAndOrWithoutParentheses(
                "SELECT A FROM T WHERE End = 1 AND B = 2 OR C = 3",
                "SELECT A FROM T WHERE CASE End WHEN 1 THEN End ELSE T.End END = 1 AND B = 2 OR C = 3");
            AssertContradictoryCondition("SELECT A FROM T WHERE End = 1 AND End = 2");
            AssertNullComparison("SELECT A FROM T WHERE B = (SELECT MAX(End) FROM U) AND C = NULL");
            AssertStringLiteralInOrderOrGroupByClause("SELECT A FROM T ORDER BY (SELECT B FROM U WHERE End = 1 LIMIT 1), 'x'");
        }

        [Fact]
        public void DoesNotTreatColumnNamedEndAfterOperatorWordAsEndOfCase()
        {
            AssertNotDetected(
                "UPDATE T SET A = CASE WHEN A LIKE End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A NOT LIKE End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A LIKE B ESCAPE End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A GLOB End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A NOT REGEXP End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A MATCH End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A IS NOT End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A IS DISTINCT FROM End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A IS NOT DISTINCT FROM End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A MOD End = 1 AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN NOT End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN Like LIKE End AND B = 2 THEN 1 ELSE 0 END WHERE Id = @id");
        }

        [Fact]
        public void TreatsEndAfterColumnNamedLikeOperatorWordAsEndOfCase()
        {
            // 値を書く位置にある Like などは、演算子ではなく列名。
            AssertSelfAssignmentInSetClause(
                "UPDATE T SET A = CASE WHEN A = 1 THEN B ELSE T.Like END, Name = Name WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A = 1 THEN B ELSE Like END, Name = Name WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A = 1 THEN B ELSE Escape END, Name = Name WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A = 1 THEN B ELSE C + Glob END, Name = Name WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A = 1 THEN B ELSE T.Not END, Name = Name WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN A = 1 THEN B ELSE T.Then END, Name = Name WHERE Id = @id");
        }

        [Fact]
        public void TreatsEndAfterValueAsEndOfCaseOrBlock()
        {
            // ? や、小数点で終わる数値 (0.) の後の END は、演算子の後の列名ではなく CASE の終わり。
            AssertMixedAndOrWithoutParentheses(
                "SELECT A FROM T WHERE CASE WHEN B = ? THEN ? END = 1 AND C = 2 OR D = 3",
                "SELECT A FROM T WHERE CASE WHEN B = 1 THEN 0. END = 1 AND C = 2 OR D = 3",
                "SELECT A FROM T WHERE CASE WHEN B = 1 THEN (1) END = 1 AND C = 2 OR D = 3");
            // BEGIN ... END の END で条件が終わり、次の IF の条件とは関係しない。
            AssertNotDetected("IF @a = 1 BEGIN SELECT A FROM T WHERE B = 1 AND C = 2 END IF @b = 1 OR @c = 2 SELECT 1");
        }

        [Fact]
        public void DoesNotTreatQualifiedColumnNamedCaseAsStartOfCase()
        {
            AssertContradictoryCondition("SELECT A FROM T WHERE T.Case = 1 AND A = 1 AND A = 2");
            AssertNullComparison("SELECT A FROM T WHERE T.Case = 1 AND A = NULL");
            AssertUnreachableWhenClause(
                "SELECT CASE WHEN (T.Case = 1) THEN 1 WHEN (T.Case = 1) THEN 2 END FROM T",
                "SELECT CASE WHEN A = 1 THEN (CASE WHEN (T.Case = 1) THEN 1 END) WHEN A = 1 THEN 2 END FROM T");
            AssertSelfAssignmentInSetClause("UPDATE T SET B = T.Case, Name = Name WHERE Id = @id");
            AssertStringLiteralInOrderOrGroupByClause("SELECT A FROM T GROUP BY T.Case, 'x'");
            AssertNotDetected("SELECT CASE WHEN A = 1 THEN CASE WHEN (T.Case = 1) THEN 1 END WHEN (T.Case = 1) THEN 2 END FROM T");
        }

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
                new[] { CommandTextIssue.LiteralUsedAsCondition, CommandTextIssue.ChainedComparison, CommandTextIssue.MissingCommaInList, CommandTextIssue.NullComparison },
                CommandTextValidator.Validate("SELECT A FROM T WHERE A = 1 OR 2 OR 1 < B < 3 OR N IN ('a' 'b') OR C = NULL", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.AlwaysTrueCondition, CommandTextIssue.SelfComparison },
                CommandTextValidator.Validate("SELECT A FROM T WHERE 1 = 1 AND A = A", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.NullComparison, CommandTextIssue.UnreachableWhenClause, CommandTextIssue.MissingWhereClause },
                CommandTextValidator.Validate("UPDATE T SET A = CASE WHEN B = NULL THEN 1 WHEN B = NULL THEN 2 END", ParameterBindingMode.Named).ToArray());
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
                new[] { CommandTextIssue.MissingWhereClause, CommandTextIssue.SelfAssignmentInSetClause },
                CommandTextValidator.Validate("UPDATE T SET A = A", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.DuplicateColumnInSetClause, CommandTextIssue.SelfAssignmentInSetClause },
                CommandTextValidator.Validate("UPDATE T SET A = 1, A = A WHERE Id = @id", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.AlwaysTrueCondition, CommandTextIssue.StringLiteralInOrderOrGroupByClause },
                CommandTextValidator.Validate("SELECT A FROM T WHERE 1 = 1 ORDER BY 'A'", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.AlwaysTrueCondition, CommandTextIssue.StringLiteralInOrderOrGroupByClause, CommandTextIssue.ParameterInOrderOrGroupByClause },
                CommandTextValidator.Validate("SELECT A FROM T WHERE 1 = 1 ORDER BY 'A', B, @sort", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.ParameterInOrderOrGroupByClause, CommandTextIssue.StringLiteralInOrderOrGroupByClause },
                CommandTextValidator.Validate("SELECT A FROM T GROUP BY (@category) ORDER BY 'A'", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { CommandTextIssue.ParameterInOrderOrGroupByClause, CommandTextIssue.OffsetWithoutOrderByClause },
                CommandTextValidator.Validate("SELECT A FROM T GROUP BY @category LIMIT 10 OFFSET 20", ParameterBindingMode.Named).ToArray());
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
                "SELECT A FROM T ORDER BY ('CreatedAt') COLLATE pg_catalog.\"C\" DESC",
                "SELECT A FROM T ORDER BY ('CreatedAt' COLLATE NOCASE)",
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
                "SELECT A FROM T ORDER BY 'a' COLLATE NOCASE = A DESC",
                "SELECT A FROM T ORDER BY ('a') COLLATE \"C\" || B",
                "SELECT A FROM T ORDER BY ('a' COLLATE NOCASE) || B",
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

        [Fact]
        public void DetectsParameterInOrderBy()
        {
            AssertParameterInOrderOrGroupByClause(
                "SELECT A FROM T ORDER BY @sort",
                "select a from t order by @sort desc",
                "SELECT A FROM T ORDER BY @sort ASC NULLS LAST",
                "SELECT A FROM T ORDER BY @sort COLLATE Latin1_General_CS_AS",
                "SELECT A FROM T ORDER BY @sort COLLATE \"en-x-icu\" NULLS LAST",
                "SELECT A FROM T ORDER BY (@sort) COLLATE pg_catalog.\"C\", A",
                "SELECT A FROM T ORDER BY (@sort COLLATE NOCASE)",
                "SELECT A FROM T ORDER BY ((@sort) COLLATE \"C\") DESC, A",
                "SELECT A FROM T ORDER BY A, @sort DESC",
                "SELECT A FROM T ORDER BY @sort, A",
                "SELECT A FROM T ORDER BY (@sort) DESC",
                "SELECT A FROM T ORDER BY ((@sort))",
                "SELECT A FROM T ORDER BY @sort LIMIT @count",
                "SELECT A FROM T ORDER BY @sort OFFSET @offset ROWS FETCH NEXT @count ROWS ONLY",
                "SELECT A FROM T ORDER BY CASE WHEN A = 1 THEN @a END, @sort",
                "SELECT A FROM T WHERE B = @b ORDER BY @sort;",
                "SELECT A FROM T ORDER BY :sort",
                "SELECT A FROM T ORDER BY (:sort) DESC",
                "SELECT A FROM T ORDER BY :order, A",
                "SELECT A FROM T ORDER BY $1",
                "SELECT A FROM T ORDER BY A, $12 DESC",
                "SELECT A FROM T ORDER BY ?",
                "SELECT A FROM T ORDER BY (?) DESC");
            AssertReason(CommandTextIssue.ParameterInOrderOrGroupByClause, ParameterBindingMode.Positional, ["SELECT A FROM T WHERE B = ? ORDER BY ? DESC"]);
            AssertReason(CommandTextIssue.ParameterInOrderOrGroupByClause, ParameterBindingMode.OraclePositional, ["SELECT A FROM T ORDER BY :sort", "SELECT A FROM T ORDER BY :1"]);
        }

        [Fact]
        public void DetectsParameterInGroupBy()
        {
            AssertParameterInOrderOrGroupByClause(
                "SELECT COUNT(*) FROM T GROUP BY @category",
                "SELECT COUNT(*) FROM T GROUP BY A, :category",
                "SELECT COUNT(*) FROM T GROUP BY (@category) HAVING COUNT(*) > 1",
                "SELECT COUNT(*) FROM T GROUP BY ALL ?",
                "SELECT COUNT(*) FROM T GROUP BY $1 ORDER BY A");
        }

        [Fact]
        public void DetectsParameterInNestedOrderBy()
        {
            AssertParameterInOrderOrGroupByClause(
                "SELECT STRING_AGG(A, ',' ORDER BY @sort) FROM T",
                "SELECT A FROM (SELECT A FROM T ORDER BY @sort) X",
                "WITH X AS (SELECT TOP 10 A FROM T ORDER BY @sort) SELECT A FROM X",
                "WITH X AS (WITH Y AS (SELECT A FROM T) SELECT A FROM Y ORDER BY @sort LIMIT 1) SELECT A FROM X",
                "SELECT ROW_NUMBER() OVER (ORDER BY A) FROM T ORDER BY @sort",
                "SELECT ROW_NUMBER() OVER (ORDER BY (SELECT TOP 1 A FROM U ORDER BY @sort)) FROM T");
        }

        [Fact]
        public void DoesNotDetectParameterInWindowOrderBy()
        {
            // SQL Server では、行の順序を決めないことを表すために、変数やパラメーターを書くことがある。
            AssertNotDetected(
                "SELECT ROW_NUMBER() OVER (ORDER BY @x) FROM T",
                "SELECT ROW_NUMBER() OVER (ORDER BY (@x) DESC) FROM T",
                "SELECT ROW_NUMBER() OVER (PARTITION BY A ORDER BY B, @x) FROM T",
                "SELECT SUM(A) OVER (ORDER BY @x ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) FROM T",
                "SELECT ROW_NUMBER() OVER (ORDER BY CASE WHEN A = 1 THEN 1 END, ?) FROM T",
                "SELECT ROW_NUMBER() OVER W FROM T WINDOW W AS (ORDER BY @x)",
                "SELECT ROW_NUMBER() OVER V FROM T WINDOW W AS (PARTITION BY A), V AS (W ORDER BY @x)");
        }

        [Fact]
        public void DoesNotDetectNonStandaloneParameterInOrderOrGroupByClause()
        {
            AssertNotDetected(
                "SELECT A FROM T ORDER BY CASE @sort WHEN 1 THEN A ELSE B END",
                "SELECT A FROM T ORDER BY CASE WHEN @sort = 1 THEN A END DESC, B",
                "SELECT A FROM T ORDER BY @base + A",
                "SELECT A FROM T ORDER BY A - @base",
                "SELECT A FROM T ORDER BY (@base) + A",
                "SELECT A FROM T ORDER BY A = @a DESC",
                "SELECT A FROM T ORDER BY @a = A",
                "SELECT A FROM T ORDER BY ? = A",
                "SELECT A FROM T ORDER BY @a COLLATE NOCASE = A DESC",
                "SELECT A FROM T ORDER BY (@a) COLLATE NOCASE || A",
                "SELECT A FROM T ORDER BY (@a COLLATE NOCASE) || A",
                "SELECT A FROM T ORDER BY (@a COLLATE NOCASE = A) DESC",
                "SELECT A FROM T ORDER BY COALESCE(A, @default)",
                "SELECT A FROM T ORDER BY FIELD(A, @a, @b)",
                "SELECT A FROM T ORDER BY T.A, \"@sort\", [@sort]",
                "SELECT A FROM T GROUP BY COALESCE(Category, :default)",
                // SQL Server のシステム関数と疑似列。
                "SELECT A FROM T ORDER BY @@SPID",
                "SELECT A FROM T ORDER BY $IDENTITY");
        }

        [Fact]
        public void DoesNotDetectParametersOutsideOrderOrGroupBy()
        {
            AssertNotDetected(
                "SELECT A FROM T ORDER BY A LIMIT @count",
                "SELECT A FROM T ORDER BY A LIMIT @offset, @count",
                "SELECT A FROM T ORDER BY A LIMIT ? OFFSET ?",
                "SELECT A FROM T ORDER BY A OFFSET @offset ROWS FETCH NEXT @count ROWS ONLY",
                "SELECT STRING_AGG(A, @separator) WITHIN GROUP (ORDER BY A) FROM T",
                "SELECT GROUP_CONCAT(A ORDER BY B SEPARATOR ', '), @p FROM T",
                "SELECT A FROM T GROUP BY A HAVING MAX(B) = @b",
                "SELECT A FROM T ORDER BY A; SELECT @a, @b",
                "SELECT A FROM T ORDER BY A EXEC P @a, @b");
        }
    }
}
