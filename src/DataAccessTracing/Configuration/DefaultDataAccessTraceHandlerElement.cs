#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Configuration
{
    // dataAccessTracing セクションの defaultDataAccessTraceHandler 要素。
    // 属性は DefaultDataAccessTraceHandler のプロパティに対応し、すべてのインスタンス (派生クラスを含む) の初期値としてコンストラクターで反映する。
    internal sealed class DefaultDataAccessTraceHandlerElement : ConfigurationElement
    {
        // 既定値は DefaultDataAccessTraceHandler のプロパティの初期値と同じにする。
        private static readonly ConfigurationProperty s_isCommandExceptionTraceEnabled = new("isCommandExceptionTraceEnabled", typeof(bool), false);

        private static readonly ConfigurationPropertyCollection s_properties = new() { s_isCommandExceptionTraceEnabled };

        protected override ConfigurationPropertyCollection Properties => s_properties;

        internal void ApplyTo(DefaultDataAccessTraceHandler handler)
            => handler.IsCommandExceptionTraceEnabled = (bool)this[s_isCommandExceptionTraceEnabled];
    }
}
#endif
