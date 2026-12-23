using System.ComponentModel;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using DataAccessTracing.Formatting;
using DataAccessTracing.Internal;
using DataAccessTracing.Monitoring;

namespace DataAccessTracing.Diagnostics
{
    /// <summary>
    /// Provides information about a database command execution.
    /// </summary>
    /// <remarks>
    /// Read what you need during the notifications. After the execution completes, <see cref="Exception"/> is cleared and the parameters are released,
    /// so <see cref="GetParameters"/> and the expanded command text include parameter values only if they were captured during the execution,
    /// such as by expanding the command text.
    /// </remarks>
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
        /// <remarks>
        /// This property is <see langword="null"/> if the connection is not traced, such as for a command created directly from a data source.
        /// </remarks>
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
        /// cannot be determined, including when called from an asynchronous method,
        /// or if <see cref="DataAccessTracingOptions.IsCallerMethodCaptureEnabled"/> is <see langword="false"/>.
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
        /// Gets a hash that identifies the command text.
        /// </summary>
        /// <remarks>
        /// The hash is the first 16 hexadecimal digits of the SHA-256 hash of the UTF-8 encoded command text, with line breaks normalized to LF.
        /// Specify it in <see cref="DataAccessTracingOptions.ValidationSuppressedCommandTextHashes"/> to suppress validation notifications for the command text.
        /// </remarks>
        public string CommandTextHash
        {
            get
            {
                return field ??= ComputeHash(CommandText);

                // 改行コードは、ソースファイルの改行コード (git の autocrlf など) によって変わらないようにそろえる。
                static string ComputeHash(string text)
                {
                    if (text.IndexOf('\r') >= 0)
                        text = text.Replace("\r\n", "\n").Replace('\r', '\n');
                    // キーは実行環境のバイト順の long のため、ハッシュの先頭のバイトから順に 16 進数で並ぶよう、ビッグエンディアンにそろえる。
                    return IPAddress.HostToNetworkOrder(HashKey.Compute(text)).ToString("x16", CultureInfo.InvariantCulture);
                }
            }
        }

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
        /// is invoked and is cleared after the execution finishes. It is <see langword="null" /> in other cases.
        /// To use the exception after the notification, such as from another thread, copy it in the handler.
        /// </remarks>
        public Exception? Exception { get; internal set; }

        private DbParameterCollection? _parameterCollection;

        private readonly TracingContext _context;

        private readonly IStopwatch _sw;

        // N+1 問題の検出で数える実行 (ExecuteReader、 ExecuteScalar、 DataAdapter の Fill など) か。
        private readonly bool _isQuery;

        internal CommandExecutionInfo(CommandInfo info, ConnectionInfo? connectionInfo, TransactionInfo? transactionInfo,
            string commandText, CommandType commandType, DbParameterCollection parameterCollection, string executionMethodName, MethodBase? callerMethod,
            TracingContext context, IStopwatch stopwatch, Guid? batchExecutionId = null, bool isQuery = false)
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
            _isQuery = isQuery;
        }

        private static readonly ParameterInfo[] s_emptyParameters = [];

        // 展開と検証で同じパラメーターの一覧を使うために保存する。展開時点の値のため、 GetParameters では実行終了後にだけ使う。
        // 値の書式化で例外が発生しても一覧が残るよう、展開結果とは別に、展開の前に保存する。
        private ParameterInfo[]? _expansionParameters;

        private ParameterInfo[] ExpansionParameters => _expansionParameters ??= CreateParameters();

        private CommandTextExpansion Expansion => field ??= new(CommandText, CommandType, ExpansionParameters, _context);

        /// <summary>
        /// Gets the command text with parameter placeholders replaced by their values.
        /// </summary>
        /// <remarks>
        /// Expansion is intended for diagnostics and follows the configured binding mode without parsing SQL, so literals and comments may be affected.
        /// Provider-specific conventions are not fully handled, so the result may not be directly executable.
        /// Parameter names registered without a prefix, as Dapper does, match only placeholders that start with <c>@</c> or <c>:</c>.
        /// Oracle positional expansion may differ from PL/SQL or provider behavior.
        /// Values of parameters whose names match a sensitive keyword are replaced with <c>'***'</c>.
        /// Other values may still contain sensitive or personal information; handle the result with care.
        /// </remarks>
        public string GetParameterExpandedCommandText() => Expansion.Text;

        /// <summary>
        /// Gets the parameter-expanded command text with line breaks inserted for readability.
        /// </summary>
        /// <remarks>
        /// Line breaks are inserted before major clauses, AND/OR conditions and list commas, based on tokens rather than full SQL parsing.
        /// Command text that already contains line breaks and stored procedure calls are returned as by <see cref="GetParameterExpandedCommandText"/>.
        /// The same cautions about parameter values as <see cref="GetParameterExpandedCommandText"/> apply.
        /// </remarks>
        public string GetFormattedExpandedCommandText() => Expansion.FormattedText;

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
                ? (_expansionParameters.Length == 0 ? s_emptyParameters : (ParameterInfo[])_expansionParameters.Clone())
                : CreateParameters();

        private ParameterInfo[] CreateParameters()
        {
            if (_parameterCollection is not { Count: > 0 } collection)
                return s_emptyParameters;
            var parameters = new ParameterInfo[collection.Count];
            var masking = _context.SensitiveParameterMasking;
            bool maskValues = masking.IsParameterInfoValueMaskingEnabled;
            // foreach は列挙のたびに列挙子を割り当てるため、添字で回す。
            for (int i = 0; i < parameters.Length; i++)
            {
                DbParameter parameter = collection[i];
                string name = parameter.ParameterName;
                parameters[i] = maskValues && masking.IsSensitive(name)
                    ? new ParameterInfo(name, SensitiveParameterMasking.MaskedValue, parameter.DbType, parameter.Direction, true)
                    : new ParameterInfo(name, parameter.Value, parameter.DbType, parameter.Direction);
            }
            return parameters;
        }

#if COMMAND_TEXT_VALIDATION || REPEATED_QUERY_DETECTION || UNPARAMETERIZED_QUERY_DETECTION
        // コマンドテキストの検証、 N+1 問題の検出、リテラル違いの検出で共有し、 1 回の実行で 1 度だけ取得する。
        private CommandTextAnalysis Analysis => field ??= CommandTextAnalysis.Get(CommandText);
#endif

#if REPEATED_QUERY_DETECTION || UNPARAMETERIZED_QUERY_DETECTION
        private CommandShape Shape => Analysis.Shape;
#endif

        // バッチでは Validate だけを呼ぶため、 N+1 問題の検出では数えない。
        internal void Begin()
        {
            Validate();
#if REPEATED_QUERY_DETECTION
            int threshold = _context.RepeatedQueryThreshold;
            // 0 の場合は N+1 問題の検出を行わない。
            if (_isQuery && threshold > 0)
                CountRepeatedExecution(threshold);
#endif
            // ハンドラーの処理時間を実行時間に含めないよう、通知の後に計測を開始する。
            _sw.Start();
        }

        // バッチでは、バッチの実行前にコマンドごとに呼び出す。
        internal void Validate()
        {
            if (_context.IsParameterValidationEnabled)
                ValidateParameters();
#if COMMAND_TEXT_VALIDATION
            if (_context.IsCommandTextValidationEnabled)
                ValidateCommandText();
#endif
#if UNPARAMETERIZED_QUERY_DETECTION
            // 検証とは独立した検出のため、検証で通知したかどうかにかかわらず検査する。
            // ストアドプロシージャ名などは SQL ではないため Text の場合だけとし、リテラルのない形は覚えない。
            if (_context.LiteralVariationTracker is { } tracker && CommandType == CommandType.Text
                && Shape.Literals.Length > 0 && tracker.TryReport(Shape))
            {
                _context.TraceHandler.OnUnparameterizedQueryDetected(new UnparameterizedQueryDetails(this, Shape.Text));
            }
#endif
        }

#if COMMAND_TEXT_VALIDATION
        // ストアドプロシージャ名などは SQL ではないため、 Text の場合だけ検証する。
        private void ValidateCommandText()
        {
            if (CommandType != CommandType.Text
                || _context.ValidationSuppression.AreAllCommandTextIssuesSuppressed
                || _context.ValidationSuppression.AreAllReasonsSuppressedByCallerMethod(CallerMethod))
                return;
            // 抑止された理由は飛ばし、同じコマンドテキストの別の理由を調べる。通知は最初の 1 つだけとする。
            foreach (var reason in Analysis.GetIssues(_context.ParameterBindingMode))
            {
                if (!IsSuppressed(reason))
                {
                    _context.TraceHandler.OnCommandTextIssueDetected(new CommandTextIssueDetails(this, reason));
                    return;
                }
            }
        }
#endif

        // ValidationSuppressedCommandTextHashes、ValidationSuppressedCallerMethods、および検証種別ごとの抑止理由で指定されたものは、検出しても通知しない。
        private bool IsSuppressed(Enum reason) => _context.ValidationSuppression.IsSuppressed(this, reason);

        [SuppressMessage("Style", "IDE0305")]
        private void ValidateParameters()
        {
            var suppression = _context.ValidationSuppression;
            bool checkDuplicate = !suppression.IsReasonSuppressed(InvalidParameterReason.DuplicateParameterName);
            bool checkMissing = !suppression.IsReasonSuppressed(InvalidParameterReason.MissingInCommandText);
            if (!checkDuplicate && !checkMissing)
                return;

            // ハンドラーが throw すると _parameterCollection は null になるが、通知するどの経路でも先に ExpansionParameters を参照してパラメーターの一覧を保存する。
            // Expansion はその一覧と CommandText から遅延して作るため、先に展開しておかなくても、その後に展開後のコマンドテキストとパラメーターを取得できる。
            bool isNamed = _context.ParameterBindingMode is ParameterBindingMode.Named or ParameterBindingMode.NamedCaseSensitive;
            if (checkDuplicate && (CommandType == CommandType.StoredProcedure || isNamed))
            {
                ParameterInfo[] parameters = ExpansionParameters;
                // 通知しない場合は、検出しなかった場合と同じく、続けてコマンドテキストにないパラメーターを検証する。
                if (HasDuplicateParameterName(parameters, _context.ParameterNameComparer)
                    && !IsSuppressed(InvalidParameterReason.DuplicateParameterName))
                {
                    var duplicatedParams = parameters
                        .GroupBy(p => p.ParameterName, _context.ParameterNameComparer)
                        .Where(g => g.Count() > 1)
                        .SelectMany(g => g)
                        .ToArray();
                    var details = new InvalidParameterDetails(this, duplicatedParams, InvalidParameterReason.DuplicateParameterName);
                    _context.TraceHandler.OnInvalidParameterDetected(details);
                    return;
                }
            }
            // コマンドテキストにないパラメーターは展開時に検出する。
            if (checkMissing && Expansion.MissingParameters is not null && !IsSuppressed(InvalidParameterReason.MissingInCommandText))
            {
                var details = new InvalidParameterDetails(this, Expansion.MissingParameters.ToArray(), InvalidParameterReason.MissingInCommandText);
                _context.TraceHandler.OnInvalidParameterDetected(details);
            }

            static bool HasDuplicateParameterName(ParameterInfo[] parameters, StringComparer comparer)
            {
                // 少数なら、 HashSet を割り当てるより総当たりで比較するほうが速い (計測では 4 ～ 12 個で逆転する)。
                const int LinearThreshold = 8;

                if (parameters.Length <= 1)
                    return false;

                if (parameters.Length <= LinearThreshold)
                {
                    for (int i = 0; i < parameters.Length - 1; i++)
                    {
                        string name = parameters[i].ParameterName;
                        for (int j = i + 1; j < parameters.Length; j++)
                        {
                            if (comparer.Equals(name, parameters[j].ParameterName))
                                return true;
                        }
                    }
                    return false;
                }

                var seen = new HashSet<string>(comparer);
                foreach (ParameterInfo parameter in parameters)
                {
                    if (!seen.Add(parameter.ParameterName))
                        return true;
                }
                return false;
            }
        }

#if REPEATED_QUERY_DETECTION
        private void CountRepeatedExecution(int threshold)
        {
            // スコープがあればスコープ、なければ開いている接続ごとに数える。
            // 破棄済みのスコープ (破棄後も続く Fire-and-forget など) では、接続ごとにも戻さず数えない。
            var scope = DataAccessTraceScope.Current;
            var counter = scope is null ? ConnectionInfo?.RepeatedQueryCounter
                : scope.IsDisposed ? null
                : scope.RepeatedQueryCounter;
            if (counter is null)
                return;

            // ストアドプロシージャ名などは SQL ではないため、 Text の場合だけリテラルを置き換えた形で数える。
            string key = CommandType == CommandType.Text ? Shape.Text : CommandText;
            if (counter.Increment(key, threshold, this, GetValueKey, out int count, out int distinctValueSetCount))
                _context.TraceHandler.OnRepeatedQueryDetected(new RepeatedQueryDetails(this, key, count, distinctValueSetCount, scope));

            // 値の組み合わせを区別するキー。リテラルの数に続けて、リテラルと入力パラメーターの値を「長さ:値」の形で並べる。
            // 値にどんな文字が含まれても組み合わせが混ざらないよう、区切り文字ではなく長さで区切る。
            // IN リストはリテラルとパラメーターのどちらも同じ形に畳むため、先頭のリテラルの数で両者の境目を区別する。
            // マスキングは表示のためのもので、キーは公開しないため元の値で数える。
            // バイナリは展開と同じく先頭 32 バイトと長さで書式化するため、それより後ろだけが違う値は同じとして数える。
            // 通知まで持ち続けるため、長い値でもメモリが増えず、マスキング前の値が平文で残らないよう、 SHA-256 の先頭 8 バイトにする。
            // 衝突すると少なく数えるが、値の組み合わせの数は元から近似値のため許容する。
            static long GetValueKey(CommandExecutionInfo info)
            {
                try
                {
                    // ストアドプロシージャ名などにはリテラルがないため、形を作らない。
                    string[] literals = info.CommandType == CommandType.Text ? info.Shape.Literals : [];
                    var sb = new StringBuilder();
                    sb.Append(literals.Length).Append(':');
                    foreach (var literal in literals)
                        AppendPart(literal);
                    if (info._parameterCollection is { } parameters)
                    {
                        for (int i = 0; i < parameters.Count; i++)
                        {
                            DbParameter parameter = parameters[i];
                            if (parameter.Direction is ParameterDirection.Input or ParameterDirection.InputOutput)
                                AppendPart(CommandTextExpansion.FormatRawParameterValue(parameter.Value, parameter.DbType, quote: true));
                        }
                    }
                    return HashKey.Compute(sb);

                    void AppendPart(string part) => sb.Append(part.Length).Append(':').Append(part);
                }
                catch
                {
                    // 診断のためにクエリを失敗させないよう、 DataAccessTraceHandler の通知と同じく例外を無視する。
                    // 値を取得できなかった実行は、まとめて 1 つの組み合わせ (0) に数える。
                    return 0;
                }
            }
        }
#endif

        internal void End() => _sw.Stop();

        internal void Fail(Exception exception)
        {
            Exception = exception;
            _sw.Stop();
        }

        // InvalidParameterException のメッセージで、重複の検出と同じ比較方法を使うため。
        internal StringComparer ParameterNameComparer => _context.ParameterNameComparer;

        // 実行の通知先。検証や検出の通知と同じく、この実行情報を作った設定のハンドラーとする。
        // DataAdapter から実行するコマンドのように、実行する側とコマンドでハンドラーが異なる場合も、 1 回の実行の通知が 1 つのハンドラーにそろう。
        internal DataAccessTraceHandler TraceHandler => _context.TraceHandler;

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
