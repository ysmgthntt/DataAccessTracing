using System.Reflection;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Internal
{
    // ValidationSuppressedCommandTextHashes、ValidationSuppressedCallerMethods、および検証種別ごとの抑止理由の指定を、判定しやすい形で持つ。
    // ハッシュは小文字、理由名は enum の名前の大文字と小文字にそろえ、 "対象" と "対象:理由" の文字列集合、および理由ごとの enum 集合にする。
    internal sealed class ValidationSuppression(
        HashSet<string> commandTextHashes,
        HashSet<string> callerMethods,
        HashSet<InvalidParameterReason> invalidParameterReasons,
        HashSet<CommandTextIssue> commandTextIssues)
    {
#pragma warning disable CA2263
        private static readonly InvalidParameterReason[] s_invalidParameterReasons =
            (InvalidParameterReason[])Enum.GetValues(typeof(InvalidParameterReason));
        private static readonly CommandTextIssue[] s_commandTextIssues =
            (CommandTextIssue[])Enum.GetValues(typeof(CommandTextIssue));
#pragma warning restore CA2263

        internal static ValidationSuppression Empty { get; } = new([], [], [], []);

        // 理由を指定しない (すべての理由が対象の) 呼び出し元メソッドの指定があるか。
        private readonly bool _hasUnqualifiedCallerMethod = callerMethods.Any(entry => entry.IndexOf(':') < 0);

        internal bool AreAllCommandTextIssuesSuppressed { get; } =
            Array.TrueForAll(s_commandTextIssues, commandTextIssues.Contains);

        // 呼び出し元メソッドの指定で、すべての理由が抑止されているか。検証の実行自体を省くために使う。
        // ハッシュの指定は、問題のないコマンドでも実行のたびに SHA-256 を計算することになるため、ここでは判定せず、検出後に IsSuppressed で判定する。
        internal bool AreAllReasonsSuppressedByCallerMethod(MethodBase? callerMethod)
            => _hasUnqualifiedCallerMethod && MatchesCallerMethod(callerMethod, reason: null);

        internal bool IsReasonSuppressed(InvalidParameterReason reason)
            => invalidParameterReasons.Count > 0 && invalidParameterReasons.Contains(reason);

        internal bool IsReasonSuppressed(CommandTextIssue reason)
            => commandTextIssues.Count > 0 && commandTextIssues.Contains(reason);

        // 指定がなければハッシュやメソッド名を作らない (検出のたびに SHA-256 を計算しないように)。
        internal bool IsSuppressed(CommandExecutionInfo info, Enum reason)
        {
            bool isReasonSuppressed = reason switch
            {
                InvalidParameterReason parameterReason => IsReasonSuppressed(parameterReason),
                CommandTextIssue commandTextReason => IsReasonSuppressed(commandTextReason),
                _ => false,
            };
            return isReasonSuppressed
                || (commandTextHashes.Count > 0 && Contains(commandTextHashes, info.CommandTextHash, reason))
                || (callerMethods.Count > 0 && MatchesCallerMethod(info.CallerMethod, reason));
        }

        // "対象" か "対象:理由" の指定があるか。 reason が null の場合は、理由を指定しない "対象" だけを調べる。
        private static bool Contains(HashSet<string> entries, string target, Enum? reason)
            => entries.Contains(target) || (reason is not null && entries.Contains($"{target}:{reason}"));

        private bool MatchesCallerMethod(MethodBase? method, Enum? reason)
        {
            if (method?.DeclaringType is not { FullName: not null } type)
                return false;
            // 抑止の対象でないメソッドでも実行のたびに照合するため、キャッシュされた完全修飾名を使う。
            if (Contains(callerMethods, DataAccessTraceHandler.GetFullMethodName(method), reason))
                return true;

            // async メソッドとイテレーターは、ステートマシン ("<元のメソッド名>d__番号") の MoveNext になる。
            // 番号は再ビルドで変わることがあるため、元のメソッド名でも一致させる。
            int end = type.Name.IndexOf(">d__", StringComparison.Ordinal);
            return method.Name == "MoveNext" && end > 1 && type.Name[0] == '<' && type.DeclaringType is { FullName: { } parentTypeName }
                && Contains(callerMethods, $"{parentTypeName}.{type.Name.Substring(1, end - 1)}", reason);
        }

        internal const string InvalidCommandTextHashMessage = "is not a valid validation suppressed CommandText hash. Specify a 16-digit hexadecimal hash";
        internal const string InvalidCallerMethodMessage = "is not a valid validation suppressed caller method. Specify a method name qualified with its type name";
        internal const string InvalidReasonMessage = "is not a valid validation suppression reason";

        // 書き間違えた指定は効かず気づきにくいため、設定の時点で例外にする。
        internal static HashSet<string> CreateCommandTextHashes(IEnumerable<string> values, string paramName)
            => CreateEntries(values, paramName, NormalizeCommandTextHash,
                "Validation suppressed CommandText hashes must not contain null.",
                InvalidCommandTextHashMessage);

        // メソッド名は大文字と小文字を区別するため、そのまま持つ。型名を含まない指定や空白を含む指定は一致しないため、例外にする。
        internal static HashSet<string> CreateCallerMethods(IEnumerable<string> values, string paramName)
            => CreateEntries(values, paramName, NormalizeCallerMethod,
                "Validation suppressed caller methods must not contain null.",
                InvalidCallerMethodMessage);

        internal static HashSet<InvalidParameterReason> CreateParameterReasons(IEnumerable<InvalidParameterReason> values, string paramName)
            => CreateEnumReasons(values, paramName);

        internal static HashSet<CommandTextIssue> CreateCommandTextIssues(IEnumerable<CommandTextIssue> values, string paramName)
            => CreateEnumReasons(values, paramName);

        internal static bool TryParseInvalidParameterReason(string text, out InvalidParameterReason reason)
            => TryParseReason(s_invalidParameterReasons, text, out reason);

        internal static bool TryParseCommandTextIssue(string text, out CommandTextIssue reason)
            => TryParseReason(s_commandTextIssues, text, out reason);

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2263")]
        private static HashSet<T> CreateEnumReasons<T>(IEnumerable<T> values, string paramName) where T : struct, Enum
        {
            var entries = new HashSet<T>();
            foreach (var value in values)
            {
                if (!Enum.IsDefined(typeof(T), value))
                    throw new ArgumentException($"'{value}' {InvalidReasonMessage}.", paramName);
                entries.Add(value);
            }
            return entries;
        }

        private static bool TryParseReason<T>(T[] definedValues, string text, out T reason) where T : struct, Enum
        {
            foreach (var defined in definedValues)
            {
                if (string.Equals(defined.ToString(), text, StringComparison.OrdinalIgnoreCase))
                {
                    reason = defined;
                    return true;
                }
            }
            reason = default;
            return false;
        }

        internal static string? NormalizeCommandTextHash(string text)
            => text.Length == 16 && text.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F'))
                ? text.ToLowerInvariant()
                : null;

        internal static string? NormalizeCallerMethod(string text)
        {
            var separator = text.LastIndexOf('.');
            return separator > 0 && separator < text.Length - 1 && !text.Any(character => char.IsWhiteSpace(character) || character == ':')
                ? text
                : null;
        }

        // 理由の名前は、パラメーター検証とコマンドテキスト検証で重ならないため、どちらの理由かを区別せずに指定できる。
        internal static string? NormalizeReason(string text)
            => TryParseInvalidParameterReason(text, out var parameterReason) ? parameterReason.ToString()
                : TryParseCommandTextIssue(text, out var commandTextReason) ? commandTextReason.ToString()
                : null;

        private static HashSet<string> CreateEntries(IEnumerable<string> values, string paramName, Func<string, string?> normalizeTarget, string nullMessage, string invalidMessage)
        {
            // 一覧の区切りと同じく、 ':' の前後の空白も無視する。
            string? Normalize(string value)
            {
                var parts = value.Split(':').Select(part => part.Trim()).ToArray();
                if (parts.Length > 2 || normalizeTarget(parts[0]) is not { } target)
                    return null;
                if (parts.Length == 1)
                    return target;
                var reason = NormalizeReason(parts[1]);
                return reason is null ? null : $"{target}:{reason}";
            }

            var entries = new HashSet<string>();
            foreach (var value in values)
            {
                if (value is null)
                    throw new ArgumentException(nullMessage, paramName);
                entries.Add(Normalize(value)
                    ?? throw new ArgumentException($"'{value}' {invalidMessage}, optionally followed by ':' and a reason name.", paramName));
            }
            return entries;
        }
    }
}
