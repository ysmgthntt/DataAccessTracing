# Known Issues

This page lists known limitations of DataAccessTracing, and issues that occur when it is combined with other libraries.

## Provider-specific types and features

DataAccessTracing wraps the provider's connections, commands, and transactions.
Code that casts them to the provider's own types, such as `SqlConnection`, fails with an `InvalidCastException`.

```csharp
// The connection was created by a traced provider.
using var bulkCopy = new SqlBulkCopy((SqlConnection)connection); // InvalidCastException
```

For this reason, features that require the provider's own types, such as `SqlBulkCopy` (SQL Server) and `NpgsqlConnection.BeginBinaryImport` (PostgreSQL), cannot be used with a traced connection.

**Workaround:** For those operations, use a connection that is not traced, created directly from the provider, such as `new SqlConnection(connectionString)`.
Because it is a separate connection, it cannot use a transaction begun on the traced connection.

## Dapper

Dapper changes some behavior based on the type of the connection or command it receives.
When DataAccessTracing wraps them, Dapper sees `TracingConnection` and `TracingCommand` instead of the provider's own types, so it may behave differently than without tracing.

### Npgsql: array parameters are expanded into lists

Without tracing, Dapper passes an array to Npgsql as a single array parameter.
With tracing, Dapper treats the connection as one that does not support arrays, and expands the array into a list of parameters such as `(@ids1,@ids2)`.

| Command text | Without tracing | With tracing |
|---|---|---|
| `WHERE Id = ANY(@ids)` | Works | Fails with `42809: op ANY/ALL (array) requires array on right side` |
| `WHERE Id IN @ids` | Fails | Works |

**Cause:** Dapper decides whether arrays are supported by checking whether the connection type name is `NpgsqlConnection`.
See [DapperLib/Dapper#1318](https://github.com/DapperLib/Dapper/issues/1318).

**Workaround:**

- Use `IN @ids` for connections created through DataAccessTracing.
- If you need `= ANY(@ids)`, run that query on a connection that is not traced.

This applies only to Dapper. When you add an array parameter to a command yourself, it is passed to Npgsql as is, and `= ANY(@ids)` works with tracing.

### Oracle (ODP.NET): parameters are bound by position

Without tracing, Dapper sets `OracleCommand.BindByName` to `true`, so parameters are bound by name.
With tracing, `TracingCommand` has no `BindByName` property, so Dapper cannot set it, and parameters are bound by position.
Because Dapper adds parameters in the order the properties are declared, values may be bound to the wrong placeholders.

**Workaround:** Enable name binding in ODP.NET itself, before creating commands. Commands created from a connection inherit its setting.

- Set `OracleConfiguration.BindByName = true` at application startup, before any connection is opened.
  See [OracleConfiguration Class](https://docs.oracle.com/en/database/oracle/oracle-database/26/odpnt/OracleConfigurationClass.html).
- On .NET Framework, set `BindByName` in the `<oracle.manageddataaccess.client>` section of app.config or web.config.
  See [Oracle Data Provider for .NET, Managed Driver Configuration](https://docs.oracle.com/en/database/oracle/oracle-database/26/odpnt/InstallManagedConfig.html).
- Or set `OracleConnection.BindByName = true` on each connection, for example in a custom `DbProviderFactory` that you wrap with `TracingProviderFactory`.

Set `DataAccessTracingOptions.ParameterBindingMode` to match the actual binding, so that the expanded command text shows the bound values:
`ParameterBindingMode.Named` when name binding is enabled, and `ParameterBindingMode.OraclePositional` otherwise.
