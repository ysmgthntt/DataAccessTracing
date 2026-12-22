using System.Collections;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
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
                    while (end < _commandText.Length && IsIdentifierCharacter(_commandText[end]))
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
                        if (!IsIdentifierCharacter(name[i]))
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

            static bool HasPrefix(string name) => name[0] == '$' || !IsIdentifierCharacter(name[0]);
        }

        private static bool IsPartOfPrecedingWord(char preceding, char prefix)
            => IsIdentifierCharacter(prefix) ? IsIdentifierCharacter(preceding) : preceding == prefix;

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
                && (end == _commandText.Length || !IsIdentifierCharacter(_commandText[end]))
                && (position == 0 || !IsPartOfPrecedingWord(_commandText[position - 1], prefix))
                ? end - position
                : 0;
        }

        // 名前の続きになり得る文字。英字・数字・結合文字と _ $ # (Oracle の識別子の規則) を対象とする。
        // SqlFormatter でも、語の区切りを同じ規則で判定するために使う。
        internal static bool IsIdentifierCharacter(char character)
            => character is '_' or '$' or '#' || char.GetUnicodeCategory(character) is
                UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or
                UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.NonSpacingMark or
                UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.DecimalDigitNumber;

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
                while (end < _commandText.Length && IsIdentifierCharacter(_commandText[end]))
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
                : FormatRawParameterValue(parameter.Value, parameter.DbType, quote);

        // 展開後の SQL はそのまま実行できることを優先し、カルチャに依存しない書式にする。
        // 日付は InvariantCulture だと米国式になるため ISO 8601 形式にする。小数部が 0 の場合は省略する。
        // quote が true の場合は、文字列や日付を SQL リテラルとして ' で囲み、 ' をエスケープする。
        internal static string FormatRawParameterValue(object? value, DbType dbType, bool quote)
        {
            if (value is null or DBNull)
                return "NULL";

            if (value is byte[] bytes)
                return FormatBinary(bytes);

            if (value is IList list)
                return FormatArray(list, quote);

            bool isQuotedType = value is Guid || dbType is
                DbType.String or
                DbType.StringFixedLength or
                DbType.AnsiString or
                DbType.AnsiStringFixedLength or
                DbType.Date or
                DbType.Time or
                DbType.DateTime or
                DbType.DateTime2 or
                DbType.DateTimeOffset or
                DbType.Guid;

            if (!isQuotedType && value is Enum enumValue)
                return $"{FormatEnumUnderlyingValue(enumValue)}/*{enumValue}*/";

            var text = value switch
            {
                DateTime v => v.ToString(dbType switch
                {
                    DbType.Date => "yyyy-MM-dd",
                    DbType.Time => "HH:mm:ss.FFFFFFF",
                    _ => "yyyy-MM-dd HH:mm:ss.FFFFFFF",
                }, CultureInfo.InvariantCulture),
                DateTimeOffset v => v.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF zzz", CultureInfo.InvariantCulture),
#if NET
                DateOnly v => v.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                TimeOnly v => v.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
#endif
                IFormattable v => v.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString(),
            } ?? "";

            return quote && isQuotedType ? "'" + text.Replace("'", "''") + "'" : text;
        }

        // バイナリは SQL Server のリテラルと同じ 0x 形式の 16 進数にする。
        // 大きなデータでログがあふれないよう、 MaxBinaryDisplayLength バイトを超える部分は省略し、全体の長さをコメントで示す。
        private static string FormatBinary(byte[] bytes)
        {
            const int MaxBinaryDisplayLength = 32;
            const string HexChars = "0123456789ABCDEF";

            int length = Math.Min(bytes.Length, MaxBinaryDisplayLength);
            var sb = new StringBuilder(2 + length * 2 + 32);
            sb.Append("0x");
            for (int i = 0; i < length; i++)
            {
                byte b = bytes[i];
                sb.Append(HexChars[b >> 4]).Append(HexChars[b & 0xF]);
            }
            if (bytes.Length > MaxBinaryDisplayLength)
                sb.Append(".../*").Append(bytes.Length.ToString(CultureInfo.InvariantCulture)).Append(" bytes*/");
            return sb.ToString();
        }

        // 配列をパラメーターに渡せるのは主に PostgreSQL のため、PostgreSQL の配列の書き方 (ARRAY[1, 2]) にする。
        // 要素の DbType はわからないため、要素の型から引用符で囲むかを決める。
        // 遅延評価のシーケンスを列挙しないよう、IList (配列や List<T>) だけを対象にする。
        // 日時や Guid の配列は ARRAY['...'] だと text[] になり、列と比較できないため、Npgsql の既定の型で配列全体を型変換する。
        // 型は最初の null でない要素から決める。PostgreSQL の配列の型は次元数を持たないため、入れ子の配列でも外側だけを型変換する。
        // 空やすべての要素が null の配列は、ARRAY[] では型が決まらず、ARRAY[NULL] では text[] になるため、文字列の形 ('{}' や '{NULL}') にする。
        // 比較の相手がない場所 (cardinality(...) など) でも型が決まるよう、配列や List<T> の宣言された要素の型で型変換する。
        // UTC の日時は、セッションのタイムゾーンで解釈されないよう +00 を付ける。
        private static string FormatArray(IList list, bool quote)
        {
            var firstValue = FindFirstValue(list);
            string text;
            string? typeName;
            if (firstValue is null)
            {
                text = Quote(FormatNullElements(list));
                typeName = GetDeclaredElementType(list.GetType()) is { } elementType ? GetPostgreSqlTypeName(elementType) : null;
            }
            else
            {
                text = FormatElements(list);
                typeName = firstValue is DateTime { Kind: DateTimeKind.Utc } ? "timestamptz" : GetQuotedPostgreSqlTypeName(firstValue.GetType());
            }
            return quote && typeName is not null ? text + "::" + typeName + "[]" : text;

            string Quote(string value) => quote ? "'" + value + "'" : value;

            string FormatElements(IList elements)
            {
                if (elements.Count == 0)
                    return Quote("{}");

                var sb = new StringBuilder("ARRAY[");
                string separator = "";
                foreach (var element in elements)
                {
                    sb.Append(separator).Append(element switch
                    {
                        IList inner and not byte[] => FormatElements(inner),
                        DateTime { Kind: DateTimeKind.Utc } utc => Quote(utc.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture) + "+00"),
                        TimeSpan span => Quote(FormatInterval(span)),
                        _ => FormatRawParameterValue(element, GetElementDbType(element), quote),
                    });
                    separator = ", ";
                }
                return sb.Append(']').ToString();
            }

            static object? FindFirstValue(IList elements)
            {
                foreach (var element in elements)
                {
                    if (element is IList inner and not byte[])
                    {
                        if (FindFirstValue(inner) is { } innerValue)
                            return innerValue;
                    }
                    else if (element is not (null or DBNull))
                    {
                        return element;
                    }
                }
                return null;
            }

            static string FormatNullElements(IList elements)
            {
                var sb = new StringBuilder("{");
                string separator = "";
                foreach (var element in elements)
                {
                    sb.Append(separator).Append((element is IList inner and not byte[]) ? FormatNullElements(inner) : "NULL");
                    separator = ", ";
                }
                return sb.Append('}').ToString();
            }

            // 配列や List<T> の宣言された要素の型。入れ子の配列は内側までたどり、null 許容型は基になる型にする。わからない場合は null を返す。
            static Type? GetDeclaredElementType(Type listType)
            {
                Type? type = listType;
                while (type is not null && type != typeof(byte[]) && typeof(IList).IsAssignableFrom(type))
                {
                    type = type.IsArray ? type.GetElementType()
                        : type.IsGenericType && type.GetGenericArguments() is { Length: 1 } arguments ? arguments[0]
                        : null;
                }
                return type is null ? null : Nullable.GetUnderlyingType(type) ?? type;
            }

            // 値がない配列で、要素の型から決める PostgreSQL の型。値の UTC かどうかはわからないため、DateTime は timestamp にする。
            static string? GetPostgreSqlTypeName(Type type)
                => GetQuotedPostgreSqlTypeName(type) ?? (type.IsEnum ? null : Type.GetTypeCode(type) switch
                {
                    TypeCode.Int16 => "smallint",
                    TypeCode.Int32 => "integer",
                    TypeCode.Int64 => "bigint",
                    TypeCode.Decimal => "numeric",
                    TypeCode.Single => "real",
                    TypeCode.Double => "double precision",
                    TypeCode.Boolean => "boolean",
                    TypeCode.String => "text",
                    _ => null,
                });

            // 値を引用符で囲む型のうち、text[] にならないよう型変換が必要な型の PostgreSQL の型。それ以外は null を返す。
            static string? GetQuotedPostgreSqlTypeName(Type type)
                => type == typeof(DateTime) ? "timestamp"
                    : type == typeof(DateTimeOffset) ? "timestamptz"
                    : type == typeof(Guid) ? "uuid"
                    : type == typeof(TimeSpan) ? "interval"
#if NET
                    : type == typeof(DateOnly) ? "date"
                    : type == typeof(TimeOnly) ? "time"
#endif
                    : null;

            // PostgreSQL の interval は 1.02:03:04 の形式の日数を正しく解釈しないため、日数を空白で区切る (1 02:03:04)。
            // 負の値は、日数と時刻のそれぞれに符号を付ける (-1 -02:03:04)。
            static string FormatInterval(TimeSpan span)
            {
                string sign = span.Ticks < 0 ? "-" : "";
                var sb = new StringBuilder();
                if (span.Days != 0)
                    sb.Append(sign).Append(Math.Abs(span.Days).ToString(CultureInfo.InvariantCulture)).Append(' ');
                sb.Append(sign)
                    .Append(Math.Abs(span.Hours).ToString("00", CultureInfo.InvariantCulture)).Append(':')
                    .Append(Math.Abs(span.Minutes).ToString("00", CultureInfo.InvariantCulture)).Append(':')
                    .Append(Math.Abs(span.Seconds).ToString("00", CultureInfo.InvariantCulture));
                long fraction = Math.Abs(span.Ticks % TimeSpan.TicksPerSecond);
                if (fraction != 0)
                    sb.Append('.').Append(fraction.ToString("0000000", CultureInfo.InvariantCulture).TrimEnd('0'));
                return sb.ToString();
            }

            static DbType GetElementDbType(object? element) => element switch
            {
                string or char => DbType.String,
                DateTime => DbType.DateTime,
                DateTimeOffset => DbType.DateTimeOffset,
#if NET
                DateOnly => DbType.Date,
                TimeOnly => DbType.Time,
#endif
                _ => DbType.Object,
            };
        }

        // Convert.ToInt32 だと long, uint, ulong などを基になる型とする enum で OverflowException が発生するため、基になる型のまま文字列化する。
        private static string? FormatEnumUnderlyingValue(Enum value)
        {
            var underlyingValue = Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture);
            return ((IFormattable)underlyingValue).ToString(null, CultureInfo.InvariantCulture);
        }
    }
}
