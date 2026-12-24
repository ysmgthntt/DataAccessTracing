using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Formatting
{
    // コマンドテキストのパラメーターを値に置き換えた結果。展開と同時に、コマンドテキストにないパラメーターを検出する。
    internal sealed class CommandTextExpansion
    {
        internal string Text { get; }

        // 整形は求められた場合だけ行う。ストアドプロシージャは SQL ではなくパラメーターの一覧を付けたテキストのため、整形しない。
        internal string FormattedText => field ??= _commandType == CommandType.StoredProcedure ? Text : SqlFormatter.Format(Text);

        // パラメーターの検証が有効な場合だけ検出する。
        internal List<ParameterInfo>? MissingParameters { get; private set; }

        private readonly string _commandText;

        private readonly CommandType _commandType;

        private readonly ParameterInfo[] _parameters;

        private readonly TracingContext _context;

        internal CommandTextExpansion(string commandText, CommandType commandType, ParameterInfo[] parameters, TracingContext context)
        {
            _commandText = commandText;
            _commandType = commandType;
            _parameters = parameters;
            _context = context;
            Text = _parameters.Length == 0 ? commandText
                : commandType == CommandType.StoredProcedure ? FormatStoredProcedure()
                : context.ParameterBindingMode switch
                {
                    ParameterBindingMode.Positional => ExpandPositional(),
                    ParameterBindingMode.OraclePositional => ExpandOraclePositional(),
                    _ => ExpandNamed(),
                };
        }

        private static readonly char[] s_standardPrefixes = ['@', ':', '$'];

        private string ExpandNamed()
        {
            int count = _parameters.Length;
            bool ignoreCase = _context.ParameterNameComparison == StringComparison.OrdinalIgnoreCase;

            // パラメーターが始まり得る文字の位置でだけ照合し、間の文字はまとめて写す。
            // すべての名前が同じ記号で始まる場合は、その 1 文字だけを検索する。
            bool hasCommonPrefix = TryGetCommonPrefix(out char commonPrefix);
            char[] prefixes = hasCommonPrefix ? [] : GetPrefixes();

            int[]? buckets = null;
            int[]? next = null;
            if (count > 1 && CanIndexNames())
            {
                // 同じバケット内は登録順にたどる。0 はリストの終端。
                int size = 8;
                while (size < count * 2)
                    size <<= 1;
                buckets = new int[size];
                next = new int[count];
                for (int i = count - 1; i >= 0; i--)
                {
                    string name = _parameters[i].ParameterName;
                    if (string.IsNullOrEmpty(name))
                        continue;
                    int bucket = Hash(name, HasPrefix(name) ? 1 : 0, name.Length) & (size - 1);
                    next[i] = buckets[bucket];
                    buckets[bucket] = i + 1;
                }
            }

            // 整形済みの値を再利用し、null を未検出の印とする。出力専用の場合は空文字を記録する。
            string? singleValue = null;
            string?[]? values = count == 1 ? null : new string?[count];
            StringBuilder? sb = null;
            // コマンドテキストのうち、 sb に写し終えた位置。
            int copiedEnd = 0;
            for (int position = 0; position < _commandText.Length;)
            {
                position = hasCommonPrefix ? _commandText.IndexOf(commonPrefix, position) : _commandText.IndexOfAny(prefixes, position);
                if (position < 0)
                    break;

                int match = FindMatch(position, out int length);
                if (match < 0)
                {
                    // $ は識別子の一部にも次の名前の先頭にもなり得る (例: :$id)。
                    position++;
                    continue;
                }

                // 出力パラメーターは値を持たないため、名前を置き換えずに残す。
                ParameterInfo parameter = _parameters[match];
                ref string? value = ref (values is null ? ref singleValue : ref values[match]);
                if (parameter.Direction is ParameterDirection.Input or ParameterDirection.InputOutput)
                {
                    sb ??= new StringBuilder(_commandText.Length);
                    sb.Append(_commandText, copiedEnd, position - copiedEnd).Append(value ??= FormatParameterValue(parameter));
                    copiedEnd = position + length;
                }
                else
                {
                    value = "";
                }
                position += length;
            }

            if (_context.IsParameterValidationEnabled)
            {
                for (int i = 0; i < count; i++)
                {
                    if ((values is null ? singleValue : values[i]) is null)
                        (MissingParameters ??= []).Add(_parameters[i]);
                }
                // 従来の通知順を維持する。同じ長さの名前は登録順のままにする。
                if (MissingParameters is { Count: > 1 })
                    MissingParameters = MissingParameters.OrderByDescending(p => p.ParameterName?.Length ?? 0).ToList();
            }

            return sb is null ? _commandText : sb.Append(_commandText, copiedEnd, _commandText.Length - copiedEnd).ToString();

            int FindMatch(int position, out int length)
            {
                int entry = 1;
                if (buckets is not null)
                {
                    char prefix = _commandText[position];
                    if (position > 0 && IsPartOfPrecedingWord(_commandText[position - 1], prefix))
                    {
                        length = 0;
                        return -1;
                    }
                    int start = position + 1;
                    int end = start;
                    while (end < _commandText.Length && SqlTokenizer.IsIdentifierCharacter(_commandText[end]))
                        end++;
                    entry = buckets[Hash(_commandText, start, end) & (buckets.Length - 1)];
                }

                // 索引を使えない名前は全件を比較する。最長の名前を優先し、同じ長さなら最初の一致を使う。
                int match = -1;
                int longest = 0;
                length = 0;
                while (entry != 0 && entry <= count)
                {
                    int index = entry - 1;
                    string name = _parameters[index].ParameterName;
                    if (!string.IsNullOrEmpty(name) && name.Length > longest)
                    {
                        int candidateLength = GetParameterLengthAt(position, name, hasCommonPrefix || HasPrefix(name));
                        if (candidateLength > 0)
                        {
                            match = index;
                            length = candidateLength;
                            longest = name.Length;
                            if (next is not null && length == longest)
                                break;
                        }
                    }
                    entry = next is null ? entry + 1 : next[index];
                }
                return match;
            }

            // 空の名前はどこにも一致しないため、ほかの名前だけで判定する。
            bool TryGetCommonPrefix(out char prefix)
            {
                prefix = '\0';
                bool found = false;
                foreach (ParameterInfo parameter in _parameters)
                {
                    string name = parameter.ParameterName;
                    if (string.IsNullOrEmpty(name))
                        continue;
                    if (!HasPrefix(name) || (found && name[0] != prefix))
                        return false;
                    prefix = name[0];
                    found = true;
                }
                // 記号にも Ⓐ と ⓐ のように大文字と小文字があり、その場合は 1 文字の検索では足りない。
                return found && char.ToUpperInvariant(prefix) == char.ToLowerInvariant(prefix);
            }

            // 記号を付けずに登録した名前の前の @ と : は、s_standardPrefixes に含まれる。
            char[] GetPrefixes()
            {
                List<char>? characters = null;
                foreach (ParameterInfo parameter in _parameters)
                {
                    string name = parameter.ParameterName;
                    if (string.IsNullOrEmpty(name) || name[0] is '@' or ':' or '$' || !HasPrefix(name))
                        continue;
                    characters ??= new List<char>(s_standardPrefixes);
                    AddPrefix(characters, name[0]);
                    AddPrefix(characters, char.ToUpperInvariant(name[0]));
                    AddPrefix(characters, char.ToLowerInvariant(name[0]));
                }
                return characters is null ? s_standardPrefixes : characters.ToArray();
            }

            // 重複を除く (IndexOfAny は文字が少ないほど速いため)。
            static void AddPrefix(List<char> characters, char character)
            {
                if (!characters.Contains(character))
                    characters.Add(character);
            }

            // 記号を除いた名前が識別子の文字だけなら、コマンドテキスト上の名前の末尾を一意に決められる。空の名前は索引に入れない。
            bool CanIndexNames()
            {
                foreach (ParameterInfo parameter in _parameters)
                {
                    string name = parameter.ParameterName;
                    if (string.IsNullOrEmpty(name))
                        continue;
                    int start = HasPrefix(name) ? 1 : 0;
                    if (start == name.Length)
                        return false;
                    for (int i = start; i < name.Length; i++)
                    {
                        if (!SqlTokenizer.IsIdentifierCharacter(name[i]))
                            return false;
                    }
                }
                return true;
            }

            int Hash(string text, int start, int end)
            {
                uint hash = 2166136261u;
                for (int i = start; i < end; i++)
                {
                    char c = text[i];
                    if (ignoreCase)
                    {
                        if (c is >= 'a' and <= 'z')
                            c = (char)(c - ('a' - 'A'));
                        else if (c > '\x7F')
                            c = char.ToUpperInvariant(c);
                    }
                    hash = (hash ^ c) * 16777619u;
                }
                return (int)hash;
            }

            static bool HasPrefix(string name) => name[0] == '$' || !SqlTokenizer.IsIdentifierCharacter(name[0]);
        }

        // prefix の文字が、名前の始まりではなく、直前の文字から続く語の一部 (@@ROWCOUNT、 x::int、 total$id など) か。
        internal static bool IsPartOfPrecedingWord(char preceding, char prefix)
            => SqlTokenizer.IsIdentifierCharacter(prefix) ? SqlTokenizer.IsIdentifierCharacter(preceding) : preceding == prefix;

        // position にパラメーターがあれば、コマンドテキスト上の長さを返す。なければ 0 を返す。
        // 記号を付けずに登録した名前 (Dapper の a など) は、直前に @ か : がある場合だけ一致とし、記号を含めた長さを返す。
        // 記号を付けない語はプレースホルダーにならないため、列名や別名 (AS A など) には一致させない。
        // $ は Oracle の識別子の文字だが、SQLite では $id のように名前の記号として使われるため、記号で始まる名前として扱う。
        // 前後の文字で、より長い別の語の一部かどうかを判定し、その場合は一致とみなさない。
        // 直後に識別子の文字が続く場合は別の語 (@id に対する @idx など)。
        // 記号は SELECT@id のように識別子の直後にも書けるため、直前が同じ記号の場合 (@@ROWCOUNT や x::int など) だけを別の語とする。
        // ただし $ は識別子の文字でもあるため、直前が識別子の文字の場合 ($id に対する total$id など) を別の語とする。
        private int GetParameterLengthAt(int position, string name, bool hasPrefix)
        {
            char prefix = _commandText[position];
            if (!hasPrefix && prefix is not ('@' or ':'))
                return 0;

            int start = hasPrefix ? position : position + 1;
            int end = start + name.Length;
            return end <= _commandText.Length
                && string.Compare(_commandText, start, name, 0, name.Length, _context.ParameterNameComparison) == 0
                && (end == _commandText.Length || !SqlTokenizer.IsIdentifierCharacter(_commandText[end]))
                && (position == 0 || !IsPartOfPrecedingWord(_commandText[position - 1], prefix))
                ? end - position
                : 0;
        }

        private string ExpandPositional()
        {
            var sb = new StringBuilder(_commandText.Length);
            int parameterIndex = 0;
            // コマンドテキストのうち、 sb に写し終えた位置。 ? の間の文字はまとめて写す。
            int copiedEnd = 0;
            for (int position = _commandText.IndexOf('?'); position >= 0 && parameterIndex < _parameters.Length; position = _commandText.IndexOf('?', position + 1))
            {
                // 出力パラメーターは値を持たないため、 ? を置き換えずに残す。
                var parameter = _parameters[parameterIndex++];
                if (parameter.Direction is ParameterDirection.Input or ParameterDirection.InputOutput)
                {
                    sb.Append(_commandText, copiedEnd, position - copiedEnd).Append(FormatParameterValue(parameter));
                    copiedEnd = position + 1;
                }
            }
            sb.Append(_commandText, copiedEnd, _commandText.Length - copiedEnd);

            SetMissingPositionalParameters(parameterIndex);

            var sql = sb.ToString();
            return sql;
        }

        // Oracle は、パラメーターが残っている間はプレースホルダーごとに順に割り当て、使い切った後は、既に出てきた名前に
        // その名前の最初の値を使う (名前ごとに 1 つだけパラメーターを追加する Dapper など)。名前の大文字と小文字は区別しない。
        // 出てきていない名前は Oracle ではエラーになるため、置き換えずに残す。出力パラメーターの名前は値を持たないため、null で記録する。
        [SuppressMessage("Style", "IDE0028")]
        private string ExpandOraclePositional()
        {
            var sb = new StringBuilder(_commandText.Length);
            Dictionary<string, string?>? firstValues = null;
            int parameterIndex = 0;
            int position = 0;
            int copiedPosition = 0;
            while (true)
            {
                int start = _commandText.IndexOf(':', position);
                if (start < 0)
                    break;

                int end = start + 1;
                while (end < _commandText.Length && SqlTokenizer.IsIdentifierCharacter(_commandText[end]))
                    end++;
                position = end;
                if (end == start + 1)
                    continue;

                string name = _commandText.Substring(start + 1, end - start - 1);
                string? value;
                if (parameterIndex < _parameters.Length)
                {
                    var parameter = _parameters[parameterIndex++];
                    value = parameter.Direction is ParameterDirection.Input or ParameterDirection.InputOutput
                        ? FormatParameterValue(parameter)
                        : null;
                    (firstValues ??= new(StringComparer.OrdinalIgnoreCase)).TryAdd(name, value);
                }
                else
                {
                    value = firstValues is not null && firstValues.TryGetValue(name, out var firstValue) ? firstValue : null;
                }

                if (value is null)
                    continue;

                sb.Append(_commandText, copiedPosition, start - copiedPosition);
                sb.Append(value);
                copiedPosition = end;
            }
            sb.Append(_commandText, copiedPosition, _commandText.Length - copiedPosition);

            SetMissingPositionalParameters(parameterIndex);

            var sql = sb.ToString();
            return sql;
        }

        // 位置指定では、プレースホルダーに対応しなかった残りのパラメーターを、コマンドテキストにないものとして記録する。
        private void SetMissingPositionalParameters(int usedCount)
        {
            if (_context.IsParameterValidationEnabled && usedCount < _parameters.Length)
            {
                var missing = new List<ParameterInfo>(_parameters.Length - usedCount);
                for (int i = usedCount; i < _parameters.Length; i++)
                    missing.Add(_parameters[i]);
                MissingParameters = missing;
            }
        }

        private string FormatStoredProcedure()
        {
            var sb = new StringBuilder(_commandText);
            foreach (var p in _parameters)
            {
                string direction = p.Direction == ParameterDirection.Input ? "" : " " + p.Direction;
                sb.AppendLine();
                sb.Append(null, $"{p.ParameterName} ({p.DbType}{direction}): {FormatParameterValue(p, quote: false)}");
            }

            var text = sb.ToString();
            return text;
        }

        private string FormatParameterValue(ParameterInfo parameter, bool quote = true)
            => parameter.IsValueMasked || _context.SensitiveParameterMasking.IsSensitive(parameter.ParameterName)
                ? SensitiveParameterMasking.MaskedValue
                : ParameterValueFormatter.Format(parameter.Value, parameter.DbType, quote);
    }
}
