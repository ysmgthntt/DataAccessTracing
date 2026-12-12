#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Configuration
{
    // 構成ファイルの dataAccessTracing セクション。
    // 適用範囲が分かるよう、ライブラリ全体の設定 (isDbProviderFactoriesReplacementEnabled) だけを属性にし、
    // DataAccessTrace.DefaultOptions の設定は defaultOptions 要素、DefaultDataAccessTraceHandler の初期値は defaultDataAccessTraceHandler 要素で行う。
    internal sealed class DataAccessTracingSection : ConfigurationSection
    {
        private const string SectionName = "dataAccessTracing";

        // DbProviderFactories の置き換え (ConfiguredTracingProviderFactory と ReplaceDbProviderFactoriesWithTracingProviders) を有効にするか。
        // オプションではなく、セクションがない場合と同じく既定で有効にするため、既定値を指定する。
        private static readonly ConfigurationProperty s_isDbProviderFactoriesReplacementEnabled = new("isDbProviderFactoriesReplacementEnabled", typeof(bool), true);

        private static readonly ConfigurationProperty s_defaultOptions = new("defaultOptions", typeof(DefaultOptionsElement));
        private static readonly ConfigurationProperty s_defaultDataAccessTraceHandler = new("defaultDataAccessTraceHandler", typeof(DefaultDataAccessTraceHandlerElement));

        private static readonly ConfigurationPropertyCollection s_properties = new()
        {
            s_isDbProviderFactoriesReplacementEnabled,
            s_defaultOptions,
            s_defaultDataAccessTraceHandler,
        };

        protected override ConfigurationPropertyCollection Properties => s_properties;

        // 構成ファイルのセクション。セクションが登録されていなければ null。
        // 別の型で登録されている場合は、設定が無視されたことに気付けるよう例外にする。
        private static DataAccessTracingSection? Current => ConfigurationManager.GetSection(SectionName) switch
        {
            null => null,
            DataAccessTracingSection section => section,
            var other => throw new ConfigurationErrorsException(
                $"The '{SectionName}' configuration section must be of type '{typeof(DataAccessTracingSection).FullName}', but was '{other.GetType().FullName}'."),
        };

        // 構成ファイルで DbProviderFactories の置き換えが有効か。セクションがなければ有効。
        internal static bool IsDbProviderFactoriesReplacementEnabledInConfiguration => Current?.IsDbProviderFactoriesReplacementEnabled ?? true;

        // 構成ファイルにセクションがあれば、defaultOptions 要素で指定された値をオプションに反映する。
        internal static void ApplyConfiguration(DataAccessTracingOptions options) => Current?.ApplyTo(options);

        // 構成ファイルにセクションがあれば、defaultDataAccessTraceHandler 要素の値を初期値として反映する。
        internal static void ApplyConfiguration(DefaultDataAccessTraceHandler handler) => Current?.ApplyTo(handler);

        internal bool IsDbProviderFactoriesReplacementEnabled => (bool)this[s_isDbProviderFactoriesReplacementEnabled];

        private DefaultOptionsElement DefaultOptionsElement => (DefaultOptionsElement)this[s_defaultOptions];

        private DefaultDataAccessTraceHandlerElement DefaultDataAccessTraceHandlerElement => (DefaultDataAccessTraceHandlerElement)this[s_defaultDataAccessTraceHandler];

        internal void ApplyTo(DataAccessTracingOptions options) => DefaultOptionsElement.ApplyTo(options);

        internal void ApplyTo(DefaultDataAccessTraceHandler handler) => DefaultDataAccessTraceHandlerElement.ApplyTo(handler);
    }
}
#endif
