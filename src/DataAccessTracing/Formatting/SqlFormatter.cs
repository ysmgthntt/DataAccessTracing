using System.Text;

namespace DataAccessTracing.Formatting
{
    // 人が読みやすいよう、主な句・条件の AND / OR・リストのカンマの前で改行し、キーワードを SELECT の幅に右揃えする。
    // SQL を構文解析せず、字句 (リテラル・引用符付き識別子・コメント・括弧) だけを見て改行する位置を決める。
    // 改行を含む SQL は、人が整形したものとみなしてそのまま返す。
    // 方言によって終わりが変わるリテラルがある場合も、値を変えてしまわないよう整形せずに返す。
    internal static class SqlFormatter
    {
        // キーワードを右揃えする幅。 SELECT・INSERT・UPDATE・DELETE・VALUES の長さに合わせる。
        private const int KeywordWidth = 6;

        private static readonly char[] s_lineBreakCharacters = ['\r', '\n'];

        // LEFT OUTER JOIN などで JOIN の前に置かれる語。最初の語の前で改行する。
        private static readonly string[] s_joinModifiers = ["INNER", "LEFT", "RIGHT", "FULL", "CROSS", "NATURAL", "OUTER"];

        // OpenParenthesis / CloseParenthesis には、 ( ) のほかに ARRAY[...] の角かっこも含む。
        private enum TokenKind { Whitespace, Word, Quoted, Comment, OpenParenthesis, CloseParenthesis, Comma, Semicolon, Other }

        private readonly struct Token(TokenKind kind, int start, int length)
        {
            public TokenKind Kind { get; } = kind;
            public int Start { get; } = start;
            public int Length { get; } = length;
        }

        private enum Clause { None, Select, From, Join, Where, GroupBy, Having, OrderBy, Set, Values }

        // 括弧の中ごとの状態。副問い合わせの括弧の中 (と全体) だけを改行の対象にする。
        private sealed class Frame(bool isQuery)
        {
            public bool IsQuery { get; } = isQuery;
            public bool IsStarted { get; set; }
            // 最初のトークンの列。キーワードはこの列を基準に右揃えする。
            public int Base { get; set; }
            public Clause Clause { get; set; }
            public bool IsInBetween { get; set; }
            public int CaseDepth { get; set; }
        }

        internal static string Format(string sql)
        {
            var tokens = Tokenize(sql);

            // 方言によって終わりが変わり、正しく区切れているか判断できないリテラルか。
            // バックスラッシュで引用符をエスケープする方言 (MySQL、 PostgreSQL の E'...') と、 Oracle の q'[...]' が該当する。
            bool IsAmbiguousLiteral(int index)
            {
                var token = tokens[index];
                char quote = sql[token.Start];
                if (token.Kind != TokenKind.Quoted || quote is not ('\'' or '"' or '`'))
                    return false;
                for (int position = token.Start + 1; position < token.Start + token.Length - 1; position++)
                {
                    if (sql[position] == '\\' && sql[position + 1] == quote)
                        return true;
                }
                return quote == '\'' && index > 0 && (IsWord(index - 1, "q") || IsWord(index - 1, "nq"))
                    && tokens[index - 1].Start + tokens[index - 1].Length == token.Start;
            }

            for (int i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Kind == TokenKind.Whitespace && sql.IndexOfAny(s_lineBreakCharacters, token.Start, token.Length) >= 0)
                    return sql;
                if (IsAmbiguousLiteral(i))
                    return sql;
            }

            bool IsWord(int index, string word)
            {
                if (index < 0 || index >= tokens.Count)
                    return false;
                var token = tokens[index];
                return token.Kind == TokenKind.Word && token.Length == word.Length
                    && string.Compare(sql, token.Start, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;
            }

            bool IsJoinModifier(int index)
            {
                foreach (var modifier in s_joinModifiers)
                {
                    if (IsWord(index, modifier))
                        return true;
                }
                return false;
            }

            int NextSignificant(int index)
            {
                for (index++; index < tokens.Count; index++)
                {
                    if (tokens[index].Kind is not (TokenKind.Whitespace or TokenKind.Comment))
                        return index;
                }
                return -1;
            }

            var frames = new Stack<Frame>();
            var frame = new Frame(isQuery: true);
            int previous = -1;

            // 句を切り替え、その句の最初のトークンでなければ、右揃えする語の長さを返す。
            int StartClause(Clause clause, int width)
            {
                frame.Clause = clause;
                frame.IsInBetween = false;
                return frame.IsStarted ? width : -1;
            }

            // 語の前で改行する場合は、右揃えする語の長さを返す。改行しない場合は -1 を返す。
            int GetWordBreakWidth(int index)
            {
                if (IsWord(index, "CASE"))
                {
                    frame.CaseDepth++;
                    return -1;
                }
                if (frame.CaseDepth > 0)
                {
                    if (IsWord(index, "END"))
                        frame.CaseDepth--;
                    return -1;
                }

                int length = tokens[index].Length;
                if (IsWord(index, "SELECT"))
                    return StartClause(Clause.Select, length);
                if (IsWord(index, "FROM"))
                {
                    // DELETE FROM は 1 つのキーワードとして扱う。
                    if (IsWord(previous, "DELETE"))
                    {
                        frame.Clause = Clause.From;
                        return -1;
                    }
                    return StartClause(Clause.From, length);
                }
                if (IsWord(index, "WHERE"))
                    return StartClause(Clause.Where, length);
                if (IsWord(index, "HAVING"))
                    return StartClause(Clause.Having, length);
                if (IsWord(index, "SET"))
                    return StartClause(Clause.Set, length);
                if (IsWord(index, "VALUES"))
                    return StartClause(Clause.Values, length);
                if (IsWord(index, "GROUP") && IsWord(NextSignificant(index), "BY"))
                    return StartClause(Clause.GroupBy, length);
                if (IsWord(index, "ORDER") && IsWord(NextSignificant(index), "BY"))
                    return StartClause(Clause.OrderBy, length);
                if (IsWord(index, "UNION") || IsWord(index, "INTERSECT") || IsWord(index, "EXCEPT"))
                    return StartClause(Clause.None, length);
                if (IsWord(index, "INSERT") || IsWord(index, "UPDATE") || IsWord(index, "DELETE"))
                {
                    // FOR UPDATE や MERGE の THEN UPDATE などと区別するため、文の先頭の場合だけ句として扱う。
                    return previous < 0 || tokens[previous].Kind == TokenKind.Semicolon
                        ? StartClause(Clause.None, length)
                        : -1;
                }
                if (IsJoinModifier(index) || IsWord(index, "JOIN") || IsWord(index, "APPLY"))
                {
                    // LEFT OUTER JOIN などは最初の語の前でだけ改行する。 LEFT( などの関数は JOIN が続かないため改行しない。
                    if (IsJoinModifier(previous))
                        return -1;
                    int next = index;
                    while (IsJoinModifier(next))
                        next = NextSignificant(next);
                    return IsWord(next, "JOIN") || IsWord(next, "APPLY") ? StartClause(Clause.Join, length) : -1;
                }
                if ((IsWord(index, "AND") || IsWord(index, "OR")) && frame.Clause is Clause.Where or Clause.Having)
                {
                    // BETWEEN の AND は条件の区切りではないため改行しない。
                    if (frame.IsInBetween && IsWord(index, "AND"))
                    {
                        frame.IsInBetween = false;
                        return -1;
                    }
                    return length;
                }
                if (IsWord(index, "BETWEEN"))
                    frame.IsInBetween = true;
                return -1;
            }

            var sb = new StringBuilder(sql.Length + sql.Length / 4);
            int lineStart = 0;
            bool forceSingleSpace = false;
            for (int i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Kind == TokenKind.Whitespace)
                    continue;

                int breakColumn = -1;
                if (frame.IsQuery)
                {
                    switch (token.Kind)
                    {
                        case TokenKind.Word:
                            int width = GetWordBreakWidth(i);
                            if (width >= 0)
                                breakColumn = frame.Base + Math.Max(0, KeywordWidth - width);
                            break;
                        // カンマは右揃えしたキーワードの直前の列に置き、後ろを空白 1 つにして項目の先頭をそろえる。
                        case TokenKind.Comma when frame.CaseDepth == 0
                            && frame.Clause is Clause.Select or Clause.From or Clause.GroupBy or Clause.OrderBy or Clause.Set or Clause.Values:
                            breakColumn = frame.Base + KeywordWidth - 1;
                            break;
                        case TokenKind.Semicolon:
                            frame.Clause = Clause.None;
                            frame.IsInBetween = false;
                            break;
                    }
                }
                if (token.Kind == TokenKind.CloseParenthesis && frames.Count > 0)
                    frame = frames.Pop();

                // 改行する場合は、直前の空白を改行とインデントに置き換える。
                if (breakColumn >= 0)
                {
                    sb.AppendLine();
                    lineStart = sb.Length;
                    sb.Append(' ', breakColumn);
                }
                else if (forceSingleSpace)
                {
                    sb.Append(' ');
                }
                else if (i > 0 && tokens[i - 1].Kind == TokenKind.Whitespace)
                {
                    sb.Append(sql, tokens[i - 1].Start, tokens[i - 1].Length);
                }
                forceSingleSpace = breakColumn >= 0 && token.Kind == TokenKind.Comma;

                if (token.Kind != TokenKind.Comment)
                {
                    if (!frame.IsStarted)
                    {
                        frame.Base = sb.Length - lineStart;
                        frame.IsStarted = true;
                    }
                    previous = i;
                }
                sb.Append(sql, token.Start, token.Length);

                if (token.Kind == TokenKind.OpenParenthesis)
                {
                    frames.Push(frame);
                    int next = NextSignificant(i);
                    frame = new Frame(isQuery: IsWord(next, "SELECT") || IsWord(next, "WITH"));
                }
            }
            if (tokens.Count > 0 && tokens[tokens.Count - 1] is { Kind: TokenKind.Whitespace } trailing)
                sb.Append(sql, trailing.Start, trailing.Length);

            return sb.ToString();
        }

        private static List<Token> Tokenize(string sql)
        {
            static bool IsWordCharacter(char character)
                => character == '@' || CommandTextExpansion.IsIdentifierCharacter(character);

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
                var delimiter = sql.Substring(start, tagEnd + 1 - start);
                int close = sql.IndexOf(delimiter, tagEnd + 1, StringComparison.Ordinal);
                return close < 0 ? sql.Length : close + delimiter.Length;
            }

            var tokens = new List<Token>();

            // 直前の (空白とコメントを除く) トークンが ARRAY か。
            bool FollowsArrayKeyword()
            {
                for (int index = tokens.Count - 1; index >= 0; index--)
                {
                    var token = tokens[index];
                    if (token.Kind is TokenKind.Whitespace or TokenKind.Comment)
                        continue;
                    return token.Kind == TokenKind.Word && token.Length == 5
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
                TokenKind kind;
                if (char.IsWhiteSpace(character))
                {
                    kind = TokenKind.Whitespace;
                    do
                        position++;
                    while (position < sql.Length && char.IsWhiteSpace(sql[position]));
                }
                else if (character == '[' && FollowsArrayKeyword())
                {
                    kind = TokenKind.OpenParenthesis;
                    arrayBracketDepth++;
                    position++;
                }
                else if (character == ']' && arrayBracketDepth > 0)
                {
                    kind = TokenKind.CloseParenthesis;
                    arrayBracketDepth--;
                    position++;
                }
                else if (character is '\'' or '"' or '`' or '[')
                {
                    kind = TokenKind.Quoted;
                    position = SkipQuoted(sql, position, character == '[' ? ']' : character);
                }
                else if (character == '$' && SkipDollarQuoted(sql, position) is int dollarQuotedEnd and >= 0)
                {
                    kind = TokenKind.Quoted;
                    position = dollarQuotedEnd;
                }
                else if (character == '-' && next == '-')
                {
                    kind = TokenKind.Comment;
                    int end = sql.IndexOfAny(s_lineBreakCharacters, position);
                    position = end < 0 ? sql.Length : end;
                }
                else if (character == '/' && next == '*')
                {
                    kind = TokenKind.Comment;
                    int end = sql.IndexOf("*/", position + 2, StringComparison.Ordinal);
                    position = end < 0 ? sql.Length : end + 2;
                }
                else if (IsWordCharacter(character))
                {
                    kind = TokenKind.Word;
                    do
                        position++;
                    while (position < sql.Length && IsWordCharacter(sql[position]));
                }
                else
                {
                    kind = character switch
                    {
                        '(' => TokenKind.OpenParenthesis,
                        ')' => TokenKind.CloseParenthesis,
                        ',' => TokenKind.Comma,
                        ';' => TokenKind.Semicolon,
                        _ => TokenKind.Other,
                    };
                    position++;
                }
                tokens.Add(new Token(kind, start, position - start));
            }
            return tokens;
        }
    }
}
