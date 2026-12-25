namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
        [Fact]
        public void DetectsProblemsInConditionsWithColumnNamedLikeClauseWord()
        {
            // 句の始まりの語と同じ名前の列で、条件が終わったとみなさない。
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE Offset = 1 AND 1 = 1",
                "SELECT A FROM T WHERE T.Offset = 1 AND 1 = 1",
                "SELECT A FROM T WHERE dbo.T.Offset = 1 AND 1 = 1",
                "SELECT A FROM T WHERE B = Limit AND 1 = 1",
                "SELECT A FROM T WHERE B = C + Option AND 1 = 1",
                "SELECT A FROM T WHERE B LIKE Window AND 1 = 1",
                "SELECT A FROM T WHERE B BETWEEN Offset AND Limit AND 1 = 1",
                "SELECT A FROM T WHERE B IS DISTINCT FROM Offset AND 1 = 1",
                "SELECT A FROM T WHERE F(B, Offset) = 1 AND 1 = 1",
                "SELECT A FROM T WHERE NOT Offset = 1 AND 1 = 1",
                "SELECT A FROM T GROUP BY Offset HAVING Offset = 1 AND 1 = 1",
                "UPDATE T SET B = Offset WHERE Offset = 1 AND 1 = 1");
            AssertLiteralUsedAsCondition("SELECT A FROM T WHERE T.Offset = 1 OR 2");
            AssertSelfComparison("SELECT A FROM T WHERE Offset = 1 AND B = B");
            AssertDuplicateCondition(
                "SELECT A FROM T WHERE Offset = 1 AND Offset = 1",
                "SELECT A FROM T WHERE B = 1 AND T.Offset = 2 AND B = 1");
            AssertContradictoryCondition(
                "SELECT A FROM T WHERE T.Offset > 5 AND T.Offset < 3",
                "SELECT A FROM T WHERE B = 1 AND Limit = 2 AND B = 3");
            AssertNotEqualJoinedByOr("SELECT A FROM T WHERE Offset <> 1 OR Offset <> 2");
            AssertMixedAndOrWithoutParentheses(
                "SELECT A FROM T WHERE B = 1 AND T.Offset = 2 OR C = 3",
                "SELECT A FROM T WHERE (Offset = 1 AND B = 2 OR C = 3)");
            AssertNullComparison(
                "SELECT A FROM T WHERE Offset = NULL",
                "SELECT A FROM T WHERE T.Offset <> NULL",
                "SELECT A FROM T WHERE T.Offset IN (1, NULL)",
                "SELECT A FROM T WHERE B = Limit AND C = NULL");
        }

        [Fact]
        public void DetectsProblemsInConditionsWithQualifiedColumnNamedLikeKeyword()
        {
            // 修飾すれば、予約語も囲まずに列名にできるデータベース (MySQL、 PostgreSQL など) がある。
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE T.Select = 1 AND 1 = 1",
                "SELECT A FROM T WHERE B = T.Values AND 1 = 1",
                "SELECT A FROM T WHERE T.Between = 1 AND 1 = 1");
            AssertDuplicateCondition("SELECT A FROM T WHERE B = 1 AND T.When = 2 AND B = 1");
            AssertNullComparison("SELECT A FROM T WHERE T.Null = NULL");
            AssertAndInSetClause("UPDATE T SET B = T.From AND C = 1 WHERE Id = @id");
            AssertSelfAssignmentInSetClause("UPDATE T SET B = T.Select, C = C WHERE Id = @id");
        }

        [Fact]
        public void DoesNotTreatQualifiedColumnNameAsKeyword()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE T.Null = 1",
                "SELECT A FROM T WHERE T.Or = 1 AND B = 2",
                "SELECT A FROM T WHERE B = 1 OR C = T.And",
                "SELECT T.Where, T.B = 1 AND T.C = 2 OR T.D = 3 FROM T",
                "SELECT A FROM T ORDER BY COALESCE(T.By, 'x')",
                "UPDATE T SET T.On = NULL WHERE Id = @id",
                "UPDATE T SET T.When = NULL, T.B = 1 WHERE Id = @id",
                "UPDATE T SET T.Delete = 1 WHERE Id = @id",
                "UPDATE T SET B = T.And WHERE Id = @id");
        }

        [Fact]
        public void TreatsKeywordAfterColumnNamedByAsKeyword()
        {
            // 値を書く位置にある By は、 ORDER BY などの BY ではなく列名で、直後の THEN や END は列名ではない。
            AssertNotDetected(
                "SELECT CASE WHEN A = 1 OR By THEN C AND D END FROM T",
                "SELECT CASE WHEN A = 1 OR B = By THEN C AND D END FROM T",
                "SELECT A FROM T WHERE B = 1 OR C > By GROUP BY D AND E");
            AssertSelfAssignmentInSetClause("UPDATE T SET A = CASE WHEN B = 1 THEN By END, C = C WHERE Id = @id");
            AssertMixedAndOrWithoutParentheses("SELECT A FROM T WHERE CASE WHEN B = 1 THEN By END = 1 AND C = 2 OR D = 3");
            AssertStringLiteralInOrderOrGroupByClause(
                "SELECT A FROM T ORDER BY CASE WHEN B = 1 THEN By END, 'x'",
                "SELECT A FROM T ORDER BY By, 'x'");
        }

        [Fact]
        public void TreatsStatementAfterSetOptionOnAsOutsideOfCondition()
        {
            // SET ... ON の直後は、 ON 句の条件の始まりと同じ位置になるが、 EXEC などは列名ではなく次の文の始まり。
            AssertNotDetected(
                "SET NOCOUNT ON EXEC P @a = NULL",
                "SET NOCOUNT ON EXECUTE P @a = NULL",
                "SET NOCOUNT ON DECLARE @a INT = NULL",
                "SET NOCOUNT ON SET @a = NULL",
                "SET NOCOUNT ON UPDATE T SET A = NULL WHERE Id = @id");
        }

        [Fact]
        public void TreatsWordAfterOdbcEscapeSequenceAsKeyword()
        {
            // {d '...'} の } は、演算子ではなく値の終わり。
            AssertSelfAssignmentInSetClause("UPDATE T SET A = CASE WHEN B = 1 THEN {d '2020-01-01'} END, C = C WHERE Id = @id");
            AssertMixedAndOrWithoutParentheses("SELECT A FROM T WHERE CASE WHEN B = 1 THEN {fn NOW()} END = 1 AND C = 2 OR D = 3");
            AssertNotDetected("SELECT CASE WHEN A = 1 OR B > {d '2020-01-01'} THEN C AND D END FROM T");
        }
    }
}
