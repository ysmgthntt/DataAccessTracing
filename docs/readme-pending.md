# README 反映待ちの文案

internal の実験中の機能は README.md に書かない（`docs/ai/readme.md`）。公開時に README.md へ反映する文案と、公開時の作業をここに置く。反映したら、その機能の節を削除する。

## パラメーター化されていないクエリの検出（UnparameterizedQuery）

### 公開時の作業

- `IsUnparameterizedQueryDetectionEnabled`・`OnUnparameterizedQueryDetected`・`UnparameterizedQueryDetails` の `// 実験中` を外して public（`OnUnparameterizedQueryDetected` は `protected virtual`）にする。
- `DefaultOptionsElement` の `isUnparameterizedQueryDetectionEnabled` のコメントアウトを戻す。
- csproj の `IncludeUnparameterizedQueryDetection`（`IncludeExperimentalFeatures` に連動）と `UNPARAMETERIZED_QUERY_DETECTION` の扱いを決める。
- 下記の文案を README.md に反映する。Features は `src/DataAccessTracing/README.md` にも同じ変更を入れる。

### Features（`README.md` と `src/DataAccessTracing/README.md`）

「Parameter validation」の後に追加する。

```markdown
- **Unparameterized query detection**
  - Detect queries that embed values in the command text instead of passing them as parameters, which can lead to SQL injection.
  - Detection is based on executions of the same query with different literal values.
```

### Configuration（`README.md`）

「Connection and Transaction Detection」の後に節を追加する。

````markdown
### Unparameterized Query Detection

Queries that embed values in the command text instead of passing them as parameters can be vulnerable to SQL injection. Unparameterized query detection helps you find such queries. It is disabled by default.

```csharp
var options = new DataAccessTracingOptions
{
    IsUnparameterizedQueryDetectionEnabled = true
};
var factory = new TracingProviderFactory(SqlClientFactory.Instance, options);
```

A query is detected when a command text with the same shape, with literals replaced by placeholders, is executed again with different literal values:

```sql
SELECT * FROM Orders WHERE CustomerId = 1
SELECT * FROM Orders WHERE CustomerId = 2
```

Commands that pass some values as parameters are also detected when their other literal values differ. Each command shape is reported once through `OnUnparameterizedQueryDetected`. The default handler writes the details to `System.Diagnostics.Trace`, and does not throw an exception even when `ThrowOnValidationFailure` is `true`, because values may be embedded intentionally.

> [!IMPORTANT]
> Not being detected does not mean that a query is safe from SQL injection. Only literal values that differ between executions are detected, so queries executed only once, or queries whose shape is changed by the embedded text, are not detected. Pass values from user input as parameters.

Command shapes are tracked **per `TracingProviderFactory` or `TracingDataSource` instance**, in the same way as open connections are counted.
````

### Tracing Options の表（`README.md`）

`OpenConnectionCountThreshold` の行の後に追加する。

```markdown
| `IsUnparameterizedQueryDetectionEnabled` | `false` | See [Unparameterized Query Detection](#unparameterized-query-detection). |
```

### Custom Trace Handler の表（`README.md`）

`OnInvalidParameterDetected` の行の後に追加する。

```markdown
| `OnUnparameterizedQueryDetected` | A query that embeds values instead of using parameters is detected. |
```

### 反映しなくてよいもの

- Configuration File: 属性名は「プロパティ名の先頭を小文字にしたもの」という既存の説明で足りる（`isUnparameterizedQueryDetectionEnabled`）。
- Exception Handling: 例外は投げないため、追記しない。
- 文字列での比較（`2` と `2.0`）や上限 10,000 件などの細かい仕様は、XML ドキュメントコメントに記載済み。
