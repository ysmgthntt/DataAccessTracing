using DataAccessTracing.Formatting;

namespace DataAccessTracing.Tests
{
    public class SqlFormatterTest
    {
        private static string Lines(params string[] lines) => string.Join(Environment.NewLine, lines);

        [Fact]
        public void FormatsSelectWithJoinAndConditions()
        {
            var sql = "SELECT TA.A, TA.B, TB.C FROM TABLEA AS TA LEFT JOIN TABLEB AS TB ON TA.A = TB.A WHERE TA.A = 1 AND TA.B = 'x'";
            Assert.Equal(Lines(
                "SELECT TA.A",
                "     , TA.B",
                "     , TB.C",
                "  FROM TABLEA AS TA",
                "  LEFT JOIN TABLEB AS TB ON TA.A = TB.A",
                " WHERE TA.A = 1",
                "   AND TA.B = 'x'"), SqlFormatter.Format(sql));
        }

        [Fact]
        public void KeepsKeywordCase()
        {
            Assert.Equal(Lines(
                "select a",
                "     , b",
                "  from t",
                " where c = 1",
                "    or d = 2"), SqlFormatter.Format("select a, b from t where c = 1 or d = 2"));
        }

        [Fact]
        public void DoesNotBreakInsideLiteralsQuotedIdentifiersAndComments()
        {
            var sql = "SELECT 'a FROM b, c' AS [x, FROM], \"WHERE\" FROM T /* WHERE a AND b */ WHERE A = 'it''s, AND'";
            Assert.Equal(Lines(
                "SELECT 'a FROM b, c' AS [x, FROM]",
                "     , \"WHERE\"",
                "  FROM T /* WHERE a AND b */",
                " WHERE A = 'it''s, AND'"), SqlFormatter.Format(sql));
        }

        // PostgreSQL の ARRAY[...] の角かっこは引用符付き識別子ではなく括弧として扱い、中の文字列リテラルの ] で区切りが終わらない。
        // 要素の区切りのカンマでは改行しない。ARRAY に続かない角かっこは、引用符付き識別子のまま扱う。
        [Fact]
        public void TreatsArrayBracketsAsParentheses()
        {
            var sql = "SELECT ARRAY['] FROM X', 'a'] AS a, array [ARRAY[1, 2], ARRAY[3, 4]] AS b, [c, d] FROM T WHERE x = ANY(ARRAY['] AND y'])";
            Assert.Equal(Lines(
                "SELECT ARRAY['] FROM X', 'a'] AS a",
                "     , array [ARRAY[1, 2], ARRAY[3, 4]] AS b",
                "     , [c, d]",
                "  FROM T",
                " WHERE x = ANY(ARRAY['] AND y'])"), SqlFormatter.Format(sql));
        }

        [Fact]
        public void DoesNotBreakInsideNonQueryParentheses()
        {
            var sql = "SELECT COUNT(A, B), LEFT(C, 1) FROM T WHERE (D = 1 OR E = 2) AND F IN (1, 2) GROUP BY G, H ORDER BY I";
            Assert.Equal(Lines(
                "SELECT COUNT(A, B)",
                "     , LEFT(C, 1)",
                "  FROM T",
                " WHERE (D = 1 OR E = 2)",
                "   AND F IN (1, 2)",
                " GROUP BY G",
                "     , H",
                " ORDER BY I"), SqlFormatter.Format(sql));
        }

        [Fact]
        public void IndentsSubqueryFromItsStartColumn()
        {
            var sql = "SELECT A FROM T WHERE B IN (SELECT B FROM U WHERE C = 1 AND D = 2) AND E = 3";
            Assert.Equal(Lines(
                "SELECT A",
                "  FROM T",
                " WHERE B IN (SELECT B",
                "               FROM U",
                "              WHERE C = 1",
                "                AND D = 2)",
                "   AND E = 3"), SqlFormatter.Format(sql));
        }

        [Fact]
        public void DoesNotBreakAndOfBetween()
        {
            Assert.Equal(Lines(
                "SELECT A",
                "  FROM T",
                " WHERE B BETWEEN 1 AND 2",
                "   AND C = 3"), SqlFormatter.Format("SELECT A FROM T WHERE B BETWEEN 1 AND 2 AND C = 3"));
        }

        [Fact]
        public void DoesNotBreakInsideCase()
        {
            var sql = "SELECT CASE WHEN A = 1 AND B = 2 THEN 'x' ELSE 'y' END AS C, D FROM T WHERE CASE WHEN E = 1 OR F = 2 THEN 1 END = 1 OR G = 3";
            Assert.Equal(Lines(
                "SELECT CASE WHEN A = 1 AND B = 2 THEN 'x' ELSE 'y' END AS C",
                "     , D",
                "  FROM T",
                " WHERE CASE WHEN E = 1 OR F = 2 THEN 1 END = 1",
                "    OR G = 3"), SqlFormatter.Format(sql));
        }

        [Fact]
        public void FormatsJoinVariantsAndUnion()
        {
            var sql = "SELECT A FROM T INNER JOIN U ON T.X = U.X AND T.Y = U.Y LEFT OUTER JOIN V ON 1 = 1 CROSS JOIN W UNION ALL SELECT B FROM X";
            Assert.Equal(Lines(
                "SELECT A",
                "  FROM T",
                " INNER JOIN U ON T.X = U.X AND T.Y = U.Y",
                "  LEFT OUTER JOIN V ON 1 = 1",
                " CROSS JOIN W",
                " UNION ALL",
                "SELECT B",
                "  FROM X"), SqlFormatter.Format(sql));
        }

        [Fact]
        public void FormatsInsertUpdateAndDelete()
        {
            Assert.Equal(Lines(
                "INSERT INTO T (A, B)",
                "VALUES (1, 2)",
                "     , (3, 4)"), SqlFormatter.Format("INSERT INTO T (A, B) VALUES (1, 2), (3, 4)"));
            Assert.Equal(Lines(
                "UPDATE T",
                "   SET A = 1",
                "     , B = 2",
                " WHERE C = 3"), SqlFormatter.Format("UPDATE T SET A = 1, B = 2 WHERE C = 3"));
            Assert.Equal(Lines(
                "DELETE FROM T",
                " WHERE A = 1"), SqlFormatter.Format("DELETE FROM T WHERE A = 1"));
        }

        [Fact]
        public void BreaksBeforeStatementAfterSemicolon()
        {
            Assert.Equal(Lines(
                "UPDATE T",
                "   SET A = 1;",
                "SELECT A",
                "  FROM T FOR UPDATE"), SqlFormatter.Format("UPDATE T SET A = 1; SELECT A FROM T FOR UPDATE"));
        }

        [Fact]
        public void PutsSingleSpaceAfterBrokenComma()
        {
            Assert.Equal(Lines(
                "SELECT A",
                "     , B",
                "  FROM T"), SqlFormatter.Format("SELECT A,B FROM T"));
        }

        [Fact]
        public void ReturnsTextWithLineBreaksAsIs()
        {
            var sql = "SELECT A, B" + Environment.NewLine + "FROM T WHERE C = 1 AND D = 2";
            Assert.Same(sql, SqlFormatter.Format(sql));
            var withComment = "SELECT A -- comment" + "\n" + "FROM T";
            Assert.Same(withComment, SqlFormatter.Format(withComment));
        }

        [Fact]
        public void FormatsTextWithLineBreakInsideLiteral()
        {
            Assert.Equal(Lines(
                "SELECT A",
                "  FROM T",
                " WHERE B = 'x\ny'"), SqlFormatter.Format("SELECT A FROM T WHERE B = 'x\ny'"));
        }

        [Fact]
        public void DoesNotBreakInsideDollarQuotedStrings()
        {
            var sql = "SELECT $$a,b FROM c$$, $tag$x, WHERE $1$tag$ FROM T";
            Assert.Equal(Lines(
                "SELECT $$a,b FROM c$$",
                "     , $tag$x, WHERE $1$tag$",
                "  FROM T"), SqlFormatter.Format(sql));
        }

        [Fact]
        public void DoesNotBreakInsideDollarQuotedStringsWithNonAsciiTag()
        {
            // 結合文字 (e + U+0301) や記号など、 ASCII 以外の文字を含むタグ。
            var sql = "SELECT $é$a,b FROM c$é$, $tag★$x, WHERE$tag★$ FROM T";
            Assert.Equal(Lines(
                "SELECT $é$a,b FROM c$é$",
                "     , $tag★$x, WHERE$tag★$",
                "  FROM T"), SqlFormatter.Format(sql));
        }

        [Fact]
        public void TreatsDollarNumberAsPositionalParameter()
        {
            Assert.Equal(Lines(
                "SELECT A",
                "  FROM T",
                " WHERE B = $1",
                "   AND C = $2"), SqlFormatter.Format("SELECT A FROM T WHERE B = $1 AND C = $2"));
        }

        [Fact]
        public void ReturnsTextWithBackslashEscapedQuoteAsIs()
        {
            var mysql = "SELECT 'it\\'s, FROM', B FROM T";
            Assert.Same(mysql, SqlFormatter.Format(mysql));
            var postgres = "SELECT E'it\\'s, FROM', B FROM T";
            Assert.Same(postgres, SqlFormatter.Format(postgres));
            var doubleQuoted = "SELECT \"a\\\", FROM\", B FROM T";
            Assert.Same(doubleQuoted, SqlFormatter.Format(doubleQuoted));
        }

        [Fact]
        public void ReturnsTextWithOracleQuotedStringAsIs()
        {
            var sql = "SELECT q'[it's, FROM]', B FROM T";
            Assert.Same(sql, SqlFormatter.Format(sql));
            var national = "SELECT nq'{a, b}', B FROM T";
            Assert.Same(national, SqlFormatter.Format(national));
        }

        [Fact]
        public void FormatsWordEndingWithQBeforeLiteral()
        {
            // q 以外の語の直後のリテラルや、空白を挟んだ q は q 引用ではない。
            Assert.Equal(Lines(
                "SELECT A",
                "  FROM T",
                " WHERE seq = 'a'",
                "   AND q = 'b'"), SqlFormatter.Format("SELECT A FROM T WHERE seq = 'a' AND q = 'b'"));
        }

        [Fact]
        public void ReturnsTextWithoutKeywordsUnchanged()
        {
            Assert.Equal("EXEC dbo.Proc 1, 2 ", SqlFormatter.Format("EXEC dbo.Proc 1, 2 "));
            Assert.Equal("", SqlFormatter.Format(""));
        }
    }
}
