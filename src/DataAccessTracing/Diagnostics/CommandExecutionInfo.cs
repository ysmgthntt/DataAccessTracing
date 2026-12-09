using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database command execution.
    /// </summary>
    public sealed class CommandExecutionInfo
    {
        /// <summary>
        /// Gets the unique identifier of the command execution.
        /// </summary>
        public Guid ExecutionId { get; }

        /// <summary>
        /// Gets the identifier of the batch execution containing this command execution.
        /// </summary>
        /// <remarks>
        /// This matches the batch execution's identifier and is <see langword="null" />
        /// when the command is not executed as part of a batch.
        /// </remarks>
#if !NET
        [EditorBrowsable(EditorBrowsableState.Never)]
#endif
        public Guid? BatchExecutionId { get; }

        /// <summary>
        /// Gets information about the command.
        /// </summary>
        public CommandInfo CommandInfo { get; }

        /// <summary>
        /// Gets information about the connection used to execute the command.
        /// </summary>
        public ConnectionInfo? ConnectionInfo { get; }

        /// <summary>
        /// Gets information about the transaction associated with the command execution.
        /// </summary>
        public TransactionInfo? TransactionInfo { get; }

        /// <summary>
        /// Gets the name of the method used to execute the command.
        /// </summary>
        public string ExecutionMethodName { get; }

        /// <summary>
        /// Gets the calling method.
        /// </summary>
        /// <remarks>
        /// This property may return <see langword="null" /> if the calling method
        /// cannot be determined, including when called from an asynchronous method.
        /// </remarks>
        public MethodBase? CallerMethod { get; }

        /// <summary>
        /// Gets the command text.
        /// </summary>
        public string CommandText { get; }

        /// <summary>
        /// Gets the type of the command.
        /// </summary>
        public CommandType CommandType { get; }

        /// <summary>
        /// Gets whether the command is executed as part of a batch.
        /// </summary>
#if !NET
        [EditorBrowsable(EditorBrowsableState.Never)]
#endif
        public bool IsInBatch => BatchExecutionId.HasValue;

        /// <summary>
        /// Gets the duration of the command execution.
        /// </summary>
        /// <remarks>
        /// For a command in a batch, this is the shared batch execution duration,
        /// not the duration of the individual command.
        /// </remarks>
        public TimeSpan Duration => _sw.Elapsed;

        /// <summary>
        /// Gets the number of records affected by the command execution.
        /// </summary>
        /// <remarks>
        /// This property contains the return value of <see cref="System.Data.Common.DbCommand.ExecuteNonQuery"/>.
        /// It is always 0 when the command is executed using <see cref="System.Data.Common.DbCommand.ExecuteScalar"/>
        /// or <see cref="System.Data.Common.DbCommand.ExecuteReader()"/>.
        /// </remarks>
        public int RecordsAffected { get; internal set; }

        /// <summary>
        /// Gets the exception associated with the command execution.
        /// </summary>
        /// <remarks>
        /// This property is populated only when <see cref="DataAccessTraceHandler.OnCommandException"/>
        /// is invoked. It is <see langword="null" /> in other cases.
        /// </remarks>
        public Exception? Exception { get; internal set; }

        private IDataParameterCollection? _parameterCollection;

        private readonly TracingContext _context;

        private readonly IStopwatch _sw;

        internal CommandExecutionInfo(CommandInfo info, ConnectionInfo? connectionInfo, TransactionInfo? transactionInfo,
            string commandText, CommandType commandType, IDataParameterCollection parameterCollection, string executionMethodName, MethodBase? callerMethod,
            TracingContext context, IStopwatch stopwatch, Guid? batchExecutionId = null)
        {
            ExecutionId = Guid.NewGuid();
            BatchExecutionId = batchExecutionId;
            CommandInfo = info;
            ConnectionInfo = connectionInfo;
            TransactionInfo = transactionInfo;
            ExecutionMethodName = executionMethodName;
            CallerMethod = callerMethod;

            CommandText = commandText;
            CommandType = commandType;
            _parameterCollection = parameterCollection;

            _context = context;
            _sw = stopwatch;
        }

        private string? _expandedCommandText;

        /// <summary>
        /// Gets the command text with parameter placeholders replaced by their values.
        /// </summary>
        /// <remarks>
        /// Expansion follows the configured binding mode without parsing SQL, so literals and comments may be affected.
        /// Oracle positional expansion treats each occurrence separately and may differ from PL/SQL or provider behavior.
        /// Values of parameters whose names match a sensitive keyword are replaced with <c>'***'</c>.
        /// Other values may still contain sensitive or personal information; handle the result with care.
        /// </remarks>
        public string GetParameterExpandedCommandText()
            => _expandedCommandText ??= CommandType == CommandType.StoredProcedure ? GetStoredProcCommandText() : ExpandCommandText();

        // 展開と検証で同じパラメーターの一覧を使うために保存する。展開時点の値のため、 GetParameters では実行終了後にだけ使う。
        private List<ParameterInfo>? _expansionParameters;

        [SuppressMessage("Style", "IDE0028"), SuppressMessage("Style", "IDE0306")]
        private List<ParameterInfo> ExpansionParameters => _expansionParameters ??= new(EnumerateParameters());

        /// <summary>
        /// Gets the parameters of the command.
        /// </summary>
        /// <returns>
        /// The command's parameters with their values at the time of the call.
        /// </returns>
        /// <remarks>
        /// In <see cref="DataAccessTraceHandler.OnCommandExecuted"/>, output parameters have their values after execution.
        /// After the execution completes, the values at the time the command text was expanded are returned, or an empty collection if it was not expanded.
        /// Sensitive values are masked only when <see cref="DataAccessTracingOptions.IsParameterInfoValueMaskingEnabled"/> is enabled.
        /// Otherwise values may contain sensitive or personal information; handle them with care.
        /// </remarks>
        public IEnumerable<ParameterInfo> GetParameters()
            // 実行中は呼んだ時点の値で確定させる。遅延評価にすると、列挙するまでに値が変わったり、実行終了後に空になったりする。
            // 実行終了後はパラメーターを参照できないため、展開時に保存した一覧を返す (検証の例外を catch した後などに取得できるように)。
            => _parameterCollection is null && _expansionParameters is not null
                ? _expansionParameters.ToArray()
                : EnumerateParameters().ToArray();

        private IEnumerable<ParameterInfo> EnumerateParameters()
        {
            if (_parameterCollection is null)
                yield break;
            var masking = _context.SensitiveParameterMasking;
            foreach (DbParameter parameter in _parameterCollection)
            {
                if (masking.IsParameterInfoValueMaskingEnabled && masking.IsSensitive(parameter.ParameterName))
                    yield return new ParameterInfo(parameter.ParameterName, SensitiveParameterMasking.MaskedValue, parameter.DbType, parameter.Direction, true);
                else
                    yield return new ParameterInfo(parameter.ParameterName, parameter.Value, parameter.DbType, parameter.Direction);
            }
        }

        internal void Begin()
        {
            if (_context.IsParameterValidationEnabled)
                ValidateParameters();

            _sw.Start();
        }

        [SuppressMessage("Style", "IDE0305")]
        internal void ValidateParameters()
        {
            // コマンドテキストにないパラメーターは展開時に検出するため、先に展開する。
            // また throw されると _parameterCollection は null になるため、その後も展開後のコマンドテキストを取得できるようにしておく。
            if (_expandedCommandText is null)
                GetParameterExpandedCommandText();

            bool isNamed = _context.ParameterBindingMode is ParameterBindingMode.Named or ParameterBindingMode.NamedCaseSensitive;
            if (CommandType == CommandType.StoredProcedure || isNamed)
            {
                var duplicatedParams = ExpansionParameters
                    .GroupBy(p => p.ParameterName, _context.ParameterNameComparer)
                    .Where(g => g.Count() > 1)
                    .SelectMany(g => g)
                    .ToArray();
                if (duplicatedParams.Length > 0)
                {
                    var details = new InvalidParameterDetails(this, duplicatedParams, InvalidParameterReason.DuplicateParameterName);
                    _context.TraceHandler.OnInvalidParameterDetected(details);
                    return;
                }
            }
            if (_missingParametersInCommandText is not null)
            {
                var details = new InvalidParameterDetails(this, _missingParametersInCommandText.ToArray(), InvalidParameterReason.MissingInCommandText);
                _context.TraceHandler.OnInvalidParameterDetected(details);
            }
        }

        internal void End() => _sw.Stop();

        internal void Fail(Exception exception)
        {
            Exception = exception;
            _sw.Stop();
        }

        private List<ParameterInfo>? _missingParametersInCommandText;

        [SuppressMessage("Style", "IDE0028"), SuppressMessage("Style", "IDE0306")]
        private string ExpandCommandText()
        {
            var parameters = ExpansionParameters;
            if (parameters.Count == 0)
                return CommandText;

            if (_context.ParameterBindingMode == ParameterBindingMode.Positional)
                return ExpandPositionalCommandText(parameters);
            if (_context.ParameterBindingMode == ParameterBindingMode.OraclePositional)
                return ExpandOraclePositionalCommandText(parameters);

            var sortedParameters = parameters.OrderByDescending(p => p.ParameterName?.Length ?? 0).ToArray();

            var found = new bool[sortedParameters.Length];
            var values = new string?[sortedParameters.Length];
            var sb = new StringBuilder(CommandText.Length);
            for (int position = 0; position < CommandText.Length;)
            {
                int match = -1;
                for (int i = 0; i < sortedParameters.Length; i++)
                {
                    string name = sortedParameters[i].ParameterName;
                    if (!string.IsNullOrEmpty(name) && IsParameterNameAt(position, name))
                    {
                        match = i;
                        break;
                    }
                }

                if (match < 0)
                {
                    sb.Append(CommandText[position++]);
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
                    sb.Append(CommandText, position, parameter.ParameterName.Length);
                }
                found[match] = true;
                position += parameter.ParameterName.Length;
            }

            if (_context.IsParameterValidationEnabled)
            {
                for (int i = 0; i < sortedParameters.Length; i++)
                {
                    if (!found[i])
                        (_missingParametersInCommandText ??= new()).Add(sortedParameters[i]);
                }
            }

            var sql = sb.ToString();
            return sql;
        }

        // InvalidParameterException のメッセージで、重複の検出と同じ比較方法を使うため。
        internal StringComparer ParameterNameComparer => _context.ParameterNameComparer;

        // 直後に識別子の文字が続く場合は、より長い別の名前 (@id に対する @idx など) の一部のため、一致とみなさない。
        private bool IsParameterNameAt(int position, string name)
        {
            int end = position + name.Length;
            return end <= CommandText.Length
                && string.Compare(CommandText, position, name, 0, name.Length, _context.ParameterNameComparison) == 0
                && (end == CommandText.Length || !IsIdentifierCharacter(CommandText[end]));
        }

        // 名前の続きになり得る文字。英字・数字・結合文字と _ $ # (Oracle の識別子の規則) を対象とする。
        private static bool IsIdentifierCharacter(char character)
            => character is '_' or '$' or '#' || char.GetUnicodeCategory(character) is
                UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter or
                UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.NonSpacingMark or
                UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.DecimalDigitNumber;

        private string ExpandPositionalCommandText(List<ParameterInfo> parameters)
        {
            var sb = new StringBuilder(CommandText.Length);
            int parameterIndex = 0;
            foreach (char character in CommandText)
            {
                if (character != '?' || parameterIndex >= parameters.Count)
                {
                    sb.Append(character);
                    continue;
                }

                var parameter = parameters[parameterIndex++];
                if (parameter.Direction is ParameterDirection.Input or ParameterDirection.InputOutput)
                    sb.Append(FormatParameterValue(parameter));
                else
                    sb.Append(character);
            }

            SetMissingPositionalParameters(parameters, parameterIndex);

            var sql = sb.ToString();
            return sql;
        }

        private string ExpandOraclePositionalCommandText(List<ParameterInfo> parameters)
        {
            var sb = new StringBuilder(CommandText.Length);
            int parameterIndex = 0;
            int position = 0;
            int copiedPosition = 0;
            while (parameterIndex < parameters.Count)
            {
                int start = CommandText.IndexOf(':', position);
                if (start < 0)
                    break;

                int end = start + 1;
                while (end < CommandText.Length && IsIdentifierCharacter(CommandText[end]))
                    end++;
                position = end;
                if (end == start + 1)
                    continue;

                sb.Append(CommandText, copiedPosition, start - copiedPosition);
                var parameter = parameters[parameterIndex++];
                if (parameter.Direction is ParameterDirection.Input or ParameterDirection.InputOutput)
                    sb.Append(FormatParameterValue(parameter));
                else
                    sb.Append(CommandText, start, end - start);
                copiedPosition = end;
            }
            sb.Append(CommandText, copiedPosition, CommandText.Length - copiedPosition);

            SetMissingPositionalParameters(parameters, parameterIndex);

            var sql = sb.ToString();
            return sql;
        }

        // 位置指定では、プレースホルダーに対応しなかった残りのパラメーターを、コマンドテキストにないものとして記録する。
        private void SetMissingPositionalParameters(List<ParameterInfo> parameters, int usedCount)
        {
            if (_context.IsParameterValidationEnabled && usedCount < parameters.Count)
                _missingParametersInCommandText = parameters.GetRange(usedCount, parameters.Count - usedCount);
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

        private string GetStoredProcCommandText()
        {
            var parameters = ExpansionParameters;
            if (parameters.Count == 0)
                return CommandText;

            var sb = new StringBuilder(CommandText);
            foreach (var p in parameters)
            {
                string direction = p.Direction == ParameterDirection.Input ? "" : " " + p.Direction;
                sb.AppendLine();
                sb.Append(null, $"{p.ParameterName} ({p.DbType}{direction}): {FormatParameterValue(p, quote: false)}");
            }

            var text = sb.ToString();
            return text;
        }

        internal void Dispose()
        {
            _parameterCollection = null;
            Exception = null;
            _sw.Stop();
        }

        internal struct Disposer(CommandExecutionInfo info) : IDisposable
        {
            public readonly void Dispose() => info.Dispose();
        }

        internal Disposer GetDisposer() => new(this);
    }
}
