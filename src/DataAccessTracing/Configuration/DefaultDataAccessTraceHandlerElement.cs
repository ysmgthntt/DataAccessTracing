#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Configuration
{
    // dataAccessTracing セクションの defaultDataAccessTraceHandler 要素。
    // 属性は DefaultDataAccessTraceHandler のプロパティに対応し、指定された属性だけをすべてのインスタンス (派生クラスを含む) の初期値としてコンストラクターで反映する。
    internal sealed class DefaultDataAccessTraceHandlerElement : ConfigurationElement
    {
        // 指定されていない属性は反映しないため、既定値は使わない。
        // 実験中
        // 復活させるときは、27bce78 の DataAccessTracingSectionTest にある isCommandExceptionTraceEnabled のテストも戻す。
        //private static readonly ConfigurationProperty s_isCommandExceptionTraceEnabled = new("isCommandExceptionTraceEnabled", typeof(bool), null, ConfigurationPropertyOptions.None);
        private static readonly ConfigurationProperty s_isValidationExceptionEnabled = new("isValidationExceptionEnabled", typeof(bool), null, ConfigurationPropertyOptions.None);

        private static readonly ConfigurationPropertyCollection s_properties = new()
        {
            // 実験中
            //s_isCommandExceptionTraceEnabled,
            s_isValidationExceptionEnabled,
        };

        protected override ConfigurationPropertyCollection Properties => s_properties;

        internal void ApplyTo(DefaultDataAccessTraceHandler handler)
        {
            // 実験中
            //if (ElementInformation.Properties[s_isCommandExceptionTraceEnabled.Name].ValueOrigin != PropertyValueOrigin.Default)
            //    handler.IsCommandExceptionTraceEnabled = (bool)this[s_isCommandExceptionTraceEnabled];
            if (ElementInformation.Properties[s_isValidationExceptionEnabled.Name].ValueOrigin != PropertyValueOrigin.Default)
                handler.IsValidationExceptionEnabled = (bool)this[s_isValidationExceptionEnabled];
        }
    }
}
#endif
