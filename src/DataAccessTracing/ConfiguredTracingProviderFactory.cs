#if NETFRAMEWORK
using System.Data;
using System.Data.Common;
using System.Security;
using System.Security.Permissions;
using DataAccessTracing.Configuration;

namespace DataAccessTracing
{
    /// <summary>
    /// A provider factory registered in the <c>DbProviderFactories</c> section of the configuration file to trace another provider.
    /// </summary>
    /// <remarks>
    /// Register this type in the <c>system.data/DbProviderFactories</c> section and set the <c>description</c> attribute
    /// to the invariant name of the provider to wrap. The factory delegates to a <see cref="TracingProviderFactory"/> that wraps the provider,
    /// or to the provider itself when the <c>isDbProviderFactoriesReplacementEnabled</c> attribute of the <c>dataAccessTracing</c> section is <see langword="false"/>.
    /// Only one entry of this type is supported.
    /// </remarks>
    public sealed class ConfiguredTracingProviderFactory : DbProviderFactory
    {
        // DbProviderFactories は Instance フィールドの宣言型が DbProviderFactory の派生型であることを要求するため、
        // トレースの有無でラップ前のプロバイダーを返し分けられるよう、委譲するこの型にする。

        /// <summary>
        /// Gets the factory that delegates to the provider specified in the configuration file.
        /// </summary>
        /// <remarks>
        /// The instance is created on first access with <see cref="DataAccessTrace.DefaultOptions"/>, which can no longer be changed afterwards.
        /// If the configuration is invalid, every access throws <see cref="TypeInitializationException"/>
        /// (wrapped in <see cref="System.Reflection.TargetInvocationException"/> by <see cref="DbProviderFactories"/>)
        /// whose inner exception describes the cause.
        /// </remarks>
        public static readonly ConfiguredTracingProviderFactory Instance = CreateInstance();

        private static ConfiguredTracingProviderFactory CreateInstance()
        {
            var target = InstanceCreator.Create(
                DbProviderFactories.GetFactoryClasses(), DbProviderFactories.GetFactory, DataAccessTracingSection.IsDbProviderFactoriesReplacementEnabledInConfiguration);
            // 作成後の DefaultOptions の変更が黙って無視されないよう、変更を禁止する。置き換えが無効でラップ前のプロバイダーを使う場合は DefaultOptions を使わないため、禁止しない。
            // テストから InstanceCreator.Create を呼んでもプロセス全体の DefaultOptions を凍結しないよう、 Create の中ではなくここで行う。
            if (target is TracingProviderFactory)
                DataAccessTrace.MarkConfiguredFactoryCreated();
            return new(target);
        }

        // テストから委譲先を指定して作成するため internal にする。
        internal ConfiguredTracingProviderFactory(DbProviderFactory target)
        {
            Target = target;
        }

        // 委譲先。置き換えが有効なら TracingProviderFactory、無効ならラップ前のプロバイダーのファクトリー。
        internal DbProviderFactory Target { get; }

        /// <inheritdoc />
        public override string ToString() => base.ToString() + ", Target: " + Target.ToString();

        /// <inheritdoc />
        public override bool CanCreateDataSourceEnumerator => Target.CanCreateDataSourceEnumerator;

        /// <inheritdoc />
        public override DbCommand? CreateCommand() => Target.CreateCommand();

        /// <inheritdoc />
        public override DbCommandBuilder? CreateCommandBuilder() => Target.CreateCommandBuilder();

        /// <inheritdoc />
        public override DbConnection? CreateConnection() => Target.CreateConnection();

        /// <inheritdoc />
        public override DbConnectionStringBuilder? CreateConnectionStringBuilder() => Target.CreateConnectionStringBuilder();

        /// <inheritdoc />
        public override DbDataAdapter? CreateDataAdapter() => Target.CreateDataAdapter();

        /// <inheritdoc />
        public override DbDataSourceEnumerator? CreateDataSourceEnumerator() => Target.CreateDataSourceEnumerator();

        /// <inheritdoc />
        public override DbParameter? CreateParameter() => Target.CreateParameter();

        /// <inheritdoc />
        public override CodeAccessPermission? CreatePermission(PermissionState state) => Target.CreatePermission(state);

        // .NET Framework では静的メソッドの呼び出しでも型の初期化 (Instance の作成) が走ることがあるため、
        // テストから Instance を作らずに呼び出せるよう、別の型に分ける。
        // テストから直接呼ぶため internal にする。
        internal static class InstanceCreator
        {
            // テストでグローバルのプロバイダーテーブルや構成を使わずに確認できるよう、テーブル、ファクトリーの取得方法、トレースの有無を引数で受け取る。
            // 委譲先 (置き換えが有効なら TracingProviderFactory、無効ならラップ前のプロバイダーのファクトリー) を返す。
            internal static DbProviderFactory Create(DataTable providerTable, Func<string, DbProviderFactory> getFactory, bool isReplacementEnabled)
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

                // 置き換えが無効でも、設定の誤りに気付けるよう、ここまでの確認は行う。
                if (!isReplacementEnabled)
                    return innerFactory;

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
