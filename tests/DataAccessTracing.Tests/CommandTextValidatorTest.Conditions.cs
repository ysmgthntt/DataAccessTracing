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
    }
}
