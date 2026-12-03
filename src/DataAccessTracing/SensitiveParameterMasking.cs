namespace DataAccessTracing
{
    internal sealed class SensitiveParameterMasking(string[]? keywords, bool isParameterInfoValueMaskingEnabled)
    {
        internal const string MaskedValue = "'***'";

        internal static readonly string[] DefaultKeywords =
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

        internal string[]? Keywords => keywords;

        internal bool IsParameterInfoValueMaskingEnabled => isParameterInfoValueMaskingEnabled;

        internal bool IsSensitive(string? parameterName)
        {
            if (keywords is null || string.IsNullOrEmpty(parameterName))
                return false;
            foreach (var keyword in keywords)
            {
#if NET || NETSTANDARD2_1
                if (parameterName!.Contains(keyword, StringComparison.OrdinalIgnoreCase))
#else
                if (parameterName!.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
#endif
                    return true;
            }
            return false;
        }

        internal static string[]? CopyKeywords(IEnumerable<string>? keywords, string paramName)
        {
            if (keywords is null)
                return null;
            var array = keywords.ToArray();
            if (Array.Exists(array, keyword => string.IsNullOrEmpty(keyword)))
                throw new ArgumentException("Sensitive parameter name keywords must not contain null or empty strings.", paramName);
            return array;
        }
    }
}
