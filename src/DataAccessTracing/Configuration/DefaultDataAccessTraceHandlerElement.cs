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
        // 復活させるときは、aa06f22 の DataAccessTracingSectionTest にある isCommandExceptionTraceEnabled のテストも、 traceCommandExceptions に名前を変えて戻す。
        //private static readonly ConfigurationProperty s_traceCommandExceptions = new("traceCommandExceptions", typeof(bool), null, ConfigurationPropertyOptions.None);
        private static readonly ConfigurationProperty s_throwOnValidationFailure = new("throwOnValidationFailure", typeof(bool), null, ConfigurationPropertyOptions.None);
        // 実験中
        // 復活させるときは、 DataAccessTracingSectionTest に throwOnCommandTextIssue のテストを追加する。コマンドテキスト検証を除外したビルドでは、属性を受け付けるが反映しない。
        //private static readonly ConfigurationProperty s_throwOnCommandTextIssue = new("throwOnCommandTextIssue", typeof(bool), null, ConfigurationPropertyOptions.None);

        private static readonly ConfigurationPropertyCollection s_properties = new()
        {
            // 実験中
            //s_traceCommandExceptions,
            s_throwOnValidationFailure,
            // 実験中
            //s_throwOnCommandTextIssue,
        };

        protected override ConfigurationPropertyCollection Properties => s_properties;

        internal void ApplyTo(DefaultDataAccessTraceHandler handler)
        {
            // 実験中
            //if (ElementInformation.Properties[s_traceCommandExceptions.Name].ValueOrigin != PropertyValueOrigin.Default)
            //    handler.TraceCommandExceptions = (bool)this[s_traceCommandExceptions];
            if (ElementInformation.Properties[s_throwOnValidationFailure.Name].ValueOrigin != PropertyValueOrigin.Default)
                handler.ThrowOnValidationFailure = (bool)this[s_throwOnValidationFailure];
            // 実験中
            //#if COMMAND_TEXT_VALIDATION
            //if (ElementInformation.Properties[s_throwOnCommandTextIssue.Name].ValueOrigin != PropertyValueOrigin.Default)
            //    handler.ThrowOnCommandTextIssue = (bool)this[s_throwOnCommandTextIssue];
            //#endif
        }
    }
}
#endif
