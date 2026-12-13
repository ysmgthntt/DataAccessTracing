#if NETFRAMEWORK
using System.Configuration;
using DataAccessTracing.Diagnostics;
using DataAccessTracing.Internal;

namespace DataAccessTracing.Configuration
{
    // defaultOptions 要素の validationSuppressedCommandTextHashes / validationSuppressedCallerMethods 要素の基底クラス。
    // <add> / <remove> / <clear> で抑止対象と任意の reason を指定する。
    internal abstract class ValidationSuppressionCollection : ConfigurationElementCollection
    {
        // <remove> で reason 属性を指定できるよう IsKey を付ける (任意属性のため IsRequired は付けない)。
        private static readonly ConfigurationProperty s_reason = new("reason", typeof(string), "", ConfigurationPropertyOptions.IsKey);

        private protected abstract class EntryElement : ConfigurationElement
        {
            protected abstract ConfigurationProperty TargetProperty { get; }

            internal string Target => (string)this[TargetProperty];

            internal string Reason => (string)this[s_reason];

            internal PropertyInformation TargetPropertyInfo => ElementInformation.Properties[TargetProperty.Name];

            internal PropertyInformation ReasonPropertyInfo => ElementInformation.Properties[s_reason.Name];
        }

        // コード側の HashSet と同じく、同じ対象と理由の重複指定 (大文字・小文字違いや親の構成ファイルからの引き継ぎを含む) は上書きとして許容する。
        protected override bool ThrowOnDuplicate => false;

        // 構成ファイルに要素が指定されているか、親の構成ファイルから引き継いだ項目があれば true。
        // 親の構成ファイルに空の要素だけがあり子で省略された場合は区別しない (初期値が空のため実運用では影響しない)。
        internal bool HasEntriesOrIsPresent => Count > 0 || ElementInformation.IsPresent;

        protected abstract string? NormalizeTarget(string target);

        protected abstract string InvalidTargetMessage { get; }

        protected override object GetElementKey(ConfigurationElement element)
        {
            var entry = (EntryElement)element;
            var target = entry.Target.Trim();
            // 対象と理由の組み合わせをキーにし、同じ対象に対して異なる理由を複数指定できるようにする。
            // 区切りに NUL を使い、対象に ':' を誤記した項目が別項目と衝突しないようにする。
            return $"{NormalizeTarget(target) ?? target}\0{entry.Reason.Trim().ToLowerInvariant()}";
        }

        // 各 <add> 要素を検証し、DataAccessTracingOptions に渡す "対象" または "対象:理由" の配列を返す。
        internal string[] ToEntries()
        {
            var entries = new string[Count];
            for (var i = 0; i < Count; i++)
            {
                var entry = (EntryElement)BaseGet(i);
                var target = entry.Target.Trim();
                if (NormalizeTarget(target) is null)
                {
                    var info = entry.TargetPropertyInfo;
                    throw new ConfigurationErrorsException(
                        $"The value of the attribute '{info.Name}' is invalid. '{target}' {InvalidTargetMessage}.",
                        info.Source, info.LineNumber);
                }

                var reasonInfo = entry.ReasonPropertyInfo;
                if (reasonInfo.ValueOrigin == PropertyValueOrigin.Default)
                {
                    entries[i] = target;
                    continue;
                }

                var reason = entry.Reason.Trim();
                if (ValidationSuppression.NormalizeReason(reason) is null)
                {
                    throw new ConfigurationErrorsException(
                        $"The value of the attribute '{reasonInfo.Name}' is invalid. '{reason}' {ValidationSuppression.InvalidReasonMessage}.",
                        reasonInfo.Source, reasonInfo.LineNumber);
                }

                entries[i] = $"{target}:{reason}";
            }
            return entries;
        }

        protected static ConfigurationPropertyCollection CreateProperties(ConfigurationProperty targetProperty)
            => new() { targetProperty, s_reason };
    }

    // defaultOptions 要素の validationSuppressedCommandTextHashes 要素。
    internal sealed class ValidationSuppressedCommandTextHashCollection : ValidationSuppressionCollection
    {
        private sealed class Element : EntryElement
        {
            private static readonly ConfigurationProperty s_hash = new("hash", typeof(string), null, ConfigurationPropertyOptions.IsRequired | ConfigurationPropertyOptions.IsKey);
            private static readonly ConfigurationPropertyCollection s_properties = CreateProperties(s_hash);

            protected override ConfigurationProperty TargetProperty => s_hash;

            protected override ConfigurationPropertyCollection Properties => s_properties;
        }

        protected override ConfigurationElement CreateNewElement() => new Element();

        protected override string? NormalizeTarget(string target) => ValidationSuppression.NormalizeCommandTextHash(target);

        protected override string InvalidTargetMessage => ValidationSuppression.InvalidCommandTextHashMessage;
    }

    // defaultOptions 要素の validationSuppressedCallerMethods 要素。
    internal sealed class ValidationSuppressedCallerMethodCollection : ValidationSuppressionCollection
    {
        private sealed class Element : EntryElement
        {
            private static readonly ConfigurationProperty s_method = new("method", typeof(string), null, ConfigurationPropertyOptions.IsRequired | ConfigurationPropertyOptions.IsKey);
            private static readonly ConfigurationPropertyCollection s_properties = CreateProperties(s_method);

            protected override ConfigurationProperty TargetProperty => s_method;

            protected override ConfigurationPropertyCollection Properties => s_properties;
        }

        protected override ConfigurationElement CreateNewElement() => new Element();

        protected override string? NormalizeTarget(string target) => ValidationSuppression.NormalizeCallerMethod(target);

        protected override string InvalidTargetMessage => ValidationSuppression.InvalidCallerMethodMessage;
    }

    // defaultOptions 要素の validationSuppressedReasons 要素。
    // <add> / <remove> / <clear> でルール全体を抑止する reason を指定する。
    internal sealed class ValidationSuppressedReasonCollection : ConfigurationElementCollection
    {
        private sealed class Element : ConfigurationElement
        {
            private static readonly ConfigurationProperty s_reason = new("reason", typeof(string), null, ConfigurationPropertyOptions.IsRequired | ConfigurationPropertyOptions.IsKey);
            private static readonly ConfigurationPropertyCollection s_properties = new() { s_reason };

            internal string Reason => (string)this[s_reason];

            internal PropertyInformation ReasonPropertyInfo => ElementInformation.Properties[s_reason.Name];

            protected override ConfigurationPropertyCollection Properties => s_properties;
        }

        // コード側の HashSet と同じく、同じ理由の重複指定 (大文字・小文字違いや親の構成ファイルからの引き継ぎを含む) は上書きとして許容する。
        protected override bool ThrowOnDuplicate => false;

        protected override ConfigurationElement CreateNewElement() => new Element();

        protected override object GetElementKey(ConfigurationElement element)
            => ((Element)element).Reason.Trim().ToLowerInvariant();

        // 各 <add> 要素を検証し、検証種別ごとの抑止理由として DataAccessTracingOptions に反映する。
        internal void ApplyTo(DataAccessTracingOptions options)
        {
            if (Count == 0 && !ElementInformation.IsPresent)
                return;

            var invalidParameterReasons = new List<InvalidParameterReason>();
            var problematicCommandTextReasons = new List<ProblematicCommandTextReason>();
            for (var i = 0; i < Count; i++)
            {
                var entry = (Element)BaseGet(i);
                var reason = entry.Reason.Trim();
                if (ValidationSuppression.TryParseInvalidParameterReason(reason, out var parameterReason))
                    invalidParameterReasons.Add(parameterReason);
                else if (ValidationSuppression.TryParseProblematicCommandTextReason(reason, out var commandTextReason))
                    problematicCommandTextReasons.Add(commandTextReason);
                else
                {
                    var info = entry.ReasonPropertyInfo;
                    throw new ConfigurationErrorsException(
                        $"The value of the attribute '{info.Name}' is invalid. '{reason}' {ValidationSuppression.InvalidReasonMessage}.",
                        info.Source, info.LineNumber);
                }
            }
            options.ValidationSuppressedInvalidParameterReasons = invalidParameterReasons.ToArray();
            options.ValidationSuppressedProblematicCommandTextReasons = problematicCommandTextReasons.ToArray();
        }
    }
}
#endif
