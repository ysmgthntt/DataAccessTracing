using System.Collections;

namespace DataAccessTracing.Formatting
{
    internal sealed class SensitiveParameterMasking(string[] keywords, bool isParameterInfoValueMaskingEnabled)
    {
        internal const string MaskedValue = "'***'";

        internal static string[] DefaultKeywords { get; } =
        [
            "password",
            "passwd",
            "pwd",
            "passphrase",
            "secret",
            "token",
            "apikey",
            "api_key",
            "accesskey",
            "access_key",
            "privatekey",
            "private_key",
            "credential",
            "creditcard",
            "cardnumber",
            "cvv",
        ];

        internal string[] Keywords => keywords;

        internal bool IsParameterInfoValueMaskingEnabled => isParameterInfoValueMaskingEnabled;

        // 判定結果をキャッシュする名前の数の上限。達したら新しい名前は追加しない (キャッシュにない名前は毎回判定する)。
        internal const int Capacity = 10_000;

        // 名前ごとの判定結果。展開では実行のたびに同じ名前を判定し、キーワードの検索は .NET Framework では遅いため、キャッシュする。
        // 持つのは名前だけで、値は持たない。 Hashtable は書き込みが同時に 1 つだけなら、ロックせずに読み取れるため、書き込みだけをロックする
        // (ConcurrentDictionary は net35 にない)。
        private readonly Hashtable _results = new();

        internal bool IsSensitive(string? parameterName)
        {
            // キーワードが空 (マスキングが無効) なら結果は常に false のため、キャッシュしない。
            if (keywords.Length == 0 || parameterName is null || parameterName.Length == 0)
                return false;
            if (_results[parameterName] is bool cached)
                return cached;

            bool result = ContainsKeyword(parameterName);
            lock (_results)
            {
                if (_results.Count < Capacity)
                    _results[parameterName] = result;
            }
            return result;

            bool ContainsKeyword(string name)
            {
                foreach (var keyword in keywords)
                {
#if NET || NETSTANDARD2_1
                    if (name.Contains(keyword, StringComparison.OrdinalIgnoreCase))
#else
                    if (name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
#endif
                        return true;
                }
                return false;
            }
        }

        internal static string[] CopyKeywords(IEnumerable<string> keywords, string paramName)
        {
            var array = keywords.ToArray();
            if (Array.Exists(array, keyword => string.IsNullOrEmpty(keyword)))
                throw new ArgumentException("Sensitive parameter name keywords must not contain null or empty strings.", paramName);
            return array;
        }
    }
}
