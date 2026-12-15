using DataAccessTracing.Formatting;

namespace DataAccessTracing.Tests
{
    public class CommandShapeTest
    {
        private static void AssertShape(string expectedText, string commandText, params string[] expectedLiterals)
        {
            var shape = CommandShape.Create(commandText);
            Assert.Equal(expectedText, shape.Text);
            Assert.Equal(expectedLiterals, shape.Literals);
        }

        private static void AssertUnchanged(string commandText)
        {
            var shape = CommandShape.Create(commandText);
            Assert.Same(commandText, shape.Text);
            Assert.Empty(shape.Literals);
        }

        [Fact]
        public void ReplacesStringLiterals()
        {
            AssertShape("SELECT * FROM T WHERE A = ? AND B = ? AND C = ?",
                "SELECT * FROM T WHERE A = 'x' AND B = 'it''s' AND C = ''",
                "'x'", "'it''s'", "''");
        }

        // 空白なしで付く接頭辞はリテラルに含める。離れている場合は語として残す。
        [Fact]
        public void IncludesStringPrefixes()
        {
            AssertShape("SELECT ?, ?, ?, ?, N ?",
                "SELECT N'abc', e'x', X'1F', b'01', N 'd'",
                "N'abc'", "e'x'", "X'1F'", "b'01'", "'d'");
        }

        [Fact]
        public void ReplacesDollarQuotedStrings()
        {
            AssertShape("SELECT ?, ?", "SELECT $$it's$$, $tag$a$b$tag$", "$$it's$$", "$tag$a$b$tag$");
        }

        [Fact]
        public void ReplacesNumericLiterals()
        {
            AssertShape("SELECT ?, ?, ?, ?, ? FROM T", "SELECT 1, 10, 1.5, 0x1F, 1e5 FROM T", "1", "10", "1.5", "0x1F", "1e5");
        }

        // 小数点の後に数字が続かない場合、 . は形に残す。符号もリテラルに含めず形に残す。
        [Fact]
        public void KeepsDotAndSignOutsideNumericLiterals()
        {
            AssertShape("SELECT ?. FROM T WHERE A = -? AND B = .?", "SELECT 1. FROM T WHERE A = -1 AND B = .5", "1", "1", "5");
        }

        [Fact]
        public void DoesNotReplaceIdentifiersAndParametersContainingDigits()
        {
            AssertUnchanged("SELECT t1.col2, t.1, [t].2, #t3.c FROM t1 WHERE a = @p1 AND b = :p1 AND c = $1 AND d = :1");
        }

        [Fact]
        public void KeepsQuotedIdentifiersAndComments()
        {
            AssertUnchanged("SELECT \"it's 1\", [2'], `3` FROM T -- '4' 5\r\n/* 'x' 6 */");
        }

        [Fact]
        public void KeepsExistingPositionalPlaceholders()
        {
            AssertShape("SELECT * FROM T WHERE A = ? AND B = ?", "SELECT * FROM T WHERE A = ? AND B = 1", "1");
        }

        [Fact]
        public void FoldsInListOfLiterals()
        {
            AssertShape("SELECT * FROM T WHERE A IN (?) AND B NOT IN (?)",
                "SELECT * FROM T WHERE A IN (1, 2, 3) AND B NOT IN ('a', N'b', -1, +2.5)",
                "1", "2", "3", "'a'", "N'b'", "-1", "+2.5");
        }

        [Fact]
        public void FoldsInListOfParameters()
        {
            AssertShape("SELECT * FROM T WHERE A IN (?) AND B IN (?)",
                "SELECT * FROM T WHERE A IN (@ids1, @ids2) AND B IN (:p, $1, ?, 'x')",
                "'x'");
        }

        // 単独の $ はパラメーターではないため、リストを畳まない。
        [Fact]
        public void FoldsInListOfDollarParametersOnly()
        {
            AssertUnchanged("SELECT * FROM T WHERE x IN ($, $1)");
            AssertShape("SELECT * FROM T WHERE x IN (?) AND y IN (?)", "SELECT * FROM T WHERE x IN ($1, $2) AND y IN ($name, $other)");
        }

        // 数字を含まない位置指定パラメーターのリストも、字句に分けて畳む。
        [Fact]
        public void FoldsInListsOfPositionalParametersIntoSameShape()
        {
            var first = CommandShape.Create("SELECT * FROM T WHERE x IN (?, ?)");
            var second = CommandShape.Create("SELECT * FROM T WHERE x IN (?, ?, ?)");
            Assert.Equal("SELECT * FROM T WHERE x IN (?)", first.Text);
            Assert.Equal(first.Text, second.Text);
            Assert.Empty(first.Literals);
            Assert.Empty(second.Literals);
        }

        // SQLite の ?1 は、数字の部分をリテラルとみなさない。
        [Fact]
        public void TreatsNumberedPositionalParametersAsParameters()
        {
            AssertUnchanged("SELECT * FROM T WHERE x = ?1");
            AssertShape("SELECT * FROM T WHERE x IN (?)", "SELECT * FROM T WHERE x IN (?1, ?2)");
        }

        // Dapper のリスト展開などで要素数だけが違うコマンドは、同じ形になる。
        [Fact]
        public void FoldsInListsOfDifferentLengthsIntoSameShape()
        {
            Assert.Equal(
                CommandShape.Create("SELECT * FROM T WHERE A IN (@ids1, @ids2)").Text,
                CommandShape.Create("SELECT * FROM T WHERE A IN (@ids1, @ids2, @ids3)").Text);
            Assert.Equal(
                CommandShape.Create("SELECT * FROM T WHERE A IN (1, 2)").Text,
                CommandShape.Create("SELECT * FROM T WHERE A IN (3)").Text);
        }

        // IN と ( の間の空白とコメントは残す。リストの中のコメントは、リストとともに畳む。
        [Fact]
        public void FoldsInListCaseInsensitivelyAfterWhitespaceAndComments()
        {
            AssertShape("select * from t where a in/* c */\r\n(?) and b In(?)",
                "select * from t where a in/* c */\r\n( 1 /* x */, 2 ) and b In(@p)",
                "1", "2");
        }

        // 単独のリテラルかパラメーター以外を含むリストは畳まず、中のリテラルを 1 つずつ置き換える。
        [Fact]
        public void DoesNotFoldInListWithOtherElements()
        {
            AssertShape("SELECT * FROM T WHERE A IN (?, B) AND C IN (? + ?) AND D IN ((?), ?) AND E IN () AND F IN (- ?)",
                "SELECT * FROM T WHERE A IN (1, B) AND C IN (1 + 2) AND D IN ((3), 4) AND E IN () AND F IN (- 5)",
                "1", "1", "2", "3", "4", "5");
            AssertShape("SELECT * FROM T WHERE A IN (SELECT Id FROM U WHERE X = ?)",
                "SELECT * FROM T WHERE A IN (SELECT Id FROM U WHERE X = 1)",
                "1");
            AssertShape("SELECT * FROM T WHERE A IN (?, ?", "SELECT * FROM T WHERE A IN (1, 2", "1", "2");
        }

        // 畳めなかったリストの中で読んだリテラルは取り消し、前後のリテラルとともに出現順で返す。
        [Fact]
        public void KeepsLiteralOrderAfterUnfoldableInList()
        {
            AssertShape("SELECT ?, x IN (?, ?+?), ?", "SELECT 0, x IN (1, 2+3), 4", "0", "1", "2", "3", "4");
        }

        [Fact]
        public void ReturnsOriginalTextForAmbiguousLiterals()
        {
            AssertUnchanged("SELECT 'a\\'b' FROM T WHERE A = 1");
            AssertUnchanged("SELECT q'[it's]' FROM T WHERE A = 1");
            AssertUnchanged("SELECT 1 WHERE x IN (2,3) AND y=q'[abc]'");
        }

        [Fact]
        public void ReturnsOriginalTextWithoutLiteralCharacters()
        {
            AssertUnchanged("SELECT A FROM T WHERE B = @p");
        }

        [Fact]
        public void SharesEmptyLiterals()
        {
            Assert.Same(
                CommandShape.Create("SELECT A FROM T").Literals,
                CommandShape.Create("SELECT B FROM T1 WHERE C IN (@p1, @p2)").Literals);
        }

        [Fact]
        public void ProducesSameTextForCommandsDifferingOnlyInLiterals()
        {
            var first = CommandShape.Create("SELECT * FROM T WHERE Id = 1 AND Name = N'a' AND Price > 1.5");
            var second = CommandShape.Create("SELECT * FROM T WHERE Id = 22 AND Name = N'bc' AND Price > 10.25");
            Assert.Equal("SELECT * FROM T WHERE Id = ? AND Name = ? AND Price > ?", first.Text);
            Assert.Equal(first.Text, second.Text);
            Assert.Equal(new[] { "1", "N'a'", "1.5" }, first.Literals);
            Assert.Equal(new[] { "22", "N'bc'", "10.25" }, second.Literals);
        }
    }
}
