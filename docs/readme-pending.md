# README 反映待ちの文案

internal の実験中の機能は README.md に書かない（`docs/ai/readme.md`）。公開時に README.md へ反映する文案と、公開時の作業をここに置く。反映したら、その機能の節を削除する。

文案は書いた時点の仕様に基づく。公開時には XML ドキュメントコメントと見比べて、仕様の変更を反映する。

## N+1 問題の検出（RepeatedQuery）

`docs-repeated-command` ブランチ（b1145d4）の下書きを、現在の仕様（名称を `RepeatedCommandThreshold` → `RepeatedQueryThreshold`、`DataAccessTraceScope` の追加、リテラルを正規化した形で数える）に合わせて書き直したもの。

### 公開時の作業

- `RepeatedQueryThreshold`・`OnRepeatedQueryDetected`・`RepeatedQueryDetails`・`DataAccessTraceScope` の `// 実験中` を外して public（`OnRepeatedQueryDetected` は `protected internal virtual`、既定のハンドラーは `protected internal override`）にする。
- `DefaultOptionsElement` の `repeatedQueryThreshold` のコメントアウトを戻し、`DataAccessTracingSectionTest` に属性のテストを追加する（現在はテストがない）。
- csproj の `IncludeRepeatedQueryDetection`（`IncludeExperimentalFeatures` に連動）と `REPEATED_QUERY_DETECTION` の扱いを決める。無効時に型だけ残している `DataAccessTraceScope` の空のクラスも合わせて見直す。
- 下記の文案を README.md に反映する。Features は `src/DataAccessTracing/README.md` にも同じ変更を入れる。

### Features（`README.md` と `src/DataAccessTracing/README.md`）

「SQL execution tracing」の最後に追加する。

```markdown
  - Detect the same query executed repeatedly, which may indicate an N+1 query problem.
```

### Configuration（`README.md`）

「Connection and Transaction Detection」の後に節を追加する（UnparameterizedQuery の節も反映する場合は、この節の後に置く）。

````markdown
### Repeated Query Detection

You can detect the same query executed many times, such as once per item in a loop, which often indicates an N+1 query problem.

```csharp
var options = new DataAccessTracingOptions
{
    RepeatedQueryThreshold = 10
};
var factory = new TracingProviderFactory(SqlClientFactory.Instance, options);
```

Detection is disabled by default (`0`); otherwise, the threshold must be `2` or greater. Only queries (`ExecuteReader`, `ExecuteScalar`, and data adapter fills) are counted; `ExecuteNonQuery` and batches are not. Queries are counted by command text with literals replaced by placeholders and `IN` lists folded, so queries that differ only in embedded values or in the number of list items are counted as the same query.

When the count reaches the threshold, the trace handler is notified once through `OnRepeatedQueryDetected`, before the command is executed. `RepeatedQueryDetails.DistinctValueSetCount` contains the approximate number of distinct combinations of values, including parameter values and literals embedded in the command text, which helps tell a query executed for different items from the same query executed again with the same values.

By default, queries are counted per open connection, from when the connection is opened until it is closed. To count queries across connections, such as within a web request, begin a `DataAccessTraceScope`:

```csharp
using (DataAccessTraceScope.Begin("GET /orders"))
{
    await next(context);
}
```

The scope flows to asynchronous code started within it. Commands without a connection, such as those created by a data source, and fills on a closed connection are counted only in a scope. When the start and end of a scope are separate events, such as `BeginRequest` and `EndRequest` in ASP.NET, use `DataAccessTraceScope.Create` together with `DataAccessTraceScope.Resolver`.
````

### Tracing Options の表（`README.md`）

`OpenConnectionCountThreshold` の行の後に追加する。

```markdown
| `RepeatedQueryThreshold` | `0` (disabled) | See [Repeated Query Detection](#repeated-query-detection). |
```

### Configuration File の Default Options（`README.md`）

型の説明の箇条書きで、整数の属性に `repeatedQueryThreshold` を加える。

```markdown
- `longOpenConnectionThreshold` and `longRunningTransactionThreshold` are `TimeSpan` values (`hh:mm:ss`), and `openConnectionCountThreshold` and `repeatedQueryThreshold` are integers.
```

### Custom Trace Handler の表（`README.md`）

`OnTooManyOpenConnectionsDetected` の行の後に追加する。

```markdown
| `OnRepeatedQueryDetected` | The same query is executed the configured number of times. |
```

### 反映しなくてよいもの

- `docs-repeated-command` ブランチの LongRunningTransactionThreshold の下書き（befa1fe）: 現在の README.md の「Connection and Transaction Detection」にすでに反映済み。
- 下書きにあった「値を埋め込んだコマンドは別のコマンドとして数える」: 現在はリテラルを正規化して同じクエリとして数えるため、逆の記述になっている（上の文案で置き換え済み）。
- 閾値の異なるコンテキストの扱い、`ValidationSuppressed*` が適用されないこと、`DistinctValueSetCount` が概算である理由、破棄後のスコープの扱いなどの細かい仕様は、XML ドキュメントコメントに記載済み。
- 数える形の上限（`RepeatedQueryCounter.Capacity` = 10,000 件）は XML ドキュメントコメントにも書いていない。公開時に、UnparameterizedQuery と同様に書くかを検討する。

## パラメーター化されていないクエリの検出（UnparameterizedQuery）

### 公開時の作業

- `IsUnparameterizedQueryDetectionEnabled`・`OnUnparameterizedQueryDetected`・`UnparameterizedQueryDetails` の `// 実験中` を外して public（`OnUnparameterizedQueryDetected` は `protected internal virtual`、既定のハンドラーは `protected internal override`）にする。
- `DefaultOptionsElement` の `isUnparameterizedQueryDetectionEnabled` のコメントアウトを戻し、`DataAccessTracingSectionTest` に属性のテストを追加する（現在はテストがない）。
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

「Connection and Transaction Detection」の後に節を追加する（RepeatedQuery の節も反映する場合は、その節の後に置く）。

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

All command executions are checked, including `ExecuteNonQuery` (such as `INSERT`, `UPDATE`, and `DELETE`) and batches. Commands that pass some values as parameters are also detected when their other literal values differ. Each command shape is reported once through `OnUnparameterizedQueryDetected`. The default handler writes the details to `System.Diagnostics.Trace`, and does not throw an exception even when `ThrowOnValidationFailure` is `true`, because values may be embedded intentionally.

> [!IMPORTANT]
> Not being detected does not mean that a query is safe from SQL injection. Only literal values that differ between executions are detected, so queries executed only once, or queries whose shape is changed by the embedded text, are not detected. Pass values from user input as parameters.

Command shapes are tracked **per `TracingProviderFactory` or `TracingDataSource` instance**, in the same way as open connections are counted.
````

### Tracing Options の表（`README.md`）

`OpenConnectionCountThreshold` の行の後に追加する（RepeatedQuery の行も反映する場合は、その行の後に置く）。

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

## 公開時に検討すること（API レビュー、2026-12-21）

- 「検証」と「検出」の違いを表にまとめる（1 回の実行で判定するか、`ValidationSuppressed*` が効くか、既定のハンドラーで例外になるか）。今は機能ごとの文章と XML コメントに散らばっている。
- コマンドテキスト検証の公開に合わせて、`DefaultDataAccessTraceHandler.ThrowOnCommandTextIssue` を紹介する（既存のコードで試すときに、パラメーター検証は例外のまま、コマンドテキスト検証だけをログで眺められる）。構成ファイルの `throwOnCommandTextIssue` 属性も、Default Trace Handler の表に加える。
- 設定と集計の有効範囲の表は載せない（細かい仕様のため、XML コメントに任せる）。
