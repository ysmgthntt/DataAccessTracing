#if NETFRAMEWORK
using System.Configuration;

namespace DataAccessTracing.Configuration
{
    // dataAccessTracing セクションの defaultOptions 要素。DataAccessTrace.DefaultOptions の作成時に、指定された属性だけを反映する。
    // 属性は DataAccessTracingOptions のプロパティに対応する。additional で始まる属性は、一覧のプロパティに追加する値 (置き換え用の属性があれば、その値に追加する)。
    // 属性名と DataAccessTracingOptions のプロパティの対応を ApplyTo の 1 か所にまとめるため、属性はプログラムで定義する。
    internal sealed class DefaultOptionsElement : ConfigurationElement
    {
        private static readonly ConfigurationProperty s_traceHandler = new("traceHandler", typeof(TraceHandlerElement));

        // パラメーター
        private static readonly ConfigurationProperty s_parameterBindingMode = CreateProperty("parameterBindingMode", typeof(ParameterBindingMode));
        private static readonly ConfigurationProperty s_sensitiveParameterNameKeywords = CreateProperty("sensitiveParameterNameKeywords", typeof(string));
        private static readonly ConfigurationProperty s_additionalSensitiveParameterNameKeywords = CreateProperty("additionalSensitiveParameterNameKeywords", typeof(string));
        private static readonly ConfigurationProperty s_isParameterInfoValueMaskingEnabled = CreateProperty("isParameterInfoValueMaskingEnabled", typeof(bool));

        // 検証
        private static readonly ConfigurationProperty s_isParameterValidationEnabled = CreateProperty("isParameterValidationEnabled", typeof(bool));
        // 実験中
        //private static readonly ConfigurationProperty s_isCommandTextValidationEnabled = CreateProperty("isCommandTextValidationEnabled", typeof(bool));
        private static readonly ConfigurationProperty s_validationSuppressedCommandTextHashes = new("validationSuppressedCommandTextHashes", typeof(ValidationSuppressedCommandTextHashCollection));
        private static readonly ConfigurationProperty s_validationSuppressedCallerMethods = new("validationSuppressedCallerMethods", typeof(ValidationSuppressedCallerMethodCollection));

        // 呼び出し元メソッドの取得
        private static readonly ConfigurationProperty s_isCallerMethodCaptureEnabled = CreateProperty("isCallerMethodCaptureEnabled", typeof(bool));
        private static readonly ConfigurationProperty s_stackTraceExcludedNamespacePrefixes = CreateProperty("stackTraceExcludedNamespacePrefixes", typeof(string));
        private static readonly ConfigurationProperty s_additionalStackTraceExcludedNamespacePrefixes = CreateProperty("additionalStackTraceExcludedNamespacePrefixes", typeof(string));
        private static readonly ConfigurationProperty s_isAsyncCallerMethodResolutionEnabled = CreateProperty("isAsyncCallerMethodResolutionEnabled", typeof(bool));

        // 検出のしきい値
        private static readonly ConfigurationProperty s_longOpenConnectionThreshold = CreateProperty("longOpenConnectionThreshold", typeof(TimeSpan));
        private static readonly ConfigurationProperty s_longRunningTransactionThreshold = CreateProperty("longRunningTransactionThreshold", typeof(TimeSpan));
        private static readonly ConfigurationProperty s_openConnectionCountThreshold = CreateProperty("openConnectionCountThreshold", typeof(int));

        private static readonly ConfigurationPropertyCollection s_properties = new()
        {
            s_traceHandler,
            s_parameterBindingMode,
            s_sensitiveParameterNameKeywords,
            s_additionalSensitiveParameterNameKeywords,
            s_isParameterInfoValueMaskingEnabled,
            s_isParameterValidationEnabled,
            //s_isCommandTextValidationEnabled,
            s_validationSuppressedCommandTextHashes,
            s_validationSuppressedCallerMethods,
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

        private TraceHandlerElement TraceHandlerElement => (TraceHandlerElement)this[s_traceHandler];

        private ValidationSuppressedCommandTextHashCollection ValidationSuppressedCommandTextHashes => (ValidationSuppressedCommandTextHashCollection)this[s_validationSuppressedCommandTextHashes];

        private ValidationSuppressedCallerMethodCollection ValidationSuppressedCallerMethods => (ValidationSuppressedCallerMethodCollection)this[s_validationSuppressedCallerMethods];

        internal void ApplyTo(DataAccessTracingOptions options)
        {
            // 親の構成ファイルを含めて要素がなければ、初期値のハンドラー (defaultDataAccessTraceHandler 要素の値を反映した DefaultDataAccessTraceHandler) のままにする。
            if (TraceHandlerElement.CreateHandler() is { } traceHandler)
                options.TraceHandler = traceHandler;

            // パラメーター
            Apply<ParameterBindingMode>(s_parameterBindingMode, value => options.ParameterBindingMode = value);
            Apply<string>(s_sensitiveParameterNameKeywords, value => options.SensitiveParameterNameKeywords = SplitList(value));
            // 追加用の属性は、置き換え用の属性を反映した後の一覧 (指定がなければ初期値) に追加する。
            Apply<string>(s_additionalSensitiveParameterNameKeywords,
                value => options.SensitiveParameterNameKeywords = options.SensitiveParameterNameKeywords.Concat(SplitList(value)).ToArray());
            Apply<bool>(s_isParameterInfoValueMaskingEnabled, value => options.IsParameterInfoValueMaskingEnabled = value);

            // 検証
            Apply<bool>(s_isParameterValidationEnabled, value => options.IsParameterValidationEnabled = value);
            //Apply<bool>(s_isCommandTextValidationEnabled, value => options.IsCommandTextValidationEnabled = value);
            if (ValidationSuppressedCommandTextHashes.HasEntriesOrIsPresent)
                options.ValidationSuppressedCommandTextHashes = ValidationSuppressedCommandTextHashes.ToEntries();
            if (ValidationSuppressedCallerMethods.HasEntriesOrIsPresent)
                options.ValidationSuppressedCallerMethods = ValidationSuppressedCallerMethods.ToEntries();

            // 呼び出し元メソッドの取得
            Apply<bool>(s_isCallerMethodCaptureEnabled, value => options.IsCallerMethodCaptureEnabled = value);
            Apply<string>(s_stackTraceExcludedNamespacePrefixes, value => options.StackTraceExcludedNamespacePrefixes = SplitList(value));
            Apply<string>(s_additionalStackTraceExcludedNamespacePrefixes,
                value => options.StackTraceExcludedNamespacePrefixes = options.StackTraceExcludedNamespacePrefixes.Concat(SplitList(value)).ToArray());
            Apply<bool>(s_isAsyncCallerMethodResolutionEnabled, value => options.IsAsyncCallerMethodResolutionEnabled = value);

            // 検出のしきい値
            Apply<TimeSpan>(s_longOpenConnectionThreshold, value => options.LongOpenConnectionThreshold = value);
            Apply<TimeSpan>(s_longRunningTransactionThreshold, value => options.LongRunningTransactionThreshold = value);
            Apply<int>(s_openConnectionCountThreshold, value => options.OpenConnectionCountThreshold = value);

            void Apply<T>(ConfigurationProperty property, Action<T> setValue)
            {
                // 指定されていない属性は反映せず、DataAccessTracingOptions の初期値のままにする。
                var info = ElementInformation.Properties[property.Name];
                if (info.ValueOrigin == PropertyValueOrigin.Default)
                    return;

                // 属性の値の変換や検証の誤りは、値を参照した時点で構成ファイルの位置を含む例外になる。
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
