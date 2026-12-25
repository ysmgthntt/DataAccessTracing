#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // パラメーターの名前の前に付ける記号。 ? は MySQL の ?name。
        private static readonly char[] s_parameterPrefixes = ['@', ':', '$', '?'];

        private static readonly char[] s_lineBreakCharacters = ['\r', '\n'];

        // なくても SQL として成り立つ句や条件の始まりの語。誤ってコメントになっても、エラーにならずに実行される。
        private static readonly string[] s_optionalClauseWords = ["WHERE", "HAVING", "ON", "WHEN", "AND", "OR", "LIMIT", "OFFSET", "FETCH"];

        // s_otherClauseWords にない語のうち、条件などを含むことがある文の始まりの語。 WITH はテーブルヒント (WITH (NOLOCK)) の始まりでもある。
        private static readonly string[] s_statementWords = ["WITH", "IF", "WHILE", "BEGIN", "REPLACE", "EXPLAIN"];

        // コマンドテキストの中にあっても、パラメーターの値が使われない名前。 @name、 :name などの記号を含む。
        internal sealed class UnusedNames(string[] inStringLiterals, string[] inComments)
        {
            internal static UnusedNames Empty { get; } = new([], []);

            // 文字列リテラルの中だけに現れる名前。
            internal string[] InStringLiterals { get; } = inStringLiterals;

            // 改行を忘れてコメントになった句や条件の中だけに現れる名前。
            internal string[] InComments { get; } = inComments;
        }

        // 'user@example.com' のように名前ではないものも含むため、呼び出し側で、登録済みのパラメーターの名前と照合する。
        // 文字列リテラルの値は比べず、中の名前が置き換えられないことは変わらないため、 '...' と N'...' のほかに E'...' なども対象とする。
        // 別の記号で参照できるプロバイダーがあるため、ほかの場所にある名前とは、記号の違いを無視して比べる。
        // 引用符付きの識別子とドル引用の中の名前は、方言によって扱いが違うため、値が使われるものとする。
        internal static UnusedNames FindUnusedNames(string commandText, ParameterBindingMode bindingMode)
        {
            if ((commandText.IndexOf('\'') < 0 && commandText.IndexOf("--", StringComparison.Ordinal) < 0)
                || commandText.IndexOfAny(s_parameterPrefixes) < 0 || !TryTokenize(commandText, out List<SqlToken> tokens))
                return UnusedNames.Empty;

            var literalNames = new List<string>();
            var commentNames = new List<string>();
            var otherNames = new List<string>();
            int otherStart = 0;
            // これまでに読んだ、空白とコメントを除いた字句。
            var precedingTokens = new List<SqlToken>();
            var precedingText = new CommandTextValidator(commandText, precedingTokens, bindingMode);
            // 同じ行の前の部分に、空白とコメント以外の字句があるか。
            bool followsCode = false;
            foreach (var token in tokens)
            {
                if (token.Kind is SqlTokenKind.Whitespace or SqlTokenKind.Comment)
                {
                    if (commandText.IndexOfAny(s_lineBreakCharacters, token.Start, token.Length) >= 0)
                        followsCode = false;
                }
                else
                {
                    followsCode = true;
                    precedingTokens.Add(token);
                }

                bool isStringLiteral = token.Kind == SqlTokenKind.Quoted && commandText[token.Start] == '\'';
                bool isDollarQuoted = token.Kind == SqlTokenKind.Quoted && commandText[token.Start] == '$';
                if (!isStringLiteral && !isDollarQuoted && token.Kind != SqlTokenKind.Comment)
                    continue;
                AddNames(otherNames, otherStart, token.Start);
                otherStart = token.Start + token.Length;
                if (isStringLiteral)
                {
                    AddNames(literalNames, token.Start + 1, otherStart - 1);
                }
                else if (isDollarQuoted)
                {
                    // $ は名前に使える文字のため、前後の記号 ($$ や $tag$) を除き、 $$@name$$ の名前を @name$$ と読まないようにする。
                    int delimiterLength = commandText.IndexOf('$', token.Start + 1) + 1 - token.Start;
                    AddNames(otherNames, token.Start + delimiterLength, otherStart - delimiterLength);
                }
                // 値を書く位置 (AND の直後など) のコメントは、句の語で始まらなくても、コメントアウトした条件や値のことが多い。
                // 行の先頭から始まるコメントも、コメントアウトした行と区別できない。
                else if (followsCode && commandText[token.Start] == '-' && !precedingText.IsOperandStart(precedingTokens.Count)
                    && FindClauseAfterDescription(token.Start + 2, otherStart) is int clauseStart and >= 0)
                {
                    AddNames(commentNames, clauseStart, otherStart);
                }
            }
            AddNames(otherNames, otherStart, commandText.Length);

            var comparison = bindingMode == ParameterBindingMode.NamedCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            return new(ExceptOtherNames(literalNames), ExceptOtherNames(commentNames));

            string[] ExceptOtherNames(List<string> names)
            {
                names.RemoveAll(name => otherNames.Exists(other => EqualsWithoutPrefix(name, other)));
                return names.ToArray();
            }

            bool EqualsWithoutPrefix(string name, string other)
                => name.Length == other.Length && string.Compare(name, 1, other, 1, name.Length - 1, comparison) == 0;

            // start から end の前までにある名前を加える。名前の区切りは、 CommandTextExpansion と同じ規則とする。
            void AddNames(List<string> names, int start, int end)
            {
                for (int position = start; position < end; position++)
                {
                    position = commandText.IndexOfAny(s_parameterPrefixes, position, end - position);
                    if (position < 0)
                        break;

                    int nameEnd = position + 1;
                    while (nameEnd < end && SqlTokenizer.IsIdentifierCharacter(commandText[nameEnd]))
                        nameEnd++;
                    if (nameEnd > position + 1
                        && (position == start || !CommandTextExpansion.IsPartOfPrecedingWord(commandText[position - 1], commandText[position])))
                        names.Add(commandText.Substring(position, nameEnd - position));
                }
            }

            // 説明の文に続けて WHERE や AND などの語があるコメント (-- all rows WHERE Id = @id など) で、その語の位置を返す。なければ -1 を返す。
            // 句の語、カンマ、関数などで始まるもの (-- AND Id = @id など) と、語の前に比較があるもの (-- A = 1 AND Id = @id など) は、意図したコメントアウトとみなす。
            // 副問い合わせの中の語 (-- EXISTS (SELECT ... WHERE Id = @id) など) と CASE の WHEN も、改行を忘れた句の始まりではないため、同じく扱う。
            // 説明の文には閉じていない引用符 (user's など) もあるため、 SQL の字句ではなく、名前に使える文字の連続を語とする。
            int FindClauseAfterDescription(int start, int end)
            {
                bool hasDescription = false;
                bool hasCase = false;
                // 直前の語との間にある、空白以外の最後の記号。
                char precedingSymbol = default;
                int position = start;
                while (position < end)
                {
                    char character = commandText[position];
                    if (!SqlTokenizer.IsIdentifierCharacter(character))
                    {
                        if (character is '=' or '<' or '>' || (!hasDescription && character is ',' or '('))
                            return -1;
                        if (!char.IsWhiteSpace(character))
                            precedingSymbol = character;
                        position++;
                        continue;
                    }

                    int wordStart = position;
                    while (position < end && SqlTokenizer.IsIdentifierCharacter(commandText[position]))
                        position++;
                    // @where などの名前は、句の語ではない。 $ は名前に使える文字でもあるため、直前ではなく語の先頭にある。
                    if (commandText[wordStart] != '$' && !s_parameterPrefixes.Contains(commandText[wordStart - 1]))
                    {
                        string word = commandText.Substring(wordStart, position - wordStart);
                        if (!hasDescription && IsClauseWord(word))
                            return -1;
                        if (precedingSymbol == '(' && string.Equals(word, "SELECT", StringComparison.OrdinalIgnoreCase))
                            return -1;
                        hasCase |= string.Equals(word, "CASE", StringComparison.OrdinalIgnoreCase);
                        foreach (var clauseWord in s_optionalClauseWords)
                        {
                            if (string.Equals(word, clauseWord, StringComparison.OrdinalIgnoreCase) || EndsWithClauseWord(word, clauseWord))
                                return hasCase && clauseWord == "WHEN" ? -1 : position - clauseWord.Length;
                        }
                        // 関数で始まる式。句の語が前の語につながったもの (rowsWHERE(Id = @id) など) と区別するため、句の語の後に判定する。
                        // 日本語の説明では、語の直後に空白なしで括弧を書くことがあるため、 ASCII だけの語を関数とみなす。
                        if (!hasDescription && position < end && commandText[position] == '(' && IsAscii(word))
                            return -1;
                    }
                    hasDescription = true;
                    precedingSymbol = default;
                }
                return -1;
            }

            static bool IsClauseWord(string word)
                => s_optionalClauseWords.Contains(word, StringComparer.OrdinalIgnoreCase)
                    || s_otherClauseWords.Contains(word, StringComparer.OrdinalIgnoreCase)
                    || s_joinModifierWords.Contains(word, StringComparer.OrdinalIgnoreCase)
                    || s_statementWords.Contains(word, StringComparer.OrdinalIgnoreCase);

            // 改行だけでなく空白も忘れて、句の語が前の語につながったもの (rowsWHERE など) か。 brand や BRAND の AND と区別するため、小文字などの直後に大文字で続く場合だけとする。
            static bool EndsWithClauseWord(string word, string clauseWord)
                => word.Length > clauseWord.Length && word.EndsWith(clauseWord, StringComparison.Ordinal)
                    && word[word.Length - clauseWord.Length - 1] is var preceding && char.IsLetter(preceding) && !char.IsUpper(preceding);
        }
    }
}
#endif
