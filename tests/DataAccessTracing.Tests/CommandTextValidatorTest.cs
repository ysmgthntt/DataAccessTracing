using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;

namespace DataAccessTracing.Tests
{
    public class CommandTextValidatorTest
    {
        private static void AssertReason(ProblematicCommandTextReason? expected, ParameterBindingMode bindingMode, string[] commandTexts)
        {
            foreach (var commandText in commandTexts)
            {
                var actual = CommandTextValidator.Validate(commandText, bindingMode).Select(reason => (ProblematicCommandTextReason?)reason).FirstOrDefault();
                Assert.True(expected == actual, $"{commandText}: expected {expected?.ToString() ?? "null"}, actual {actual?.ToString() ?? "null"}");
            }
        }

        private static void AssertAlwaysTrue(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.AlwaysTrueCondition, ParameterBindingMode.Named, commandTexts);

        private static void AssertSelfComparison(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.SelfComparison, ParameterBindingMode.Named, commandTexts);

        private static void AssertDuplicateCondition(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.DuplicateCondition, ParameterBindingMode.Named, commandTexts);

        private static void AssertContradictoryCondition(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.ContradictoryCondition, ParameterBindingMode.Named, commandTexts);

        private static void AssertMixedAndOr(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.MixedAndOr, ParameterBindingMode.Named, commandTexts);

        private static void AssertNullComparison(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.NullComparison, ParameterBindingMode.Named, commandTexts);

        private static void AssertMissingWhereClause(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.MissingWhereClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertAndInSetClause(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.AndInSetClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertDuplicateColumnInSetClause(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.DuplicateColumnInSetClause, ParameterBindingMode.Named, commandTexts);

        private static void AssertStringLiteralInOrderOrGroupBy(params string[] commandTexts)
            => AssertReason(ProblematicCommandTextReason.StringLiteralInOrderOrGroupBy, ParameterBindingMode.Named, commandTexts);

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
            AssertMixedAndOr("SELECT A FROM #T WHERE A = 1 AND B = 2 OR C = 3");
        }

        [Fact]
        public void DoesNotTreatNamedParametersAsKeywords()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A = :and OR B = 2",
                "SELECT A FROM T WHERE A = :or AND B = 2");
            AssertMixedAndOr(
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
                new[] { ProblematicCommandTextReason.DuplicateCondition, ProblematicCommandTextReason.ContradictoryCondition },
                CommandTextValidator.Validate("SELECT A FROM T WHERE A = 1 AND A = 1 AND A = 2", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { ProblematicCommandTextReason.MixedAndOr },
                CommandTextValidator.Validate("SELECT A FROM T WHERE A = 1 AND B = 2 OR A = 1 AND C = 3", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { ProblematicCommandTextReason.AlwaysTrueCondition, ProblematicCommandTextReason.MixedAndOr, ProblematicCommandTextReason.NullComparison },
                CommandTextValidator.Validate("SELECT A FROM T WHERE 1 = 1 AND B = NULL OR C = 3", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { ProblematicCommandTextReason.AlwaysTrueCondition, ProblematicCommandTextReason.SelfComparison },
                CommandTextValidator.Validate("SELECT A FROM T WHERE 1 = 1 AND A = A", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { ProblematicCommandTextReason.MissingWhereClause, ProblematicCommandTextReason.AndInSetClause },
                CommandTextValidator.Validate("UPDATE T SET A = 1 AND B = 2", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { ProblematicCommandTextReason.MissingWhereClause, ProblematicCommandTextReason.DuplicateColumnInSetClause },
                CommandTextValidator.Validate("UPDATE T SET A = 1, A = 2", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { ProblematicCommandTextReason.AndInSetClause, ProblematicCommandTextReason.DuplicateColumnInSetClause },
                CommandTextValidator.Validate("UPDATE T SET A = 1 AND B = 2, A = 3 WHERE Id = @id", ParameterBindingMode.Named).ToArray());
            Assert.Equal(
                new[] { ProblematicCommandTextReason.AlwaysTrueCondition, ProblematicCommandTextReason.StringLiteralInOrderOrGroupBy },
                CommandTextValidator.Validate("SELECT A FROM T WHERE 1 = 1 ORDER BY 'A'", ParameterBindingMode.Named).ToArray());
            Assert.Empty(CommandTextValidator.Validate("SELECT A FROM T WHERE B = @b", ParameterBindingMode.Named));
        }

        [Fact]
        public void DetectsSameNumbers()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE 1=1",
                "SELECT A FROM T WHERE 1 = 1",
                "SELECT A FROM T WHERE 0 = 0",
                "select a from t where 1 = 1",
                "SELECT A FROM T WHERE 1 = 1 AND A = @a",
                "SELECT A FROM T WHERE 1 = 1 OR A = @a");
        }

        [Fact]
        public void DetectsNumericComparisonsThatAreAlwaysTrue()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE 2 > 1",
                "SELECT A FROM T WHERE 1 < 2",
                "SELECT A FROM T WHERE 1 <> 2",
                "SELECT A FROM T WHERE 1 != 2",
                "SELECT A FROM T WHERE 1 >= 1",
                "SELECT A FROM T WHERE 1 <= 2",
                "SELECT A FROM T WHERE 1.5 > 1",
                "SELECT A FROM T WHERE 1 = 1.0",
                "SELECT A FROM T WHERE -1 < 0",
                "SELECT A FROM T WHERE 0 > - 1",
                "SELECT A FROM T WHERE +1 = 1");
        }

        [Fact]
        public void DetectsSameStrings()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE 'a' = 'a'",
                "SELECT A FROM T WHERE 'it''s' = 'it''s'",
                "SELECT A FROM T WHERE 'a' >= 'a'");
        }

        [Fact]
        public void DetectsTrue()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE TRUE",
                "SELECT A FROM T WHERE true AND A = @a",
                "SELECT A FROM T WHERE TRUE = TRUE",
                "SELECT A FROM T WHERE true = TRUE",
                "SELECT A FROM T WHERE FALSE = FALSE",
                "SELECT A FROM T WHERE TRUE <> FALSE",
                "SELECT A FROM T WHERE TRUE != FALSE",
                "SELECT A FROM T WHERE TRUE > FALSE",
                "SELECT A FROM T WHERE (TRUE = TRUE)",
                "SELECT A FROM T WHERE A = 1 AND TRUE = TRUE");
        }

        [Fact]
        public void DetectsParenthesizedCondition()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE (1 = 1)",
                "SELECT A FROM T WHERE ((1 = 1))",
                "SELECT A FROM T WHERE (1 = 1 AND A = @a)",
                "SELECT A FROM T WHERE (TRUE)");
        }

        [Fact]
        public void DetectsConditionFollowedByOtherClauses()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE 1 = 1 ORDER BY A",
                "SELECT A FROM T WHERE 1 = 1;",
                "SELECT A FROM T WHERE 1 = 1 -- comment",
                "SELECT A FROM T WHERE /* comment */ 1 = 1",
                "SELECT A FROM (SELECT A FROM T WHERE 1 = 1) X",
                "SELECT A FROM T\r\nWHERE 1 = 1\r\n  AND A = @a");
        }

        [Fact]
        public void DetectsConditionFollowedByClauseKeywords()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE 1 = 1 GROUP BY A",
                "SELECT A FROM T WHERE 1 = 1 HAVING COUNT(*) > 1",
                "SELECT A FROM T WHERE 1 = 1 UNION SELECT A FROM U",
                "SELECT A FROM T WHERE 1 = 1 INTERSECT SELECT A FROM U",
                "SELECT A FROM T WHERE 1 = 1 EXCEPT SELECT A FROM U",
                "SELECT A FROM T WHERE 1 = 1 MINUS SELECT A FROM U",
                "SELECT A FROM T WHERE 1 = 1 LIMIT 10",
                "SELECT A FROM T WHERE 1 = 1 OFFSET 10 ROWS",
                "SELECT A FROM T WHERE 1 = 1 FETCH FIRST 10 ROWS ONLY",
                "SELECT A FROM T WHERE 1 = 1 FOR UPDATE",
                "SELECT A FROM T WHERE 1 = 1 WINDOW W AS (ORDER BY A)",
                "DELETE FROM T WHERE 1 = 1 RETURNING A",
                "SELECT A FROM T WHERE 1 = 1 OPTION (RECOMPILE)");
        }

        [Fact]
        public void DetectsParenthesizedConditionFollowedByConditionEnd()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE (1 = 1) AND A = @a",
                "SELECT A FROM T WHERE ((1 = 1) AND A = @a)",
                "SELECT A FROM T WHERE ((1 = 1)) ORDER BY A",
                "SELECT A FROM (SELECT A FROM T WHERE (1 = 1)) X");
            AssertSelfComparison("SELECT A FROM T WHERE (A = A) AND B = @b");
        }

        [Fact]
        public void DetectsSameEmptyStrings()
        {
            // Oracle では '' は NULL になるが、そう書くこと自体を誤りとして検出する。
            AssertAlwaysTrue("SELECT A FROM T WHERE '' = ''");
        }

        [Fact]
        public void DetectsInUpdateAndDelete()
        {
            AssertAlwaysTrue(
                "UPDATE T SET A = 1 WHERE 1 = 1",
                "DELETE FROM T WHERE 1 = 1",
                "SELECT 1; DELETE FROM T WHERE 1 = 1");
        }

        [Fact]
        public void DetectsLaterConditionsAndParenthesizedConditions()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE A = @a AND 1 = 1",
                "SELECT A FROM T WHERE A = @a OR 1 = 1",
                "SELECT A FROM T WHERE A = @a AND (1 = 1 OR B = @b)",
                "SELECT A FROM T WHERE (A = @a) OR (TRUE)",
                "SELECT A FROM T WHERE B BETWEEN 1 AND 2 AND 1 = 1");
            AssertSelfComparison(
                "SELECT A FROM T WHERE B = 1 AND A = A",
                "SELECT A FROM T WHERE A = @a AND B = B",
                "SELECT A FROM T WHERE A = @a AND ((B = B) OR C = @c)",
                "SELECT A FROM T WHERE A = (SELECT B FROM U WHERE C = 1) AND D = D",
                "SELECT A FROM T WHERE A IS DISTINCT FROM B AND C = C");
        }

        [Fact]
        public void DetectsConditionsInOnClause()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T JOIN U ON 1 = 1 AND T.Id = U.Id",
                "SELECT A FROM T JOIN U ON (1 = 1) OR T.Id = U.Id",
                "SELECT A FROM T JOIN U ON (1 = 1 AND T.Id = U.Id)",
                "SELECT A FROM T JOIN U ON T.Id = U.Id AND 1 = 1 INNER JOIN V ON V.Id = U.Id",
                "MERGE INTO T USING U ON 1 = 1 WHEN MATCHED THEN UPDATE SET T.A = U.A",
                "MERGE INTO T USING U ON TRUE WHEN MATCHED THEN DELETE",
                "MERGE INTO T USING U ON TRUE = TRUE WHEN MATCHED THEN DELETE",
                "MERGE INTO T USING (SELECT @a AS A FROM U JOIN V ON U.Id = V.Id) S ON (1 = 1) WHEN MATCHED THEN UPDATE SET T.A = S.A",
                "MERGE INTO T USING U AS S ON 1 = 1 WHEN MATCHED THEN UPDATE SET T.A = S.A; SELECT A FROM T JOIN U ON 1 = 1",
                "MERGE INTO T USING U JOIN V ON U.Id = V.Id ON 1 = 1 WHEN MATCHED THEN DELETE",
                "MERGE INTO T USING U LEFT JOIN V ON U.Id = V.Id JOIN W ON W.Id = V.Id ON TRUE WHEN MATCHED THEN DELETE",
                "MERGE INTO T USING U JOIN V USING (Id) ON 1 = 1 WHEN MATCHED THEN DELETE",
                "MERGE INTO T USING U CROSS JOIN V ON 1 = 1 WHEN MATCHED THEN DELETE",
                "MERGE INTO T USING U NATURAL LEFT JOIN V ON 1 = 1 WHEN MATCHED THEN DELETE");
            AssertSelfComparison(
                "SELECT A FROM T JOIN U ON T.Id = T.Id",
                "SELECT A FROM T JOIN U ON T.Id = U.Id AND T.Key = T.Key LEFT JOIN V ON V.Id = U.Id",
                "UPDATE T JOIN U ON T.Id = T.Id SET T.A = 1",
                "MERGE INTO T USING U ON T.Id = T.Id WHEN MATCHED THEN DELETE");
        }

        [Fact]
        public void DetectsConditionsInHavingClause()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T GROUP BY A HAVING 1 = 1",
                "SELECT A FROM T GROUP BY A HAVING COUNT(*) > 0 OR 1 = 1");
            AssertSelfComparison(
                "SELECT A FROM T GROUP BY A HAVING A = A");
        }

        [Fact]
        public void DetectsConditionsInWhenClause()
        {
            AssertAlwaysTrue(
                "SELECT CASE WHEN 1 = 1 THEN A END FROM T",
                "SELECT CASE WHEN 1 = 1 THEN 1 END FROM T",
                "SELECT CASE WHEN TRUE THEN 1 END FROM T",
                "SELECT CASE A WHEN 1 THEN CASE WHEN TRUE THEN 2 END END FROM T");
            AssertSelfComparison(
                "SELECT CASE WHEN A = 1 OR B = B THEN 1 END FROM T",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED AND T.A = T.A THEN DELETE");
        }

        [Fact]
        public void DoesNotDetectConditionFollowedByOperatorWords()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE TRUE IS FALSE",
                "SELECT A FROM T WHERE 1 = 1 IS NULL",
                "SELECT A FROM T WHERE 'a' = 'a' COLLATE Latin1_General_CS_AS",
                "SELECT A FROM T WHERE A = A IS NULL",
                "SELECT A FROM T WHERE A = A COLLATE Latin1_General_CS_AS");
        }

        [Fact]
        public void DoesNotDetectParenthesizedConditionFollowedByOperators()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE (TRUE) IS FALSE",
                "SELECT A FROM T WHERE ((TRUE)) IS FALSE",
                "SELECT A FROM T WHERE (1 = 1) = FALSE",
                "SELECT A FROM T WHERE (1 = 1) IS NULL",
                "SELECT A FROM T WHERE (A = A) IS NULL");
        }

        [Fact]
        public void DoesNotDetectConditionsThatAreNotAlwaysTrue()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE 1 = 0",
                "SELECT A FROM T WHERE 2 < 1",
                "SELECT A FROM T WHERE 1 <> 1",
                "SELECT A FROM T WHERE 'a' <> 'a'",
                "SELECT A FROM T WHERE FALSE",
                "SELECT A FROM T WHERE TRUE = FALSE",
                "SELECT A FROM T WHERE 1 = TRUE",
                "SELECT A FROM T WHERE 'TRUE' = TRUE");
        }

        [Fact]
        public void DoesNotDetectStringComparisonsThatDependOnCollation()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE 'a' = 'A'",
                "SELECT A FROM T WHERE 'a' <> 'b'",
                "SELECT A FROM T WHERE 'b' > 'a'",
                "SELECT A FROM T WHERE 1 = '1'");
        }

        [Fact]
        public void DoesNotDetectParametersAndColumnsComparedWithLiterals()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE @p = 1",
                "SELECT A FROM T WHERE 1 = @p",
                "SELECT A FROM T WHERE :p = 1",
                "SELECT A FROM T WHERE ? = 1",
                "SELECT A FROM T WHERE $1 = 1",
                "SELECT A FROM T WHERE A = 1",
                "SELECT A FROM T WHERE TRUE_FLAG = 1");
        }

        [Fact]
        public void DoesNotDetectExpressions()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE 1 + 1 = 2",
                "SELECT A FROM T WHERE 1 = 1 + A",
                "SELECT A FROM T WHERE TRUE = A",
                "SELECT A FROM T WHERE TRUE = TRUE + 1",
                "SELECT A FROM T WHERE 1 = 1e3",
                "SELECT A FROM T WHERE 1 < > 2");
        }

        [Fact]
        public void DoesNotDetectConstantOnlyJoinCondition()
        {
            AssertNotDetected(
                "SELECT A FROM T JOIN U ON TRUE",
                "SELECT A FROM T JOIN U ON TRUE = TRUE",
                "SELECT A FROM T JOIN U ON 1 = 1",
                "SELECT A FROM T JOIN U ON (1 = 1)",
                "SELECT A FROM T JOIN U ON 1 = 1 WHERE T.A = 1",
                "SELECT A FROM T LEFT JOIN LATERAL (SELECT B FROM U WHERE U.Id = T.Id) X ON TRUE WHERE T.A = 1",
                "SELECT A FROM T LEFT JOIN U ON TRUE LEFT JOIN V ON V.Id = U.Id",
                "SELECT A FROM T JOIN U USING (Id) JOIN V ON TRUE",
                "SELECT A FROM T STRAIGHT_JOIN U ON TRUE",
                "SELECT A FROM T CROSS JOIN U JOIN V ON TRUE",
                "SELECT A FROM T LEFT HASH JOIN U ON 1 = 1",
                "SELECT A FROM T JOIN U JOIN V ON U.Id = V.Id ON TRUE",
                "MERGE INTO T USING U JOIN V ON TRUE ON T.Id = V.Id WHEN MATCHED THEN DELETE");
        }

        [Fact]
        public void DoesNotDetectConditionAfterNot()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE NOT 1 = 0",
                "SELECT A FROM T WHERE NOT TRUE",
                "SELECT A FROM T WHERE NOT (1 = 1)",
                "SELECT A FROM T WHERE NOT A = A");
        }

        [Fact]
        public void DoesNotDetectSimpleCaseAndCaseResults()
        {
            AssertNotDetected(
                "SELECT CASE IsActive WHEN TRUE THEN 'Yes' ELSE 'No' END FROM T",
                "SELECT CASE IsActive WHEN (TRUE) THEN 1 END FROM T",
                "SELECT CASE A WHEN B = B THEN 1 END FROM T",
                "SELECT CASE (A) WHEN TRUE THEN 1 END FROM T",
                "SELECT CASE A WHEN 1 THEN 'a' WHEN TRUE THEN 'b' END FROM T",
                "SELECT CASE WHEN A = 1 THEN TRUE ELSE TRUE END FROM T",
                "SELECT CASE WHEN A = 1 THEN B = B END FROM T");
        }

        [Fact]
        public void DoesNotDetectOutsideConditionClause()
        {
            AssertNotDetected(
                "SELECT A FROM T",
                "SELECT 1 = 1",
                "SELECT TRUE FROM T",
                "SELECT A = A FROM T",
                "UPDATE T SET A = 1 WHERE B = @b",
                "UPDATE T SET A = (1 = 1) WHERE B = @b",
                "INSERT INTO T (A) VALUES (TRUE)",
                "SELECT A FROM T WHERE B BETWEEN 1 AND 2",
                "SELECT A FROM T WHERE B BETWEEN 1 AND TRUE",
                "SELECT A FROM T WHERE F(TRUE) = 1",
                "SELECT A FROM T WHERE F((TRUE)) = 1",
                "SELECT A FROM T WHERE A IN (TRUE)",
                "SELECT A FROM T WHERE A = (TRUE)",
                "SELECT A FROM T WHERE A = (1 = 1)");
        }

        [Fact]
        public void DoesNotDetectOperatorContinuationsInLaterConditions()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE B = 1 AND (TRUE) IS FALSE",
                "SELECT A FROM T WHERE B = 1 AND (1 = 1) = FALSE",
                "SELECT A FROM T WHERE B = 1 AND A = A + 1",
                "SELECT A FROM T WHERE B = 1 AND A = A COLLATE Latin1_General_CS_AS");
        }

        [Fact]
        public void DoesNotDetectInLiteralsAndComments()
        {
            AssertNotDetected(
                "SELECT 'WHERE 1 = 1' FROM T",
                "SELECT A FROM T -- WHERE 1 = 1",
                "SELECT A FROM T /* WHERE 1 = 1 */",
                "SELECT [WHERE] FROM T",
                "SELECT A AS \"WHERE\" FROM T");
        }

        [Fact]
        public void DetectsSameColumns()
        {
            AssertSelfComparison(
                "SELECT A FROM T WHERE A = A",
                "SELECT A FROM T WHERE A=A AND B = @b",
                "SELECT A FROM T WHERE T.A = T.A",
                "SELECT A FROM T WHERE dbo.T.A = dbo.T.A",
                "SELECT A FROM T WHERE T.FALSE = T.FALSE",
                "SELECT A FROM T WHERE T.TRUE = T.TRUE",
                "SELECT A FROM T WHERE TRUE.A = TRUE.A",
                "SELECT A FROM T WHERE \"A\" = \"A\"",
                "SELECT A FROM T WHERE [A] = [A]",
                "SELECT A FROM T WHERE `A` = `A`",
                "SELECT A FROM T WHERE (A = A)",
                "SELECT A FROM T WHERE A >= A",
                "SELECT A FROM T WHERE A <= A ORDER BY A");
        }

        [Fact]
        public void DetectsSameParameters()
        {
            AssertSelfComparison(
                "SELECT A FROM T WHERE @p = @p",
                "SELECT A FROM T WHERE :p = :p",
                "SELECT A FROM T WHERE $1 = $1");
            AssertReason(ProblematicCommandTextReason.SelfComparison, ParameterBindingMode.Positional, ["SELECT A FROM T WHERE @p = @p"]);
        }

        [Fact]
        public void DoesNotDetectDifferentColumnsAndParameters()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A = B",
                "SELECT A FROM T WHERE A = a",
                "SELECT A FROM T WHERE T.A = A",
                "SELECT A FROM T WHERE T.A = U.A",
                "SELECT A FROM T WHERE \"A\" = A",
                "SELECT A FROM T WHERE @p = @q",
                "SELECT A FROM T WHERE @p = :p");
        }

        [Fact]
        public void DoesNotDetectPositionalPlaceholders()
        {
            // 位置指定のプレースホルダーは、同じ字面でも別々の値が割り当てられる。
            AssertNotDetected("SELECT A FROM T WHERE ? = ?");
            AssertReason(null, ParameterBindingMode.OraclePositional, ["SELECT A FROM T WHERE :p = :p", "SELECT A FROM T WHERE :1 = :1"]);
            AssertReason(ProblematicCommandTextReason.SelfComparison, ParameterBindingMode.OraclePositional, ["SELECT A FROM T WHERE A = A"]);
        }

        [Fact]
        public void DoesNotDetectSelfComparisonsThatAreNeverTrue()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A <> A",
                "SELECT A FROM T WHERE A != A",
                "SELECT A FROM T WHERE A < A",
                "SELECT A FROM T WHERE A > A");
        }

        [Fact]
        public void DoesNotDetectSelfComparisonsInExpressions()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A = A + 1",
                "SELECT A FROM T WHERE A + 1 = A",
                "SELECT A FROM T WHERE F(A) = F(A)",
                "SELECT A FROM T WHERE A = A(1)",
                "SELECT A FROM T WHERE T . A = T . A");
        }

        [Fact]
        public void DetectsDuplicateCondition()
        {
            AssertDuplicateCondition(
                "SELECT A FROM T WHERE A = @a AND A = @a",
                "SELECT A FROM T WHERE FirstName = @name OR FirstName = @name",
                "SELECT A FROM T WHERE A = 1 AND 1 = A",
                "SELECT A FROM T WHERE A = 1 AND A = 1.0",
                "SELECT A FROM T WHERE A = +1 AND A = 1",
                "SELECT A FROM T WHERE A < 10 AND 10 > A",
                "SELECT A FROM T WHERE A <> 1 AND A != 1",
                "SELECT A FROM T WHERE (A = @a) AND (A = @a)",
                "SELECT A FROM T WHERE A = 1 AND (B = 2 OR C = 3) AND A = 1",
                "SELECT A FROM T WHERE A = 1 AND B = CASE WHEN C = 1 THEN 1 ELSE 2 END AND A = 1",
                "SELECT A FROM T WHERE A IS NULL OR A IS NULL",
                "SELECT A FROM T WHERE A IS NOT NULL AND A IS NOT NULL",
                "SELECT A FROM T WHERE A = :p AND A = :p",
                "SELECT A FROM T WHERE A = 'x' OR A = 'x'",
                "SELECT A FROM T WHERE A = TRUE AND A = TRUE",
                "SELECT A FROM T WHERE A = TRUE AND A = true",
                "SELECT * FROM T AS TRUE WHERE TRUE.A = 1 AND TRUE.A = 1",
                "SELECT * FROM T AS TRUE WHERE A = TRUE.B AND A = TRUE.B",
                "SELECT A FROM T WHERE (A < B AND B > A)",
                "SELECT A FROM T JOIN U ON T.K1 = U.K1 AND T.K1 = U.K1",
                "SELECT A FROM T JOIN U ON T.K1 = U.K1 AND U.K1 = T.K1",
                "SELECT A FROM T GROUP BY A HAVING A = 1 AND A = 1",
                "SELECT CASE WHEN A = 1 OR A = 1 THEN 1 END FROM T");
        }

        [Fact]
        public void DetectsContradictoryCondition()
        {
            AssertContradictoryCondition(
                "SELECT A FROM T WHERE Status = 1 AND Status = 2",
                "SELECT A FROM T WHERE Status = 1 AND 2 = Status",
                "SELECT A FROM T WHERE Status = 1 AND Status = 1.5",
                "SELECT A FROM T WHERE Status = 'open' AND Status = 'closed'",
                "SELECT A FROM T WHERE A = TRUE AND A = FALSE",
                "SELECT A FROM T WHERE A = FALSE AND TRUE = A",
                "SELECT * FROM T AS TRUE WHERE TRUE.A = 1 AND TRUE.A = 2",
                "SELECT A FROM T WHERE A = @a AND A <> @a",
                "SELECT A FROM T WHERE A = @a AND A != @a",
                "SELECT A FROM T WHERE A = @a AND @a <> A",
                "SELECT A FROM T WHERE A = B AND B <> A",
                "SELECT A FROM T WHERE A = 1 AND A > 1",
                "SELECT A FROM T WHERE A = 1 AND A < 1",
                "SELECT A FROM T WHERE A < 1 AND A > 1",
                "SELECT A FROM T WHERE A < 1 AND A >= 1",
                "SELECT A FROM T WHERE A > 1 AND A <= 1",
                "SELECT A FROM T WHERE (A = 1) AND (A = 2)",
                "SELECT A FROM T WHERE ((A = 1)) AND A = 2",
                "SELECT A FROM T WHERE A = 1 AND (B = 2 OR C = 3) AND A = 2",
                "SELECT A FROM T WHERE A IS NULL AND A IS NOT NULL",
                "SELECT A FROM T WHERE A IS NOT NULL AND A IS NULL",
                "SELECT A FROM T JOIN U ON T.A = 1 AND T.A = 2",
                "SELECT A FROM T GROUP BY A HAVING A = 1 AND A = 2",
                "SELECT CASE WHEN A = 1 AND A = 2 THEN 1 END FROM T",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED AND T.Status = 1 AND T.Status = 2 THEN DELETE");
        }

        [Fact]
        public void DoesNotDetectUnrelatedOrCompatibleConditions()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE Status = 1 OR Status = 2",
                "SELECT A FROM T WHERE A = @a OR A <> @a",
                "SELECT A FROM T WHERE A IS NULL OR A IS NOT NULL",
                "SELECT A FROM T WHERE A = 1 AND A >= 1",
                "SELECT A FROM T WHERE A <= 1 AND A >= 1",
                "SELECT A FROM T WHERE A <> 1 AND A > 1",
                "SELECT A FROM T WHERE A <> 1 AND A <> 2",
                "SELECT A FROM T WHERE A = 'a' AND A = 'A'",
                "SELECT A FROM T WHERE A = 'a' AND A = 'a '",
                "SELECT A FROM T WHERE A = 'ア' AND A = 'ｱ'",
                "SELECT A FROM T WHERE A = 'e' AND A = 'é'",
                "SELECT A FROM T WHERE A = 1 AND A = '1'",
                "SELECT A FROM T WHERE A = TRUE AND A = 1",
                "SELECT A FROM T WHERE A = 1 AND a = 1",
                "SELECT A FROM T WHERE T.A = 1 AND A = 1",
                "SELECT A FROM T WHERE A = ? AND A = ?",
                "SELECT A FROM T WHERE (A = 1 AND B = 2) OR (A = 1 AND C = 3)",
                "SELECT A FROM T WHERE (A = 1 OR B = 2) AND A = 2",
                "SELECT A FROM T WHERE A = 1 AND (A = 2 OR B = 3)",
                "SELECT A FROM T WHERE NOT A = 1 AND NOT A = 2",
                "SELECT A FROM T WHERE A = 1 AND NOT A = 1",
                "SELECT A FROM T WHERE A = 1 AND A = 1 + B",
                "SELECT A FROM T WHERE (A = 1) IS FALSE AND A = 2",
                "SELECT A FROM T WHERE A = 1 AND B BETWEEN 1 AND 2",
                "SELECT A FROM T WHERE A = 1 AND B = 2; SELECT A FROM T WHERE A = 1 AND C = 3",
                "SELECT A FROM T WHERE A = 1 AND B = 2 GROUP BY A HAVING A = 1 AND C = 3",
                "SELECT A FROM T WHERE 1 = 0 AND 1 = 0",
                "SELECT CASE A WHEN 1 THEN 1 END FROM T",
                "SELECT A FROM T GROUP BY A HAVING MAX(B) > 1 AND MAX(B) > 1");
            AssertReason(null, ParameterBindingMode.OraclePositional, [
                "SELECT A FROM T WHERE A = :p AND A = :p",
                "SELECT A FROM T WHERE A = :p AND A <> :p"]);
        }

        [Fact]
        public void DetectsMixedAndOr()
        {
            AssertMixedAndOr(
                "SELECT A FROM T WHERE A = 1 AND B = 2 OR C = 3",
                "SELECT A FROM T WHERE A = 1 OR B = 2 AND C = 3",
                "select a from t where a = 1 and b = 2 or c = 3",
                "SELECT A FROM T WHERE (A = 1 AND B = 2 OR C = 3)",
                "SELECT A FROM T WHERE D = 4 AND (A = 1 AND B = 2 OR C = 3)",
                "SELECT A FROM T WHERE (A = 1 OR B = 2) AND C = 3 OR D = 4",
                "SELECT A FROM T WHERE A = 1\r\n  AND B = 2\r\n   OR C = 3",
                "SELECT A FROM T GROUP BY A HAVING COUNT(*) > 1 AND MAX(B) = 2 OR MIN(B) = 0",
                "SELECT A FROM T JOIN U ON T.A = U.A AND U.B = 1 OR U.C = 2",
                "SELECT CASE WHEN A = 1 OR B = 2 AND C = 3 THEN 1 END FROM T",
                "SELECT A FROM T WHERE B IN (SELECT B FROM U WHERE C = 1 AND D = 2 OR E = 3)",
                "UPDATE T SET A = 1 WHERE B = 2 AND C = 3 OR D = 4",
                "DELETE FROM T WHERE B = 2 OR C = 3 AND D = 4",
                "SELECT A FROM T WHERE B BETWEEN 1 AND 2 AND C = 3 OR D = 4");
        }

        [Fact]
        public void DoesNotDetectAndOrSeparatedByParentheses()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE (A = 1 AND B = 2) OR C = 3",
                "SELECT A FROM T WHERE A = 1 AND (B = 2 OR C = 3)",
                "SELECT A FROM T WHERE (A = 1 OR B = 2) AND (C = 3 OR D = 4)",
                "SELECT A FROM T WHERE A = 1 AND B = 2 AND C = 3",
                "SELECT A FROM T WHERE A = 1 OR B = 2 OR C = 3",
                "SELECT A FROM T WHERE A = 1 AND B IN (SELECT B FROM U WHERE C = 1 OR D = 2)",
                "SELECT A FROM T WHERE CASE WHEN A = 1 OR B = 2 THEN 1 END = 1 AND C = 3");
        }

        [Fact]
        public void DoesNotDetectAndOfBetween()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE B BETWEEN 1 AND 2 OR C = 3",
                "SELECT A FROM T WHERE B NOT BETWEEN 1 AND 2 OR C BETWEEN 3 AND 4",
                "SELECT A FROM T WHERE B BETWEEN SYMMETRIC 2 AND 1 OR C = 3");
        }

        [Fact]
        public void DoesNotDetectAndOrInDifferentClauses()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A = 1 AND B = 2 GROUP BY A HAVING COUNT(*) > 1 OR MAX(B) = 2",
                "SELECT A FROM T JOIN U ON T.A = U.A AND T.B = U.B JOIN V ON V.A = T.A OR V.B = T.B",
                "SELECT A FROM T JOIN U ON T.A = U.A AND T.B = U.B WHERE T.C = 1 OR T.D = 2",
                "SELECT CASE WHEN A = 1 AND B = 2 THEN 1 WHEN C = 3 OR D = 4 THEN 2 END FROM T",
                "SELECT A FROM T WHERE A = 1 AND B = 2; SELECT A FROM T WHERE C = 3 OR D = 4",
                "SELECT A FROM T WHERE A = 1 AND B = 2 UNION SELECT A FROM U WHERE C = 3 OR D = 4",
                "SELECT A FROM T WHERE A = 'x AND y' OR B = 2",
                "SELECT A FROM T WHERE A = 1 OR B = 2 -- AND C = 3");
        }

        [Fact]
        public void DetectsNullComparisons()
        {
            AssertNullComparison(
                "SELECT A FROM T WHERE A = NULL",
                "SELECT A FROM T WHERE A=NULL",
                "SELECT A FROM T WHERE A <> NULL",
                "SELECT A FROM T WHERE A != NULL",
                "SELECT A FROM T WHERE A > NULL",
                "SELECT A FROM T WHERE A >= null",
                "SELECT A FROM T WHERE NULL = A",
                "SELECT A FROM T WHERE NULL = NULL");
        }

        [Fact]
        public void DetectsParenthesizedNullComparisons()
        {
            AssertNullComparison(
                "SELECT A FROM T WHERE A = (NULL)",
                "SELECT A FROM T WHERE A <> ((NULL))",
                "SELECT A FROM T WHERE (NULL) = A",
                "SELECT A FROM T WHERE (( /* comment */ NULL )) >= A",
                "SELECT A FROM T WHERE B = 1 AND (NULL) = A",
                "SELECT A FROM T WHERE F((NULL) = A) = 1");
        }

        [Fact]
        public void DetectsNullComparisonsInAnyCondition()
        {
            AssertNullComparison(
                "SELECT A FROM T WHERE B = @b AND A = NULL",
                "SELECT A FROM T WHERE (B = @b OR A = NULL)",
                "SELECT A FROM T WHERE B IN (SELECT B FROM U WHERE C = NULL)",
                "SELECT A FROM T WHERE B = CASE WHEN C = 1 THEN 1 END AND A = NULL",
                "SELECT A FROM T GROUP BY A HAVING MAX(B) = NULL",
                "SELECT A FROM T JOIN U ON T.A = U.A AND U.B = NULL",
                "SELECT CASE WHEN A = NULL THEN 1 END FROM T",
                "UPDATE T SET A = 1 WHERE B = NULL",
                "DELETE FROM T WHERE A = NULL",
                "MERGE INTO T USING U ON T.A = U.A WHEN MATCHED AND T.B = NULL THEN DELETE");
        }

        [Fact]
        public void DetectsNullComparisonsAfterIsDistinctFrom()
        {
            // IS [NOT] DISTINCT FROM の FROM で、条件の外とみなさない。
            AssertNullComparison(
                "SELECT A FROM T WHERE A IS DISTINCT FROM B AND C = NULL",
                "SELECT A FROM T WHERE A IS NOT DISTINCT FROM NULL AND C = NULL");
        }

        [Fact]
        public void DetectsCaseWhenNull()
        {
            AssertNullComparison(
                "SELECT CASE A WHEN NULL THEN 1 END FROM T",
                "SELECT CASE A WHEN null THEN 1 END FROM T",
                "SELECT CASE A WHEN 1 THEN 'a' WHEN NULL THEN 'b' END FROM T",
                "SELECT CASE WHEN NULL THEN 1 END FROM T",
                "SELECT CASE A WHEN (NULL) THEN 1 END FROM T",
                "SELECT CASE A WHEN ((NULL)) THEN 1 END FROM T",
                "SELECT CASE A WHEN (( /* comment */ NULL )) THEN 1 END FROM T",
                "SELECT CASE WHEN (NULL) THEN 1 END FROM T",
                "SELECT CASE A WHEN 1, NULL THEN 1 END FROM T",
                "SELECT CASE A WHEN NULL, 1 THEN 1 END FROM T",
                "SELECT CASE A WHEN 1, NULL, 2 THEN 1 END FROM T",
                "SELECT CASE A WHEN 1, (NULL) THEN 1 END FROM T",
                "SELECT CASE A WHEN (1), (NULL) THEN 1 END FROM T",
                "SELECT CASE A WHEN (1, 2), NULL THEN 1 END FROM T",
                "SELECT CASE A WHEN 1 THEN CASE B WHEN NULL THEN 2 END END FROM T",
                "SELECT CASE A WHEN CASE B WHEN 1 THEN 2 END, NULL THEN 3 END FROM T",
                "SELECT CASE A WHEN (CASE B WHEN NULL THEN 1 END) THEN 2 END FROM T");
        }

        [Fact]
        public void DetectsCaseWhenNullInAnyClause()
        {
            AssertNullComparison(
                "SELECT A FROM T WHERE CASE A WHEN NULL THEN 1 ELSE 0 END = 1",
                "SELECT A FROM T ORDER BY CASE A WHEN NULL THEN 0 ELSE 1 END",
                "UPDATE T SET A = CASE B WHEN NULL THEN 1 ELSE 2 END WHERE C = 1",
                "SELECT A FROM T GROUP BY A HAVING MAX(CASE B WHEN NULL THEN 1 END) = 1",
                "SELECT A FROM T JOIN U ON T.A = CASE U.A WHEN NULL THEN 1 ELSE U.A END");
        }

        [Fact]
        public void DetectsNullInInList()
        {
            AssertNullComparison(
                "SELECT A FROM T WHERE A IN (NULL)",
                "SELECT A FROM T WHERE A NOT IN (NULL)",
                "SELECT A FROM T WHERE A in (null)",
                "SELECT A FROM T WHERE A IN (1, NULL)",
                "SELECT A FROM T WHERE A IN (NULL, 1)",
                "SELECT A FROM T WHERE A IN (1, NULL, 2)",
                "SELECT A FROM T WHERE A NOT IN (1, 2, NULL)",
                "SELECT A FROM T WHERE A NOT IN ('a', NULL)",
                "SELECT A FROM T WHERE A IN ((NULL))",
                "SELECT A FROM T WHERE A IN (1, (NULL), 2)",
                "SELECT A FROM T WHERE A IN ((( /* comment */ NULL )))",
                "SELECT A FROM T WHERE A IN ((NULL), 1)",
                "SELECT A FROM T WHERE A IN ((SELECT 1), NULL)",
                "SELECT A FROM T WHERE A IN (CASE WHEN B = 1 THEN 1 END, NULL)",
                "SELECT A FROM T WHERE A IN (F(1), NULL)",
                "SELECT A FROM T WHERE A IN (SELECT B FROM U WHERE C IN (1, NULL))",
                "SELECT A FROM T WHERE A IN (1, B IN (2, NULL))",
                "SELECT A FROM T WHERE A IN (B IN (NULL))");
        }

        [Fact]
        public void DetectsNullInInListInAnyCondition()
        {
            AssertNullComparison(
                "SELECT A FROM T GROUP BY A HAVING MAX(B) IN (1, NULL)",
                "SELECT A FROM T JOIN U ON T.A = U.A AND U.B NOT IN (1, NULL)",
                "SELECT CASE WHEN A IN (1, NULL, 2) THEN 1 END FROM T",
                "UPDATE T SET A = 1 WHERE B IN (1, NULL)",
                "DELETE FROM T WHERE A NOT IN (NULL)",
                "MERGE INTO T USING U ON T.A = U.A WHEN MATCHED AND T.B IN (1, NULL) THEN DELETE");
        }

        [Fact]
        public void DoesNotDetectNullInFunctionOrArray()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE F(NULL) = A",
                "SELECT A FROM T WHERE F((NULL)) = A",
                "SELECT A FROM T WHERE \"F\" (NULL) = A",
                "SELECT A FROM T WHERE A = F((NULL))",
                "SELECT A FROM T WHERE ARRAY[NULL] = ARRAY[1]",
                "SELECT A FROM T WHERE (NULL) <=> A",
                "SELECT A FROM T WHERE A <=> ((NULL))",
                "SELECT A FROM T WHERE (:null) = A");
        }

        [Fact]
        public void DoesNotDetectNullAssignments()
        {
            AssertNotDetected(
                "UPDATE T SET A = NULL WHERE B = @b",
                "UPDATE T SET A = (SELECT B FROM U WHERE C = 1), B = NULL WHERE D = @d",
                "INSERT INTO T (A) VALUES (NULL)",
                "INSERT INTO T (A) VALUES (1) ON DUPLICATE KEY UPDATE A = NULL",
                "INSERT INTO T (A) VALUES (1) ON CONFLICT (A) DO UPDATE SET B = NULL",
                "MERGE INTO T USING U ON T.A = U.A WHEN MATCHED THEN UPDATE SET B = NULL",
                "SELECT CASE WHEN A = 1 THEN NULL ELSE NULL END FROM T WHERE B = @b",
                "SELECT A FROM T WHERE B = CASE WHEN C = 1 THEN NULL END",
                "EXEC P @a = NULL",
                "DECLARE @a INT = NULL",
                "SET @a = NULL",
                "SELECT NULL");
        }

        [Fact]
        public void DoesNotDetectCorrectNullChecks()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A IS NULL",
                "SELECT A FROM T WHERE A IS NOT NULL",
                "SELECT A FROM T WHERE A <=> NULL",
                "SELECT A FROM T WHERE A IS NOT DISTINCT FROM NULL",
                "SELECT A FROM T WHERE COALESCE(A, NULL) = 1",
                "SELECT A FROM T WHERE NULLIF(A, 0) = 1",
                "SELECT A FROM T WHERE A = 'NULL'",
                "SELECT A FROM T WHERE A = \"NULL\"",
                "SELECT A FROM T WHERE A = 1 -- = NULL",
                "SELECT A FROM T WHERE :null = 1",
                "SELECT A FROM T WHERE A = :null",
                "SELECT A FROM T WHERE @null = 1");
        }

        [Fact]
        public void DoesNotDetectValidNullInCase()
        {
            AssertNotDetected(
                "SELECT CASE WHEN A IS NULL THEN 1 END FROM T",
                "SELECT CASE WHEN A IS NOT NULL THEN 1 END FROM T",
                "SELECT CASE WHEN F(NULL) THEN 1 END FROM T",
                "SELECT CASE WHEN F((NULL)) THEN 1 END FROM T",
                "SELECT CASE WHEN F(1, NULL) THEN 1 END FROM T",
                "SELECT CASE WHEN F(1, NULL, 2) THEN 1 END FROM T",
                "SELECT CASE A WHEN COALESCE(B, NULL) THEN 1 END FROM T",
                "SELECT CASE A WHEN (SELECT NULL) THEN 1 END FROM T",
                "SELECT CASE A WHEN ARRAY[NULL] THEN 1 END FROM T",
                "SELECT CASE A WHEN ARRAY[(NULL)] THEN 1 END FROM T",
                "SELECT CASE A WHEN (1, NULL) THEN 1 END FROM T",
                "SELECT CASE A WHEN (1, NULL, 2) THEN 1 END FROM T",
                "SELECT CASE A WHEN (1, (NULL), 2) THEN 1 END FROM T",
                "SELECT CASE A WHEN NULL + 1 THEN 1 END FROM T",
                "SELECT CASE WHEN NULL IS NULL THEN 1 END FROM T",
                "SELECT CASE A WHEN 1 THEN NULL ELSE NULL END FROM T",
                "SELECT CASE A WHEN :null THEN 1 END FROM T",
                "SELECT CASE A WHEN 'NULL' THEN 1 END FROM T",
                "SELECT CASE A WHEN \"NULL\" THEN 1 END FROM T");
        }

        [Fact]
        public void DoesNotDetectValidNullInInList()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A IN (1, 2)",
                "SELECT A FROM T WHERE A IN (SELECT NULL FROM U)",
                "SELECT A FROM T WHERE A IN ((SELECT NULL FROM U))",
                "SELECT A FROM T WHERE A IN (VALUES (NULL))",
                "SELECT A FROM T WHERE A IN (F(NULL))",
                "SELECT A FROM T WHERE A IN (F((NULL)))",
                "SELECT A FROM T WHERE A IN (COALESCE(B, NULL))",
                "SELECT A FROM T WHERE A IN (1, F(1, NULL))",
                "SELECT A FROM T WHERE A IN (CAST(NULL AS INT))",
                "SELECT A FROM T WHERE A IN (ARRAY[NULL])",
                "SELECT A FROM T WHERE A IN (ARRAY[(NULL)])",
                "SELECT A FROM T WHERE (A, B) IN ((1, NULL))",
                "SELECT A FROM T WHERE (A, B) IN ((1, NULL), (2, 3))",
                "SELECT A FROM T WHERE (A, B) IN ((1, (NULL)))",
                "SELECT A FROM T WHERE A IN (NULL + 1)",
                "SELECT A FROM T WHERE A IN (1 + (NULL))",
                "SELECT A FROM T WHERE A IN ((NULL) + 1)",
                "SELECT A FROM T WHERE A IN (CASE WHEN B = 1 THEN NULL END)",
                "SELECT A FROM T WHERE A IN ('NULL')",
                "SELECT A FROM T WHERE A IN (\"NULL\")",
                "SELECT A FROM T WHERE A IN (:null)",
                "SELECT A FROM T WHERE A IN (@null)",
                "SELECT A FROM T WHERE A = :in AND (NULL)",
                "SELECT A FROM T WHERE :in (NULL)",
                "SELECT A IN (1, NULL) FROM T");
        }

        [Fact]
        public void DetectsUpdateAndDeleteWithoutWhere()
        {
            AssertMissingWhereClause(
                "UPDATE T SET A = 1",
                "update t set a = 1",
                "UPDATE T SET A = NULL",
                "DELETE FROM T",
                "DELETE T",
                "DELETE FROM T;",
                "UPDATE T SET A = (SELECT B FROM U WHERE C = 1)",
                "DELETE FROM T RETURNING A",
                "UPDATE TOP (10) T SET A = 1",
                "WITH X AS (SELECT A FROM U WHERE B = 1) DELETE FROM T",
                "SELECT A FROM T WHERE B = 1; DELETE FROM T",
                "DELETE FROM T WHERE A = 1; UPDATE T SET A = 1");
        }

        [Fact]
        public void DetectsUpdateAndDeleteWithoutJoinCondition()
        {
            // 結合条件のない結合は、すべての行が対象になる。
            AssertMissingWhereClause(
                "DELETE FROM T USING U",
                "UPDATE T SET A = U.A FROM U",
                "UPDATE T SET A = 1 FROM T CROSS JOIN U");
        }

        [Fact]
        public void DetectsUpdateAndDeleteWithOnlyOuterJoinCondition()
        {
            // 外部結合の ON は、結合されない側の行も残すため絞り込みにならない。
            AssertMissingWhereClause(
                "UPDATE T SET A = 1 FROM T LEFT JOIN U ON T.B = U.B",
                "DELETE T FROM T LEFT OUTER JOIN U ON T.B = U.B",
                "UPDATE T SET A = 1 FROM U RIGHT JOIN T ON T.B = U.B",
                "UPDATE T SET A = 1 FROM T FULL OUTER JOIN U ON T.B = U.B",
                "UPDATE T LEFT JOIN U ON T.B = U.B SET T.A = 1");
        }

        [Fact]
        public void DetectsUpdateAndDeleteWithOnlyOuterJoinConditionWithJoinHint()
        {
            AssertMissingWhereClause(
                "UPDATE T SET A = 1 FROM T LEFT HASH JOIN U ON T.B = U.B",
                "DELETE T FROM T LEFT OUTER MERGE JOIN U ON T.B = U.B",
                "UPDATE T SET A = 1 FROM U RIGHT LOOP JOIN T ON T.B = U.B",
                "UPDATE T SET A = 1 FROM T FULL OUTER REMOTE JOIN U ON T.B = U.B");
        }

        [Fact]
        public void DetectsUpdateAndDeleteFollowedByStatementWithoutSemicolon()
        {
            // 次の文の WHERE は、 UPDATE / DELETE の対象を絞り込まない。
            AssertMissingWhereClause(
                "UPDATE T SET A = 1 SELECT A FROM T WHERE B = 1",
                "DELETE FROM T INSERT INTO T (A) SELECT A FROM U WHERE B = 1",
                "UPDATE T SET A = 1 UPDATE U SET A = 1 WHERE B = 1",
                "DELETE FROM T MERGE INTO U USING V ON U.A = V.A WHEN MATCHED THEN DELETE");
        }

        [Fact]
        public void DetectsUpdateAndDeleteInCommonTableExpression()
        {
            AssertMissingWhereClause(
                "WITH X AS (DELETE FROM T RETURNING *) SELECT * FROM X WHERE A = 1",
                "WITH X AS (SELECT A FROM U WHERE B = 1), Y AS (UPDATE T SET A = 1 RETURNING *) SELECT * FROM Y",
                "WITH X AS MATERIALIZED (DELETE FROM T RETURNING *) SELECT * FROM X",
                "WITH X AS NOT MATERIALIZED (DELETE FROM T RETURNING *) SELECT * FROM X");
        }

        [Fact]
        public void DoesNotDetectUpdateAndDeleteWithFilter()
        {
            AssertNotDetected(
                "UPDATE T SET A = 1 WHERE B = @b",
                "DELETE FROM T WHERE A = @a",
                "UPDATE T SET A = 1 WHERE CURRENT OF C",
                "UPDATE T SET A = (SELECT B FROM U) WHERE C = @c",
                "UPDATE T SET A = U.A FROM T JOIN U ON T.B = U.B",
                "UPDATE T JOIN U ON T.B = U.B SET T.A = U.A",
                "DELETE T FROM T INNER JOIN U ON T.B = U.B",
                "WITH X AS (SELECT A FROM U) DELETE FROM T WHERE A IN (SELECT A FROM X)",
                "WITH X AS (DELETE FROM T WHERE A = 1 RETURNING *) SELECT * FROM X",
                "UPDATE T WITH (ROWLOCK) SET A = 1 WHERE B = 1",
                "UPDATE T SET A = 1 WHERE B = 1 SELECT A FROM T");
        }

        [Fact]
        public void DoesNotDetectUpdateAndDeleteWithInnerJoinOrWhereWithOuterJoin()
        {
            AssertNotDetected(
                "UPDATE T SET A = 1 FROM T INNER JOIN U ON T.B = U.B LEFT JOIN V ON U.C = V.C",
                "UPDATE T SET A = 1 FROM T LEFT JOIN U ON T.B = U.B WHERE U.B IS NULL",
                "DELETE T FROM T LEFT MERGE JOIN U ON T.B = U.B WHERE U.C = 1",
                "UPDATE T SET A = 1 FROM T INNER HASH JOIN U ON T.B = U.B");
        }

        [Fact]
        public void DetectsAndInSetClause()
        {
            AssertAndInSetClause(
                "UPDATE T SET A = 1 AND B = 2 WHERE Id = @id",
                "update t set a = 1 and b = 2 where id = @id",
                "UPDATE T SET A = @a AND B = @b WHERE Id = @id",
                "UPDATE T SET A = 1, B = 2 AND C = 3 WHERE Id = @id",
                "UPDATE TOP (10) T WITH (ROWLOCK) SET A = 1 AND B = 2 WHERE Id = @id",
                "UPDATE T JOIN U ON T.Id = U.Id SET T.A = 1 AND T.B = 2",
                "UPDATE T SET A = CASE WHEN X = 1 AND Y = 2 THEN 1 END AND B = 2 WHERE Id = @id",
                "UPDATE T SET A = (SELECT B FROM U WHERE C = 1 AND D = 2) AND E = 3 WHERE Id = @id",
                "UPDATE T SET (A, B) = (1, 2), C = 3 AND D = 4 WHERE Id = @id",
                "UPDATE T SET Output = 1 AND B = 2 WHERE Id = @id",
                "UPDATE T SET A = Output AND B = 2 WHERE Id = @id",
                "UPDATE T SET A = B IS DISTINCT FROM C AND D = 1 WHERE Id = @id",
                "WITH X AS (SELECT Id FROM U) UPDATE T SET A = 1 AND B = 2 WHERE Id IN (SELECT Id FROM X)",
                "WITH X AS (UPDATE T SET A = 1 AND B = 2 WHERE Id = @id RETURNING *) SELECT * FROM X",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED THEN UPDATE SET A = 1 AND B = 2",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON CONFLICT (Id) DO UPDATE SET A = 1 AND B = 2",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON DUPLICATE KEY UPDATE A = 1 AND B = 2");
        }

        [Fact]
        public void DoesNotDetectValidAndInUpdateStatements()
        {
            AssertNotDetected(
                "UPDATE T SET A = 1, B = 2 WHERE C = 3 AND D = 4",
                "UPDATE T SET Flag = (A = 1 AND B = 2) WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN X = 1 AND Y = 2 THEN 1 ELSE 0 END WHERE Id = @id",
                "UPDATE T SET A = (SELECT B FROM U WHERE C = 1 AND D = 2) WHERE Id = @id",
                "UPDATE T SET InRange = X BETWEEN 1 AND 10 WHERE Id = @id",
                "UPDATE T SET A = U.A FROM U JOIN V ON U.Id = V.Id AND U.Key = V.Key WHERE T.Id = U.Id",
                "UPDATE T JOIN U ON T.Id = U.Id AND T.Key = U.Key SET T.A = 1, T.B = 2",
                "UPDATE T SET A = 1 OUTPUT INSERTED.A WHERE B = 1 AND C = 2",
                "UPDATE T SET A = 1 WHERE B = 1 RETURNING C = 1 AND D = 2",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED THEN UPDATE SET A = 1 WHEN NOT MATCHED AND U.B = 1 THEN INSERT (A) VALUES (U.A)",
                "SET @a = 1 AND 2",
                "SET NOCOUNT ON; SELECT A FROM T WHERE B = 1 AND C = 2",
                "ALTER TABLE T ADD FOREIGN KEY (A) REFERENCES U (A) ON UPDATE SET NULL",
                "SELECT A FROM T WHERE B = 1 AND C = 2 FOR UPDATE",
                "UPDATE T SET A = 'x AND y' WHERE Id = @id",
                "UPDATE T SET A = 1 -- AND B = 2\r\nWHERE Id = @id",
                "UPDATE T SET A = :and WHERE Id = @id",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON DUPLICATE KEY UPDATE A = 1, B = (C = 1 AND D = 2)",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON CONFLICT (Id) DO UPDATE SET A = 1 WHERE T.B = 2 AND T.C = 3",
                "CREATE TRIGGER trg ON T AFTER INSERT, UPDATE AS SET NOCOUNT ON IF @a = 1 AND @b = 2 SELECT 1",
                "CREATE TRIGGER trg ON T INSTEAD OF UPDATE AS SET NOCOUNT ON IF @a = 1 AND @b = 2 SELECT 1",
                "CREATE TRIGGER trg AFTER UPDATE ON T FOR EACH ROW SET @x = 1 AND 2",
                "CREATE TRIGGER trg BEFORE UPDATE ON T FOR EACH ROW SET NEW.A = NEW.B AND NEW.C",
                "GRANT SELECT, UPDATE ON T TO u SET @x = 1 AND 2",
                "SELECT A FROM T FOR NO KEY UPDATE SET @x = 1 AND 2");
        }

        [Fact]
        public void DetectsDuplicateColumnInSetClause()
        {
            AssertDuplicateColumnInSetClause(
                "UPDATE T SET A = 1, A = 2 WHERE Id = @id",
                "UPDATE T SET A = @a, B = @b, A = @c WHERE Id = @id",
                "UPDATE T SET T.A = 1, T.A = 2 WHERE Id = @id",
                "UPDATE T SET \"A\" = 1, \"A\" = 2 WHERE Id = @id",
                "UPDATE T SET [A] = 1, [A] = 2 WHERE Id = @id",
                "UPDATE T SET `A` = 1, `A` = 2 WHERE Id = @id",
                "UPDATE T SET T.[A] = 1, T.[A] = 2 WHERE Id = @id",
                "UPDATE T SET T.TRUE = 1, T.TRUE = 2 WHERE Id = @id",
                "UPDATE T SET A = 1, A += 2 WHERE Id = @id",
                "UPDATE T SET A += 1, A += 2 WHERE Id = @id",
                "UPDATE T SET Output = 1, Output = 2 WHERE Id = @id",
                "UPDATE T SET A = Output, A = 2 WHERE Id = @id",
                "UPDATE T SET (A, A) = (1, 2) WHERE Id = @id",
                "UPDATE T SET (A, B) = (1, 2), A = 3 WHERE Id = @id",
                "UPDATE T SET A = 1, (B, A) = (2, 3) WHERE Id = @id",
                "UPDATE T SET A = CASE WHEN X = 1 THEN 1 ELSE 2 END, A = 3 WHERE Id = @id",
                "UPDATE T SET A = COALESCE(B, C), A = 2 WHERE Id = @id",
                "UPDATE T SET A = (SELECT B FROM U WHERE C = 1), A = 2 WHERE Id = @id",
                "UPDATE TOP (10) T WITH (ROWLOCK) SET A = 1, A = 2 WHERE Id = @id",
                "UPDATE T JOIN U ON T.Id = U.Id SET T.A = 1, T.A = 2",
                "WITH X AS (UPDATE T SET A = 1, A = 2 WHERE Id = @id RETURNING *) SELECT * FROM X",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED THEN UPDATE SET A = 1, A = 2",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON CONFLICT (Id) DO UPDATE SET A = 1, A = 2",
                "INSERT INTO T (Id, A, B) VALUES (1, 2, 3) ON DUPLICATE KEY UPDATE A = 1, B = 2, A = 3");
        }

        [Fact]
        public void DoesNotDetectNonDuplicateAssignmentsInSetClause()
        {
            AssertNotDetected(
                "UPDATE T SET A = 1, B = 2 WHERE Id = @id",
                "UPDATE T SET A = A + 1 WHERE Id = @id",
                "UPDATE T SET A = COALESCE(B, A), B = 2 WHERE Id = @id",
                "UPDATE T SET A = 1, a = 2 WHERE Id = @id",
                "UPDATE T SET \"A\" = 1, A = 2 WHERE Id = @id",
                "UPDATE T SET T.A = 1, A = 2 WHERE Id = @id",
                "UPDATE T1 JOIN T2 ON T1.Id = T2.Id SET T1.A = 1, T2.A = 2",
                "UPDATE T SET (A, B) = (1, 2), C = 3 WHERE Id = @id",
                "UPDATE T SET Arr[1] = 10, Arr[2] = 20 WHERE Id = @id",
                "UPDATE T SET XmlCol.modify('delete /a'), XmlCol.modify('delete /b') WHERE Id = @id",
                "UPDATE T SET (Comp).X = 1, (Comp).Y = 2 WHERE Id = @id",
                "UPDATE T SET @x = 1, @x = @x + 1, A = @x WHERE Id = @id",
                "UPDATE T SET A = 1 WHERE A = 2",
                "UPDATE T SET A = 1 OUTPUT B = INSERTED.B, A = DELETED.A WHERE Id = @id",
                "UPDATE T SET A = 1 WHERE Id = 1; UPDATE T SET A = 2 WHERE Id = 2",
                "WITH X AS (UPDATE T SET A = 1 WHERE Id = 1 RETURNING Id) UPDATE U SET A = 2 WHERE Id IN (SELECT Id FROM X)",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED AND U.Flag = 1 THEN UPDATE SET A = 1 WHEN MATCHED AND U.Flag = 2 THEN UPDATE SET A = 2");
        }

        [Fact]
        public void DoesNotDetectUpdateAndDeleteKeywordsInOtherStatements()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE B = @b FOR UPDATE",
                "INSERT INTO T (A) VALUES (1) ON DUPLICATE KEY UPDATE A = 2",
                "INSERT INTO T (A) VALUES (1) ON CONFLICT (A) DO UPDATE SET B = 2",
                "MERGE INTO T USING U ON T.A = U.A WHEN MATCHED THEN UPDATE SET B = U.B WHEN NOT MATCHED BY SOURCE THEN DELETE",
                "ALTER TABLE T ADD FOREIGN KEY (A) REFERENCES U (A) ON DELETE CASCADE ON UPDATE CASCADE",
                "GRANT UPDATE, DELETE ON T TO U",
                "UPDATE STATISTICS T",
                "SELECT 'DELETE FROM T' FROM U WHERE A = @a",
                "SELECT A FROM T WHERE B = @b -- DELETE FROM T",
                "INSERT INTO T (A) VALUES (1)");
        }

        [Fact]
        public void DetectsStringLiteralInOrderBy()
        {
            AssertStringLiteralInOrderOrGroupBy(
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
                "SELECT A FROM T ORDER BY CASE WHEN A = 1 THEN 'a' END, 'CreatedAt'");
        }

        [Fact]
        public void DetectsStringLiteralInGroupBy()
        {
            AssertStringLiteralInOrderOrGroupBy(
                "SELECT A FROM T GROUP BY 'Category'",
                "SELECT A FROM T GROUP BY A, 'Category'",
                "SELECT A FROM T GROUP BY T.Range, 'Category'",
                "SELECT A FROM T GROUP BY ('Category') HAVING COUNT(*) > 1",
                "SELECT A FROM T GROUP BY ALL (('Category'))",
                "SELECT A FROM T GROUP BY DISTINCT 'Category'",
                "SELECT A FROM T GROUP BY 'Category' ORDER BY A",
                "SELECT A FROM T GROUP BY A ORDER BY 'Category';");
        }

        [Fact]
        public void DetectsStringLiteralInNestedOrderBy()
        {
            AssertStringLiteralInOrderOrGroupBy(
                "SELECT ROW_NUMBER() OVER (ORDER BY 'Id') FROM T",
                "SELECT ROW_NUMBER() OVER (PARTITION BY A ORDER BY 'Id' DESC) FROM T",
                "SELECT ROW_NUMBER() OVER (ORDER BY 'Id' ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) FROM T",
                "SELECT STRING_AGG(A, ',' ORDER BY 'Id') FROM T",
                "SELECT A FROM (SELECT A FROM T ORDER BY 'A') X",
                "SELECT A FROM T GROUP BY A, (SELECT 'B' FROM U ORDER BY 'C')");
        }

        [Fact]
        public void DoesNotDetectNonStandaloneStringLiteralInOrderOrGroupBy()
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
