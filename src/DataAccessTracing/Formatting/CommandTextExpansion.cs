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

        private readonly List<ParameterInfo> _parameters;

        private readonly TracingContext _context;

        internal CommandTextExpansion(string commandText, CommandType commandType, List<ParameterInfo> parameters, TracingContext context)
        {
            _commandText = commandText;
            _commandType = commandType;
            _parameters = parameters;
            _context = context;
            Text = _parameters.Count == 0 ? commandText
                : commandType == CommandType.StoredProcedure ? FormatStoredProcedure()
                : context.ParameterBindingMode switch
                {
                    ParameterBindingMode.Positional => ExpandPositional(),
                    ParameterBindingMode.OraclePositional => ExpandOraclePositional(),
                    _ => ExpandNamed(),
                };
        }

        [SuppressMessage("Style", "IDE0028")]
        private string ExpandNamed()
        {
            var sortedParameters = _parameters.OrderByDescending(p => p.ParameterName?.Length ?? 0).ToArray();

            var found = new bool[sortedParameters.Length];
            var values = new string?[sortedParameters.Length];
            var sb = new StringBuilder(_commandText.Length);
            for (int position = 0; position < _commandText.Length;)
            {
                int match = -1;
                int length = 0;
                for (int i = 0; i < sortedParameters.Length; i++)
                {
                    string name = sortedParameters[i].ParameterName;
                    if (!string.IsNullOrEmpty(name) && (length = GetParameterLengthAt(position, name)) > 0)
                    {
                        match = i;
                        break;
                    }
                }

                if (match < 0)
                {
                    sb.Append(_commandText[position++]);
                    continue;
                }

                var parameter = sortedParameters[match];
                if (parameter.Direction is ParameterDirection.Input or ParameterDirection.InputOutput)
                {
                    if (!found[match])
                    {
                        values[match] = FormatParameterValue(parameter);
                    }
                    sb.Append(values[match]);
                }
                else
                {
                    sb.Append(_commandText, position, length);
                }
                found[match] = true;
                position += length;
            }

            if (_context.IsParameterValidationEnabled)
            {
                for (int i = 0; i < sortedParameters.Length; i++)
                {
                    if (!found[i])
                        (MissingParameters ??= new()).Add(sortedParameters[i]);
                }
            }

            var sql = sb.ToString();
            return sql;
        }

        // position にパラメーターがあれば、コマンドテキスト上の長さを返す。なければ 0 を返す。
        // 記号を付けずに登録した名前 (Dapper の a など) は、直前に @ か : がある場合だけ一致とし、記号を含めた長さを返す。
        // 記号を付けない語はプレースホルダーにならないため、列名や別名 (AS A など) には一致させない。
        // $ は Oracle の識別子の文字だが、SQLite では $id のように名前の記号として使われるため、記号で始まる名前として扱う。
        // 前後の文字で、より長い別の語の一部かどうかを判定し、その場合は一致とみなさない。
        // 直後に識別子の文字が続く場合は別の語 (@id に対する @idx など)。
        // 記号は SELECT@id のように識別子の直後にも書けるため、直前が同じ記号の場合 (@@ROWCOUNT や x::int など) だけを別の語とする。
        // ただし $ は識別子の文字でもあるため、直前が識別子の文字の場合 ($id に対する total$id など) を別の語とする。
        private int GetParameterLengthAt(int position, string name)
        {
            char prefix = _commandText[position];
            bool hasPrefix = name[0] == '$' || !IsIdentifierCharacter(name[0]);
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

            static bool IsPartOfPrecedingWord(char preceding, char prefix)
                => IsIdentifierCharacter(prefix) ? IsIdentifierCharacter(preceding) : preceding == prefix;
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
            foreach (char character in _commandText)
            {
                if (character != '?' || parameterIndex >= _parameters.Count)
                {
                    sb.Append(character);
                    continue;
                }

                var parameter = _parameters[parameterIndex++];
                if (parameter.Direction is ParameterDirection.Input or ParameterDirection.InputOutput)
                    sb.Append(FormatParameterValue(parameter));
                else
                    sb.Append(character);
            }

            SetMissingPositionalParameters(parameterIndex);

            var sql = sb.ToString();
            return sql;
        }

        // Oracle は、パラメーターが残っている間はプレースホルダーごとに順に割り当て、使い切った後は、既に出てきた名前に
        // その名前の最初の値を使う (名前ごとに 1 つだけパラメーターを追加する Dapper など)。名前の大文字と小文字は区別しない。
        // 出てきていない名前は Oracle ではエラーになるため、置き換えずに残す。出力パラメーターの名前は値を持たないため、null で記録する。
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
                if (parameterIndex < _parameters.Count)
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
            if (_context.IsParameterValidationEnabled && usedCount < _parameters.Count)
                MissingParameters = _parameters.GetRange(usedCount, _parameters.Count - usedCount);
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
        private static string FormatRawParameterValue(object? value, DbType dbType, bool quote)
        {
            if (value is null or DBNull)
                return "NULL";

            if (value is byte[] bytes)
                return FormatBinary(bytes);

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

            var length = Math.Min(bytes.Length, MaxBinaryDisplayLength);
            var sb = new StringBuilder(2 + length * 2 + 32);
            sb.Append("0x");
            for (int i = 0; i < length; i++)
                sb.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
            if (bytes.Length > MaxBinaryDisplayLength)
                sb.Append("...").Append("/*").Append(bytes.Length.ToString(CultureInfo.InvariantCulture)).Append(" bytes*/");
            return sb.ToString();
        }

        // Convert.ToInt32 だと long, uint, ulong などを基になる型とする enum で OverflowException が発生するため、基になる型のまま文字列化する。
        private static string? FormatEnumUnderlyingValue(Enum value)
        {
            var underlyingValue = Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture);
            return ((IFormattable)underlyingValue).ToString(null, CultureInfo.InvariantCulture);
        }
    }
}
