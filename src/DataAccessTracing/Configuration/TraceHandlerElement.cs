#if NETFRAMEWORK
using System.ComponentModel;
using System.Configuration;
using System.Reflection;
using DataAccessTracing.Diagnostics;

namespace DataAccessTracing.Configuration
{
    // dataAccessTracing セクションの defaultOptions 要素の traceHandler 要素。DataAccessTrace.DefaultOptions のハンドラーを type の型で作成する。
    // type 以外の属性は type のハンドラーの public プロパティに対応し、作成後に構成ファイルに書かれた順に設定する。
    // 属性はハンドラーの型によって異なるため、定義せずに未定義の属性として受け取る。
    internal sealed class TraceHandlerElement : ConfigurationElement
    {
        private static readonly ConfigurationProperty s_type = new(
            "type", typeof(Type), null, new TypeNameConverter(), new SubclassTypeValidator(typeof(DataAccessTraceHandler)), ConfigurationPropertyOptions.IsRequired);

        private static readonly ConfigurationPropertyCollection s_properties = new() { s_type };

        protected override ConfigurationPropertyCollection Properties => s_properties;

        // type 以外の属性。名前はプロパティ名の先頭を小文字にしたもの。
        private readonly List<KeyValuePair<string, string>> _handlerProperties = [];

        // 親の構成ファイル (machine.config など) の値を引き継ぐ。
        // 基底クラスが引き継ぐのは定義した属性 (type) だけのため、未定義の属性はここでコピーする。
        protected override void Reset(ConfigurationElement parentElement)
        {
            base.Reset(parentElement);
            _handlerProperties.Clear();
            if (parentElement is TraceHandlerElement parent)
                _handlerProperties.AddRange(parent._handlerProperties);
        }

        protected override bool OnDeserializeUnrecognizedAttribute(string name, string value)
        {
            // 親の構成ファイルから引き継いだ属性は、位置を変えずに値を上書きする。
            var index = _handlerProperties.FindIndex(handlerProperty => handlerProperty.Key == name);
            if (index >= 0)
                _handlerProperties[index] = new KeyValuePair<string, string>(name, value);
            else
                _handlerProperties.Add(new KeyValuePair<string, string>(name, value));
            return true;
        }

        // 親の構成ファイルを含めて要素がなければ null。
        // 親の構成ファイルから引き継いだ要素は IsPresent が false になるため、type の有無で判断する。
        internal DataAccessTraceHandler? CreateHandler()
        {
            if (this[s_type] is not Type type)
                return null;

            DataAccessTraceHandler handler;
            try
            {
                handler = (DataAccessTraceHandler)Activator.CreateInstance(type);
            }
            catch (Exception ex)
            {
                throw CreateError($"The trace handler '{type.FullName}' cannot be created.", ex);
            }

            foreach (var handlerProperty in _handlerProperties)
                SetProperty(handlerProperty.Key, handlerProperty.Value);

            return handler;

            void SetProperty(string name, string value)
            {
                var setter = char.IsLower(name[0]) ? FindSetter(type, char.ToUpperInvariant(name[0]) + name.Substring(1)) : null;
                if (setter is null)
                {
                    throw new ConfigurationErrorsException(
                        $"The attribute '{name}' of the 'traceHandler' element does not match any settable public property of '{type.FullName}'.",
                        ElementInformation.Source, ElementInformation.LineNumber);
                }

                try
                {
                    var converter = TypeDescriptor.GetConverter(setter.GetParameters()[0].ParameterType);
                    setter.Invoke(handler, [converter.ConvertFromInvariantString(value)]);
                }
                catch (Exception ex)
                {
                    throw CreateError($"The value of the attribute '{name}' of the 'traceHandler' element is invalid.", ex);
                }
            }

            // new で隠したプロパティがあっても AmbiguousMatchException にならないよう、C# と同じく最も派生したクラスのプロパティを使う。
            // そのため、型の階層を派生クラスから 1 段ずつ探す。インデクサーは対象外。
            static MethodInfo? FindSetter(Type type, string propertyName)
            {
                for (var current = type; current is not null; current = current.BaseType)
                {
                    var property = current.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .FirstOrDefault(property => property.Name == propertyName && property.GetIndexParameters().Length == 0);
                    if (property is null)
                        continue;
                    if (property.GetSetMethod() is { } setter)
                        return setter;

                    // get だけを override したプロパティは set アクセサーを持たないため、基底クラスの set アクセサーを探す。
                    // override でなければ (読み取り専用か、new で隠した読み取り専用のプロパティ)、設定できない。
                    if (property.GetGetMethod() is not { } getter || getter.GetBaseDefinition() == getter)
                        return null;
                }
                return null;
            }

            ConfigurationErrorsException CreateError(string message, Exception ex)
            {
                // コンストラクターやプロパティの set アクセサーの例外は TargetInvocationException に包まれるため、原因の例外を使う。
                var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                return new ConfigurationErrorsException($"{message} {cause.Message}", cause, ElementInformation.Source, ElementInformation.LineNumber);
            }
        }
    }
}
#endif
