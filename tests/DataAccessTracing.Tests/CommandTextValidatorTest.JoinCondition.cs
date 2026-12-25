namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
        [Fact]
        public void DetectsJoinConditionWithoutJoinedTable()
        {
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM T JOIN U ON T.Id = U.TId JOIN V ON T.Id = U.TId",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id",
                "select a from t join u on t.uid = u.id join v on t.vid = u.id",
                "SELECT A FROM T JOIN V ON T.VId = T.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON (T.VId = U.Id)",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId <> U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON dbo.T.VId = dbo.U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON [T].[VId] = [U].[Id]");
            // 結合の種類。
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM T JOIN U ON T.UId = U.Id INNER JOIN V ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id LEFT JOIN V ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id LEFT OUTER JOIN V ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id INNER HASH JOIN V ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id STRAIGHT_JOIN V ON T.VId = U.Id",
                "SELECT A FROM T CROSS JOIN U JOIN V ON T.VId = U.Id");
            // 列の比較以外の条件を含む場合。
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND U.Kind = @kind AND T.B = :b AND T.C = ?",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON U.Kind = 1 AND T.B = N'x' AND T.C = -1.5 AND T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND T.B IN (1, 2) AND T.C BETWEEN 1 AND 2 AND T.D IS NOT NULL AND T.E NOT LIKE 'a%'",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND (T.B = 1 OR U.B = 2)",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND T.B IS DISTINCT FROM U.B",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND COALESCE(T.B, 0) = dbo.F(U.B)",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND LEFT(T.B, 3) = 'abc'");
            // ON の条件の後に続くもの。
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id;",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id, W",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id WHERE V.A = 1",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND T.B > 0. WHERE V.A = 1",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND T.B NOT LIKE 'x!%' ESCAPE '!' WHERE V.A = 1",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND T.B GLOB 'x*'",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND T.B IS NOT DISTINCT FROM U.B",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id ORDER BY V.A",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id LEFT JOIN W ON W.Id = V.WId",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id JOIN W ON W.Id = V.WId",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id CROSS APPLY F(V.Id) X");
            // SELECT 文の外側以外。
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM X WHERE EXISTS (SELECT 1 FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id)",
                "SELECT A FROM X JOIN (T JOIN U ON T.UId = T.Id) ON X.Id = T.Id",
                "UPDATE T SET A = 1 FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id",
                "UPDATE T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id SET T.A = V.A",
                "DELETE T FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id",
                "MERGE INTO T USING U JOIN V ON U.VId = U.Id ON T.Id = U.Id WHEN MATCHED THEN DELETE");
        }

        [Fact]
        public void DetectsJoinConditionWithoutJoinedTableForVariousTableNames()
        {
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V X ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V AS X ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN dbo.V ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN [dbo].[V] AS [X] ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN \"V\" \"X\" ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN `V` `X` ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN #V ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN @v X ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN (SELECT Id FROM W WHERE (B = 1)) X ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN (SELECT Id FROM W) AS X ON T.VId = U.Id",
                // SQL Server のテーブルヒント。
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V WITH (NOLOCK) ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V AS X WITH (NOLOCK, INDEX(IX_V)) ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V (NOLOCK) ON T.VId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V X (NOLOCK) ON T.VId = U.Id");
        }

        [Fact]
        public void DoesNotDetectJoinConditionReferringToJoinedTable()
        {
            AssertNotDetected(
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = V.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON V.Id = T.VId",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.Kind = U.Kind AND V.Id = 1",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON (T.Kind = U.Kind) AND (T.VId = V.Id)",
                "SELECT A FROM T JOIN T X ON T.ParentId = X.Id",
                "SELECT A FROM T JOIN U JOIN V ON U.VId = V.Id ON T.UId = U.Id");
            // 大文字と小文字、引用符、スキーマ名の違い。
            AssertNotDetected(
                "SELECT A FROM T JOIN V ON T.VId = v.Id",
                "SELECT A FROM T JOIN [V] ON T.VId = V.Id",
                "SELECT A FROM T JOIN V ON T.VId = [V].[Id]",
                "SELECT A FROM T JOIN V AS \"X\" ON T.VId = X.Id",
                "SELECT A FROM T JOIN V AS `X` ON T.VId = X.Id",
                "SELECT A FROM T JOIN dbo.V ON T.VId = V.Id",
                "SELECT A FROM T JOIN dbo.V ON dbo.T.VId = dbo.V.Id",
                "SELECT A FROM T JOIN #V ON T.VId = #V.Id",
                "SELECT A FROM T JOIN @v ON T.VId = [@v].Id",
                // Oracle のデータベースリンク。
                "SELECT A FROM T JOIN V@remote ON T.VId = V.Id");
            // 関数の引数などの中だけで参照する場合。 LEFT / RIGHT / INSERT は、結合や文の始まりではなく関数。
            AssertNotDetected(
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.Kind = U.Kind AND COALESCE(V.Id, 0) = T.VId",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.Kind = U.Kind AND LEFT(V.Code, 3) = T.Code",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.Kind = U.Kind AND RIGHT(V.Code, 3) = T.Code",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.Kind = U.Kind AND INSERT(V.Code, 1, 1, 'x') = T.Code",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.Kind = U.Kind AND V.Data.value('(/a)[1]', 'int') = T.VId",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.Kind = U.Kind AND T.VId IN (V.Id, V.OldId)");
            // 句の始まりの語と同じ別名。
            AssertNotDetected(
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V option ON T.Kind = U.Kind AND option.Id = T.VId",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V [left] ON T.Kind = U.Kind AND [left].Id = T.VId");
        }

        [Fact]
        public void DoesNotDetectJoinConditionThatCannotBeRead()
        {
            // 修飾のない列は、どのテーブルのものか分からない。
            AssertNotDetected(
                "SELECT A FROM T JOIN V ON VId = Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND Kind = 1",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND [Kind] = 1",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND COALESCE(Kind, 0) = 1");
            // 副問い合わせと CASE。
            AssertNotDetected(
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND EXISTS (SELECT 1 FROM W WHERE W.VId = V.Id)",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.Kind = U.Kind AND T.VId = CASE WHEN T.B = 1 THEN V.Id ELSE V.OldId END");
            // 列同士を比べない ON は、条件によって結合するかどうかを切り替える書き方。
            AssertNotDetected(
                "SELECT A FROM T LEFT JOIN V ON T.Kind = 1",
                "SELECT A FROM T LEFT JOIN V ON T.Kind = @kind AND T.B = 2",
                "SELECT A FROM T JOIN V ON 1 = 1",
                "SELECT A FROM T LEFT JOIN V ON TRUE");
            // 前の行を参照できる結合 (LATERAL と関数) は、 ON ではなく結合先の中に条件を書ける。
            AssertNotDetected(
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN LATERAL (SELECT Id FROM W WHERE W.TId = T.Id) X ON T.Kind = U.Kind",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN LATERAL F(T.Id) X ON T.Kind = U.Kind",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN F(T.Id) X ON T.Kind = U.Kind",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN F(T.Id) ON T.Kind = U.Kind");
            // ON が別の結合のものである場合。
            AssertNotDetected(
                "SELECT A FROM T JOIN U CROSS JOIN V ON T.UId = U.Id",
                "SELECT A FROM T JOIN U NATURAL JOIN V ON T.UId = U.Id",
                "SELECT A FROM T JOIN U JOIN V USING (Id) ON T.UId = U.Id",
                "SELECT A FROM T JOIN (U CROSS JOIN V) ON T.UId = U.Id",
                "MERGE INTO T USING U ON T.Id = U.Id WHEN MATCHED THEN DELETE",
                "MERGE INTO T USING U CROSS JOIN V ON T.Id = U.Id WHEN MATCHED THEN DELETE",
                "MERGE INTO T USING U JOIN V ON U.VId = V.Id ON T.Id = U.Id WHEN MATCHED THEN DELETE");
            // 名前の後に別の指定が続く結合。
            AssertNotDetected(
                "SELECT A FROM T JOIN V PARTITION (p0) ON T.VId = V.Id",
                "SELECT A FROM T JOIN V USE INDEX (IX_V) ON T.VId = V.Id",
                "SELECT A FROM T JOIN V X INDEXED BY IX_V ON T.VId = X.Id",
                "SELECT A FROM T JOIN V FOR SYSTEM_TIME AS OF @time X ON T.VId = X.Id",
                "SELECT A FROM T JOIN (VALUES (1), (2)) AS X(Id) ON T.VId = X.Id",
                "SELECT A FROM T JOIN db..V X ON T.VId = X.Id");
        }

        [Fact]
        public void DetectsJoinConditionReferringToOriginalNameInsteadOfAlias()
        {
            // 別名を付けた結合先は、元のテーブル名では参照できない。自己結合では、元のテーブル名はもう一方のテーブルを指す。
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM Employees JOIN Employees AS Manager ON Employees.ManagerId = Employees.Id",
                "SELECT A FROM Employees JOIN Employees Manager ON Employees.ManagerId = Employees.Id",
                "SELECT A FROM dbo.Employees JOIN dbo.Employees Manager WITH (NOLOCK) ON dbo.Employees.ManagerId = dbo.Employees.Id");
            AssertNotDetected(
                "SELECT A FROM Employees JOIN Employees AS Manager ON Employees.ManagerId = Manager.Id",
                "SELECT A FROM Employees JOIN Employees Manager ON Employees.ManagerId = Manager.Id",
                // FINAL は、 ClickHouse ではテーブル名の後に続く指定だが、別名のこともある。
                "SELECT A FROM T JOIN V FINAL ON T.VId = V.Id",
                "SELECT A FROM T JOIN V Final ON T.VId = Final.Id");
        }

        [Fact]
        public void TreatsLastPartOfQuotedPathAsJoinedTable()
        {
            // BigQuery では、パス全体を 1 組の引用符で囲み、最後の部分を別名のように使える。
            AssertNotDetected(
                "SELECT A FROM T JOIN `p.d.V` ON T.VId = V.Id",
                "SELECT A FROM `p.d.T` JOIN `p.d.V` ON T.VId = V.Id",
                "SELECT A FROM T JOIN `p.d`.V ON T.VId = V.Id",
                "SELECT A FROM T JOIN `p.d.V` ON T.VId = `p.d.V`.Id",
                "SELECT A FROM T JOIN `p.d.V` X ON T.VId = X.Id",
                "SELECT A FROM T JOIN [a.b] ON T.VId = [a.b].Id");
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN `p.d.V` ON T.VId = U.Id",
                "SELECT A FROM `p.d.T` JOIN `p.d.T` X ON T.ParentId = T.Id",
                // バッククォート以外で囲んだ名前の . は、パスの区切りではなく、 1 つのテーブル名の一部。
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN [archive.U] ON T.UId = U.Id",
                "SELECT A FROM T JOIN U ON T.UId = U.Id JOIN \"archive.U\" ON T.UId = U.Id");
        }

        [Fact]
        public void DoesNotDetectJoinConditionWithUnqualifiedColumnNamedLikeKeyword()
        {
            // 演算子や AND / OR の直後にある語は、句や結合の始まりではなく列。
            AssertNotDetected(
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C = Offset",
                "SELECT A FROM T JOIN V ON T.A = T.B AND Offset = T.C",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C = Offset ORDER BY T.A",
                "SELECT A FROM T JOIN V ON Offset = T.C AND T.A = T.B",
                "SELECT A FROM T JOIN V ON T.A = T.B AND NOT Full",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C LIKE Option",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C BETWEEN 1 AND Minus",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C IS DISTINCT FROM Offset",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C ? Offset");
        }

        [Fact]
        public void DoesNotDetectJoinConditionWithUnqualifiedColumnNamedEscape()
            => AssertNotDetected("SELECT A FROM T JOIN V ON T.A = T.B AND T.C = Escape");

        [Fact]
        public void DoesNotDetectJoinConditionWithUnqualifiedColumnNamedLike()
        {
            // 値を書く位置にある Like は、演算子ではなく、結合先の列かもしれない。
            AssertNotDetected(
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C = Like",
                "SELECT A FROM T JOIN V ON T.A = T.B AND Like = T.C",
                "SELECT A FROM T JOIN V ON T.A = T.B AND (Like = T.C OR T.C = 1)",
                "SELECT A FROM T JOIN V ON T.A = T.B AND COALESCE(T.C, Like) = 1",
                "SELECT A FROM T JOIN V ON T.A = T.B AND ABS(DISTINCT Glob) = 1",
                "SELECT A FROM T JOIN V ON T.A = T.B AND TRIM('x' FROM Glob) = 'a'",
                "SELECT A FROM T JOIN V ON T.A = T.B AND SUBSTRING(T.C FROM Glob) = 'a'");
        }

        [Fact]
        public void DoesNotDetectJoinConditionWithUnqualifiedColumnStartingWithDollarSign()
            => AssertNotDetected("SELECT A FROM T JOIN V ON T.A = T.B AND T.C = $col");

        [Fact]
        public void DetectsJoinConditionFollowedByClauseAfterValue()
        {
            // 値の直後にある語は、句や結合の始まり。
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C = 1 ORDER BY T.A",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C = 'x' ORDER BY T.A",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C = @c ORDER BY T.A",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C = $1 ORDER BY T.A",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C = ? ORDER BY T.A",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C = TRUE ORDER BY T.A",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C IS NOT NULL ORDER BY T.A",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C IN (1, 2) ORDER BY T.A");
        }

        [Fact]
        public void DetectsJoinConditionOnlyWithComparisonOperators()
        {
            AssertJoinConditionWithoutJoinedTable(
                "SELECT A FROM T JOIN V ON T.A != T.B",
                "SELECT A FROM T JOIN V ON T.A < T.B",
                "SELECT A FROM T JOIN V ON T.A <= T.B",
                "SELECT A FROM T JOIN V ON T.A > T.B",
                "SELECT A FROM T JOIN V ON T.A >= T.B");
            AssertNotDetected(
                "SELECT A FROM T LEFT JOIN V ON T.A >> T.B = 1",
                "SELECT A FROM T LEFT JOIN V ON T.A << T.B = 1",
                "SELECT A FROM T LEFT JOIN V ON T.A & T.B = 1",
                "SELECT A FROM T LEFT JOIN V ON T.A - T.B = 1");
        }

        [Fact]
        public void DoesNotFailOnIncompleteJoin()
        {
            AssertNotDetected(
                "SELECT A FROM T JOIN V ON",
                "SELECT A FROM T JOIN",
                "SELECT A FROM T JOIN V X WITH (NOLOCK ON T.A = T.B",
                "SELECT A FROM T JOIN (SELECT A ON T.A = T.B",
                "SELECT A FROM T JOIN V ON T.A =",
                "SELECT A FROM T JOIN V ON T.A = T.",
                "SELECT A FROM T JOIN V ON T.A = \"",
                "SELECT A FROM T JOIN [");
        }
    }
}
