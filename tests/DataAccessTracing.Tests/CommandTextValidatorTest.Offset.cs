namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
        [Fact]
        public void DetectsOffsetWithoutOrderBy()
        {
            AssertOffsetWithoutOrderByClause(
                "SELECT A FROM T LIMIT 10 OFFSET 20",
                "select a from t limit 10 offset 20",
                "SELECT A FROM T LIMIT @take OFFSET @skip",
                "SELECT A FROM T LIMIT :take OFFSET :skip",
                "SELECT A FROM T LIMIT $1 OFFSET $2",
                "SELECT A FROM T LIMIT ? OFFSET ?",
                "SELECT A FROM T LIMIT ALL OFFSET 20",
                "SELECT A FROM T OFFSET 20",
                "SELECT A FROM T OFFSET 20 LIMIT 10;",
                "SELECT A FROM T WHERE B = @b LIMIT 10 OFFSET 20",
                "SELECT A FROM T WHERE B = ? LIMIT 10 OFFSET ?",
                "SELECT A, COUNT(*) FROM T GROUP BY A LIMIT 10 OFFSET 20",
                "SELECT A FROM T OFFSET 20 ROWS FETCH NEXT 10 ROWS ONLY",
                "SELECT A FROM T OFFSET :skip ROWS FETCH FIRST :take ROWS ONLY",
                "SELECT A FROM T LIMIT 10 OFFSET 20 FOR UPDATE",
                "SELECT A FROM T Like OFFSET 20",
                "SELECT A FROM T Glob LIMIT 20, 10",
                "SELECT A FROM T Offset LIMIT 10 OFFSET 20",
                "SELECT A FROM T WHERE B > 0. OFFSET 20");
        }

        [Fact]
        public void DetectsOffsetExpressionWithoutOrderBy()
        {
            AssertOffsetWithoutOrderByClause(
                "SELECT A FROM T LIMIT @size OFFSET (@page - 1) * @size",
                "SELECT A FROM T LIMIT ? OFFSET (? - 1) * ?",
                "SELECT A FROM T LIMIT @size OFFSET @page * @size",
                "SELECT A FROM T OFFSET (:page - 1) * :size ROWS FETCH NEXT :size ROWS ONLY",
                "SELECT A FROM T LIMIT 10 OFFSET 0 + 20",
                "SELECT A FROM T LIMIT 10 OFFSET (0 + 20)",
                "SELECT A FROM T LIMIT 10 OFFSET (0) + 20",
                "SELECT A FROM T LIMIT 1 + 9 OFFSET 20",
                "SELECT A FROM T LIMIT (1 + 9) OFFSET 20",
                "SELECT A FROM T LIMIT 20, 1 + 9",
                "SELECT A FROM T OFFSET 20 ROWS FETCH NEXT 1 PERCENT ROWS ONLY",
                "(SELECT A FROM T) UNION ALL (SELECT A FROM U) LIMIT 10 OFFSET (@page - 1) * 10");
        }

        [Fact]
        public void DetectsLimitWithOffsetWithoutOrderBy()
        {
            // MySQL と SQLite の LIMIT 20, 10 は、 LIMIT 10 OFFSET 20 と同じ意味。
            AssertOffsetWithoutOrderByClause(
                "SELECT A FROM T LIMIT 20, 10",
                "SELECT A FROM T LIMIT @skip, @take",
                "SELECT A FROM T LIMIT ?, ?",
                "SELECT A FROM T LIMIT :skip, :take",
                // カンマの後の副問い合わせは、テーブルではなく件数。
                "SELECT A FROM T LIMIT 20, (SELECT B FROM U ORDER BY C LIMIT 1)",
                "SELECT A FROM T WHERE B = 1 LIMIT @skip, (SELECT B FROM U ORDER BY C LIMIT 1)");
        }

        [Fact]
        public void DetectsOffsetWithOrderByOfOtherQueries()
        {
            // ウィンドウや集計関数、値を求める副問い合わせの ORDER BY は、結果の並び順を決めない。
            AssertOffsetWithoutOrderByClause(
                "SELECT A, ROW_NUMBER() OVER (ORDER BY B) FROM T LIMIT 10 OFFSET 20",
                "SELECT A, RANK() OVER W FROM T WINDOW W AS (ORDER BY B) LIMIT 10 OFFSET 20",
                "SELECT STRING_AGG(A, ',' ORDER BY A) FROM T GROUP BY B LIMIT 10 OFFSET 20",
                "SELECT (SELECT B FROM U ORDER BY C LIMIT 1) FROM T LIMIT 10 OFFSET 20",
                "SELECT A IS DISTINCT FROM 1, (SELECT B FROM U ORDER BY C LIMIT 1) FROM T LIMIT 10 OFFSET 20",
                "SELECT A, B FROM T UNION ALL SELECT A, (SELECT B FROM U ORDER BY C LIMIT 1) FROM T LIMIT 10 OFFSET 20",
                "SELECT A FROM T WHERE B IN (SELECT B FROM U ORDER BY C LIMIT 5) LIMIT 10 OFFSET 20",
                "SELECT A FROM T WHERE B IS DISTINCT FROM (SELECT B FROM U ORDER BY C LIMIT 1) LIMIT 10 OFFSET 20",
                "SELECT A FROM T GROUP BY A, (SELECT B FROM U ORDER BY C LIMIT 1) LIMIT 10 OFFSET 20",
                "SELECT * FROM (SELECT A, ROW_NUMBER() OVER (ORDER BY B) N FROM T) X LIMIT 10 OFFSET 20",
                "SELECT * FROM T JOIN LATERAL (SELECT B FROM U WHERE U.TId = T.Id ORDER BY C LIMIT 1) X ON TRUE LIMIT 10 OFFSET 20",
                "SELECT * FROM T, LATERAL (SELECT B FROM U WHERE U.TId = T.Id ORDER BY C LIMIT 1) X LIMIT 10 OFFSET 20",
                "SELECT * FROM T CROSS APPLY (SELECT B FROM U WHERE U.TId = T.Id ORDER BY C) X OFFSET 20 ROWS",
                "SELECT T.Order FROM T LIMIT 10 OFFSET 20",
                "SELECT A FROM T ORDER BY A; SELECT A FROM U LIMIT 10 OFFSET 20",
                "SELECT A FROM T LIMIT 10 OFFSET 20; SELECT A FROM U ORDER BY A");
        }

        [Fact]
        public void DetectsOffsetOfSetOperationWithOrderedOperand()
        {
            // 集合演算の対象が並んでいても、結果全体の並び順は決まらない。
            AssertOffsetWithoutOrderByClause(
                "(SELECT A FROM T ORDER BY A LIMIT 10) UNION ALL (SELECT A FROM U) LIMIT 10 OFFSET 20",
                "(SELECT A FROM T) UNION ALL (SELECT A FROM U ORDER BY A LIMIT 10) LIMIT 10 OFFSET 20",
                "(SELECT A FROM T ORDER BY A) EXCEPT (SELECT A FROM U ORDER BY A) LIMIT 10 OFFSET 20",
                "SELECT * FROM ((SELECT A FROM T ORDER BY A) UNION ALL (SELECT A FROM U)) X LIMIT 10 OFFSET 20",
                "SELECT A FROM (SELECT A FROM T ORDER BY A) X UNION ALL SELECT A FROM U LIMIT 10 OFFSET 20",
                "SELECT A FROM U UNION ALL SELECT A FROM (SELECT A FROM T ORDER BY A) X LIMIT 10 OFFSET 20",
                "WITH X AS (SELECT A FROM T ORDER BY A) SELECT A FROM X UNION ALL SELECT A FROM U LIMIT 10 OFFSET 20");
        }

        [Fact]
        public void DetectsOffsetWithoutOrderByInSubquery()
        {
            AssertOffsetWithoutOrderByClause(
                "SELECT * FROM (SELECT A FROM T LIMIT 10 OFFSET 20) X ORDER BY A",
                "SELECT A FROM T WHERE B IN (SELECT B FROM U LIMIT 10 OFFSET 20) ORDER BY A",
                "WITH X AS (SELECT A FROM T LIMIT 10 OFFSET 20) SELECT * FROM X ORDER BY A",
                "SELECT A FROM T UNION ALL SELECT A FROM U LIMIT 10 OFFSET 20",
                "(SELECT A FROM T) UNION ALL (SELECT A FROM U) LIMIT 10 OFFSET 20");
        }

        [Fact]
        public void DoesNotDetectOffsetWithOrderBy()
        {
            AssertNotDetected(
                "SELECT A FROM T ORDER BY A LIMIT 10 OFFSET 20",
                "SELECT A FROM T ORDER BY A LIMIT 20, 10",
                "SELECT A FROM T ORDER BY A OFFSET (@page - 1) * @size ROWS FETCH NEXT @size ROWS ONLY",
                "SELECT A FROM T ORDER BY (SELECT NULL) OFFSET 20 ROWS",
                "SELECT A FROM T ORDER SIBLINGS BY A OFFSET 20 ROWS",
                "SELECT A FROM T UNION ALL SELECT A FROM U ORDER BY A LIMIT 10 OFFSET 20",
                "(SELECT A FROM T) UNION ALL (SELECT A FROM U) ORDER BY A LIMIT 10 OFFSET 20",
                "SELECT * FROM (SELECT A FROM T ORDER BY A LIMIT 10 OFFSET 20) X");
        }

        [Fact]
        public void DoesNotDetectOffsetOfOrderedSubquery()
        {
            // 標準では副問い合わせの並び順は外側に引き継がれないが、ページングの共通処理でよく使われ、期待どおりに動くことが多い。
            AssertNotDetected(
                "SELECT * FROM (SELECT A FROM T ORDER BY A) X LIMIT 10 OFFSET 20",
                "SELECT * FROM (SELECT A FROM (SELECT A FROM T ORDER BY A) Y) X LIMIT 10 OFFSET 20",
                "SELECT * FROM ((SELECT A FROM T ORDER BY A)) X LIMIT 10 OFFSET 20",
                "(SELECT A FROM T ORDER BY A) LIMIT 10 OFFSET 20",
                "WITH X AS (SELECT A FROM T) (SELECT A FROM X ORDER BY A) LIMIT 10 OFFSET 20",
                "SELECT * FROM U JOIN (SELECT A FROM T ORDER BY A) X ON U.A = X.A LIMIT 10 OFFSET 20",
                "SELECT * FROM U, (SELECT A FROM T ORDER BY A) X WHERE U.A = X.A LIMIT 10 OFFSET 20",
                "SELECT * FROM U Limit, (SELECT A FROM T ORDER BY A) X LIMIT 10 OFFSET 20",
                "SELECT * FROM U Offset, (SELECT A FROM T ORDER BY A) X LIMIT 20, 10",
                "SELECT * FROM Window, (SELECT A FROM T ORDER BY A) X LIMIT 20, 10",
                "SELECT * FROM (SELECT A FROM T ORDER BY A) X JOIN LATERAL (SELECT B FROM U WHERE U.A = X.A) Y ON TRUE LIMIT 10 OFFSET 20",
                "WITH X AS (SELECT A FROM T ORDER BY A) SELECT * FROM X LIMIT 10 OFFSET 20",
                "WITH X AS MATERIALIZED (SELECT A FROM T ORDER BY A) SELECT * FROM X LIMIT 10 OFFSET 20",
                "SELECT * FROM (WITH Y AS (SELECT A FROM T) SELECT A FROM Y ORDER BY A) X LIMIT 10 OFFSET 20",
                "SELECT * FROM (SELECT A FROM T UNION ALL SELECT A FROM U ORDER BY A) X LIMIT 10 OFFSET 20",
                "SELECT * EXCEPT (B) FROM (SELECT A, B FROM T ORDER BY A) X LIMIT 10 OFFSET 20");
        }

        [Fact]
        public void DoesNotDetectOffsetOfOrderedSubqueryInParenthesizedJoin()
        {
            AssertNotDetected(
                "SELECT * FROM (T JOIN (SELECT A FROM U ORDER BY A) X ON T.A = X.A) LIMIT 10 OFFSET 20",
                "SELECT * FROM ((T JOIN (SELECT A FROM U ORDER BY A) X ON T.A = X.A) JOIN V ON T.A = V.A) LIMIT 10 OFFSET 20",
                "SELECT * FROM V JOIN (T JOIN (SELECT A FROM U ORDER BY A) X ON T.A = X.A) ON T.A = V.A LIMIT 10 OFFSET 20",
                "SELECT * FROM V, (T JOIN (SELECT A FROM U ORDER BY A) X ON T.A = X.A) LIMIT 10 OFFSET 20",
                "SELECT * FROM V LEFT JOIN (T, (SELECT A FROM U ORDER BY A) X) ON T.A = V.A LIMIT 10 OFFSET 20",
                "SELECT * FROM T STRAIGHT_JOIN (SELECT A FROM U ORDER BY A) X ON T.A = X.A LIMIT 10 OFFSET 20");
            // 結合の中でも、値を求める副問い合わせと LATERAL の ORDER BY は、結果の並び順を決めない。
            AssertOffsetWithoutOrderByClause(
                "SELECT * FROM (T JOIN U ON T.A = U.A) LIMIT 10 OFFSET 20",
                "SELECT * FROM (T JOIN U ON T.A = (SELECT B FROM V ORDER BY C LIMIT 1)) LIMIT 10 OFFSET 20",
                "SELECT * FROM (T JOIN U ON T.A = F(1, (SELECT B FROM V ORDER BY C LIMIT 1))) LIMIT 10 OFFSET 20",
                "SELECT * FROM (T JOIN U ON (T.A, 1) IN ((SELECT B, C FROM V ORDER BY C LIMIT 1))) LIMIT 10 OFFSET 20",
                "SELECT * FROM (T JOIN LATERAL (SELECT B FROM U WHERE U.TId = T.Id ORDER BY C LIMIT 1) X ON TRUE) LIMIT 10 OFFSET 20",
                "SELECT * FROM (VALUES (1, 2), (3, (SELECT B FROM U ORDER BY C LIMIT 1))) X LIMIT 10 OFFSET 20");
        }

        [Fact]
        public void DoesNotDetectZeroOffset()
        {
            // PostgreSQL では、最適化を抑えるために OFFSET 0 と書くことがある。
            AssertNotDetected(
                "SELECT * FROM (SELECT A FROM T WHERE B = 1 OFFSET 0) X WHERE A = 1",
                "SELECT A FROM T LIMIT 10 OFFSET 0",
                "SELECT A FROM T LIMIT 10 OFFSET (0)",
                "SELECT A FROM T OFFSET ((0)) LIMIT 10",
                "SELECT A FROM T LIMIT 0, 10",
                "SELECT A FROM T OFFSET 0 ROWS FETCH NEXT 10 ROWS ONLY");
        }

        [Fact]
        public void DoesNotDetectOffsetLimitedToSingleRow()
        {
            // ランダムに 1 行を選ぶ場合や、 n 行より多いかを調べる場合は、並び順を決めなくてよい。
            AssertNotDetected(
                "SELECT A FROM T LIMIT 1 OFFSET @n",
                "SELECT A FROM T OFFSET @n LIMIT 1",
                "SELECT A FROM T OFFSET ? LIMIT 1",
                "SELECT A FROM T LIMIT @n, 1",
                "SELECT A FROM T LIMIT 1 OFFSET (@n - 1)",
                "SELECT A FROM T LIMIT (1) OFFSET 20",
                "SELECT A FROM T LIMIT @n, (1)",
                "SELECT A FROM T OFFSET :n ROWS FETCH NEXT (1) ROWS ONLY",
                "SELECT A FROM T OFFSET :n ROWS FETCH NEXT 1 ROW ONLY",
                "SELECT A FROM T OFFSET :n ROWS FETCH FIRST ROW ONLY",
                "SELECT A FROM T OFFSET 20 ROWS FETCH FIRST ROWS ONLY",
                "SELECT A FROM T OFFSET 20 ROWS FETCH NEXT ROWS ONLY");
        }

        [Fact]
        public void DoesNotDetectLimitWithoutOffset()
        {
            AssertNotDetected(
                "SELECT A FROM T LIMIT 10",
                "SELECT A FROM T LIMIT @take",
                "SELECT (SELECT A FROM T LIMIT 10), 20",
                "SELECT A FROM T FETCH FIRST 10 ROWS ONLY");
        }

        [Fact]
        public void DoesNotTreatNamesAsOffset()
        {
            AssertNotDetected(
                "SELECT Offset, A FROM T",
                "SELECT A Offset FROM T",
                "SELECT T.Offset FROM T WHERE T.Offset > 10",
                "SELECT A FROM T WHERE Offset = 10",
                "SELECT A FROM T WHERE B = Offset AND C = 1",
                "SELECT A FROM T WHERE T.Offset ? 'x'",
                "SELECT A FROM T WHERE Offset(A) = 1 GROUP BY Offset(A)",
                "SELECT A[OFFSET(1)] FROM T",
                "SELECT A FROM T UNION ALL SELECT Offset(A) FROM U",
                "INSERT INTO Offset (A) VALUES (1)",
                "INSERT INTO T (Limit, Offset) VALUES (@limit, @offset)",
                "UPDATE T SET Offset = 10 WHERE Id = @id",
                "SELECT Limit, Offset FROM T",
                "SELECT A FROM T WHERE B = :offset",
                "SELECT 'LIMIT 10 OFFSET 20' FROM T",
                "SELECT A FROM T -- LIMIT 10 OFFSET 20");
        }

        [Fact]
        public void DoesNotTreatTableNamesAndAliasesAsOffset()
        {
            AssertNotDetected(
                "SELECT A FROM T JOIN (VALUES (1), (2)) AS Offset(n) ON T.Id = Offset.n",
                "SELECT A FROM (VALUES (1, 2)) AS Offset (n, m)",
                "SELECT A FROM T CROSS APPLY (SELECT 1) AS Offset(n)",
                "SELECT A FROM T UNION ALL SELECT A FROM U AS Offset(A)",
                "SELECT A FROM T JOIN Offset (NOLOCK) ON T.Id = Offset.Id",
                "SELECT A FROM T CROSS JOIN Offset(1) X",
                "SELECT A FROM T CROSS APPLY Offset(T.Id) X");
            AssertOffsetWithoutOrderByClause(
                "SELECT A FROM (SELECT A FROM T) OFFSET (@page - 1) * @size ROWS",
                "SELECT A FROM (VALUES (1)) AS Offset(n) OFFSET (@page - 1) * @size ROWS");
        }
    }
}
