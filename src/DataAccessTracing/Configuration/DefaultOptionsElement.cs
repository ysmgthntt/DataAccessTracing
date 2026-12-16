#if NETFRAMEWORK
using System.Configuration;

namespace DataAccessTracing.Configuration
{
    // dataAccessTracing セクションの defaultOptions 要素。DataAccessTrace.DefaultOptions の作成時に、指定された属性・子要素だけを反映する。
    // 属性および子要素は DataAccessTracingOptions のプロパティに対応する。
    // 属性名と DataAccessTracingOptions のプロパティの対応を ApplyTo の 1 か所にまとめるため、属性はプログラムで定義する。
    internal sealed class DefaultOptionsElement : ConfigurationElement
    {
        private static readonly ConfigurationProperty s_traceHandler = new("traceHandler", typeof(TraceHandlerElement));

        // パラメーター
        private static readonly ConfigurationProperty s_parameterBindingMode = CreateProperty("parameterBindingMode", typeof(ParameterBindingMode));
        private static readonly ConfigurationProperty s_sensitiveParameterNameKeywords = new("sensitiveParameterNameKeywords", typeof(StringListElement));
        private static readonly ConfigurationProperty s_isParameterInfoValueMaskingEnabled = CreateProperty("isParameterInfoValueMaskingEnabled", typeof(bool));

        // 検証
        private static readonly ConfigurationProperty s_isParameterValidationEnabled = CreateProperty("isParameterValidationEnabled", typeof(bool));
        // 実験中
        //private static readonly ConfigurationProperty s_isCommandTextValidationEnabled = CreateProperty("isCommandTextValidationEnabled", typeof(bool));
        private static readonly ConfigurationProperty s_validationSuppressedCommandTextHashes = new("validationSuppressedCommandTextHashes", typeof(ValidationSuppressedCommandTextHashCollection));
        private static readonly ConfigurationProperty s_validationSuppressedCallerMethods = new("validationSuppressedCallerMethods", typeof(ValidationSuppressedCallerMethodCollection));
        private static readonly ConfigurationProperty s_validationSuppressedReasons = new("validationSuppressedReasons", typeof(ValidationSuppressedReasonCollection));

        // 呼び出し元メソッドの取得
        private static readonly ConfigurationProperty s_isCallerMethodCaptureEnabled = CreateProperty("isCallerMethodCaptureEnabled", typeof(bool));
        private static readonly ConfigurationProperty s_stackTraceExcludedNamespacePrefixes = new("stackTraceExcludedNamespacePrefixes", typeof(StringListElement));
        private static readonly ConfigurationProperty s_isAsyncCallerMethodResolutionEnabled = CreateProperty("isAsyncCallerMethodResolutionEnabled", typeof(bool));

        // 検出
        private static readonly ConfigurationProperty s_longOpenConnectionThreshold = CreateProperty("longOpenConnectionThreshold", typeof(TimeSpan));
        private static readonly ConfigurationProperty s_longRunningTransactionThreshold = CreateProperty("longRunningTransactionThreshold", typeof(TimeSpan));
        private static readonly ConfigurationProperty s_openConnectionCountThreshold = CreateProperty("openConnectionCountThreshold", typeof(int));
        // 実験中
        //private static readonly ConfigurationProperty s_repeatedCommandThreshold = CreateProperty("repeatedCommandThreshold", typeof(int));
        // 実験中
        //private static readonly ConfigurationProperty s_isLiteralInsteadOfParameterDetectionEnabled = CreateProperty("isLiteralInsteadOfParameterDetectionEnabled", typeof(bool));

        private static readonly ConfigurationPropertyCollection s_properties = new()
        {
            s_traceHandler,
            s_parameterBindingMode,
            s_sensitiveParameterNameKeywords,
            s_isParameterInfoValueMaskingEnabled,
            s_isParameterValidationEnabled,
            //s_isCommandTextValidationEnabled,
            s_validationSuppressedCommandTextHashes,
            s_validationSuppressedCallerMethods,
            s_validationSuppressedReasons,
            s_isCallerMethodCaptureEnabled,
            s_stackTraceExcludedNamespacePrefixes,
            s_isAsyncCallerMethodResolutionEnabled,
            s_longOpenConnectionThreshold,
            s_longRunningTransactionThreshold,
            s_openConnectionCountThreshold,
            //s_repeatedCommandThreshold,
            //s_isLiteralInsteadOfParameterDetectionEnabled,
        };

        // 指定されていない属性は反映しないため、既定値は使わない (null を渡すと、値型では型の既定値になる)。
        private static ConfigurationProperty CreateProperty(string name, Type type)
            => new(name, type, null, ConfigurationPropertyOptions.None);

        protected override ConfigurationPropertyCollection Properties => s_properties;

        private TraceHandlerElement TraceHandlerElement => (TraceHandlerElement)this[s_traceHandler];

        private StringListElement SensitiveParameterNameKeywords => (StringListElement)this[s_sensitiveParameterNameKeywords];

        private ValidationSuppressedCommandTextHashCollection ValidationSuppressedCommandTextHashes => (ValidationSuppressedCommandTextHashCollection)this[s_validationSuppressedCommandTextHashes];

        private ValidationSuppressedCallerMethodCollection ValidationSuppressedCallerMethods => (ValidationSuppressedCallerMethodCollection)this[s_validationSuppressedCallerMethods];

        private ValidationSuppressedReasonCollection ValidationSuppressedReasons => (ValidationSuppressedReasonCollection)this[s_validationSuppressedReasons];

        private StringListElement StackTraceExcludedNamespacePrefixes => (StringListElement)this[s_stackTraceExcludedNamespacePrefixes];

        internal void ApplyTo(DataAccessTracingOptions options)
        {
            // 親の構成ファイルを含めて要素がなければ、初期値のハンドラー (defaultDataAccessTraceHandler 要素の値を反映した DefaultDataAccessTraceHandler) のままにする。
            if (TraceHandlerElement.CreateHandler() is { } traceHandler)
                options.TraceHandler = traceHandler;

            // パラメーター
            Apply<ParameterBindingMode>(s_parameterBindingMode, value => options.ParameterBindingMode = value);
            SensitiveParameterNameKeywords.ApplyTo(() => options.SensitiveParameterNameKeywords, value => options.SensitiveParameterNameKeywords = value);
            Apply<bool>(s_isParameterInfoValueMaskingEnabled, value => options.IsParameterInfoValueMaskingEnabled = value);

            // 検証
            Apply<bool>(s_isParameterValidationEnabled, value => options.IsParameterValidationEnabled = value);
            //Apply<bool>(s_isCommandTextValidationEnabled, value => options.IsCommandTextValidationEnabled = value);
            if (ValidationSuppressedCommandTextHashes.HasEntriesOrIsPresent)
                options.ValidationSuppressedCommandTextHashes = ValidationSuppressedCommandTextHashes.ToEntries();
            if (ValidationSuppressedCallerMethods.HasEntriesOrIsPresent)
                options.ValidationSuppressedCallerMethods = ValidationSuppressedCallerMethods.ToEntries();
            ValidationSuppressedReasons.ApplyTo(options);

            // 呼び出し元メソッドの取得
            Apply<bool>(s_isCallerMethodCaptureEnabled, value => options.IsCallerMethodCaptureEnabled = value);
            StackTraceExcludedNamespacePrefixes.ApplyTo(() => options.StackTraceExcludedNamespacePrefixes, value => options.StackTraceExcludedNamespacePrefixes = value);
            Apply<bool>(s_isAsyncCallerMethodResolutionEnabled, value => options.IsAsyncCallerMethodResolutionEnabled = value);

            // 検出
            Apply<TimeSpan>(s_longOpenConnectionThreshold, value => options.LongOpenConnectionThreshold = value);
            Apply<TimeSpan>(s_longRunningTransactionThreshold, value => options.LongRunningTransactionThreshold = value);
            Apply<int>(s_openConnectionCountThreshold, value => options.OpenConnectionCountThreshold = value);
            //Apply<int>(s_repeatedCommandThreshold, value => options.RepeatedCommandThreshold = value);
            //Apply<bool>(s_isLiteralInsteadOfParameterDetectionEnabled, value => options.IsLiteralInsteadOfParameterDetectionEnabled = value);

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
        }
    }
}
#endif
