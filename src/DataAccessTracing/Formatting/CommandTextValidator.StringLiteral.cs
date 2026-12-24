#if COMMAND_TEXT_VALIDATION
namespace DataAccessTracing.Formatting
{
    internal sealed partial class CommandTextValidator
    {
        // パラメーターの名前の前に付ける記号。 ? は MySQL の ?name。
        private static readonly char[] s_parameterPrefixes = ['@', ':', '$', '?'];

        // 文字列リテラルの中だけに現れる、記号付きの名前 (@name、 :name など) を返す。
        // リテラルの値は比べず、中の名前が置き換えられないことは変わらないため、 '...' と N'...' のほかに E'...' なども対象とする。
        // 'user@example.com' のように名前ではないものも含むため、呼び出し側で、登録済みのパラメーターの名前と照合する。
        // 別の記号で参照できるプロバイダーがあるため、リテラルの外にある名前とは、記号の違いを無視して比べる。
        // コメントの中の名前は、どちらにも含めない。引用符付きの識別子とドル引用の中の名前は、方言によって扱いが違うため、リテラルの外にあるものとする。
        internal static string[] FindNamesOnlyInStringLiterals(string commandText, ParameterBindingMode bindingMode)
        {
            if (commandText.IndexOf('\'') < 0 || commandText.IndexOfAny(s_parameterPrefixes) < 0 || !TryTokenize(commandText, out List<SqlToken> tokens))
                return [];

            var literalNames = new List<string>();
            var otherNames = new List<string>();
            int otherStart = 0;
            foreach (var token in tokens)
            {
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
            }
            AddNames(otherNames, otherStart, commandText.Length);

            var comparison = bindingMode == ParameterBindingMode.NamedCaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            literalNames.RemoveAll(name => otherNames.Exists(other => string.Compare(name, 1, other, 1, name.Length, comparison) == 0));
            return literalNames.ToArray();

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
        }
    }
}
#endif
