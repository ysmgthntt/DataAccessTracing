#if NETFRAMEWORK
using System.Data;
using System.Data.Common;

namespace DataAccessTracing
{
    /// <summary>
    /// Provides a <see cref="TracingProviderFactory"/> registered in the <c>DbProviderFactories</c> section of the configuration file.
    /// </summary>
    /// <remarks>
    /// Register this type in the <c>system.data/DbProviderFactories</c> section and set the <c>description</c> attribute
    /// to the invariant name of the provider to wrap. <see cref="DbProviderFactories.GetFactory(string)"/> then returns
    /// a tracing factory that wraps that provider. Only one entry of this type is supported.
    /// </remarks>
    public static class ConfiguredTracingProviderFactory
    {
        /// <summary>
        /// Gets the tracing provider factory that wraps the provider specified in the configuration file.
        /// </summary>
        /// <remarks>
        /// The instance is created on first access with <see cref="DataAccessTrace.DefaultOptions"/>.
        /// If the configuration is invalid, every access throws <see cref="TypeInitializationException"/>
        /// (wrapped in <see cref="System.Reflection.TargetInvocationException"/> by <see cref="DbProviderFactories"/>)
        /// whose inner exception describes the cause.
        /// </remarks>
        public static readonly TracingProviderFactory Instance = InstanceCreator.Create(DbProviderFactories.GetFactoryClasses(), DbProviderFactories.GetFactory);

        // .NET Framework では静的メソッドの呼び出しでも型の初期化 (Instance の作成) が走ることがあるため、
        // テストから Instance を作らずに呼び出せるよう、別の型に分ける。
        internal static class InstanceCreator
        {
            // テストでグローバルのプロバイダーテーブルを使わずに確認できるよう、テーブルとファクトリーの取得方法を引数で受け取る。
            internal static TracingProviderFactory Create(DataTable providerTable, Func<string, DbProviderFactory> getFactory)
            {
                var row = FindConfiguredRow();
                var name = row["Name"];
                if (row["Description"] is not string { Length: > 0 } innerInvariantName)
                    throw new InvalidOperationException($"The description of the DbProviderFactories entry '{name}' must be the invariant name of the provider to wrap.");

                // 自分自身を指定すると、初期化中の Instance (null) を取得することになり、原因の分かりにくい例外になるため先に確認する。
                if (string.Equals(innerInvariantName, row["InvariantName"] as string, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"The description of the DbProviderFactories entry '{name}' must not refer to the entry itself.");

                DbProviderFactory innerFactory;
                try
                {
                    innerFactory = getFactory(innerInvariantName);
                }
                catch (Exception ex)
                {
                    // GetFactory の例外はプロバイダー名を含まないため、どの設定が原因かが分かるように包む。
                    throw new InvalidOperationException($"Failed to get the provider '{innerInvariantName}' specified in the description of the DbProviderFactories entry '{name}'.", ex);
                }

                // ReplaceDbProviderFactoriesWithTracingProviders で置き換え済みのファクトリーは、そのまま使う。
                return innerFactory as TracingProviderFactory ?? new TracingProviderFactory(innerFactory);

                DataRow FindConfiguredRow()
                {
                    var rows = providerTable.Rows.Cast<DataRow>().Where(IsConfiguredRow).ToList();
                    return rows.Count switch
                    {
                        1 => rows[0],
                        0 => throw new InvalidOperationException($"No DbProviderFactories entry with the type '{typeof(ConfiguredTracingProviderFactory).FullName}' was found."),
                        _ => throw new InvalidOperationException($"Multiple DbProviderFactories entries with the type '{typeof(ConfiguredTracingProviderFactory).FullName}' were found: "
                            + string.Join(", ", rows.Select(r => r["Name"].ToString()).ToArray())),
                    };
                }

                static bool IsConfiguredRow(DataRow row)
                {
                    // 無関係なプロバイダーのアセンブリを読み込まないよう、型名で絞り込んでから型を解決する。
                    // アセンブリ名のない型名は DbProviderFactories (System.Data) からは解決できないため、対象にしない。
                    if (row["AssemblyQualifiedName"] is not string typeName)
                        return false;
                    int comma = typeName.IndexOf(',');
                    return comma >= 0
                        && typeName.Substring(0, comma).Trim() == typeof(ConfiguredTracingProviderFactory).FullName
                        && Type.GetType(typeName) == typeof(ConfiguredTracingProviderFactory);
                }
            }
        }
    }
}
#endif
