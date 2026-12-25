using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Formatting;
using DataAccessTracing.Internal;

namespace DataAccessTracing.Monitoring
{
    // コマンドの実行直前に、設定で有効な検証と検出を行い、見つかった問題をハンドラーに通知する。
    // ValidationSuppression で抑止された検証の問題は、見つけても通知しない。
    internal static class CommandExecutionInspector
    {
        // isQuery: N+1 問題の検出で数えるクエリか。バッチでは Validate だけを呼ぶため、 N+1 問題の検出では数えない。
        internal static void Inspect(CommandExecutionInfo info, TracingContext context, bool isQuery)
        {
            Validate(info, context);
#if REPEATED_QUERY_DETECTION
            int threshold = context.RepeatedQueryThreshold;
            // 0 の場合は N+1 問題の検出を行わない。
            if (isQuery && threshold > 0)
                CountRepeatedExecution(info, context, threshold);
#endif
        }

        internal static void Validate(CommandExecutionInfo info, TracingContext context)
        {
            if (context.IsParameterValidationEnabled)
                ValidateParameters(info, context);
#if COMMAND_TEXT_VALIDATION
            if (context.IsCommandTextValidationEnabled)
                ValidateCommandText(info, context);
#endif
#if UNPARAMETERIZED_QUERY_DETECTION
            // 検証とは独立した検出のため、検証で通知したかどうかにかかわらず検査する。
            // ストアドプロシージャ名などは SQL ではないため Text の場合だけとし、リテラルのない形は覚えない。
            if (context.LiteralVariationTracker is { } tracker && info.CommandType == CommandType.Text
                && info.Analysis.Shape is { Literals.Length: > 0 } shape && tracker.TryReport(shape))
            {
                context.TraceHandler.OnUnparameterizedQueryDetected(new UnparameterizedQueryDetails(info, shape.Text));
            }
#endif
        }

        [SuppressMessage("Style", "IDE0305")]
        private static void ValidateParameters(CommandExecutionInfo info, TracingContext context)
        {
            var suppression = context.ValidationSuppression;
            bool checkDuplicate = !suppression.IsReasonSuppressed(InvalidParameterReason.DuplicateParameterName);
            bool checkMissing = !suppression.IsReasonSuppressed(InvalidParameterReason.MissingInCommandText);
            if (!checkDuplicate && !checkMissing)
                return;

            // ハンドラーが throw すると ParameterCollection は null になるが、通知するどの経路でも先に ExpansionParameters を参照してパラメーターの一覧を保存する。
            // Expansion はその一覧と CommandText から遅延して作るため、先に展開しておかなくても、その後に展開後のコマンドテキストとパラメーターを取得できる。
            bool isNamed = context.ParameterBindingMode is ParameterBindingMode.Named or ParameterBindingMode.NamedCaseSensitive;
            if (checkDuplicate && (info.CommandType == CommandType.StoredProcedure || isNamed))
            {
                ParameterInfo[] parameters = info.ExpansionParameters;
                // 通知しない場合は、検出しなかった場合と同じく、続けてコマンドテキストにないパラメーターを検証する。
                if (HasDuplicateParameterName(parameters, context.ParameterNameComparer)
                    && !suppression.IsSuppressed(info, InvalidParameterReason.DuplicateParameterName))
                {
                    var duplicatedParams = parameters
                        .GroupBy(p => p.ParameterName, context.ParameterNameComparer)
                        .Where(g => g.Count() > 1)
                        .SelectMany(g => g)
                        .ToArray();
                    var details = new InvalidParameterDetails(info, duplicatedParams, InvalidParameterReason.DuplicateParameterName);
                    context.TraceHandler.OnInvalidParameterDetected(details);
                    return;
                }
            }
            // コマンドテキストにないパラメーターは展開時に検出する。
            if (checkMissing && info.Expansion.MissingParameters is { } missingParameters
                && !suppression.IsSuppressed(info, InvalidParameterReason.MissingInCommandText))
            {
                var details = new InvalidParameterDetails(info, missingParameters.ToArray(), InvalidParameterReason.MissingInCommandText);
                context.TraceHandler.OnInvalidParameterDetected(details);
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

#if COMMAND_TEXT_VALIDATION
        // ストアドプロシージャ名などは SQL ではないため、 Text の場合だけ検証する。
        private static void ValidateCommandText(CommandExecutionInfo info, TracingContext context)
        {
            var suppression = context.ValidationSuppression;
            if (info.CommandType != CommandType.Text
                || suppression.AreAllCommandTextIssuesSuppressed
                || suppression.AreAllReasonsSuppressedByCallerMethod(info.CallerMethod))
                return;
            var result = info.Analysis.GetValidationResult(context.ParameterBindingMode);
            // 抑止された理由は飛ばし、同じコマンドテキストの別の理由を調べる。通知は最初の 1 つだけとする。
            foreach (var reason in result.Issues)
            {
                if (suppression.IsSuppressed(info, reason))
                    continue;
                Notify(reason);
                return;
            }
            // 位置指定では、名前ではなく順番で対応させるため、名前の場所は調べない。
            if (context.ParameterBindingMode is not (ParameterBindingMode.Named or ParameterBindingMode.NamedCaseSensitive)
                || info.ParameterCollection is not { Count: > 0 } parameters)
                return;
            // 抑止された理由のために、コマンドテキストから名前を探さない。
            if (!suppression.IsReasonSuppressed(CommandTextIssue.ParameterInStringLiteral)
                && TryNotifyUnusedName(CommandTextIssue.ParameterInStringLiteral, result.UnusedNames.InStringLiterals))
                return;
            if (!suppression.IsReasonSuppressed(CommandTextIssue.ParameterInComment))
                TryNotifyUnusedName(CommandTextIssue.ParameterInComment, result.UnusedNames.InComments);

            void Notify(CommandTextIssue reason)
                => context.TraceHandler.OnCommandTextIssueDetected(new CommandTextIssueDetails(info, reason));

            bool TryNotifyUnusedName(CommandTextIssue reason, string[] names)
            {
                if (!HasParameterNamedAny(names) || suppression.IsSuppressed(info, reason))
                    return false;
                // ハンドラーが throw した後も、値が使われないパラメーターを調べられるよう、通知の前にパラメーターの一覧を保存する。
                _ = info.ExpansionParameters;
                Notify(reason);
                return true;
            }

            // names のどれかが、登録済みのパラメーターの名前か。
            // 'user@example.com' などのリテラルがあると実行のたびに照合するため、 ExpansionParameters や部分文字列を作らずに比べる。
            bool HasParameterNamedAny(string[] names)
            {
                if (names.Length == 0)
                    return false;

                // foreach は列挙のたびに列挙子を割り当てるため、添字で回す。
                for (int i = 0; i < parameters.Count; i++)
                {
                    string? parameterName = parameters[i].ParameterName;
                    foreach (var name in names)
                    {
                        if (IsNameOf(parameterName, name))
                            return true;
                    }
                }
                return false;
            }

            // 記号を付けずに登録した名前 (Dapper など) は、展開と同じく @ と : の後の名前に対応させる。
            bool IsNameOf(string? parameterName, string name)
                => string.Equals(name, parameterName, context.ParameterNameComparison)
                    || (name[0] is '@' or ':' && parameterName?.Length == name.Length - 1
                        && string.Compare(name, 1, parameterName, 0, name.Length - 1, context.ParameterNameComparison) == 0);
        }
#endif

#if REPEATED_QUERY_DETECTION
        private static void CountRepeatedExecution(CommandExecutionInfo info, TracingContext context, int threshold)
        {
            // スコープがあればスコープ、なければ開いている接続ごとに数える。
            // 破棄済みのスコープ (破棄後も続く Fire-and-forget など) では、接続ごとにも戻さず数えない。
            var scope = DataAccessTraceScope.Current;
            var counter = scope is null ? info.ConnectionInfo?.RepeatedQueryCounter
                : scope.IsDisposed ? null
                : scope.RepeatedQueryCounter;
            if (counter is null)
                return;

            // ストアドプロシージャ名などは SQL ではないため、 Text の場合だけリテラルを置き換えた形で数える。
            string key = info.CommandType == CommandType.Text ? info.Analysis.Shape.Text : info.CommandText;
            if (counter.Increment(key, threshold, info, GetValueKey, out int count, out int distinctValueSetCount))
                context.TraceHandler.OnRepeatedQueryDetected(new RepeatedQueryDetails(info, key, count, distinctValueSetCount, scope));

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
                    string[] literals = info.CommandType == CommandType.Text ? info.Analysis.Shape.Literals : [];
                    var sb = new StringBuilder();
                    sb.Append(literals.Length).Append(':');
                    foreach (var literal in literals)
                        AppendPart(literal);
                    if (info.ParameterCollection is { } parameters)
                    {
                        for (int i = 0; i < parameters.Count; i++)
                        {
                            DbParameter parameter = parameters[i];
                            if (parameter.Direction is ParameterDirection.Input or ParameterDirection.InputOutput)
                                AppendPart(ParameterValueFormatter.Format(parameter.Value, parameter.DbType, quote: true));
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
    }
}
