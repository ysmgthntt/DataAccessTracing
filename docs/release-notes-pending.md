# リリースノート反映待ちの文案

`DataAccessTracing.csproj` の `PackageReleaseNotes` は、最後にリリースしたバージョンの内容のまま変更せず、リリース時に次のバージョンの内容へ置き換える。それまでの間、リリースノートに書く必要がある変更の文案をここに置く。反映したら、その項目を削除する。

すべての変更の一覧ではない。リリース時には、前回のタグからのコミットも確認する。

## v1.3.0 の次のバージョン

### 既存のコードの動作が変わるもの

- `TracingProviderFactory` で `ConfiguredTracingProviderFactory` を包むと、`ArgumentException` になる（.NET Framework）。v1.3.0 では例外にならず、同じ操作が 2 回トレースされていた。構成ファイルで置き換えを無効にしている場合は 2 回トレースされていなかったが、設定によって結果が変わらないよう、同じく例外にした。

  ```text
  - Fixed a TracingProviderFactory being allowed to wrap a ConfiguredTracingProviderFactory on .NET Framework, which traced the same operations twice. This now throws ArgumentException, regardless of the configuration file settings. Wrap the original provider factory instead.
  ```

- `OpenConnectionCountThreshold` に 1 を設定すると、`ArgumentOutOfRangeException` になる。v1.3.0 では設定でき、ほかに開いている接続がなくても、接続を 1 つ開くだけで通知されていた。「この数を超えたら通知」と解釈した誤設定であることが多いため、受け付けないようにした。

  ```text
  - OpenConnectionCountThreshold no longer accepts 1, which caused a notification even when only one connection was open. Setting it now throws ArgumentOutOfRangeException. Use 0 to disable the detection, or 2 or greater.
  ```

- `ConfiguredTracingProviderFactory` を使い始めた後に `DataAccessTrace.DefaultOptions` を変更すると、`InvalidOperationException` になる（.NET Framework）。v1.3.0 では例外にならず、変更がそのファクトリーに反映されないだけだった。構成ファイルで置き換えを無効にしている場合は、`DefaultOptions` を使わないため例外にならない。

  ```text
  - Changing DataAccessTrace.DefaultOptions after ConfiguredTracingProviderFactory is first used now throws InvalidOperationException on .NET Framework. Previously, the change was silently ignored by that factory. Change the options before the factory is first used.
  ```

### 追加した機能

- `ConnectionInfo` に `DataSource` と `Database` を追加した。1 つのハンドラーを複数の DB で使うときに、どの DB への接続や SQL かを区別できる。既定のハンドラーの出力は変わらない。

  ```text
  - Added ConnectionInfo.DataSource and ConnectionInfo.Database, which contain the values reported by the provider when the connection was opened.
  ```
