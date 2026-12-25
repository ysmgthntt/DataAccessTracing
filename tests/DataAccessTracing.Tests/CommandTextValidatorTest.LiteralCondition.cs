using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
        private static void AssertLiteralUsedAsCondition(params string[] commandTexts)
            => AssertReason(CommandTextIssue.LiteralUsedAsCondition, ParameterBindingMode.Named, commandTexts);

        [Fact]
        public void DetectsLiteralUsedAsCondition()
        {
            AssertLiteralUsedAsCondition(
                "SELECT A FROM T WHERE A = 1 OR 2",
                "SELECT A FROM T WHERE A = 1 OR 0",
                "SELECT A FROM T WHERE A = 1 OR -2.5",
                "SELECT A FROM T WHERE A = 1 AND 2",
                "SELECT A FROM T WHERE N = 'a' OR 'b'",
                "SELECT A FROM T WHERE N = N'a' OR N'b'",
                "SELECT A FROM T WHERE N LIKE 'a%' OR 'b%'",
                "SELECT A FROM T WHERE A = 1 OR 2 ORDER BY A",
                "SELECT A FROM T WHERE A = 1 OR 2 OR 3",
                "SELECT A FROM T WHERE (A = 1 OR 2) AND B = 3",
                "SELECT A FROM T WHERE A = 1 OR (2)",
                "SELECT A FROM T WHERE A BETWEEN 1 AND 2 OR 3",
                "SELECT A FROM T JOIN U ON T.Id = U.TId AND 2",
                "SELECT A FROM T GROUP BY A HAVING COUNT(*) = 1 OR 2",
                "SELECT CASE WHEN A = 1 OR 2 THEN 'x' END FROM T",
                "UPDATE T SET A = 0 WHERE A = 1 OR 2",
                "DELETE FROM T WHERE A = 1 OR 2;");
        }

        [Fact]
        public void DoesNotDetectLiteralsInOtherPlacesAsCondition()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE A BETWEEN 1 AND 2",
                "SELECT A FROM T WHERE A NOT BETWEEN 'a' AND 'b'",
                "SELECT A FROM T WHERE A = 1 OR 2 = B",
                "SELECT A FROM T WHERE A = 1 OR 2 IN (B, C)",
                "SELECT A FROM T WHERE N = 'a' OR 'b' LIKE N",
                "SELECT A FROM T WHERE A = 1 OR 2 + B > C",
                "SELECT A FROM T WHERE A = 1 OR 2 BETWEEN B AND C",
                "SELECT A FROM T WHERE A = 1 OR DATE '2020-01-01' < D",
                "SELECT CASE A WHEN 1 THEN 'x' WHEN 2 THEN 'y' END FROM T",
                "SELECT A FROM T WHERE A IN (1, 2)",
                // 列やパラメーターは、真偽値として正しく使える。
                "SELECT A FROM T WHERE A = 1 OR IsActive",
                "SELECT A FROM T WHERE @all OR A = 1",
                "SELECT A FROM T WHERE A = 1 OR @all",
                // 条件を書く句の外。
                "SELECT A OR 2 FROM T WHERE A = 1");
        }

        [Fact]
        public void DoesNotTreatFirstLiteralOfRowValueAsCondition()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE (1, 2) = (A, B)",
                "SELECT A FROM T WHERE ((1, 2)) = (A, B)",
                "SELECT A FROM T WHERE (TRUE, A) = (B, C)",
                "SELECT CASE WHEN (1, A) = (B, C) THEN 1 END FROM T",
                "SELECT A FROM T WHERE A = 1 AND ('US', Id) IN (SELECT Country, Id FROM U)",
                "SELECT A FROM T WHERE A = 1 AND (1, A) > (B, C)",
                "SELECT A FROM T WHERE A = 1 OR (-1, A) IN ((1, 2), (3, 4))");
        }

        [Fact]
        public void DetectsConditionFollowedByArgumentSeparator()
        {
            // 条件を囲む括弧をすべて閉じた後のカンマは、行値ではなく引数の区切り。
            AssertLiteralUsedAsCondition("SELECT A FROM T WHERE COALESCE(A = 1 OR (2), FALSE)");
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE COALESCE(A = 1 OR 1 = 1, FALSE)",
                "SELECT A FROM T WHERE COALESCE(A = 1 OR (1 = 1), FALSE)");
        }

        [Fact]
        public void DetectsNonzeroNumberAsAlwaysTrueCondition()
        {
            AssertAlwaysTrue(
                "SELECT A FROM T WHERE 1",
                "SELECT A FROM T WHERE (1)",
                "SELECT A FROM T WHERE 1 AND A = 1",
                "SELECT A FROM T WHERE -1",
                "SELECT A FROM T GROUP BY A HAVING 1",
                "SELECT CASE WHEN 1 THEN 'x' END FROM T",
                "DELETE FROM T WHERE 1");
            // 0 は、 1 = 0 と同じく検出しない。結合の ON 句の条件全体の場合は、 ON TRUE と同じく検出しない。
            AssertNotDetected(
                "SELECT A FROM T WHERE 0",
                "SELECT A FROM T WHERE 0.0",
                "SELECT A FROM T WHERE 0 OR A = 1",
                "SELECT A FROM T WHERE 1 < A",
                "SELECT A FROM T JOIN U ON 1");
        }
    }
}
