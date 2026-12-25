using System.Text;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    // MySQL の ?name の形のパラメーター。
    public partial class CommandTextValidatorTest
    {
        [Fact]
        public void DoesNotTreatQuestionMarkParameterNamesAsKeywords()
        {
            AssertNotDetected(
                "UPDATE T SET A = ?delete WHERE Id = ?id",
                "SELECT A FROM T WHERE A = ?and OR B = 2",
                "SELECT A FROM T WHERE A = ?or AND B = 2",
                "SELECT A FROM T WHERE A BETWEEN ?from AND ?to AND B = 2",
                "SELECT A FROM T ORDER BY A LIMIT ?limit OFFSET ?offset",
                "UPDATE T SET A = BINARY ?delete WHERE Id = ?id",
                "SELECT A FROM T WHERE Name LIKE BINARY ?or AND B = 2");
            AssertMixedAndOrWithoutParentheses(
                "SELECT A FROM T WHERE A = ?between AND B = 2 OR C = 3",
                "SELECT A FROM T WHERE CASE WHEN D < ?end THEN 1 END = 1 AND B = 2 OR C = 3");
            AssertNullComparison("SELECT A FROM T WHERE A = ?from AND B = NULL");
            AssertMissingWhereClause(
                "UPDATE T SET A = ?where",
                "UPDATE T SET A = BINARY ?where");
            AssertAndInSetClause("UPDATE T SET A = ?between AND B = 2 WHERE Id = ?id");
        }

        [Fact]
        public void ReadsQuestionMarkParameters()
        {
            AssertParameterInOrderOrGroupByClause(
                "SELECT A FROM T ORDER BY ?sort",
                "SELECT A FROM T ORDER BY ?sort DESC",
                "SELECT A FROM T ORDER BY A, (?order) DESC",
                "SELECT COUNT(*) FROM T GROUP BY ?category");
            AssertOffsetWithoutOrderByClause(
                "SELECT A FROM T LIMIT ?skip, ?take",
                "SELECT A FROM T LIMIT ?take OFFSET ?skip");
            AssertDuplicateCondition("SELECT A FROM T WHERE A = ?a OR A = ?a");
            AssertContradictoryCondition("SELECT A FROM T WHERE A = ?a AND A <> ?a");
            AssertSelfComparison("SELECT A FROM T WHERE ?a = ?a");
            AssertReason(CommandTextIssue.ChainedComparison, ParameterBindingMode.Named, ["SELECT A FROM T WHERE 1 < ?a < 10"]);
            AssertUnreachableWhenClause(
                "SELECT CASE WHEN A = ?a THEN 1 WHEN A = ?a THEN 2 END FROM T",
                "SELECT CASE WHEN A > B + INTERVAL ?days DAY THEN 1 WHEN A > B + INTERVAL ?days DAY THEN 2 END FROM T",
                "SELECT CASE WHEN SUBSTRING(A FROM 1 FOR ?n) = 'x' THEN 1 WHEN SUBSTRING(A FROM 1 FOR ?n) = 'x' THEN 2 END FROM T");
            AssertJoinConditionWithoutJoinedTable("SELECT A FROM T JOIN U ON T.UId = U.Id JOIN V ON T.VId = U.Id AND T.B = ?b");
            AssertNotDetected(
                "SELECT A FROM T ORDER BY ?base + A",
                "SELECT A FROM T LIMIT ?skip, 1",
                "SELECT A FROM T WHERE A = ?a OR A = ?b",
                "SELECT CASE WHEN A = ?a THEN 1 WHEN A = ?b THEN 2 END FROM T",
                "UPDATE T SET Name = ?Name WHERE Id = ?Id");
        }

        [Fact]
        public void TreatsWordAfterQuestionMarkAsKeywordInPositionalMode()
        {
            // 位置指定では、 ? だけで 1 つのパラメーターになるため、空白なしで続く語はキーワード。
            AssertReason(CommandTextIssue.OffsetWithoutOrderByClause, ParameterBindingMode.Positional, ["SELECT A FROM T LIMIT ?OFFSET ?"]);
            AssertReason(CommandTextIssue.MixedAndOrWithoutParentheses, ParameterBindingMode.Positional, ["SELECT A FROM T WHERE A = ?AND B = 2 OR C = 3"]);
            AssertReason(null, ParameterBindingMode.Positional, ["SELECT A FROM T WHERE A = ?OR A = ?"]);
        }

        [Fact]
        public void DoesNotTreatColumnAfterJsonbOperatorAsParameter()
        {
            // PostgreSQL の jsonb の演算子の ? に、空白なしで続く列。
            AssertNotDetected(
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C ?Offset",
                "SELECT A FROM T JOIN V ON T.A = T.B AND T.C ?Key",
                "SELECT A FROM T WHERE T.Data ?'a' AND T.Data ?'b'");
        }

        [Fact]
        public void TreatsCaseAfterJsonbOperatorAsKeyword()
        {
            AssertNullComparison(
                "SELECT A FROM T WHERE T.Data ? CASE WHEN B = 1 THEN 'x' ELSE 'y' END AND A = NULL",
                "SELECT A FROM T WHERE T.Data ?CASE WHEN B = 1 THEN 'x' ELSE 'y' END AND A = NULL",
                "SELECT A FROM T WHERE (T.Data) ?CASE WHEN B = 1 THEN 'x' ELSE 'y' END AND A = NULL");
            AssertUnreachableWhenClause(
                "SELECT A FROM T WHERE T.Data ? CASE WHEN B = 1 THEN 'x' WHEN B = 1 THEN 'y' END",
                "SELECT A FROM T WHERE T.Data ?CASE WHEN B = 1 THEN 'x' WHEN B = 1 THEN 'y' END");
            // 内側の単純 CASE の WHEN の値 (1) を、外側の CASE の条件とみなさない。
            AssertNotDetected("SELECT CASE WHEN T.Data ?CASE B WHEN 1 THEN 'x' ELSE 'y' END THEN 1 END FROM T");
        }

        [Fact]
        public void DetectsRepeatedWhenClauseWithJsonbOperator()
        {
            AssertUnreachableWhenClause(
                "SELECT CASE WHEN T.Data ? 'a' THEN 1 WHEN T.Data ? 'a' THEN 2 END FROM T",
                "SELECT CASE WHEN T.Data ? @key THEN 1 WHEN T.Data ? @key THEN 2 END FROM T",
                "SELECT CASE WHEN T.Data ?| ARRAY['a', 'b'] THEN 1 WHEN T.Data ?| ARRAY['a', 'b'] THEN 2 END FROM T",
                "SELECT CASE WHEN T.Data ?& ARRAY['a', 'b'] THEN 1 WHEN T.Data ?& ARRAY['a', 'b'] THEN 2 END FROM T");
            AssertNotDetected("SELECT CASE WHEN T.Data ? 'a' THEN 1 WHEN T.Data ? 'b' THEN 2 END FROM T");
        }

        [Fact]
        public void DoesNotDetectWhenClauseWithQuestionMarkAfterOtherWordsInPositionalMode()
        {
            // 値を書く位置と判定できない ? も、位置指定では、出てくる順に別の値が割り当てられるパラメーター。
            AssertReason(null, ParameterBindingMode.Positional,
            [
                "SELECT CASE WHEN A SIMILAR TO ? THEN 1 WHEN A SIMILAR TO ? THEN 2 END FROM T",
                "SELECT CASE WHEN A AT TIME ZONE ? > B THEN 1 WHEN A AT TIME ZONE ? > B THEN 2 END FROM T",
                "SELECT CASE WHEN SUBSTRING(A FROM 1 FOR ?) = 'x' THEN 1 WHEN SUBSTRING(A FROM 1 FOR ?) = 'x' THEN 2 END FROM T",
            ]);
        }

        [Fact]
        public void DoesNotTreatQuestionMarkParameterAsColumnInSetClause()
        {
            // @p や :p と同じく、代入先がパラメーターの SQL (エラーになる) は対象としない。
            AssertNotDetected(
                "UPDATE T SET A = 1, ?p = ?p WHERE Id = 1",
                "UPDATE T SET A = 1, ?p = 1, ?p = 2 WHERE Id = 1");
        }

        [Fact]
        public void ValidatesManyConsecutiveQuestionMarks()
        {
            // ? がパラメーターかどうかは前の字句で決まるため、続けて書いても、判定の回数が ? の数に対して指数的に増えないこと。
            var builder = new StringBuilder("SELECT A FROM T WHERE T.Data");
            for (int i = 0; i < 100; i++)
                builder.Append(" ?AND ?NOT");
            AssertNotDetected(builder.ToString());
        }
    }
}
