using System.Data;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Tests.Mocks;

namespace DataAccessTracing.Tests
{
    public partial class CommandExecutionInfoTest
    {
        private static void AssertParameterInComment(bool expected, string parameterName, params string[] commandTexts)
        {
            foreach (var commandText in commandTexts)
            {
                CommandTextIssue[] expectedIssues = expected ? [CommandTextIssue.ParameterInComment] : [];
                Assert.True(expectedIssues.SequenceEqual(GetNotifiedIssues(commandText, [parameterName])), $"{parameterName}: {commandText}");
            }
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInComment()
        {
            AssertParameterInComment(true, "@id",
                "SELECT A FROM T -- all rows WHERE Id = @id",
                "SELECT A FROM T --all rows WHERE Id = @id",
                "select a from t -- all rows where id = @ID",
                "SELECT A FROM T WHERE B = 1 -- active only AND Id = @id",
                "SELECT A FROM T WHERE B = 1 -- active only OR Id = @id",
                "UPDATE T SET A = 1 WHERE B = 2 -- this tenant AND Id = @id",
                "DELETE FROM T WHERE B = 2 -- this tenant AND Id = @id",
                "SELECT A FROM T JOIN U ON U.TId = T.Id -- active only AND U.Id = @id",
                "SELECT A FROM T GROUP BY A -- large groups HAVING COUNT(*) > @id",
                "SELECT A FROM T ORDER BY A -- first page LIMIT @id",
                "SELECT A FROM T ORDER BY A LIMIT 10 -- next page OFFSET @id",
                "SELECT A FROM T ORDER BY A OFFSET 0 ROWS -- first page FETCH NEXT @id ROWS ONLY",
                "SELECT A FROM T; -- the others SELECT A FROM U WHERE Id = @id",
                // 説明の文の中の引用符は、閉じていないことがある。
                "SELECT A FROM T -- the user's rows WHERE Id = @id",
                "SELECT A FROM T -- 有効なユーザーのみ WHERE Id = @id",
                "SELECT A FROM T -- TODO: WHERE Id = @id",
                "SELECT A FROM T /* T */ -- all rows WHERE Id = @id");
            AssertParameterInComment(true, ":id", "SELECT A FROM T -- all rows WHERE Id = :id");
            AssertParameterInComment(true, "$id", "SELECT A FROM T -- all rows WHERE Id = $id");
            AssertParameterInComment(true, "?id", "SELECT A FROM T -- all rows WHERE Id = ?id");
            // 記号を付けずに登録した名前 (Dapper など)。
            AssertParameterInComment(true, "id", "SELECT A FROM T -- all rows WHERE Id = @id");
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInCommentOfMultilineCommandText()
        {
            // 1 か所だけ改行を忘れた場合。
            AssertParameterInComment(true, "@id",
                "SELECT A\r\nFROM T -- all rows WHERE Id = @id\r\nORDER BY A",
                "SELECT A\nFROM T\nWHERE B = 1 -- active only AND Id = @id\nORDER BY A",
                "SELECT 'a\r\nb' FROM T -- all rows WHERE Id = @id");
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInCommentWithoutSpaceBeforeClause()
        {
            // 改行だけでなく空白も忘れると、句の語が前の語につながる。
            AssertParameterInComment(true, "@id",
                "SELECT A FROM T -- all rowsWHERE Id = @id",
                "SELECT A FROM T -- rowsWHERE Id = @id",
                "SELECT A FROM T -- rowsWHERE(Id = @id)",
                "SELECT A FROM T -- rowsWHERE (Id = @id)",
                "SELECT A FROM T -- rows WHERE(Id = @id)",
                "SELECT A FROM T WHERE B = 1 -- 有効なユーザーのみAND Id = @id");
            AssertParameterInComment(false, "@id",
                "SELECT A FROM T -- brand @id",
                "SELECT A FROM T -- BRAND @id",
                "SELECT A FROM T -- MAX_OR @id");
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterCommentedOutByNegativeNumber()
        {
            // 負の数を文字列として埋め込むと、 - が 2 つ続いてコメントになる。
            AssertParameterInComment(true, "@id", "SELECT A FROM T WHERE B > C--1 AND Id = @id");
        }

        [Fact]
        public void CommandTextValidationDoesNotNotifyParameterReferencedOutsideComment()
        {
            AssertParameterInComment(false, "@id",
                "SELECT A FROM T WHERE Id = @id",
                "SELECT A FROM T WHERE Id = @id -- all rows WHERE Id = @id",
                "SELECT A FROM T -- all rows WHERE Id = @id\r\nWHERE Id = @ID",
                "SELECT A FROM T -- all rows WHERE Id = @id\r\nWHERE Id = :id",
                "SELECT A FROM T WHERE N = '-- all rows WHERE' AND Id = @id");
        }

        [Fact]
        public void CommandTextValidationDoesNotNotifyParameterCommentedOutOnPurpose()
        {
            AssertParameterInComment(false, "@id",
                "SELECT A FROM T -- WHERE Id = @id",
                "SELECT A FROM T --WHERE Id = @id",
                "SELECT A FROM T --- WHERE Id = @id AND B = 1",
                "SELECT A FROM T WHERE B = 1 -- AND Id = @id",
                "SELECT A FROM T WHERE B = 1 -- or Id = @id AND C = 2",
                "SELECT A FROM T -- LEFT JOIN U ON U.Id = @id",
                "SELECT A FROM T -- ORDER BY A LIMIT @id",
                "SELECT A FROM T; -- DELETE FROM T WHERE Id = @id",
                "SELECT A FROM T; -- WITH U AS (SELECT Id FROM V) SELECT * FROM U WHERE Id = @id",
                "SELECT A FROM T; -- IF EXISTS (SELECT 1 FROM U WHERE Id = @id) DELETE FROM U",
                "SELECT A FROM T; -- WHILE EXISTS (SELECT 1 FROM U WHERE Id = @id) DELETE TOP (10) FROM U",
                "SELECT A FROM T; -- BEGIN DELETE FROM U WHERE Id = @id END",
                "SELECT A FROM T; -- REPLACE INTO U SELECT A FROM V WHERE Id = @id",
                "SELECT A FROM T; -- EXPLAIN SELECT A FROM U WHERE Id = @id",
                "SELECT A FROM T -- WITH (NOLOCK) WHERE Id = @id",
                "SELECT A -- , (SELECT MAX(B) FROM U WHERE Id = @id)\r\nFROM T",
                "SELECT A FROM T WHERE B = 1 -- B = 2 AND Id = @id",
                "SELECT A FROM T WHERE B = 1 -- (B IS NULL OR Id = @id)",
                // 値を書く位置では、句の語で始まらなくても条件や値になる。
                "SELECT A FROM T WHERE -- EXISTS (SELECT 1 FROM U WHERE U.Id = @id) AND\r\nB = 1",
                "SELECT A FROM T WHERE B = 1 AND -- C IS NULL OR Id = @id AND\r\nD = 2",
                "SELECT A, -- COALESCE((SELECT MAX(B) FROM U WHERE Id = @id), 0),\r\nC FROM T");
        }

        [Fact]
        public void CommandTextValidationDoesNotNotifyParameterInCommentedOutExpression()
        {
            // CASE の WHEN、副問い合わせの中の句、関数で始まる式は、改行を忘れてコメントになった句ではない。
            AssertParameterInComment(false, "@id",
                "SELECT A, B -- CASE WHEN @id = 1 THEN C ELSE D END\r\nFROM T",
                "SELECT A, B -- CASE A WHEN @id THEN C ELSE D END\r\nFROM T",
                "SELECT A, B -- C + CASE WHEN @id > 0 THEN 1 ELSE 0 END\r\nFROM T",
                "SELECT A, B -- MAX(CASE WHEN @id > 0 THEN C END)\r\nFROM T",
                "SELECT A FROM T WHERE B = 1 -- EXISTS (SELECT 1 FROM U WHERE Id = @id)",
                "SELECT A FROM T WHERE B = 1 -- NOT EXISTS (SELECT 1 FROM U WHERE Id = @id)",
                "SELECT A FROM T WHERE B = 1 -- C IN ( SELECT C FROM U WHERE Id = @id)",
                "SELECT A FROM T WHERE B = 1 -- DATEDIFF(day, C, D) BETWEEN 1 AND @id");
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInCommentAfterDescriptionSimilarToExpression()
        {
            AssertParameterInComment(true, "@id",
                "SELECT A FROM T -- case insensitive WHERE N = @id",
                "SELECT A FROM T -- please select rows WHERE Id = @id",
                "SELECT A FROM T -- the row(s) WHERE Id = @id",
                "SELECT A FROM T -- active (not deleted) WHERE Id = @id",
                "SELECT A FROM T -- not deleted WHERE Id = @id",
                "SELECT A FROM T -- 有効(削除済みを除く) WHERE Id = @id",
                "SELECT A FROM T WHERE B = 1 -- active only AND EXISTS (SELECT 1 FROM U WHERE Id = @id)");
        }

        [Fact]
        public void CommandTextValidationDoesNotNotifyParameterInOtherComments()
        {
            AssertParameterInComment(false, "@id",
                // 行の先頭から始まるコメントは、コメントアウトした行のことが多い。
                "SELECT A FROM T\r\n-- active only AND Id = @id\r\nWHERE B = 1",
                "SELECT A FROM T /* a\r\nb */ -- active only AND Id = @id",
                "-- all rows WHERE Id = @id\r\nSELECT A FROM T",
                "SELECT A FROM T /* all rows WHERE Id = @id */",
                // 句の語がないか、名前が句の語より前にある。
                "SELECT A FROM T -- @id",
                "SELECT A FROM T -- see @id",
                "SELECT A FROM T -- see @id WHERE B = 1",
                "SELECT A FROM T -- see @where @id",
                // 別のパラメーター。
                "SELECT A FROM T -- all rows WHERE Id = @ids",
                "SELECT A FROM T -- all rows WHERE Id = @@id",
                "SELECT A FROM T -- all rows WHERE Id = id");
            Assert.Empty(GetNotifiedIssues("SELECT A FROM T -- all rows WHERE Id = @id", []));
        }

        [Fact]
        public void CommandTextValidationDoesNotTreatParameterNamedLikeClauseAsClause()
        {
            AssertParameterInComment(false, "@offset", "SELECT A FROM T -- see @limit, @offset");
            AssertParameterInComment(false, ":offset", "SELECT A FROM T -- see :limit, :offset");
            AssertParameterInComment(false, "$offset", "SELECT A FROM T -- see $limit, $offset");
            AssertParameterInComment(false, "?offset", "SELECT A FROM T -- see ?limit, ?offset");
            // 名前の末尾が句の語と同じ場合も、句の語が前の語につながったものとはみなさない。
            AssertParameterInComment(false, "@id", "SELECT A FROM T -- see @isON, @id");
            AssertParameterInComment(false, ":id", "SELECT A FROM T -- see :isON, :id");
            AssertParameterInComment(false, "$id", "SELECT A FROM T -- see $isON, $id");
            AssertParameterInComment(false, "?id", "SELECT A FROM T -- see ?isON, ?id");
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInCommentOnlyInNamedMode()
        {
            const string commandText = "SELECT A FROM T -- all rows WHERE Id = :id";

            Assert.Equal(new[] { CommandTextIssue.ParameterInComment }, GetNotifiedIssues(commandText, [":id"], ParameterBindingMode.NamedCaseSensitive));
            Assert.Empty(GetNotifiedIssues(commandText, [":ID"], ParameterBindingMode.NamedCaseSensitive));
            Assert.Empty(GetNotifiedIssues(commandText, [":id"], ParameterBindingMode.Positional));
            Assert.Empty(GetNotifiedIssues(commandText, [":id"], ParameterBindingMode.OraclePositional));
            Assert.Empty(GetNotifiedIssues(commandText, [":id"], commandType: CommandType.StoredProcedure));
        }

        [Fact]
        public void CommandTextValidationNotifiesParameterInCommentAfterOtherIssues()
        {
            const string commandText = "UPDATE T SET N = '@name' -- all rows WHERE Id = @id";

            Assert.Equal(new[] { CommandTextIssue.MissingWhereClause }, GetNotifiedIssues(commandText, ["@name", "@id"]));
            Assert.Equal(new[] { CommandTextIssue.ParameterInStringLiteral },
                GetNotifiedIssues(commandText, ["@name", "@id"], suppressedIssues: [CommandTextIssue.MissingWhereClause]));
            Assert.Equal(new[] { CommandTextIssue.ParameterInComment },
                GetNotifiedIssues(commandText, ["@name", "@id"], suppressedIssues: [CommandTextIssue.MissingWhereClause, CommandTextIssue.ParameterInStringLiteral]));
            Assert.Empty(GetNotifiedIssues(commandText, ["@name", "@id"],
                suppressedIssues: [CommandTextIssue.MissingWhereClause, CommandTextIssue.ParameterInStringLiteral, CommandTextIssue.ParameterInComment]));
            Assert.Empty(GetNotifiedIssues(commandText, ["@name"],
                suppressedIssues: [CommandTextIssue.MissingWhereClause, CommandTextIssue.ParameterInStringLiteral]));
        }

        [Fact]
        public void CommandTextValidationKeepsParametersAfterThrowingForUnusedParameterName()
        {
            static void AssertParametersKept(CommandTextIssue expected, string commandText)
            {
                TestParameterCollection parameters =
                [
                    new TestParameter { ParameterName = "@other", Value = 1 },
                    new TestParameter { ParameterName = "@id", Value = 2 },
                ];
                var info = CreateCommandExecutionInfo(commandText, CommandType.Text, parameters,
                    nameof(CommandTextValidationKeepsParametersAfterThrowingForUnusedParameterName), new DefaultDataAccessTraceHandler(), false,
                    isCommandTextValidationEnabled: true);

                var ex = Assert.Throws<CommandTextIssueException>(() =>
                {
                    using (info.GetDisposer())
                        info.Begin();
                });

                // 実行終了後も、値が使われないパラメーターを調べられること。
                Assert.Equal(expected, ex.Reason);
                Assert.Equal(new object?[] { 1, 2 }, ex.ExecutionInfo.GetParameters().Select(parameter => parameter.Value));
            }

            AssertParametersKept(CommandTextIssue.ParameterInStringLiteral, "SELECT A FROM T WHERE B = @other AND N = '@id'");
            AssertParametersKept(CommandTextIssue.ParameterInComment, "SELECT A FROM T WHERE B = @other -- all rows AND Id = @id");
        }

        [Fact]
        public void CommandTextValidationDoesNotKeepParametersWhenUnusedParameterNameIsSuppressed()
        {
            static CommandExecutionInfo CreateInfo(params string[] suppressedHashes)
            {
                TestParameterCollection parameters = [new TestParameter { ParameterName = "@id", Value = 1 }];
                return CreateCommandExecutionInfo("SELECT A FROM T WHERE N = '@id'", CommandType.Text, parameters,
                    nameof(CommandTextValidationDoesNotKeepParametersWhenUnusedParameterNameIsSuppressed), new DefaultDataAccessTraceHandler(), false,
                    isCommandTextValidationEnabled: true, validationSuppressedCommandTextHashes: suppressedHashes);
            }

            var info = CreateInfo(CreateInfo().CommandTextHash);
            using (info.GetDisposer())
                info.Begin();

            // 通知しない場合は、実行のたびにパラメーターの一覧を作らないこと (保存した一覧がなければ、実行終了後は空になる)。
            Assert.Empty(info.GetParameters());
        }

        [Fact]
        public void CommandTextValidationIgnoresParameterWithoutName()
        {
            const string commandText = "SELECT A FROM T WHERE N = '@name'";

            Assert.Empty(GetNotifiedIssues(commandText, [null!, ""]));
            Assert.Equal(new[] { CommandTextIssue.ParameterInStringLiteral }, GetNotifiedIssues(commandText, [null!, "", "name"]));
        }
    }
}
