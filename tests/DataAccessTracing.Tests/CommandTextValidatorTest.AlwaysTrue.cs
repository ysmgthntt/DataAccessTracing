namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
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
                "SELECT A FROM T WHERE 'a' >= 'a'",
                "SELECT A FROM T WHERE N'a' = N'a'",
                "SELECT A FROM T WHERE N'a' = 'a'",
                "SELECT A FROM T WHERE 'a' = n'a'",
                "SELECT A FROM T WHERE (N'it''s' = N'it''s')",
                "SELECT A FROM T WHERE 'あ' = 'あ'",
                "SELECT A FROM T WHERE N'あ' = N'あ'");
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
                "SELECT A FROM T WHERE COALESCE(A = @a OR 1 = 1, B)",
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
        public void DoesNotDetectValueInWhenClauseOfCaseStatement()
        {
            // PL/SQL などの CASE 文では、 ; の後の WHEN が単純 CASE のものか分からないため、単独のリテラルは条件とみなさない。
            AssertNotDetected(
                "BEGIN CASE :x WHEN 1 THEN UPDATE T SET A = 1 WHERE Id = 1; WHEN 2 THEN UPDATE T SET A = 2 WHERE Id = 1; END CASE; END;",
                "BEGIN CASE :x WHEN 1 THEN UPDATE T SET A = 1 WHERE Id = 1; WHEN (2) THEN UPDATE T SET A = 2 WHERE Id = 1; END CASE; END;",
                "BEGIN CASE :x WHEN 1 THEN BEGIN UPDATE T SET A = 1 WHERE Id = 1; END; WHEN 2 THEN UPDATE T SET A = 2 WHERE Id = 1; END CASE; END;",
                "BEGIN CASE :x WHEN FALSE THEN UPDATE T SET A = 1 WHERE Id = 1; WHEN TRUE THEN UPDATE T SET A = 2 WHERE Id = 1; END CASE; END;");
            // 比較は、 ; の後でも条件と分かる。 ; の後で始まる CASE 式は、単純 CASE かどうかも分かる。
            AssertAlwaysTrue(
                "BEGIN CASE WHEN :x = 1 THEN DELETE FROM T WHERE Id = 1; WHEN 1 = 1 THEN DELETE FROM U WHERE Id = 1; END CASE; END;",
                "DELETE FROM T WHERE Id = 1; SELECT CASE WHEN 1 THEN 1 END FROM T",
                "DELETE FROM T WHERE Id = 1; SELECT CASE WHEN TRUE THEN 1 END FROM T");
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
                "SELECT A FROM T WHERE 1 = '1'",
                "SELECT A FROM T WHERE N'a' = N'A'",
                "SELECT A FROM T WHERE N'a' <> 'b'",
                "SELECT A FROM T WHERE 1 = N'1'",
                "SELECT A FROM T WHERE N'あ' = 'あ'",
                "SELECT A FROM T WHERE 'あ' = N'あ'");
        }

        [Fact]
        public void DoesNotDetectStringsWithOtherPrefixes()
        {
            // E'...' はエスケープの解釈が変わり、 X'...' と B'...' はバイナリのため、テキストだけでは値を比べられない。
            AssertNotDetected(
                "SELECT A FROM T WHERE E'a' = E'a'",
                "SELECT A FROM T WHERE X'41' = X'41'",
                "SELECT A FROM T WHERE B'01' = B'01'",
                @"SELECT A FROM T WHERE A = E'\x41' AND A = E'A'",
                "SELECT A FROM T WHERE A = X'4a' AND A = X'4A'",
                "SELECT A FROM T WHERE A = X'41' AND A = 'A'",
                "SELECT A FROM T ORDER BY E'Name'");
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
        public void DoesNotDetectNumbersBeyondDecimalPrecision()
        {
            // 28 桁を超える数値は decimal では丸められ、異なる数値が等しくなることがある (nearEight は 29 桁で 8 に丸められる)。
            var nearOne = "1." + new string('0', 28) + "1";
            var nearZero = "0." + new string('0', 28) + "1";
            var nearEight = "8." + new string('0', 27) + "1";
            var large = "1" + new string('0', 28);
            AssertNotDetected(
                $"SELECT A FROM T WHERE {nearOne} = 1",
                $"SELECT A FROM T WHERE {nearEight} = 8",
                $"SELECT A FROM T WHERE A = {nearZero} OR A = 0",
                $"SELECT A FROM T WHERE A = {large}.1 AND A = {large}.2");

            // 28 桁までは正確に表せるため検出する。
            AssertAlwaysTrue("SELECT A FROM T WHERE 0." + new string('0', 26) + "1 > 0");
        }

        [Fact]
        public void DoesNotDetectConstantOnlyJoinCondition()
        {
            AssertNotDetected(
                "SELECT A FROM T JOIN U ON TRUE",
                "SELECT A FROM T JOIN U ON TRUE = TRUE",
                "SELECT A FROM T JOIN U ON 1 = 1",
                "SELECT A FROM T JOIN U ON (1 = 1)",
                "SELECT A FROM T JOIN U ON 1 = 1, V",
                "SELECT A FROM T LEFT JOIN LATERAL (SELECT B FROM U WHERE U.Id = T.Id) X ON TRUE, V",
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
        public void DoesNotDetectArguments()
        {
            // 引数やリストの要素は、単独では条件ではなく値として書かれる。
            AssertNotDetected(
                "SELECT A FROM T WHERE COALESCE(A, TRUE)",
                "SELECT A FROM T WHERE COALESCE(A, TRUE, FALSE) AND B = 1",
                "SELECT A FROM T WHERE A IN (FALSE, TRUE)");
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
    }
}
