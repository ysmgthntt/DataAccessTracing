#if NETFRAMEWORK
using System.Configuration;

namespace DataAccessTracing.Configuration
{
    // defaultOptions 要素のカンマ区切りの一覧 (sensitiveParameterNameKeywords / stackTraceExcludedNamespacePrefixes) を表す要素。
    // values は一覧全体を置き換え、additional は既存の一覧 (values があればその後の一覧) に追加する。
    // 既定値の置き換え・追加を簡潔に表し、将来 <add> 等の子要素を追加する余地も残すため、子要素の属性として定義する。
    internal sealed class StringListElement : ConfigurationElement
    {
        private static readonly ConfigurationProperty s_values = new("values", typeof(string), null, ConfigurationPropertyOptions.None);
        private static readonly ConfigurationProperty s_additional = new("additional", typeof(string), null, ConfigurationPropertyOptions.None);

        private static readonly ConfigurationPropertyCollection s_properties = new()
        {
            s_values,
            s_additional,
        };

        protected override ConfigurationPropertyCollection Properties => s_properties;

        internal void ApplyTo(Func<IEnumerable<string>> getCurrent, Action<IEnumerable<string>> setValue)
        {
            Apply(s_values, values => setValue(values));
            // additional は、values を反映した後の一覧 (指定がなければ初期値) に追加する。
            Apply(s_additional, values => setValue(getCurrent().Concat(values).ToArray()));

            void Apply(ConfigurationProperty property, Action<string[]> apply)
            {
                // 指定されていない属性は反映せず、既存の値のままにする。
                var info = ElementInformation.Properties[property.Name];
                if (info.ValueOrigin == PropertyValueOrigin.Default)
                    return;

                var value = (string)this[property];
                try
                {
                    apply(SplitList(value));
                }
                catch (Exception ex)
                {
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
