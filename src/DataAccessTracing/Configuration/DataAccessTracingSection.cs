#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Configuration
{
    // 構成ファイルの dataAccessTracing セクション。
    // isDbProviderFactoriesReplacementEnabled 以外の属性は DataAccessTracingOptions のプロパティに対応し、DataAccessTrace.DefaultOptions の作成時に、指定された属性だけを反映する。
    // additional で始まる属性は、一覧のプロパティに追加する値 (置き換え用の属性があれば、その値に追加する)。
    // 属性名と DataAccessTracingOptions のプロパティの対応を ApplyTo の 1 か所にまとめるため、属性はプログラムで定義する。
    // ハンドラーの設定は子要素の traceHandler (DefaultOptions のハンドラー) と defaultDataAccessTraceHandler (DefaultDataAccessTraceHandler の初期値) で行う。
    internal sealed class DataAccessTracingSection : ConfigurationSection
    {
        private const string SectionName = "dataAccessTracing";

        // DbProviderFactories の置き換え (ConfiguredTracingProviderFactory と ReplaceDbProviderFactoriesWithTracingProviders) を有効にするか。
        // オプションではなく、セクションがない場合と同じく既定で有効にするため、既定値を指定する。
        private static readonly ConfigurationProperty s_isDbProviderFactoriesReplacementEnabled = new("isDbProviderFactoriesReplacementEnabled", typeof(bool), true);

        private static readonly ConfigurationProperty s_traceHandler = new("traceHandler", typeof(TraceHandlerElement));
        private static readonly ConfigurationProperty s_defaultDataAccessTraceHandler = new("defaultDataAccessTraceHandler", typeof(DefaultDataAccessTraceHandlerElement));

        private static readonly ConfigurationProperty s_isParameterValidationEnabled = CreateProperty("isParameterValidationEnabled", typeof(bool));
        private static readonly ConfigurationProperty s_parameterBindingMode = CreateProperty("parameterBindingMode", typeof(ParameterBindingMode));
        private static readonly ConfigurationProperty s_sensitiveParameterNameKeywords = CreateProperty("sensitiveParameterNameKeywords", typeof(string));
        private static readonly ConfigurationProperty s_additionalSensitiveParameterNameKeywords = CreateProperty("additionalSensitiveParameterNameKeywords", typeof(string));
        private static readonly ConfigurationProperty s_isParameterInfoValueMaskingEnabled = CreateProperty("isParameterInfoValueMaskingEnabled", typeof(bool));
        private static readonly ConfigurationProperty s_isCallerMethodCaptureEnabled = CreateProperty("isCallerMethodCaptureEnabled", typeof(bool));
        private static readonly ConfigurationProperty s_stackTraceExcludedNamespacePrefixes = CreateProperty("stackTraceExcludedNamespacePrefixes", typeof(string));
        private static readonly ConfigurationProperty s_additionalStackTraceExcludedNamespacePrefixes = CreateProperty("additionalStackTraceExcludedNamespacePrefixes", typeof(string));
        private static readonly ConfigurationProperty s_isAsyncCallerMethodResolutionEnabled = CreateProperty("isAsyncCallerMethodResolutionEnabled", typeof(bool));
        private static readonly ConfigurationProperty s_longOpenConnectionThreshold = CreateProperty("longOpenConnectionThreshold", typeof(TimeSpan));
        private static readonly ConfigurationProperty s_longRunningTransactionThreshold = CreateProperty("longRunningTransactionThreshold", typeof(TimeSpan));
        private static readonly ConfigurationProperty s_openConnectionCountThreshold = CreateProperty("openConnectionCountThreshold", typeof(int));

        private static readonly ConfigurationPropertyCollection s_properties = new()
        {
            s_isDbProviderFactoriesReplacementEnabled,
            s_traceHandler,
            s_defaultDataAccessTraceHandler,
            s_isParameterValidationEnabled,
            s_parameterBindingMode,
            s_sensitiveParameterNameKeywords,
            s_additionalSensitiveParameterNameKeywords,
            s_isParameterInfoValueMaskingEnabled,
            s_isCallerMethodCaptureEnabled,
            s_stackTraceExcludedNamespacePrefixes,
            s_additionalStackTraceExcludedNamespacePrefixes,
            s_isAsyncCallerMethodResolutionEnabled,
            s_longOpenConnectionThreshold,
            s_longRunningTransactionThreshold,
            s_openConnectionCountThreshold,
        };

        // 指定されていない属性は反映しないため、既定値は使わない (null を渡すと、値型では型の既定値になる)。
        private static ConfigurationProperty CreateProperty(string name, Type type)
            => new(name, type, null, ConfigurationPropertyOptions.None);

        protected override ConfigurationPropertyCollection Properties => s_properties;

        // 構成ファイルのセクション。セクションが登録されていなければ null。
        private static DataAccessTracingSection? Current => ConfigurationManager.GetSection(SectionName) as DataAccessTracingSection;

        // 構成ファイルで DbProviderFactories の置き換えが有効か。セクションがなければ有効。
        internal static bool IsDbProviderFactoriesReplacementEnabledInConfiguration => Current?.IsDbProviderFactoriesReplacementEnabled ?? true;

        // 構成ファイルにセクションがあれば、指定された値をオプションに反映する。
        internal static void ApplyConfiguration(DataAccessTracingOptions options) => Current?.ApplyTo(options);

        // 構成ファイルにセクションがあれば、defaultDataAccessTraceHandler 要素の値を初期値として反映する。
        internal static void ApplyConfiguration(DefaultDataAccessTraceHandler handler) => Current?.DefaultDataAccessTraceHandlerElement.ApplyTo(handler);

        internal bool IsDbProviderFactoriesReplacementEnabled => (bool)this[s_isDbProviderFactoriesReplacementEnabled];

        private TraceHandlerElement TraceHandlerElement => (TraceHandlerElement)this[s_traceHandler];

        private DefaultDataAccessTraceHandlerElement DefaultDataAccessTraceHandlerElement => (DefaultDataAccessTraceHandlerElement)this[s_defaultDataAccessTraceHandler];

        internal void ApplyTo(DataAccessTracingOptions options)
        {
            // 親の構成ファイルを含めて要素がなければ、初期値のハンドラー (defaultDataAccessTraceHandler 要素の値を反映した DefaultDataAccessTraceHandler) のままにする。
            if (TraceHandlerElement.CreateHandler() is { } traceHandler)
                options.TraceHandler = traceHandler;

            Apply<bool>(s_isParameterValidationEnabled, value => options.IsParameterValidationEnabled = value);
            Apply<ParameterBindingMode>(s_parameterBindingMode, value => options.ParameterBindingMode = value);
            // 追加用の属性は、置き換え用の属性を反映した後の一覧 (指定がなければ初期値) に追加する。
            Apply<string>(s_sensitiveParameterNameKeywords, value => options.SensitiveParameterNameKeywords = SplitList(value));
            Apply<string>(s_additionalSensitiveParameterNameKeywords,
                value => options.SensitiveParameterNameKeywords = options.SensitiveParameterNameKeywords.Concat(SplitList(value)).ToArray());
            Apply<bool>(s_isParameterInfoValueMaskingEnabled, value => options.IsParameterInfoValueMaskingEnabled = value);
            Apply<bool>(s_isCallerMethodCaptureEnabled, value => options.IsCallerMethodCaptureEnabled = value);
            Apply<string>(s_stackTraceExcludedNamespacePrefixes, value => options.StackTraceExcludedNamespacePrefixes = SplitList(value));
            Apply<string>(s_additionalStackTraceExcludedNamespacePrefixes,
                value => options.StackTraceExcludedNamespacePrefixes = options.StackTraceExcludedNamespacePrefixes.Concat(SplitList(value)).ToArray());
            Apply<bool>(s_isAsyncCallerMethodResolutionEnabled, value => options.IsAsyncCallerMethodResolutionEnabled = value);
            Apply<TimeSpan>(s_longOpenConnectionThreshold, value => options.LongOpenConnectionThreshold = value);
            Apply<TimeSpan>(s_longRunningTransactionThreshold, value => options.LongRunningTransactionThreshold = value);
            Apply<int>(s_openConnectionCountThreshold, value => options.OpenConnectionCountThreshold = value);

            void Apply<T>(ConfigurationProperty property, Action<T> setValue)
            {
                // 指定されていない属性は反映せず、DataAccessTracingOptions の初期値のままにする。
                var info = ElementInformation.Properties[property.Name];
                if (info.ValueOrigin == PropertyValueOrigin.Default)
                    return;

                // 属性の値の変換や検証の誤りは、読み込みの時点で構成ファイルの位置を含む例外になっている。
                var value = (T)this[property];
                try
                {
                    setValue(value);
                }
                catch (Exception ex)
                {
                    // 値の範囲外などを、構成ファイルの位置を含む例外にする。
                    throw new ConfigurationErrorsException($"The value of the attribute '{property.Name}' is invalid. {ex.Message}", ex, info.Source, info.LineNumber);
                }
            }

            // カンマ区切りの一覧。前後の空白と空の要素を除くため、空文字列は空の一覧になる。
            static string[] SplitList(string value)
                => value.Split(',').Select(item => item.Trim()).Where(item => item.Length > 0).ToArray();
        }
    }
}
#endif
