using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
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
                "SELECT A FROM T WHERE COALESCE(B OR A = A, C)",
                "SELECT A FROM T JOIN U ON T.A = T.A, V",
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
            AssertReason(CommandTextIssue.SelfComparison, ParameterBindingMode.Positional, ["SELECT A FROM T WHERE @p = @p"]);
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
            AssertReason(CommandTextIssue.SelfComparison, ParameterBindingMode.OraclePositional, ["SELECT A FROM T WHERE A = A"]);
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
                "SELECT A FROM T WHERE A = N'x' OR A = N'x'",
                "SELECT A FROM T WHERE A = N'x' AND A = 'x'",
                "SELECT A FROM T WHERE N'あ' = A OR A = N'あ'",
                "SELECT A FROM T WHERE A = TRUE AND A = TRUE",
                "SELECT A FROM T WHERE A = TRUE AND A = true",
                "SELECT * FROM T AS TRUE WHERE TRUE.A = 1 AND TRUE.A = 1",
                "SELECT * FROM T AS TRUE WHERE A = TRUE.B AND A = TRUE.B",
                "SELECT A FROM T WHERE (A < B AND B > A)",
                "SELECT A FROM T JOIN U ON T.K1 = U.K1 AND T.K1 = U.K1",
                "SELECT A FROM T JOIN U ON T.K1 = U.K1 AND U.K1 = T.K1",
                "SELECT A FROM T GROUP BY A HAVING A = 1 AND A = 1",
                "SELECT A FROM T WHERE IF(A = 1 AND A = 1, B, C)",
                "SELECT A FROM T WHERE COALESCE(A IS NULL OR A IS NULL, (A IS NULL))",
                "SELECT A FROM T WHERE IF(B, A = 1 OR A = 1, C)",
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
                "SELECT A FROM T WHERE Status = N'open' AND Status = N'closed'",
                "SELECT A FROM T WHERE Status = N'open' AND Status = 'closed'",
                "SELECT A FROM T WHERE N'open' = Status AND Status <> N'open'",
                "SELECT A FROM T WHERE N = 1 AND N = 2",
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
                "SELECT A FROM T WHERE IF(A = 1 AND A = 2, B, C)",
                "SELECT A FROM T WHERE COALESCE(B, A = 1 AND A = 2)",
                "SELECT A FROM T JOIN U ON T.A = 1 AND T.A = 2, V",
                "SELECT CASE WHEN A = 1 AND A = 2 THEN 1 END FROM T",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED AND T.Status = 1 AND T.Status = 2 THEN DELETE");
        }

        [Fact]
        public void DetectsContradictoryNumericRanges()
        {
            AssertContradictoryCondition(
                "SELECT A FROM T WHERE A > 10 AND A < 5",
                "SELECT A FROM T WHERE A < 5 AND A > 10",
                "SELECT A FROM T WHERE A >= 10 AND A <= 5",
                "SELECT A FROM T WHERE 10 < A AND 5 > A",
                "SELECT A FROM T WHERE A = 1 AND A > 5",
                "SELECT A FROM T WHERE A >= 5 AND A = 1",
                "SELECT A FROM T WHERE A = 10 AND A < 5",
                "SELECT A FROM T WHERE A > -1 AND A < -1.5",
                "SELECT A FROM T WHERE T.A > 10 AND B = @b AND T.A < 5",
                "SELECT A FROM T WHERE @p > 10 AND @p < 5",
                "SELECT A FROM T WHERE (A > 10) AND (A < 5)",
                "SELECT A FROM T JOIN U ON T.A > 10 AND T.A < 5",
                "SELECT A FROM T GROUP BY A HAVING A > 10 AND A < 5",
                "SELECT CASE WHEN A > 10 AND A < 5 THEN 1 END FROM T");
        }

        [Fact]
        public void DoesNotDetectCompatibleNumericRanges()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A > 5 AND A < 10",
                "SELECT A FROM T WHERE A >= 5 AND A <= 10",
                "SELECT A FROM T WHERE A > 5 AND A > 10",
                "SELECT A FROM T WHERE A < 5 AND A <= 10",
                "SELECT A FROM T WHERE A = 7 AND A > 5",
                "SELECT A FROM T WHERE A = 7 AND A <= 10",
                "SELECT A FROM T WHERE A <> 10 AND A < 5",
                "SELECT A FROM T WHERE A > 10 AND A <> 5",
                "SELECT A FROM T WHERE A < 5 OR A > 10",
                "SELECT A FROM T WHERE A > 10 AND B < 5",
                "SELECT A FROM T WHERE A > 10 AND (A < 5 OR B = 1)",
                "SELECT A FROM T WHERE A > 10 AND A < 5 + B",
                // 列が整数とは限らないため、間に整数がない範囲も矛盾としない。
                "SELECT A FROM T WHERE A > 1 AND A < 2",
                // 文字列の大小は、照合順序によって変わる。
                "SELECT A FROM T WHERE A > 'b' AND A < 'a'",
                "SELECT A FROM T WHERE A > 10 AND A < '5'",
                "SELECT A FROM T WHERE A > @a AND A < @b");
        }

        [Fact]
        public void DetectsComparisonJoinedWithNullCheck()
        {
            AssertContradictoryCondition(
                "SELECT A FROM T WHERE A = 1 AND A IS NULL",
                "SELECT A FROM T WHERE A IS NULL AND A = 1",
                "SELECT A FROM T WHERE A <> 'x' AND A IS NULL",
                "SELECT A FROM T WHERE A > @p AND A IS NULL",
                "SELECT A FROM T WHERE @p IS NULL AND A = @p",
                "SELECT A FROM T WHERE A = B AND B IS NULL",
                "SELECT A FROM T WHERE A IS NULL AND B = 1 AND A = B",
                "SELECT A FROM T WHERE (A = 1) AND (A IS NULL)",
                "SELECT A FROM T LEFT JOIN U ON T.Id = U.Id AND U.Id IS NULL",
                "SELECT A FROM T GROUP BY A HAVING A = 1 AND A IS NULL",
                "SELECT CASE WHEN A = 1 AND A IS NULL THEN 1 END FROM T");
        }

        [Fact]
        public void DoesNotDetectValidNullChecks()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A = 1 OR A IS NULL",
                "SELECT A FROM T WHERE @p IS NULL OR A = @p",
                "SELECT A FROM T WHERE A = 1 AND A IS NOT NULL",
                "SELECT A FROM T WHERE A = 1 AND B IS NULL",
                "SELECT A FROM T WHERE A IS NULL AND B IS NULL",
                "SELECT A FROM T WHERE A IS NULL AND B IS NOT NULL",
                "SELECT A FROM T WHERE T.A = 1 AND U.A IS NULL",
                "SELECT A FROM T WHERE A = B OR (A IS NULL AND B IS NULL)",
                "SELECT A FROM T WHERE A IS NULL AND (A = 1 OR B = 1)",
                "SELECT A FROM T WHERE A IS NULL AND COALESCE(A, 1) = 1",
                // 一致する行がないことを調べる結合。
                "SELECT A FROM T LEFT JOIN U ON T.Id = U.Id WHERE U.Id IS NULL",
                "SELECT A FROM T, U WHERE T.Id = U.Id(+) AND U.Id IS NULL",
                "SELECT A FROM T, U WHERE U.Id(+) = T.Id AND U.Id IS NULL",
                "SELECT A FROM T, U WHERE T.Id *= U.Id AND U.Id IS NULL");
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
                "SELECT A FROM T WHERE A = N'a' AND A = N'A'",
                "SELECT A FROM T WHERE A = N'a' AND A = 'a '",
                "SELECT A FROM T WHERE A = N'ア' AND A = N'ｱ'",
                "SELECT A FROM T WHERE A = N'あ' OR A = 'あ'",
                "SELECT A FROM T WHERE A = N'あ' AND A <> 'あ'",
                "SELECT A FROM T WHERE A = N'a' AND A = N'b' + B",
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
                "SELECT A FROM T WHERE COALESCE(A = 1 AND B, C AND A = 1)",
                "SELECT A FROM T WHERE COALESCE(A = 1 AND B, C AND A = 2)",
                "SELECT A FROM T WHERE IF(A = 1, A = 1 AND B = 2, A = 2 AND B = 1)",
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
        public void DetectsNotEqualJoinedByOr()
        {
            AssertNotEqualJoinedByOr(
                "SELECT A FROM T WHERE Status <> 1 OR Status <> 2",
                "SELECT A FROM T WHERE Status != 1 OR Status <> 2",
                "SELECT A FROM T WHERE 1 <> Status OR Status <> 2",
                "SELECT A FROM T WHERE Status <> 1 OR Status <> 1.5",
                "SELECT A FROM T WHERE Status <> 'open' OR Status <> 'closed'",
                "SELECT A FROM T WHERE Status <> N'open' OR Status <> 'closed'",
                "SELECT A FROM T WHERE A <> TRUE OR A <> FALSE",
                "SELECT A FROM T WHERE T.Status <> 1 OR T.Status <> 2",
                "SELECT A FROM T WHERE @p <> 1 OR @p <> 2",
                "SELECT A FROM T WHERE (Status <> 1) OR (Status <> 2)",
                "SELECT A FROM T WHERE B = 3 AND (Status <> 1 OR Status <> 2)",
                "SELECT A FROM T WHERE Status <> 1 OR B = 3 OR Status <> 2",
                "SELECT A FROM T WHERE Status IS NULL OR Status <> 1 OR Status <> 2",
                "SELECT A FROM T WHERE Status <> 1 OR B IN (1, 2) OR Status <> 2",
                "SELECT A FROM T WHERE COALESCE(Status <> 1 OR Status <> 2, FALSE)",
                "SELECT A FROM T WHERE COALESCE(B, Status <> 1 OR Status <> 2)",
                "SELECT A FROM T WHERE COALESCE(B, (Status <> 1) OR (Status <> 2), C)",
                "SELECT A FROM T WHERE COALESCE(Status <> 1 OR Status <> 2 OR B, C)",
                "SELECT A FROM T WHERE COALESCE(B, C OR Status <> 1 OR Status <> 2)",
                "DELETE FROM T WHERE Status <> 1 OR Status <> 2",
                "SELECT A FROM T JOIN U ON T.Status <> 1 OR T.Status <> 2",
                "SELECT A FROM T GROUP BY A HAVING A <> 1 OR A <> 2",
                "SELECT CASE WHEN A <> 1 OR A <> 2 THEN 1 END FROM T",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED AND (T.Status <> 1 OR T.Status <> 2) THEN DELETE");
        }

        [Fact]
        public void DoesNotDetectValidNotEqualConditions()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE Status <> 1 AND Status <> 2",
                "SELECT A FROM T WHERE Status <> 1 OR B <> 2",
                "SELECT A FROM T WHERE Status <> 1 OR T.Status <> 2",
                "SELECT A FROM T WHERE Status <> 1 OR Status > 2",
                "SELECT A FROM T WHERE Status <> 1 OR Status = 2",
                "SELECT A FROM T WHERE Status <> 1 OR NOT Status <> 2",
                "SELECT A FROM T WHERE Status <> 1 OR Status <> 2 + B",
                "SELECT A FROM T WHERE (Status <> 1 AND B = 1) OR (Status <> 2 AND B = 2)",
                "SELECT A FROM T WHERE COALESCE(Status <> 1 OR B, C OR Status <> 2)",
                "SELECT A FROM T WHERE COALESCE(Status <> 1, B OR Status <> 2)",
                "SELECT A FROM T WHERE COALESCE(B OR Status <> 1, Status <> 2)",
                "SELECT A FROM T WHERE COALESCE(B OR Status <> 1, Status <> 2 OR C)",
                // 値が同じなら意味のある条件になる。
                "SELECT A FROM T WHERE Status <> @a OR Status <> @b",
                "SELECT A FROM T WHERE Status <> 1 OR Status <> @b",
                "SELECT A FROM T WHERE Status <> ? OR Status <> ?",
                "SELECT A FROM T WHERE Status <> 1 OR Status <> B",
                // 型の変換や照合順序によっては、値が等しくなる。
                "SELECT A FROM T WHERE Status <> 1 OR Status <> '1'",
                "SELECT A FROM T WHERE Status <> 'a' OR Status <> 'A'",
                "SELECT A FROM T WHERE Status <> 'a' OR Status <> 'a '",
                "SELECT A FROM T WHERE Status <> 'ア' OR Status <> 'ｱ'",
                "SELECT A FROM T WHERE Status <> N'あ' OR Status <> 'あ'");
        }

        [Fact]
        public void DetectsMixedAndOrWithoutParentheses()
        {
            AssertMixedAndOrWithoutParentheses(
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
                "SELECT A FROM T WHERE A = 1 AND COALESCE(B, C) = 1 OR D = 1",
                "SELECT A FROM T WHERE IF(A = 1 AND B = 2 OR C = 3, D, E)",
                "SELECT A FROM T WHERE IF(D, A = 1 AND B = 2 OR C = 3, E)",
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
        public void DoesNotDetectAndOrInDifferentArguments()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE IF(A = 1 AND B = 2, C = 3 OR D = 4, E)",
                "SELECT A FROM T WHERE COALESCE(A = 1 OR B, C AND D = 1)");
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
    }
}
