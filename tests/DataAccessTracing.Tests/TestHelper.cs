using System.Reflection;

namespace DataAccessTracing.Tests
{
    internal static class TestHelper
    {
        extension(object obj)
        {
            public TGet? GetPrivateFieldValue<TGet>(string fieldName)
            {
                var fi = obj.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
                Assert.NotNull(fi);
                return (TGet?)fi.GetValue(obj);
            }
        }

        // ---- ライブラリの内部状態の操作 ----

        private const BindingFlags NonPublicInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        // ReplaceDbProviderFactoriesWithTracingProviders を呼び出し済みか。
        // 置換後は DefaultOptions を変更できないため、テストで一時的に置換前の状態に戻せるようにする。
        public static bool IsDbProviderFactoriesReplaced
        {
            get => (bool)GetReplacedField().GetValue(null)!;
            set => GetReplacedField().SetValue(null, value);
        }

        private static FieldInfo GetReplacedField()
        {
            var fi = typeof(DataAccessTrace).GetField("s_replaced", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(fi);
            return fi!;
        }

        // DefaultOptions が StackTraceExcludedNamespacePrefixes の設定時にコピーした配列。
        public static string[]? GetDefaultOptionsNamespacePrefixes()
            => DataAccessTrace.DefaultOptions.GetPrivateFieldValue<string[]>("_defaultNamespacePrefixes");

        // DefaultOptions の StackTraceExcludedNamespacePrefixes を初期状態に戻す。
        // setter では StackTraceExcludedNamespacePrefixesSpecified が true になるため、リフレクションで戻す。
        public static void ResetDefaultOptionsStackTraceExcludedNamespacePrefixes()
        {
            var defaultOptions = DataAccessTrace.DefaultOptions;
            defaultOptions.StackTraceExcludedNamespacePrefixes = new List<string>() { "System.", "Microsoft." }.AsReadOnly();
            var fi = typeof(DataAccessTracingOptions).GetField("_defaultNamespacePrefixes", NonPublicInstance);
            Assert.NotNull(fi);
            fi!.SetValue(defaultOptions, null);
            var pi = typeof(DataAccessTracingOptions).GetProperty(nameof(DataAccessTracingOptions.StackTraceExcludedNamespacePrefixesSpecified), NonPublicInstance);
            Assert.NotNull(pi);
            pi!.SetValue(defaultOptions, false, null);
        }
    }
}
