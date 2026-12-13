using System.Reflection;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Internal
{
    // ValidationSuppressedCommandTextHashes、ValidationSuppressedCallerMethods、ValidationSuppressedReasons の指定を、判定しやすい形で持つ。
    // ハッシュは小文字、理由は enum の名前の大文字と小文字にそろえ、 "対象" と "対象:理由"、および理由名の集合にする。
    internal sealed class ValidationSuppression(HashSet<string> commandTextHashes, HashSet<string> callerMethods, HashSet<string> reasons)
    {
        private static readonly string[] s_problematicCommandTextReasonNames = Enum.GetNames(typeof(ProblematicCommandTextReason));

        // 理由の名前は、パラメーター検証とコマンドテキスト検証で重ならないため、どちらの理由かを区別せずに指定できる。
        private static readonly string[] s_reasonNames =
            Enum.GetNames(typeof(InvalidParameterReason)).Concat(s_problematicCommandTextReasonNames).ToArray();

        internal static ValidationSuppression Empty { get; } = new([], [], []);

        internal bool AreAllCommandTextReasonsSuppressed { get; } =
            Array.TrueForAll(s_problematicCommandTextReasonNames, reasons.Contains);

        internal bool IsReasonSuppressed(Enum reason)
            => reasons.Count > 0 && reasons.Contains(reason.ToString());

        // 指定がなければハッシュやメソッド名を作らない (検出のたびに SHA-256 を計算しないように)。
        internal bool IsSuppressed(CommandExecutionInfo info, Enum reason)
        {
            return IsReasonSuppressed(reason)
                || (commandTextHashes.Count > 0 && Contains(commandTextHashes, info.CommandTextHash))
                || (callerMethods.Count > 0 && GetCallerMethodNames(info.CallerMethod).Any(name => Contains(callerMethods, name)));

            bool Contains(HashSet<string> entries, string target)
                => entries.Contains(target) || entries.Contains($"{target}:{reason}");

            // トレースの Caller と同じ "型の完全名.メソッド名" の形にする。
            static IEnumerable<string> GetCallerMethodNames(MethodBase? method)
            {
                if (method?.DeclaringType is not { FullName: { } typeName } type)
                    yield break;
                yield return $"{typeName}.{method.Name}";

                // async メソッドとイテレーターは、ステートマシン ("<元のメソッド名>d__番号") の MoveNext になる。
                // 番号は再ビルドで変わることがあるため、元のメソッド名でも一致させる。
                var end = type.Name.IndexOf(">d__", StringComparison.Ordinal);
                if (method.Name == "MoveNext" && end > 1 && type.Name[0] == '<' && type.DeclaringType is { FullName: { } parentTypeName })
                    yield return $"{parentTypeName}.{type.Name.Substring(1, end - 1)}";
            }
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

        internal static HashSet<string> CreateReasons(IEnumerable<string> values, string paramName)
        {
            var entries = new HashSet<string>();
            foreach (var value in values)
            {
                if (value is null)
                    throw new ArgumentException("Validation suppressed reasons must not contain null.", paramName);
                entries.Add(NormalizeReason(value.Trim())
                    ?? throw new ArgumentException($"'{value}' {InvalidReasonMessage}.", paramName));
            }
            return entries;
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

        internal static string? NormalizeReason(string text)
            => Array.Find(s_reasonNames, name => string.Equals(name, text, StringComparison.OrdinalIgnoreCase));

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
