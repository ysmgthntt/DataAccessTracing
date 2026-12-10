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
namespace DataAccessTracing
{
    internal static class StringBuilderExtensions
    {
        extension(System.Text.StringBuilder sb)
        {
            public System.Text.StringBuilder Append(IFormatProvider? _, string text) => sb.Append(text);
        }
    }
}
#endif
#if NET35 || NET45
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
