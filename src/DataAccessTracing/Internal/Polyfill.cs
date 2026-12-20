#pragma warning disable IDE0130
#if NET35
namespace System.Runtime.CompilerServices
{
    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    internal sealed class CallerMemberNameAttribute : Attribute
    {
        public CallerMemberNameAttribute()
        {
        }
    }
}
#endif
#if !NET
namespace System.Runtime.CompilerServices
{
    // init アクセサーに必要。
    internal static class IsExternalInit
    {
    }
}

namespace DataAccessTracing
{
    internal static class StringBuilderExtensions
    {
        extension(System.Text.StringBuilder sb)
        {
            public System.Text.StringBuilder Append(IFormatProvider? _, string text) => sb.Append(text);
        }
    }

    internal static class SHA256Extensions
    {
        extension(System.Security.Cryptography.SHA256)
        {
            public static byte[] HashData(byte[] source)
            {
#if NETFRAMEWORK
                // SHA256.Create() が返す SHA256Managed は、 .NET Framework 4.8 より前では FIPS が有効な環境で例外になるため、 OS の実装を使う。
                using var sha256 = new System.Security.Cryptography.SHA256CryptoServiceProvider();
#else
                using var sha256 = System.Security.Cryptography.SHA256.Create();
#endif
                return sha256.ComputeHash(source);
            }
        }
    }
}
#endif
#if NETFRAMEWORK
namespace DataAccessTracing
{
    internal static class DictionaryExtensions
    {
        extension<TKey, TValue>(System.Collections.Generic.Dictionary<TKey, TValue> dictionary)
            where TKey : notnull
        {
            public bool TryAdd(TKey key, TValue value)
            {
                if (dictionary.ContainsKey(key))
                    return false;

                dictionary.Add(key, value);
                return true;
            }
        }
    }
}
#endif
