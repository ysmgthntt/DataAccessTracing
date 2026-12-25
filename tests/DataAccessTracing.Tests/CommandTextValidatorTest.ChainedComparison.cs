using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
        private static void AssertChainedComparison(params string[] commandTexts)
            => AssertReason(CommandTextIssue.ChainedComparison, ParameterBindingMode.Named, commandTexts);

        [Fact]
        public void DetectsChainedComparison()
        {
            AssertChainedComparison(
                "SELECT A FROM T WHERE 1 < A < 10",
                "SELECT A FROM T WHERE 1<A<10",
                "SELECT A FROM T WHERE 1<A<@max",
                "SELECT A FROM T WHERE 1 <= T.A <= 10",
                "SELECT A FROM T WHERE @min <= A <= @max",
                "SELECT A FROM T WHERE :min <= A <= :max",
                "SELECT A FROM T WHERE ? <= A <= ?",
                "SELECT A FROM T WHERE A = B = 1",
                "SELECT A FROM T WHERE A == B == 1",
                "SELECT A FROM T WHERE A <> B <> C",
                "SELECT A FROM T WHERE -5 < A < -1",
                "SELECT A FROM T WHERE '2020-01-01' <= D <= '2020-12-31'",
                "SELECT A FROM T WHERE DATE '2020-01-01' <= D <= DATE '2020-12-31'",
                "SELECT A FROM T WHERE 1 < LENGTH(N) < 10",
                "SELECT A FROM T WHERE 1 < A + B * 2 < 10",
                "SELECT A FROM T WHERE 1 < (A + B) < 10",
                "SELECT A FROM T WHERE (A + B) < C < 10");
        }

        [Fact]
        public void DetectsChainedComparisonInEachClause()
        {
            AssertChainedComparison(
                "SELECT A FROM T WHERE B = 1 AND 1 < A < 10",
                "SELECT A FROM T WHERE B = 1 OR 1 < A < 10",
                "SELECT A FROM T WHERE NOT 1 < A < 10",
                "SELECT A FROM T WHERE (1 < A < 10)",
                "SELECT A FROM T WHERE B = 1 AND ((1 < A < 10) OR C = 2)",
                "SELECT A FROM T WHERE NOT (1 < A < 10)",
                "SELECT A FROM T JOIN U ON T.Id = U.TId = 1",
                "SELECT A FROM T GROUP BY A HAVING 1 < COUNT(*) < 10",
                "SELECT CASE WHEN 1 < A < 10 THEN 'x' END FROM T",
                "UPDATE T SET B = 0 WHERE 1 < A < 10",
                "DELETE FROM T WHERE 1 < A < 10");
        }

        [Fact]
        public void DetectsChainedComparisonNextToMySqlLogicalOperators()
        {
            AssertChainedComparison(
                "SELECT A FROM T WHERE 1 < A < 10 && B = 1",
                "SELECT A FROM T WHERE 1 < A < 10 || B = 1",
                "SELECT A FROM T WHERE 1 < A < 10 XOR B = 1",
                "SELECT A FROM T WHERE B = 1 && 1 < A < 10",
                "SELECT A FROM T WHERE B = 1 || 1 < A < 10",
                "SELECT A FROM T WHERE B = 1 XOR 1 < A < 10");
        }

        [Fact]
        public void DoesNotDetectSeparateComparisonsAsChainedComparison()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE 1 < A AND A < 10",
                "SELECT A FROM T WHERE (A = 1) = (B = 1)",
                "SELECT A FROM T WHERE A = (B > 1)",
                "SELECT A FROM T WHERE (A, B) = (1, 2)",
                "SELECT A FROM T WHERE A = (SELECT MAX(A) FROM U WHERE B = 1)",
                "SELECT A FROM T WHERE COALESCE(A, 0) = 1",
                "SELECT A FROM T WHERE A = CASE WHEN B = 1 THEN C ELSE 2 END",
                // MySQL の && と || は AND と OR。
                "SELECT A FROM T WHERE A = 1 && B = 2",
                "SELECT A FROM T WHERE A = 1 || B = 2",
                "SELECT A FROM T WHERE A = 1 XOR B = 2",
                // セミコロンのない次の文や、一覧にない句。
                "SELECT A FROM T WHERE A = 1 IF @b = 2 SELECT 1",
                "SELECT A FROM T WHERE A = 1 QUALIFY RN = 1",
                "SELECT A FROM T WHERE A = 1 START WITH B = 0 CONNECT BY PRIOR Id = ParentId",
                // 代入。 SQL Server では @old = A = 5 と書ける。
                "UPDATE T SET @old = A = 5 WHERE Id = 1",
                "UPDATE T SET A = B = 1 WHERE Id = 1",
                "SELECT A = B = 1 FROM T WHERE Id = 1");
        }

        [Fact]
        public void DoesNotDetectConditionAfterLongNumberAsChainedComparison()
        {
            // 28 桁を超える数値はリテラルとして読まないため、続く AND や OR を値と読み違えないこと。
            AssertNotDetected(
                "SELECT A FROM T WHERE A = 100000000000000000000000000000 AND (B = 1) = TRUE",
                "SELECT A FROM T WHERE A = 100000000000000000000000000000 AND -B = 1",
                "SELECT A FROM T WHERE A < -100000000000000000000000000000 OR (B) = 1",
                "SELECT A FROM T WHERE A = 1000000000000000000000000000.05 AND 'x' = N");
        }

        [Fact]
        public void DoesNotTreatPostgreSqlContainmentOperatorsAsChainedComparison()
        {
            // @ と # は名前に使える文字でもあるため、空白がなければ、前後の名前とつながった語になる。
            AssertNotDetected(
                "SELECT A FROM T WHERE Flag = Tags <@ ARRAY['a']",
                "SELECT A FROM T WHERE Flag = Tags <@ARRAY['a']",
                "SELECT A FROM T WHERE Flag = Tags<@'{a}'",
                "SELECT A FROM T WHERE Flag = Tags <@ @p",
                "SELECT A FROM T WHERE Flag = Tags <@@p",
                "SELECT A FROM T WHERE Flag = Tags <@$1",
                "SELECT A FROM T WHERE Flag = Tags <@ (SELECT Tags FROM U)",
                "SELECT A FROM T WHERE Flag = Tags <@string_to_array(@p, ',')",
                "SELECT A FROM T WHERE Flag = T.Tags <@U.Tags",
                "SELECT A FROM T WHERE Flag = Tags @> ARRAY['a']",
                "SELECT A FROM T WHERE Flag = Tags@>ARRAY['a']",
                "SELECT A FROM T WHERE Flag = T.Tags@>ARRAY['a']",
                "SELECT A FROM T WHERE Flag = :p@>ARRAY['a']",
                "SELECT A FROM T WHERE Flag = Data#>'{a}'",
                "SELECT A FROM T WHERE Flag = T.Data#>'{a}'",
                "SELECT A FROM T WHERE 0.5 > P <@> Q");
        }

        [Fact]
        public void DoesNotTreatOtherOperatorsAsChainedComparison()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE E <-> @q < 0.5",
                "SELECT A FROM T WHERE 0.5 > E <-> @q",
                "SELECT A FROM T WHERE E <=> @q < 0.5",
                "SELECT A FROM T WHERE 0.5 > E <=> @q",
                "SELECT A FROM T WHERE A <=> B",
                "SELECT A FROM T WHERE Data -> 'a' = @p",
                "SELECT A FROM T WHERE 'x' = Data ->> 'a'",
                "SELECT A FROM T WHERE 1 = A >> 2",
                "SELECT A FROM T WHERE 1 = A << 2",
                "SELECT A FROM T WHERE A >> 1 = 2",
                "SELECT A FROM T WHERE F(a => 1, b => 2) = 3",
                "SELECT A FROM T WHERE A = -1",
                "SELECT A FROM T WHERE A=-1 AND B<-1");
        }
    }
}
