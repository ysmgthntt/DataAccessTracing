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

        // DefaultOptions が保持するプレフィックスの配列 (初期値、または StackTraceExcludedNamespacePrefixes の設定時にコピーした配列)。
        public static string[]? GetDefaultOptionsNamespacePrefixes()
            => DataAccessTrace.DefaultOptions.GetPrivateFieldValue<string[]>("_namespacePrefixArray");

        // DefaultOptions が保持するマスキング (初期値、またはキーワードやマスキング設定の変更時に作り直したもの)。
        public static SensitiveParameterMasking GetDefaultOptionsSensitiveParameterMasking()
            => DataAccessTrace.DefaultOptions.GetPrivateFieldValue<SensitiveParameterMasking>("_sensitiveParameterMasking")!;
    }
}
