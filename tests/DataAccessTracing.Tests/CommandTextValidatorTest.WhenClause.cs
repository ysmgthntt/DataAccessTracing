using DataAccessTracing.Formatting;

namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
        [Fact]
        public void DetectsRepeatedWhenClause()
        {
            AssertUnreachableWhenClause(
                "SELECT CASE WHEN A = 1 THEN 'x' WHEN A = 1 THEN 'y' END FROM T",
                "select case when a = 1 then 'x' when a = 1 then 'y' end from t",
                "SELECT CASE WHEN A = 1 THEN 1 WHEN B = 2 THEN 2 WHEN A = 1 THEN 3 ELSE 4 END FROM T",
                "SELECT CASE WHEN A = 1 AND B = 2 THEN 1 WHEN A = 1 AND B = 2 THEN 2 END FROM T",
                "SELECT CASE WHEN A IN (1, 2) THEN 1 WHEN A IN (1, 2) THEN 2 END FROM T",
                "SELECT CASE WHEN A LIKE 'x%' THEN 1 WHEN A LIKE 'x%' THEN 2 END FROM T",
                "SELECT CASE WHEN A IN (@a, @b) THEN 1 WHEN A IN (@a, @b) THEN 2 END FROM T",
                "SELECT CASE WHEN A = 1 AND (@a = 1) THEN 1 WHEN A = 1 AND (@a = 1) THEN 2 END FROM T",
                "SELECT CASE WHEN A IS NULL THEN 1 WHEN A IS NULL THEN 2 END FROM T",
                "SELECT CASE WHEN A = @a THEN 1 WHEN A = @a THEN 2 END FROM T",
                "SELECT CASE WHEN A = :a THEN 1 WHEN A = :a THEN 2 END FROM T",
                "SELECT A FROM T WHERE CASE WHEN A = 'a' THEN 1 WHEN A = 'a' THEN 2 END = 1",
                "SELECT A FROM T ORDER BY CASE WHEN A = 'a' THEN 1 WHEN A = 'a' THEN 2 END",
                "UPDATE T SET A = CASE WHEN B = 1 THEN 1 WHEN B = 1 THEN 2 END WHERE Id = @id");
        }

        [Fact]
        public void DetectsRepeatedWhenClauseWithFunctionOfColumn()
        {
            AssertUnreachableWhenClause(
                "SELECT CASE WHEN LEN(A) > 1 THEN 1 WHEN LEN(A) > 1 THEN 2 END FROM T",
                "SELECT CASE WHEN LEN([A]) > 1 THEN 1 WHEN LEN([A]) > 1 THEN 2 END FROM T",
                "SELECT CASE WHEN COALESCE(T.A, 0) = 0 THEN 1 WHEN COALESCE(T.A, 0) = 0 THEN 2 END FROM T",
                "SELECT CASE WHEN dbo.F(ABS(A), @a) = 1 THEN 1 WHEN dbo.F(ABS(A), @a) = 1 THEN 2 END FROM T",
                "SELECT CASE WHEN DATEDIFF(day, A, B) > 30 THEN 1 WHEN DATEDIFF(day, A, B) > 30 THEN 2 END FROM T",
                "SELECT CASE WHEN COUNT(*) > 1 THEN 1 WHEN COUNT(*) > 1 THEN 2 END FROM T",
                "SELECT CASE WHEN COUNT(DISTINCT A) > 1 THEN 1 WHEN COUNT(DISTINCT A) > 1 THEN 2 END FROM T",
                "SELECT CASE WHEN CAST(A AS DECIMAL(10, 2)) > 1 THEN 1 WHEN CAST(A AS DECIMAL(10, 2)) > 1 THEN 2 END FROM T",
                "SELECT CASE WHEN TRIM(BOTH ' ' FROM A) = 'a' THEN 1 WHEN TRIM(BOTH ' ' FROM A) = 'a' THEN 2 END FROM T",
                "SELECT CASE WHEN ABS(CASE WHEN @a = 1 THEN A END) > 1 THEN 1 WHEN ABS(CASE WHEN @a = 1 THEN A END) > 1 THEN 2 END FROM T",
                "SELECT CASE WHEN ABS(Like) > 1 THEN 1 WHEN ABS(Like) > 1 THEN 2 END FROM T");
        }

        [Fact]
        public void IgnoresSpacesAndCommentsInWhenClause()
        {
            AssertUnreachableWhenClause(
                "SELECT CASE WHEN A = 'a' THEN 1 WHEN A='a' THEN 2 END FROM T",
                "SELECT CASE WHEN A = 'a' THEN 1 WHEN A /* x */ = 'a' THEN 2 END FROM T",
                "SELECT CASE\r\n    WHEN A = 'a' THEN 1 -- x\r\n    WHEN A = 'a' -- y\r\n    THEN 2\r\nEND FROM T");
        }

        [Fact]
        public void DetectsRepeatedValueInSimpleCase()
        {
            AssertUnreachableWhenClause(
                "SELECT CASE A WHEN 1 THEN 'x' WHEN 1 THEN 'y' END FROM T",
                "SELECT CASE A WHEN 'a' THEN 1 WHEN 'b' THEN 2 WHEN 'a' THEN 3 ELSE 4 END FROM T",
                "SELECT CASE A + B WHEN @a THEN 1 WHEN @a THEN 2 END FROM T",
                "SELECT CASE (SELECT MAX(B) FROM U) WHEN 1 THEN 1 WHEN 1 THEN 2 END FROM T");
        }

        [Fact]
        public void DetectsUnreachableWhenClauseInNestedCase()
        {
            AssertUnreachableWhenClause(
                "SELECT CASE WHEN A = 1 THEN CASE WHEN B = 1 THEN 1 WHEN B = 1 THEN 2 END END FROM T",
                "SELECT CASE WHEN A = 1 THEN CASE WHEN B = 1 THEN 1 END WHEN A = 1 THEN 2 END FROM T",
                "SELECT CASE WHEN A = 1 THEN 1 ELSE (CASE B WHEN 1 THEN 1 WHEN 1 THEN 2 END) END FROM T",
                "SELECT CASE WHEN CASE WHEN A = 1 THEN 1 END = 1 THEN 1 WHEN CASE WHEN A = 1 THEN 1 END = 1 THEN 2 END FROM T",
                "SELECT CASE WHEN A = 1 THEN (SELECT CASE WHEN B = 1 THEN 1 END FROM U) WHEN A = 1 THEN 2 END FROM T");
        }

        [Fact]
        public void DetectsWhenClauseIncludedInPreviousRange()
        {
            AssertUnreachableWhenClause(
                "SELECT CASE WHEN S >= 60 THEN 'C' WHEN S >= 80 THEN 'B' WHEN S >= 90 THEN 'A' END FROM T",
                "SELECT CASE WHEN S >= 60 THEN 1 WHEN A = 1 THEN 2 WHEN S >= 80 THEN 3 END FROM T",
                "SELECT CASE WHEN T.S > 60 THEN 1 WHEN T.S > 80 THEN 2 END FROM T",
                "SELECT CASE WHEN S < 100 THEN 1 WHEN S < 50 THEN 2 END FROM T",
                "SELECT CASE WHEN S <= 100 THEN 1 WHEN S <= 50 THEN 2 END FROM T",
                "SELECT CASE WHEN S >= 60 THEN 1 WHEN S > 60 THEN 2 END FROM T",
                "SELECT CASE WHEN S <= 60 THEN 1 WHEN S = 60 THEN 2 END FROM T",
                "SELECT CASE WHEN S > 0 THEN 1 WHEN S = 5 THEN 2 END FROM T",
                "SELECT CASE WHEN S <> 0 THEN 1 WHEN S > 0 THEN 2 END FROM T",
                "SELECT CASE WHEN S != 0 THEN 1 WHEN S = 5 THEN 2 END FROM T",
                "SELECT CASE WHEN S >= -1.5 THEN 1 WHEN S >= 0 THEN 2 END FROM T",
                "SELECT CASE WHEN 60 <= S THEN 1 WHEN S >= 80 THEN 2 END FROM T",
                "SELECT CASE WHEN (S >= 60) THEN 1 WHEN ((S >= 80)) THEN 2 END FROM T",
                "SELECT CASE WHEN @s >= 60 THEN 1 WHEN @s >= 80 THEN 2 END FROM T");
        }

        [Fact]
        public void DoesNotDetectReachableRange()
        {
            AssertNotDetected(
                "SELECT CASE WHEN S >= 90 THEN 'A' WHEN S >= 80 THEN 'B' WHEN S >= 60 THEN 'C' ELSE 'D' END FROM T",
                "SELECT CASE WHEN S < 50 THEN 1 WHEN S < 100 THEN 2 END FROM T",
                "SELECT CASE WHEN S >= 60 THEN 1 WHEN S < 60 THEN 2 WHEN S IS NULL THEN 3 END FROM T",
                "SELECT CASE WHEN S > 60 THEN 1 WHEN S >= 60 THEN 2 END FROM T",
                "SELECT CASE WHEN S > 60 THEN 1 WHEN S = 60 THEN 2 END FROM T",
                "SELECT CASE WHEN S >= 60 THEN 1 WHEN S <> 60 THEN 2 END FROM T",
                "SELECT CASE WHEN S <> 60 THEN 1 WHEN S >= 60 THEN 2 END FROM T",
                "SELECT CASE WHEN S <> 60 THEN 1 WHEN S >= 50 THEN 2 END FROM T",
                "SELECT CASE WHEN S = 60 THEN 1 WHEN S >= 60 THEN 2 END FROM T",
                "SELECT CASE WHEN S = 1 THEN 1 WHEN S = 2 THEN 2 WHEN S = 3 THEN 3 END FROM T");
        }

        [Fact]
        public void DoesNotCompareRangeOfOtherConditions()
        {
            // 別の列、複数の条件、数値リテラル以外との比較は、範囲が含まれるとは限らない。文字列の大小は照合順序によって変わる。
            AssertNotDetected(
                "SELECT CASE WHEN S >= 60 THEN 1 WHEN B >= 80 THEN 2 END FROM T",
                "SELECT CASE WHEN S >= 60 AND B = 1 THEN 1 WHEN S >= 80 THEN 2 END FROM T",
                "SELECT CASE WHEN S >= 60 + B THEN 1 WHEN S >= 80 THEN 2 END FROM T",
                "SELECT CASE WHEN NOT S >= 60 THEN 1 WHEN S >= 80 THEN 2 END FROM T",
                "SELECT CASE WHEN S >= @min THEN 1 WHEN S >= 80 THEN 2 END FROM T",
                "SELECT CASE WHEN S >= '60' THEN 1 WHEN S >= '80' THEN 2 END FROM T");

            // 単純 CASE では、比較の結果 (真偽値) を A と比べるため、 A が偽なら 2 つ目にも当てはまる。
            AssertNotDetected("SELECT CASE A WHEN S >= 60 THEN 1 WHEN S >= 80 THEN 2 END FROM T");
        }

        [Fact]
        public void DoesNotDetectSameConditionInOtherCase()
        {
            AssertNotDetected(
                "SELECT CASE WHEN A = 1 THEN 1 END, CASE WHEN A = 1 THEN 2 END FROM T",
                "SELECT CASE A WHEN 1 THEN 1 END, CASE B WHEN 1 THEN 2 END FROM T",
                "SELECT CASE WHEN A = 1 THEN CASE WHEN A = 1 THEN 1 END END FROM T",
                "SELECT CASE WHEN A = 1 THEN (SELECT CASE WHEN A = 1 THEN 1 END FROM U) END FROM T",
                "SELECT CASE WHEN A = 1 THEN 1 END FROM T; SELECT CASE WHEN A = 1 THEN 1 END FROM T",
                "SELECT CASE WHEN A = 'a' THEN 1 WHEN A = 'A' THEN 2 END FROM T",
                "SELECT CASE WHEN A = 1 AND B = 1 THEN 1 WHEN A = 1 AND B = 2 THEN 2 WHEN A = 1 THEN 3 END FROM T",
                "SELECT CASE WHEN A = 1 THEN 'x' WHEN A = 2 THEN 'x' ELSE 'x' END FROM T");
        }

        [Fact]
        public void DoesNotDetectWhenClauseWithPositionalParameter()
        {
            AssertNotDetected(
                "UPDATE T SET A = CASE Id WHEN ? THEN ? WHEN ? THEN ? END WHERE Id IN (?, ?)",
                "SELECT CASE WHEN A = ? THEN 1 WHEN A = ? THEN 2 END FROM T",
                "SELECT CASE WHEN A = ? AND B = 1 THEN 1 WHEN A = ? AND B = 1 THEN 2 END FROM T");
            AssertReason(null, ParameterBindingMode.OraclePositional,
            [
                "UPDATE T SET A = CASE Id WHEN :p THEN :p WHEN :p THEN :p END WHERE Id IN (:p, :p)",
                "SELECT CASE WHEN A = :a THEN 1 WHEN A = :a THEN 2 END FROM T",
            ]);
        }

        [Fact]
        public void DoesNotDetectWhenClauseWithFunctionWithoutColumn()
        {
            // RAND() や randomblob(1) などは、 WHEN ごとに別の値になることがある。
            AssertNotDetected(
                "SELECT CASE WHEN RAND() < 0.5 THEN 1 WHEN RAND() < 0.5 THEN 2 END FROM T",
                "SELECT CASE WHEN ABS(CHECKSUM(NEWID())) % 3 = 0 THEN 1 WHEN ABS(CHECKSUM(NEWID())) % 3 = 0 THEN 2 END FROM T",
                "SELECT CASE WHEN hex(randomblob(1)) < '80' THEN 0 WHEN hex(randomblob(1)) < '80' THEN 1 ELSE 0 END",
                "SELECT CASE WHEN random(1, 10) <= 5 THEN 1 WHEN random(1, 10) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN random(@min, @max) <= 5 THEN 1 WHEN random(@min, @max) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN random(:min, :max) <= 5 THEN 1 WHEN random(:min, :max) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN A < random(1, 10) THEN 1 WHEN A < random(1, 10) THEN 2 END FROM T",
                "SELECT CASE WHEN CAST(random(1, 10) AS INT) = A THEN 1 WHEN CAST(random(1, 10) AS INT) = A THEN 2 END FROM T",
                "SELECT CASE WHEN CRYPT_GEN_RANDOM(1, 0x80) < 0x80 THEN 1 WHEN CRYPT_GEN_RANDOM(1, 0x80) < 0x80 THEN 2 END FROM T",
                "SELECT CASE WHEN dbo.F(N'a', E'b', NULL, TRUE) = 1 THEN 1 WHEN dbo.F(N'a', E'b', NULL, TRUE) = 1 THEN 2 END FROM T",
                "SELECT CASE A WHEN random(1, 10) THEN 1 WHEN random(1, 10) THEN 2 END FROM T");
        }

        [Fact]
        public void DoesNotTreatKeywordsInFunctionArgumentsAsColumns()
        {
            AssertNotDetected(
                "SELECT CASE WHEN hex(randomblob(CAST(1 AS INTEGER))) < '80' THEN 0 WHEN hex(randomblob(CAST(1 AS INTEGER))) < '80' THEN 1 ELSE 0 END",
                "SELECT CASE WHEN random(CAST(@min AS DOUBLE PRECISION), 10) <= 5 THEN 1 WHEN random(CAST(@min AS DOUBLE PRECISION), 10) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN random(CAST(1 AS DECIMAL(10, 2)), 10) <= 5 THEN 1 WHEN random(CAST(1 AS DECIMAL(10, 2)), 10) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN random(@min::int, 10) <= 5 THEN 1 WHEN random(@min::int, 10) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN random(CASE WHEN @a = 1 THEN 1 ELSE 2 END, 10) <= 5 THEN 1 WHEN random(CASE WHEN @a = 1 THEN 1 ELSE 2 END, 10) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN random((SELECT 1), 10) <= 5 THEN 1 WHEN random((SELECT 1), 10) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN random(7 DIV 2, 10) <= 5 THEN 1 WHEN random(7 DIV 2, 10) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN random(min => 1, max => 10) <= 5 THEN 1 WHEN random(min => 1, max => 10) <= 5 THEN 2 END FROM T",
                "SELECT CASE WHEN dbo.F(DATE '2025-01-01') = 1 THEN 1 WHEN dbo.F(DATE '2025-01-01') = 1 THEN 2 END FROM T");
        }

        [Fact]
        public void DoesNotDetectWhenClauseWithDbmsRandom()
        {
            // Oracle の DBMS_RANDOM.VALUE は、括弧を付けずに書ける。
            AssertNotDetected(
                "SELECT CASE WHEN DBMS_RANDOM.VALUE < 0.5 THEN 1 WHEN DBMS_RANDOM.VALUE < 0.5 THEN 2 END FROM DUAL",
                "SELECT CASE WHEN DBMS_RANDOM.VALUE >= 0.2 THEN 1 WHEN DBMS_RANDOM.VALUE >= 0.5 THEN 2 END FROM DUAL",
                "SELECT CASE WHEN SYS.DBMS_RANDOM.VALUE < 0.5 THEN 1 WHEN SYS.DBMS_RANDOM.VALUE < 0.5 THEN 2 END FROM DUAL",
                "SELECT CASE WHEN DBMS_RANDOM . VALUE < 0.5 THEN 1 WHEN DBMS_RANDOM . VALUE < 0.5 THEN 2 END FROM DUAL",
                "SELECT CASE WHEN DBMS_RANDOM/* x */.VALUE < 0.5 THEN 1 WHEN DBMS_RANDOM/* x */.VALUE < 0.5 THEN 2 END FROM DUAL",
                "SELECT CASE WHEN SYS.DBMS_RANDOM.VALUE(0, 1) < 0.5 THEN 1 WHEN SYS.DBMS_RANDOM.VALUE(0, 1) < 0.5 THEN 2 END FROM DUAL");
        }

        [Fact]
        public void DoesNotDetectWhenClauseWithAssignment()
        {
            // MySQL のユーザー変数への代入は、評価するたびに変数の値を変える。
            AssertNotDetected(
                "SELECT CASE WHEN (@r := @r + 1) = 1 THEN 1 WHEN (@r := @r + 1) = 1 THEN 2 END FROM T",
                "SELECT CASE A WHEN @r := @r + 1 THEN 1 WHEN @r := @r + 1 THEN 2 END FROM T");
            AssertUnreachableWhenClause("SELECT CASE WHEN @r = 1 THEN @r := 2 WHEN @r = 1 THEN @r := 3 END FROM T");
        }

        [Fact]
        public void DetectsUnreachableWhenClauseWithNameSameAsRandomPackage()
        {
            // パッケージの DBMS_RANDOM には、必ず . が続く。
            AssertUnreachableWhenClause(
                "SELECT CASE WHEN A = :DBMS_RANDOM THEN 1 WHEN A = :DBMS_RANDOM THEN 2 END FROM T",
                "SELECT CASE WHEN T.DBMS_RANDOM = 1 THEN 1 WHEN T.DBMS_RANDOM = 1 THEN 2 END FROM T");
        }

        [Fact]
        public void DoesNotTreatOtherWordsAsWhenClause()
        {
            AssertNotDetected(
                "MERGE INTO T USING U ON (T.Id = U.Id) WHEN MATCHED THEN DELETE WHEN MATCHED THEN UPDATE SET A = 1",
                "SELECT CASE WHEN A = :when THEN 1 WHEN B = :when THEN 2 END FROM T",
                "SELECT CASE WHEN A = :then AND B = 1 THEN 1 WHEN A = :then AND B = 2 THEN 2 END FROM T",
                "SELECT CASE WHEN T.When = 1 THEN 1 WHEN U.When = 1 THEN 2 END FROM T",
                "SELECT CASE WHEN T.Then = 1 THEN 1 WHEN T.Then = 2 THEN 2 END FROM T",
                "SELECT 'CASE WHEN A = 1 THEN 1 WHEN A = 1 THEN 2 END', CASE WHEN A = 1 THEN 1 END FROM T");
        }
    }
}
