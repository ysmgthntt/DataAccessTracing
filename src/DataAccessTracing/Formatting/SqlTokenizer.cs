using System.Globalization;

namespace DataAccessTracing.Formatting
{
    // OpenParenthesis / CloseParenthesis には、 ( ) のほかに ARRAY[...] の角かっこも含む。
    internal enum SqlTokenKind { Whitespace, Word, Quoted, Comment, OpenParenthesis, CloseParenthesis, Comma, Semicolon, Other }

    internal readonly struct SqlToken(SqlTokenKind kind, int start, int length)
    {
        public SqlTokenKind Kind { get; } = kind;
        public int Start { get; } = start;
        public int Length { get; } = length;
    }

    // SQL を字句 (リテラル・引用符付き識別子・コメント・括弧など) に分ける。構文解析はしない。
    // 整形 (SqlFormatter) と検証 (CommandTextValidator) で、文字列リテラルやコメントの中を同じ規則で読み飛ばすために共有する。
    internal static class SqlTokenizer
    {
        private static readonly char[] s_lineBreakCharacters = ['\r', '\n'];

        internal static List<SqlToken> Tokenize(string sql)
        {
            static bool IsWordCharacter(char character)
                => character == '@' || IsIdentifierCharacter(character);

            // 閉じる文字を 2 つ重ねたものはエスケープとして読み飛ばす。閉じていない場合は末尾までとする。
            static int SkipQuoted(string sql, int start, char close)
            {
                for (int position = start + 1; ; position += 2)
                {
                    position = sql.IndexOf(close, position);
                    if (position < 0)
                        return sql.Length;
                    if (position + 1 >= sql.Length || sql[position + 1] != close)
                        return position + 1;
                }
            }

            // PostgreSQL のドル引用 ($$...$$ や $tag$...$tag$) の終わりの位置を返す。ドル引用でない場合は -1 を返す。
            // タグは PostgreSQL の引用符なしの識別子と同じ規則 (ASCII の英字・数字・ _ と U+0080 以降の任意の文字。 $ は含まない) とする。
            // 結合文字などの ASCII 以外の文字も識別子の文字として扱われる。 $1 などの位置指定パラメーターと区別するため、数字で始まらない。
            static int SkipDollarQuoted(string sql, int start)
            {
                static bool IsTagCharacter(char character, bool isFirst)
                    => character is '_' or (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or >= '\u0080'
                        || (!isFirst && character is >= '0' and <= '9');

                int tagEnd = start + 1;
                while (tagEnd < sql.Length && IsTagCharacter(sql[tagEnd], tagEnd == start + 1))
                    tagEnd++;
                if (tagEnd >= sql.Length || sql[tagEnd] != '$')
                    return -1;
                // タグのない $$ では、部分文字列を作らずに済ませる。
                string delimiter = tagEnd == start + 1 ? "$$" : sql.Substring(start, tagEnd + 1 - start);
                int close = sql.IndexOf(delimiter, tagEnd + 1, StringComparison.Ordinal);
                return close < 0 ? sql.Length : close + delimiter.Length;
            }

            // 一般的な SQL は 1 トークンあたり 2 文字強。長いリテラルやコメントで過大に確保しないよう、上限を設ける。
            var tokens = new List<SqlToken>(Math.Min(sql.Length / 2, 1024));

            // 直前の (空白とコメントを除く) トークンが ARRAY か。
            bool FollowsArrayKeyword()
            {
                for (int index = tokens.Count - 1; index >= 0; index--)
                {
                    var token = tokens[index];
                    if (token.Kind is SqlTokenKind.Whitespace or SqlTokenKind.Comment)
                        continue;
                    return token.Kind == SqlTokenKind.Word && token.Length == 5
                        && string.Compare(sql, token.Start, "ARRAY", 0, 5, StringComparison.OrdinalIgnoreCase) == 0;
                }
                return false;
            }

            // PostgreSQL の ARRAY[...] の角かっこは、引用符付き識別子ではなく括弧として扱う。
            // 中の文字列リテラルを正しく区切るためと、括弧の中と同じく要素の区切りのカンマで改行しないため。
            int arrayBracketDepth = 0;
            for (int position = 0; position < sql.Length;)
            {
                int start = position;
                char character = sql[position];
                char next = position + 1 < sql.Length ? sql[position + 1] : '\0';
                SqlTokenKind kind;
                if (char.IsWhiteSpace(character))
                {
                    kind = SqlTokenKind.Whitespace;
                    do
                        position++;
                    while (position < sql.Length && char.IsWhiteSpace(sql[position]));
                }
                else if (character == '[' && FollowsArrayKeyword())
                {
                    kind = SqlTokenKind.OpenParenthesis;
                    arrayBracketDepth++;
                    position++;
                }
                else if (character == ']' && arrayBracketDepth > 0)
                {
                    kind = SqlTokenKind.CloseParenthesis;
                    arrayBracketDepth--;
                    position++;
                }
                else if (character is '\'' or '"' or '`' or '[')
                {
                    kind = SqlTokenKind.Quoted;
                    position = SkipQuoted(sql, position, character == '[' ? ']' : character);
                }
                else if (character == '$' && SkipDollarQuoted(sql, position) is int dollarQuotedEnd and >= 0)
                {
                    kind = SqlTokenKind.Quoted;
                    position = dollarQuotedEnd;
                }
                else if (character == '-' && next == '-')
                {
                    kind = SqlTokenKind.Comment;
                    int end = sql.IndexOfAny(s_lineBreakCharacters, position);
                    position = end < 0 ? sql.Length : end;
                }
                else if (character == '/' && next == '*')
                {
                    kind = SqlTokenKind.Comment;
                    int end = sql.IndexOf("*/", position + 2, StringComparison.Ordinal);
                    position = end < 0 ? sql.Length : end + 2;
                }
                else if (IsWordCharacter(character))
                {
                    kind = SqlTokenKind.Word;
                    do
                        position++;
                    while (position < sql.Length && IsWordCharacter(sql[position]));
                }
                else
                {
                    kind = character switch
                    {
                        '(' => SqlTokenKind.OpenParenthesis,
                        ')' => SqlTokenKind.CloseParenthesis,
                        ',' => SqlTokenKind.Comma,
                        ';' => SqlTokenKind.Semicolon,
                        _ => SqlTokenKind.Other,
                    };
                    position++;
                }
                tokens.Add(new SqlToken(kind, start, position - start));
            }
            return tokens;
        }

        // 名前の続きになり得る文字。英字・数字・結合文字と _ $ # (Oracle の識別子の規則) を対象とする。
        // CommandTextExpansion でも、パラメーターの名前の区切りを同じ規則で判定するために使う。
        internal static bool IsIdentifierCharacter(char character)
            => character is '_' or '$' or '#' || char.GetUnicodeCategory(character) is
                UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or
                UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.NonSpacingMark or
                UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.DecimalDigitNumber;

        // 方言によって終わりが変わり、正しく区切れているか判断できないリテラルか。
        // バックスラッシュで引用符をエスケープする方言 (MySQL、 PostgreSQL の E'...') と、 Oracle の q'[...]' が該当する。
        internal static bool IsAmbiguousLiteral(string sql, List<SqlToken> tokens, int index)
        {
            var token = tokens[index];
            char quote = sql[token.Start];
            if (token.Kind != SqlTokenKind.Quoted || quote is not ('\'' or '"' or '`'))
                return false;
            for (int position = token.Start + 1; position < token.Start + token.Length - 1; position++)
            {
                if (sql[position] == '\\' && sql[position + 1] == quote)
                    return true;
            }
            if (quote != '\'' || index == 0)
                return false;
            var previous = tokens[index - 1];
            return previous.Kind == SqlTokenKind.Word && previous.Start + previous.Length == token.Start
                && (IsText(previous, "q") || IsText(previous, "nq"));

            bool IsText(SqlToken target, string text)
                => target.Length == text.Length && string.Compare(sql, target.Start, text, 0, text.Length, StringComparison.OrdinalIgnoreCase) == 0;
        }
    }
}
