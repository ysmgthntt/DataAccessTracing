using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Internal
{
    // ValidationSuppressedCommandTextHashes の指定 (ハッシュ、またはハッシュ:理由) を、判定しやすい形で持つ。
    // ハッシュは小文字、理由は enum の名前の大文字と小文字にそろえ、 "ハッシュ" と "ハッシュ:理由" の文字列の集合にする。
    internal sealed class ValidationSuppression(HashSet<string> entries)
    {
        internal static ValidationSuppression Empty { get; } = new([]);

        // 理由の名前は、パラメーター検証とコマンドテキスト検証で重ならないため、どちらの理由かを区別せずに指定できる。
        private static readonly string[] s_reasonNames =
            Enum.GetNames(typeof(InvalidParameterReason)).Concat(Enum.GetNames(typeof(ProblematicCommandTextReason))).ToArray();

        // 指定がなければハッシュを計算しない (検出のたびに SHA-256 を計算しないように)。
        internal bool IsSuppressed(CommandExecutionInfo info, Enum reason)
            => entries.Count > 0 && (entries.Contains(info.CommandTextHash) || entries.Contains($"{info.CommandTextHash}:{reason}"));

        // 書き間違えた指定は効かず気づきにくいため、設定の時点で例外にする。
        internal static ValidationSuppression Create(IEnumerable<string> values, string paramName)
        {
            static bool IsHash(string text)
                => text.Length == 16 && text.All(character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F'));

            static string? Normalize(string value)
            {
                var parts = value.Trim().Split(':');
                if (parts.Length > 2 || !IsHash(parts[0]))
                    return null;
                var hash = parts[0].ToLowerInvariant();
                if (parts.Length == 1)
                    return hash;
                var reason = Array.Find(s_reasonNames, name => string.Equals(name, parts[1], StringComparison.OrdinalIgnoreCase));
                return reason is null ? null : $"{hash}:{reason}";
            }

            var entries = new HashSet<string>();
            foreach (var value in values)
            {
                if (value is null)
                    throw new ArgumentException("Validation suppressed CommandText hashes must not contain null.", paramName);
                entries.Add(Normalize(value)
                    ?? throw new ArgumentException($"'{value}' is not a valid validation suppressed CommandText hash. Specify a 16-digit hexadecimal hash, optionally followed by ':' and a reason name.", paramName));
            }
            return new(entries);
        }
    }
}
