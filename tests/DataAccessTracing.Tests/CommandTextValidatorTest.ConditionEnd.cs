namespace DataAccessTracing.Tests
{
    // 条件や SET 句の後に、セミコロンなしで続く文 (IF、 WHILE) と、一部のデータベースだけにある句 (QUALIFY、 START WITH、 CONNECT BY)。
    public partial class CommandTextValidatorTest
    {
        [Fact]
        public void DoesNotCombineConditionsAcrossFollowingClause()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A = 1 OR B = 2 START WITH P IS NULL CONNECT BY PRIOR Id = P AND C = 1",
                "SELECT A FROM T WHERE A = 1 OR B = 2 CONNECT BY PRIOR Id = P AND C = 1 START WITH P IS NULL",
                "SELECT A FROM T WHERE B = 1 AND C = 1 START WITH P IS NULL CONNECT BY PRIOR Id = P AND B IS NULL",
                "SELECT A FROM T WHERE A = 1 OR B = 2 QUALIFY ROW_NUMBER() OVER (ORDER BY A) = 1 AND C = 1",
                "SELECT A FROM T GROUP BY A HAVING COUNT(*) > 1 OR A = 1 QUALIFY RANK() OVER (ORDER BY A) = 1 AND A = 2");
        }

        [Fact]
        public void DoesNotCombineConditionsAcrossFollowingStatement()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A = 1 OR B = 2 IF @x = 1 AND @y = 2 SELECT 1",
                "SELECT A FROM T WHERE A = 1 OR B = 2 WHILE @x = 1 AND @y = 2 SET @x = 2",
                "SELECT A FROM T WHERE A = 1 AND B = @b IF @b = 1 OR @b = 2 SELECT 1",
                "SELECT A FROM T WHERE A = 1 OR B = 2 IF (@x = 1) AND @y = 2 SELECT 1",
                "SELECT A FROM T WHERE A = 1 OR B = 2 BEGIN TRAN IF @x = 1 AND @y = 2 SELECT 1",
                "SELECT A FROM T WHERE A = 1 OR B = 2 PRINT 'x' IF @x = 1 AND @y = 2 SELECT 1",
                "SELECT A FROM T JOIN U ON T.Id = U.Id AND U.B = 1 IF @x = 1 OR @y = 2 SELECT 1",
                "UPDATE T SET A = 1 WHERE Id = 1 AND B = 2 IF @@ROWCOUNT = 0 OR @x = 1 INSERT INTO T (A) VALUES (1)",
                "DELETE FROM T WHERE Id = @id AND K = 1 IF @@ERROR <> 0 OR @@ROWCOUNT = 0 ROLLBACK",
                // Offset や Interval という名前の列の後の文。
                "SELECT A FROM T WHERE A = 1 OR B = Offset IF @x = 1 AND @y = 2 SELECT 1",
                "SELECT A FROM T WHERE A = 1 OR B = Offset IF (@x = 1) AND @y = 2 SELECT 1",
                "SELECT A FROM T WHERE A = 1 OR B = Interval WHILE (@x = 1) AND @y = 2 SET @x = 2");
        }

        [Fact]
        public void DetectsProblemsBeforeFollowingClauseOrStatement()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE 1 = 1 START WITH P IS NULL CONNECT BY PRIOR Id = P",
                "SELECT A FROM T WHERE 1 = 1 CONNECT BY PRIOR Id = P",
                "SELECT A FROM T WHERE 1 = 1 QUALIFY ROW_NUMBER() OVER (ORDER BY A) = 1",
                "SELECT A FROM T WHERE 1 = 1 IF @x = 1 SELECT 1",
                "SELECT A FROM T WHERE 1 = 1 WHILE @x = 1 SET @x = 2");
            AssertSelfComparison("SELECT A FROM T WHERE A = A START WITH P IS NULL CONNECT BY PRIOR Id = P");
            AssertDuplicateCondition("SELECT A FROM T WHERE A = 1 OR A = 1 QUALIFY ROW_NUMBER() OVER (ORDER BY A) = 1");
            AssertContradictoryCondition(
                "SELECT A FROM T WHERE A = 1 AND A = 2 QUALIFY ROW_NUMBER() OVER (ORDER BY A) = 1",
                "SELECT A FROM T WHERE A = 1 AND A = 2 IF @x = 1 SELECT 1");
            AssertJoinConditionWithoutJoinedTable("SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id IF @x = 1 SELECT 1");
        }

        [Fact]
        public void DoesNotDetectProblemsInConditionsOfFollowingClauseOrStatement()
        {
            // 条件の終わりとしてだけ扱い、後の条件は検査しない。 CONNECT BY 1 = 1 は、連番を作る慣用句。
            AssertNotDetected(
                "SELECT LEVEL FROM DUAL CONNECT BY 1 = 1 AND LEVEL <= 10",
                "SELECT LEVEL FROM DUAL WHERE A = 1 CONNECT BY 1 = 1 AND LEVEL <= 10",
                "SELECT A FROM T WHERE B = 1 START WITH P = NULL CONNECT BY PRIOR Id = P",
                "SELECT A FROM T WHERE B = 1 IF @x = NULL SELECT 1",
                "SELECT A FROM T WHERE B = 1 WHILE 1 = 1 SELECT 1");
        }

        [Fact]
        public void DoesNotTreatOnOfSetOptionAsStartOfCondition()
        {
            // SET NOCOUNT ON などの ON は、結合の ON と違い、条件を書く句ではない。
            AssertNotDetected(
                "SET NOCOUNT ON IF @x = NULL SELECT 1",
                "SET NOCOUNT ON IF (@x = NULL) SELECT 1",
                "SET NOCOUNT ON WHILE @x = 1 OR @y = 2 AND @z = 3 SELECT 1",
                "SET XACT_ABORT ON IF @x = NULL SELECT 1",
                "SET NOCOUNT, XACT_ABORT ON IF @x = NULL SELECT 1");
            AssertNullComparison(
                "SET NOCOUNT ON SELECT A FROM T JOIN U ON T.Id = U.Id AND U.A = NULL",
                "SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED SELECT A FROM T JOIN U ON T.Id = U.Id AND U.A = NULL",
                // PostgreSQL では、 Set を囲まずにテーブル名にできる。
                "SELECT A FROM T JOIN Set s ON T.Id = s.Id AND s.A = NULL",
                "MERGE INTO T USING Set s ON T.Id = s.Id AND s.A = NULL WHEN MATCHED THEN DELETE");
        }

        [Fact]
        public void DoesNotTreatColumnOrFunctionAsFollowingClauseOrStatement()
        {
            AssertMixedAndOrWithoutParentheses(
                // MySQL の IF 関数。
                "SELECT A FROM T WHERE IF(A = 1, B, C) = 1 OR D = 2 AND E = 3",
                "SELECT A FROM T WHERE A = IF(B = 1, 2, 3) OR D = 2 AND E = 3",
                "SELECT A FROM T WHERE A = BINARY IF(B = 1, 'x', 'y') OR D = 2 AND E = 3",
                "SELECT A FROM T WHERE D > NOW() - INTERVAL IF(@a = 1, 1, 2) DAY OR B = 2 AND E = 3",
                "SELECT A FROM T JOIN U ON IF(T.A = 1, 2, 3) = U.B AND T.C = 1 OR U.D = 2",
                // 列名。
                "SELECT A FROM T WHERE Start = 1 OR T.Start = 2 AND Qualify = 3",
                "SELECT A FROM T WHERE A = Start OR B = Connect AND C = Qualify",
                "SELECT A FROM T WHERE A LIKE Start OR Start IS NULL AND B = 1",
                "SELECT A FROM T WHERE (Start) = 1 OR Connect BETWEEN 1 AND 2 AND B = 1",
                "SELECT A FROM T WHERE A = 1 OR T.If = 2 AND T.While = 3");
        }

        [Fact]
        public void EndsSetClauseAtFollowingStatement()
        {
            AssertNotDetected(
                "IF @a = 1 UPDATE T SET A = 1 IF @x = 1 AND @y = 2 SELECT 1",
                "IF @a = 1 UPDATE T SET A = 1 WHILE @x = 1 AND @y = 2 SET @x = 2",
                "IF @a = 1 UPDATE T SET A = 1 ELSE IF @x = 1 AND @y = 2 SELECT 1",
                "IF @a = 1 BEGIN UPDATE T SET A = 1 END IF @x = 1 AND @y = 2 SELECT 1");
            AssertSelfAssignmentInSetClause("IF @a = 1 UPDATE T SET A = A IF @x = 1 SELECT 1");
        }

        [Fact]
        public void DoesNotEndSetClauseAtColumnOrFunctionNamedIf()
        {
            AssertAndInSetClause(
                "UPDATE T SET A = IF(B = 1, 2, 3) AND C = 1 WHERE Id = 1",
                "UPDATE T SET A = BINARY IF(B = 1, 2, 3) AND C = 1 WHERE Id = 1",
                "UPDATE T SET If = 1 AND B = 2 WHERE Id = 1",
                "UPDATE T SET A = T.If AND B = 2 WHERE Id = 1",
                "UPDATE If SET A = 1 AND B = 2 WHERE Id = 1");
        }
    }
}
