using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Tests
{
    public partial class CommandTextValidatorTest
    {
        private static void AssertMissingCommaInList(params string[] commandTexts)
            => AssertReason(CommandTextIssue.MissingCommaInList, ParameterBindingMode.Named, commandTexts);

        [Fact]
        public void DetectsMissingCommaInList()
        {
            AssertMissingCommaInList(
                "SELECT A FROM T WHERE N IN ('a' 'b', 'c')",
                "SELECT A FROM T WHERE N IN ('a', 'b' 'c')",
                "SELECT A FROM T WHERE N IN ('a'\r\n    'b',\r\n    'c')",
                "SELECT A FROM T WHERE N IN ('a' -- x\r\n    'b')",
                "SELECT A FROM T WHERE N NOT IN ('a' 'b')",
                "SELECT A FROM T WHERE N IN (N'a' N'b', N'c')",
                "SELECT A FROM T WHERE N IN (N'a' 'b')",
                "SELECT A FROM T WHERE N IN (@a, 'b' 'c')",
                "SELECT A FROM T WHERE N IN (UPPER('a'), 'b' 'c')",
                "SELECT A FROM T WHERE B = 1 AND (N IN ('a' 'b'))",
                "SELECT CASE WHEN N IN ('a' 'b') THEN 1 END FROM T",
                "DELETE FROM T WHERE N IN ('a' 'b')");
        }

        [Fact]
        public void DetectsMissingCommaInListOutsideConditionClauses()
        {
            // ほかの検査に必要な句が 1 つもなくても検査する。
            AssertMissingCommaInList(
                "SELECT N IN ('a' 'b') FROM T",
                "select n not in('a' 'b') from t",
                "SELECT IF(N IN ('a' 'b'), 1, 0) FROM T",
                "SELECT N IN ('a' 'b') FROM T ORDER BY N");
        }

        [Fact]
        public void DoesNotDetectSeparatedStringLiteralsInList()
        {
            AssertNotDetected(
                "SELECT A FROM T WHERE N IN ('a', 'b')",
                "SELECT A FROM T WHERE N IN ('a''b', 'c')",
                "SELECT A FROM T WHERE N IN ('a' || 'b', 'c')",
                "SELECT A FROM T WHERE N IN ('a' COLLATE X, 'b')",
                "SELECT A FROM T WHERE D IN (DATE '2020-01-01', DATE '2020-01-02')",
                "SELECT A FROM T WHERE N IN ('a') OR M = 'b'",
                "SELECT A FROM T WHERE N IN (SELECT M FROM U WHERE B = 'a')",
                // SELECT の後の文字列は、別名のことがある。
                "SELECT A FROM T WHERE N IN (SELECT 'a' 'b')",
                "SELECT A FROM T WHERE N IN (WITH C AS (SELECT 1 AS Id) SELECT 'a' 'b' FROM C)",
                // リストの外では、長い文字列を分けて書くことがある。
                "SELECT A FROM T WHERE N = 'a' 'b'",
                "UPDATE T SET N = 'a' 'b' WHERE Id = 1",
                "SELECT A FROM T WHERE N IN (CONCAT('a' 'b'), 'c')");
        }
    }
}
