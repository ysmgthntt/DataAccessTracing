#if REPEATED_QUERY_DETECTION || UNPARAMETERIZED_QUERY_DETECTION
#if NET
using System.Buffers;
#endif
#if UNPARAMETERIZED_QUERY_DETECTION
using System.Runtime.CompilerServices;
#endif
using System.Text;
#if UNPARAMETERIZED_QUERY_DETECTION
using DataAccessTracing.Internal;
#endif

namespace DataAccessTracing.Formatting
{
    // コマンドテキストの「形」。リテラルを ? に置き換え、 IN (...) のリストを畳んだもの。
    // リテラルの値だけが違うコマンド (文字列連結で値を埋め込んだものを含む) や、 Dapper のリスト展開で要素数だけが違うコマンドを、同じ形として数えるために使う。
    // 引用符付き識別子・パラメーター・コメント・空白や語の大文字と小文字は、同じコードからは同じ書き方になるため正規化しない。
    internal sealed class CommandShape
    {
        private static readonly string[] s_noLiterals = [];

        // リテラルか、畳める位置指定パラメーターのリスト (IN (?, ?)) の始まりになり得る文字。どれも含まないコマンドは、字句に分けずに済ませる。
        // そのため、数字を含まない名前付きパラメーターのリスト (IN (@a, @b)) は畳まない (ほかの位置に数字があれば畳む)。
        // 要素数が変わるリストは Dapper (@ids1, @ids2) などが生成する番号付きの名前で、手書きのリストは要素数が変わらず同じ形になるため、実害はない。
        // @ や : を加えると、パラメーターを使う大半のコマンドを字句に分けることになるため、加えない。
#if NET
        private static readonly SearchValues<char> s_replacementStartCharacters = SearchValues.Create("'$?0123456789");
#else
        private static readonly char[] s_replacementStartCharacters = "'$?0123456789".ToCharArray();
#endif

        private CommandShape(string text, string[] literals)
        {
            Text = text;
            Literals = literals;
        }

        internal string Text { get; }

        // 置き換えたリテラルの元の文字列 (N'abc' などの接頭辞を含む) を、現れた順に並べたもの。
        // IN リストの境界は持たないため、 A IN (1, 2) AND B IN (3) と A IN (1) AND B IN (2, 3) のように、複数のリストの間で値の配分だけが違うコマンドは区別できない。
        // 同じ形のまま複数のリストの長さが変わる SQL はまれで、境界を持たせても改善は小さいため、許容する。
        internal string[] Literals { get; }

#if UNPARAMETERIZED_QUERY_DETECTION
        // リテラル違いの検出で使う、形とリテラルの値のキー (SHA-256 の先頭 8 バイト)。使う場合だけ計算し、同じコマンドテキストの次の実行でも使えるよう保存する。
        // long? は、ほかのスレッドから書き込みの途中の状態が見えることがあるため、参照で持つ。
        private StrongBox<long>? _textKey;
        private StrongBox<long>? _literalsKey;

        internal long TextKey => (_textKey ??= new(HashKey.Compute(Text))).Value;

        // リテラルは「長さ:値」の形で並べてからハッシュにする (N+1 問題の検出の値のキーと同じ方法)。
        internal long LiteralsKey => (_literalsKey ??= new(HashKey.ComputeLengthPrefixed(Literals))).Value;
#endif

        internal static CommandShape Create(string commandText)
        {
#if NET
            if (commandText.AsSpan().IndexOfAny(s_replacementStartCharacters) < 0)
#else
            if (commandText.IndexOfAny(s_replacementStartCharacters) < 0)
#endif
                return new CommandShape(commandText, s_noLiterals);

            var tokens = SqlTokenizer.Tokenize(commandText);

            // 方言によってリテラルの終わりが変わる場合は、どこまでを置き換えるか決められないため、コマンドテキストをそのまま形とする。
            for (int i = 0; i < tokens.Count; i++)
            {
                if (SqlTokenizer.IsAmbiguousLiteral(commandText, tokens, i))
                    return new CommandShape(commandText, s_noLiterals);
            }

            // @p0 のような数字を含む名前や位置指定の ? があっても置換が必要とは限らないため、最初の置換時に作る。
            StringBuilder? text = null;
            List<string>? literals = null;

            // コマンドテキストのうち、 text に写し終えた位置。
            int copiedEnd = 0;

            for (int index = 0; index < tokens.Count;)
            {
                if (IsWord(index, "IN") && TryFoldList(SkipSpaces(index + 1), out int listEnd))
                {
                    index = listEnd;
                }
                else if (ReadLiteral(index) is int literalEnd and >= 0)
                {
                    AddLiteral(index, literalEnd);
                    Replace(index, literalEnd, "?");
                    index = literalEnd;
                }
                else
                {
                    index++;
                }
            }

            return text is null
                ? new CommandShape(commandText, s_noLiterals)
                : new CommandShape(
                    text.Append(commandText, copiedEnd, commandText.Length - copiedEnd).ToString(),
                    literals?.ToArray() ?? s_noLiterals);

            bool Is(int index, SqlTokenKind kind) => index >= 0 && index < tokens.Count && tokens[index].Kind == kind;

            // Other は 1 文字ずつの字句になる。
            bool IsSymbol(int index, char symbol) => Is(index, SqlTokenKind.Other) && commandText[tokens[index].Start] == symbol;

            bool IsWord(int index, string word)
                => Is(index, SqlTokenKind.Word) && tokens[index].Length == word.Length
                    && string.Compare(commandText, tokens[index].Start, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;

            // 数字で始まる語 (1、 0x1F、 1e5 など)。 $1 や @p1 は $ や @ で始まる 1 つの語になるため該当しない。
            bool IsNumber(int index) => Is(index, SqlTokenKind.Word) && commandText[tokens[index].Start] is >= '0' and <= '9';

            // 文字列リテラル ('...') と PostgreSQL のドル引用 ($$...$$、 $tag$...$tag$)。
            bool IsString(int index) => Is(index, SqlTokenKind.Quoted) && commandText[tokens[index].Start] is '\'' or '$';

            // 文字列リテラルの直前に空白なしで付く接頭辞 (N'...'、 E'...'、 X'...'、 B'...')。
            bool IsStringPrefix(int index)
                => Is(index, SqlTokenKind.Word) && tokens[index].Length == 1
                    && commandText[tokens[index].Start] is 'N' or 'n' or 'E' or 'e' or 'X' or 'x' or 'B' or 'b';

            int SkipSpaces(int index)
            {
                while (Is(index, SqlTokenKind.Whitespace) || Is(index, SqlTokenKind.Comment))
                    index++;
                return index;
            }

            // index の字句から始まるリテラルの終わり (続く字句の位置) を返す。リテラルでなければ -1 を返す。
            // 符号はリテラルに含めない (- 1 のように離して書くこともあるため、形に残す)。
            int ReadLiteral(int index)
            {
                if (IsString(index))
                    return index + 1;
                if (IsStringPrefix(index) && IsString(index + 1))
                    return index + 2;

                // :1 と ?1 (SQLite) はパラメーター、 T.1 のように識別子に . で続く数字は修飾名の一部のため、リテラルとみなさない。
                if (!IsNumber(index) || IsSymbol(index - 1, ':') || IsSymbol(index - 1, '?')
                    || (IsSymbol(index - 1, '.') && (Is(index - 2, SqlTokenKind.Word) || Is(index - 2, SqlTokenKind.Quoted))))
                    return -1;

                // 小数 (1.5) は語・ . ・語の 3 つの字句に分かれるため、まとめて 1 つのリテラルとする。
                return IsSymbol(index + 1, '.') && IsNumber(index + 2) ? index + 3 : index + 1;
            }

            // index の字句から始まるパラメーター (@p、 $1、 :p、位置指定の ? と ?1) の終わりを返す。パラメーターでなければ -1 を返す。
            int ReadParameter(int index)
            {
                if (Is(index, SqlTokenKind.Word))
                {
                    // 単独の $ はパラメーターではない ($1 や $name は $ と名前で 1 つの語になる)。
                    char prefix = commandText[tokens[index].Start];
                    return prefix == '@' || (prefix == '$' && tokens[index].Length > 1) ? index + 1 : -1;
                }

                // SQLite の ?1 は、 ? と数字の 2 つの字句に分かれる。
                if (IsSymbol(index, '?'))
                    return IsNumber(index + 1) ? index + 2 : index + 1;
                return IsSymbol(index, ':') && Is(index + 1, SqlTokenKind.Word) ? index + 2 : -1;
            }

            // IN に続く open の位置の (...) の要素が、すべて単独のリテラルかパラメーターなら、 (?) に置き換える。
            // Dapper のリスト展開 (@ids1, @ids2, ...) などで要素数だけが違うコマンドを、同じ形にするため。
            bool TryFoldList(int open, out int end)
            {
                end = -1;
                if (!Is(open, SqlTokenKind.OpenParenthesis))
                    return false;

                // 要素のリテラルを読みながら追加するため、畳めなかった場合は取り消す (中のリテラルは、改めて 1 つずつ置き換える)。
                int literalCount = literals?.Count ?? 0;
                int close = ReadListElements(open);
                if (close < 0)
                {
                    literals?.RemoveRange(literalCount, literals.Count - literalCount);
                    return false;
                }

                Replace(open, close + 1, "(?)");
                end = close + 1;
                return true;
            }

            // 要素のリテラルを追加しながら読み進め、閉じ括弧の位置を返す。単独のリテラルかパラメーターでない要素があれば -1 を返す。
            int ReadListElements(int open)
            {
                int index = open;
                do
                {
                    int element = SkipSpaces(index + 1);
                    index = ReadParameter(element);
                    if (index < 0)
                    {
                        // 形から符号も消えるため、数値の符号はリテラルの値に含める。
                        int literal = (IsSymbol(element, '-') || IsSymbol(element, '+')) && IsNumber(element + 1) ? element + 1 : element;
                        index = ReadLiteral(literal);
                        if (index < 0)
                            return -1;
                        AddLiteral(element, index);
                    }
                    index = SkipSpaces(index);
                }
                while (Is(index, SqlTokenKind.Comma));
                return Is(index, SqlTokenKind.CloseParenthesis) ? index : -1;
            }

            void AddLiteral(int first, int end)
            {
                int start = tokens[first].Start;
                (literals ??= []).Add(commandText.Substring(start, tokens[end - 1].Start + tokens[end - 1].Length - start));
            }

            // first から end の手前までの字句を replacement に置き換える。
            void Replace(int first, int end, string replacement)
            {
                int start = tokens[first].Start;
                text ??= new StringBuilder(commandText.Length);
                text.Append(commandText, copiedEnd, start - copiedEnd).Append(replacement);
                copiedEnd = tokens[end - 1].Start + tokens[end - 1].Length;
            }
        }
    }
}
#endif
