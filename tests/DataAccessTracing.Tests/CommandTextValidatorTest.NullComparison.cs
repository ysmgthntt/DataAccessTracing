namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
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
    }
}
