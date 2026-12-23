# DataAccessTracing

**DataAccessTracing** is a .NET library that provides tracing and diagnostics for ADO.NET operations.

It helps you understand how your application uses database connections and commands by tracing SQL execution, monitoring object lifetimes, and detecting potential programming mistakes.

## Features

- **SQL execution tracing**
  - Trace SQL commands executed through ADO.NET.
  - Retrieve command text with parameter values expanded.
  - Retrieve the expanded command text with line breaks inserted for readability.
  - Mask sensitive parameter values, such as passwords, in the expanded command text.
  - Measure command execution time and obtain the number of affected records.
  - Capture exceptions raised during command execution.

- **Connection and transaction tracing**
  - Monitor connection open and close operations.
  - Measure connection lifetime.
  - Detect connections that remain open longer than a specified threshold.
  - Detect when the number of simultaneously open connections reaches a specified threshold.
  - Trace transaction begin, commit, and rollback operations.
  - Detect transactions that are not completed within a specified threshold.
  - Detect transactions that are disposed without calling commit or rollback.

- **Object lifetime diagnostics**
  - Detect objects that are not disposed properly.
  - Detect objects that are created but never used.
  - Supports connections, transactions, commands, batches, data readers, data adapters, and command builders.

- **Parameter validation**
  - Detect parameters that are not referenced in the command text.
  - Detect duplicated parameter names.
  - Receive detailed information about invalid parameters.
  - Suppress validation for specific command texts or caller methods.

- **Easy integration**
  - Wrap an existing `DbProviderFactory`, or a `DbDataSource` on .NET 8 or later.
  - On .NET Framework, replace the provider factories registered in `DbProviderFactories`.
  - On .NET Framework, enable tracing and configure its settings in the configuration file, without changing code.

- **Customizable trace handling**
  - Implement a custom `DataAccessTraceHandler` to handle tracing events.
  - Use the default handler or provide your own implementation.

## Installation

Install DataAccessTracing from NuGet.

Using the .NET CLI:

```bash
dotnet add package DataAccessTracing
```

Using the Package Manager Console:

```powershell
Install-Package DataAccessTracing
```

## Getting Started

DataAccessTracing works by wrapping an existing `DbProviderFactory` with `TracingProviderFactory`, or a `DbDataSource` with `TracingDataSource` on .NET 8 or later.

The wrapped provider continues to create the underlying ADO.NET objects, while DataAccessTracing adds tracing and diagnostic capabilities.

By default, trace information is written to `System.Diagnostics.Trace` by `DefaultDataAccessTraceHandler`. For example, you can see it in the Visual Studio Output window while debugging.

### .NET

In .NET, you can create a `TracingProviderFactory` directly.

The following example uses `Microsoft.Data.SqlClient`.

```csharp
using System.Data.Common;
using Microsoft.Data.SqlClient;
using DataAccessTracing;

DbProviderFactory factory = new TracingProviderFactory(SqlClientFactory.Instance);

using DbConnection connection = factory.CreateConnection();
connection.ConnectionString = "...";
connection.Open();

// Execute database operations as usual.
```

You can also specify a custom trace handler when creating the factory (see [Custom Trace Handler](#custom-trace-handler)).

```csharp
DbProviderFactory factory = new TracingProviderFactory(SqlClientFactory.Instance, new MyTraceHandler());
```

### .NET Framework

In .NET Framework, `DbProviderFactories.GetFactory()` can be used to obtain a tracing-enabled provider factory.

First, register the provider in your application's configuration file (`App.config` or `Web.config`) as usual.

Then call `ReplaceDbProviderFactoriesWithTracingProviders()` before obtaining the factory.

```csharp
using System.Data.Common;
using DataAccessTracing;

DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders();

DbProviderFactory factory = DbProviderFactories.GetFactory("System.Data.SqlClient");

using DbConnection connection = factory.CreateConnection();
connection.ConnectionString = "...";
connection.Open();

// Execute database operations as usual.
```

`ReplaceDbProviderFactoriesWithTracingProviders()` replaces the registered provider factories with tracing-enabled wrappers.

#### Without Code Changes

If your application obtains the factory with `DbProviderFactories.GetFactory()` using the `providerName` of a connection string, you can enable tracing only by editing the configuration file. Register `ConfiguredTracingProviderFactory` in `DbProviderFactories`, set its `description` attribute to the invariant name of the provider to wrap, and use its invariant name as the `providerName`.

```xml
<configuration>
  <system.data>
    <DbProviderFactories>
      <add name="Tracing SqlClient Data Provider"
           invariant="DataAccessTracing.SqlClient"
           description="System.Data.SqlClient"
           type="DataAccessTracing.ConfiguredTracingProviderFactory, DataAccessTracing" />
    </DbProviderFactories>
  </system.data>
  <connectionStrings>
    <add name="Main" providerName="DataAccessTracing.SqlClient" connectionString="..." />
  </connectionStrings>
</configuration>
```

`DbProviderFactories.GetFactory("DataAccessTracing.SqlClient")` then returns a tracing-enabled factory that wraps the `System.Data.SqlClient` provider. The `type` attribute must include the assembly name (`DataAccessTracing`). The settings come from `DataAccessTrace.DefaultOptions`, which can also be configured in the configuration file (see [Configuration File](#configuration-file)). To change them in code, do so before the first `GetFactory` call for this provider; changing them afterwards throws an `InvalidOperationException`.

Only one `ConfiguredTracingProviderFactory` entry can be registered, so only one provider can be wrapped this way. To trace several providers, use `ReplaceDbProviderFactoriesWithTracingProviders()`. Both can be disabled temporarily in the configuration file (see [Configuration File](#configuration-file)).

> [!NOTE]
> If the entry is invalid, for example when the `description` does not name a registered provider, every call to `GetFactory()` throws an exception until the application restarts. The cause is described in the inner exceptions.

### DbDataSource

On .NET 8 or later, you can wrap an existing `DbDataSource` directly with `TracingDataSource`, without using a `TracingProviderFactory`. For example, with Npgsql:

```csharp
using DataAccessTracing;
using Npgsql;

var innerDataSource = NpgsqlDataSource.Create(connectionString);
using var dataSource = new TracingDataSource(innerDataSource, new MyTraceHandler());

using var command = dataSource.CreateCommand("SELECT 1");
var result = command.ExecuteScalar();
```

The supplied trace handler receives events for operations performed through the data source. If the handler argument is omitted, the trace handler of `DataAccessTrace.DefaultOptions` is used, and the other settings also come from `DataAccessTrace.DefaultOptions`. To configure them per data source, pass `DataAccessTracingOptions` instead (see [Tracing Options](#tracing-options)).

Disposing `TracingDataSource` also disposes the wrapped data source. Data sources are checked for disposal leaks, but not for being unused.

## Configuration

### Default Trace Handler

You can set the default trace handler for tracing-enabled provider factories.

```csharp
DataAccessTrace.DefaultOptions.TraceHandler = new MyTraceHandler();
```

For factories created directly with `new TracingProviderFactory(...)`, you can specify a trace handler in the constructor instead.

### Parameter Validation

Parameter validation can be enabled by default for tracing-enabled provider factories.

```csharp
DataAccessTrace.DefaultOptions.IsParameterValidationEnabled = true;
```

You can also configure parameter validation individually for each `TracingProviderFactory`.

```csharp
var options = new DataAccessTracingOptions
{
    IsParameterValidationEnabled = true
};
var factory = new TracingProviderFactory(SqlClientFactory.Instance, options);
```

Parameter validation detects problems such as:

- Parameters that are not referenced in the command text, or excess parameters in positional modes.
- Multiple parameters with the same name in named mode or stored procedures.

Validation checks parameter names against the command text without parsing SQL, so names that appear only in comments or literals are treated as referenced. For stored procedures, only duplicate names are checked.

When an invalid parameter is detected, the trace handler is notified through `OnInvalidParameterDetected`. The default handler writes the details to `System.Diagnostics.Trace` and throws an `InvalidParameterException` unless `ThrowOnValidationFailure` is `false` (see [Exception Handling](#exception-handling)).

### Validation Suppression

If a command text is reported by validation but cannot be fixed immediately, you can suppress the notifications by specifying the hash of the command text or the caller method.

```csharp
DataAccessTrace.DefaultOptions.ValidationSuppressedCommandTextHashes =
[
    "3f9a1c2e7b0d4a51",                       // All reasons
    "8c41d0b7e29f6a13:MissingInCommandText",  // Only the specified reason
    "8c41d0b7e29f6a13:DuplicateParameterName",
];
```

The hash is shown as `CommandText hash: ...` in the message of `InvalidParameterException` and in the output of `DefaultDataAccessTraceHandler`. Each value is a hash, which suppresses all reasons, or a hash and an `InvalidParameterReason` name separated by a colon. Changing the command text changes its hash, so the suppression no longer applies after the command text is fixed.

To suppress the notifications for the command texts executed from a method, specify the method in `ValidationSuppressedCallerMethods`.

```csharp
DataAccessTrace.DefaultOptions.ValidationSuppressedCallerMethods =
[
    "MyApp.OrderRepository.GetOrders",                       // All reasons
    "MyApp.OrderRepository.FindOrder:MissingInCommandText",  // Only the specified reason
];
```

Each value is a method name qualified with its type name, as written after `Caller:` by `DefaultDataAccessTraceHandler`, optionally followed by a colon and a reason name.

### Connection and Transaction Detection

You can detect connections that remain open too long (for example, when `Close()` is never called), too many simultaneously open connections, and transactions that are not completed within a threshold. Each detection is disabled by default.

```csharp
var options = new DataAccessTracingOptions
{
    LongOpenConnectionThreshold = TimeSpan.FromMinutes(5),
    OpenConnectionCountThreshold = 50,
    LongRunningTransactionThreshold = TimeSpan.FromSeconds(30)
};
var factory = new TracingProviderFactory(SqlClientFactory.Instance, options);
```

`OpenConnectionCountThreshold` is the number of connections at which the notification is made, not the number of connections allowed. It must be `0` (disabled) or `2` or greater; for example, `2` detects a second connection opened while another one is open.

The trace handler is notified through `OnLongOpenConnectionDetected`, `OnTooManyOpenConnectionsDetected`, and `OnLongRunningTransactionDetected`. The long open connection and long running transaction notifications are made on a thread pool thread, so a custom trace handler must be thread-safe. `ConnectionInfo.OpenMethod` contains the method that called `Open()`, which helps locate code that leaves the connection open.

> [!NOTE]
> Open connections are counted **per `TracingProviderFactory` or `TracingDataSource` instance**, not for the whole process. A data source created by a tracing factory shares the factory's count, and the factories registered by `ReplaceDbProviderFactoriesWithTracingProviders()` are shared per provider. However, if your code creates a new `TracingProviderFactory` each time, each instance counts only its own connections.

### Tracing Options

Use `DataAccessTracingOptions` to configure the tracing settings of a `TracingProviderFactory` or `TracingDataSource` together:

```csharp
var options = new DataAccessTracingOptions
{
    TraceHandler = new MyTraceHandler(),
    IsParameterValidationEnabled = true,
    IsParameterInfoValueMaskingEnabled = true,
    LongOpenConnectionThreshold = TimeSpan.FromMinutes(5)
};
// Add to the default values.
options.SensitiveParameterNameKeywords = [.. options.SensitiveParameterNameKeywords, "email", "ssn"];
options.StackTraceExcludedNamespacePrefixes = [.. options.StackTraceExcludedNamespacePrefixes, "MyInfrastructure."];
var factory = new TracingProviderFactory(SqlClientFactory.Instance, options);
// On .NET 8 or later:
// using var dataSource = new TracingDataSource(innerDataSource, options);
```

| Property | Default | Description |
| --- | --- | --- |
| `TraceHandler` | `DefaultDataAccessTraceHandler` | The trace handler that receives notifications. Cannot be null. |
| `IsParameterValidationEnabled` | `false` | Whether parameter validation is performed. See [Parameter Validation](#parameter-validation). |
| `ParameterBindingMode` | `Named` | How parameters are matched to placeholders for expansion and validation: `Named` (case-insensitive), `NamedCaseSensitive` (for providers such as SQLite), `Positional` (`?`), or `OraclePositional` (`:name`). It does not change the provider's binding behavior. |
| `SensitiveParameterNameKeywords` | `password`, `pwd`, `secret`, `token`, etc. | Parameters whose names contain these keywords have their values masked as `'***'` in the expanded command text. |
| `IsParameterInfoValueMaskingEnabled` | `false` | Whether sensitive values are also masked in `GetParameters()`. |
| `ValidationSuppressedCommandTextHashes` | Empty | See [Validation Suppression](#validation-suppression). |
| `ValidationSuppressedCallerMethods` | Empty | See [Validation Suppression](#validation-suppression). |
| `StackTraceExcludedNamespacePrefixes` | `System.`, `Microsoft.` | Namespace prefixes skipped when determining the caller and creation methods. |
| `IsCallerMethodCaptureEnabled` | `true` | Whether the caller and creation methods are captured from the stack trace. Set to `false` to avoid this cost. |
| `IsAsyncCallerMethodResolutionEnabled` | `false` | Whether methods captured in async methods are resolved to the async methods instead of `MoveNext`. |
| `LongOpenConnectionThreshold` | `TimeSpan.Zero` (disabled) | See [Connection and Transaction Detection](#connection-and-transaction-detection). |
| `LongRunningTransactionThreshold` | `TimeSpan.Zero` (disabled) | See [Connection and Transaction Detection](#connection-and-transaction-detection). |
| `OpenConnectionCountThreshold` | `0` (disabled) | See [Connection and Transaction Detection](#connection-and-transaction-detection). |

The Default column shows the initial values of `DataAccessTrace.DefaultOptions`. These settings are used by tracing provider factories and data sources created without `DataAccessTracingOptions`, including the factories registered by `ReplaceDbProviderFactoriesWithTracingProviders()`. When only a trace handler is passed to the constructor, the other settings also come from `DataAccessTrace.DefaultOptions`.

To change the settings for all of them, set the properties of `DataAccessTrace.DefaultOptions` before calling `ReplaceDbProviderFactoriesWithTracingProviders()`. Setting them afterwards throws an `InvalidOperationException`.

```csharp
DataAccessTrace.DefaultOptions.IsCallerMethodCaptureEnabled = false;
DataAccessTrace.DefaultOptions.LongOpenConnectionThreshold = TimeSpan.FromMinutes(5);
DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders();
```

A new `DataAccessTracingOptions` instance starts with the current values of `DataAccessTrace.DefaultOptions`, so only the properties you set differ from the defaults.

Options are copied when the tracing object is created, so later changes to the options instance do not affect it. A data source created by a tracing factory uses the factory's settings.

### Configuration File

On .NET Framework, tracing can be configured in the `dataAccessTracing` section of the configuration file. Register the section in `configSections` with the name `dataAccessTracing`.

```xml
<configuration>
  <configSections>
    <section name="dataAccessTracing"
             type="DataAccessTracing.Configuration.DataAccessTracingSection, DataAccessTracing" />
  </configSections>
  <dataAccessTracing>
    <defaultOptions
        isParameterValidationEnabled="true"
        longOpenConnectionThreshold="00:05:00"
        openConnectionCountThreshold="50">
      <traceHandler type="MyApp.MyTraceHandler, MyApp" logDirectory="C:\Logs" />
      <sensitiveParameterNameKeywords additional="email" />
      <validationSuppressedCommandTextHashes>
        <add hash="3f9a1c2e7b0d4a51" />
        <add hash="8c41d0b7e29f6a13" reason="MissingInCommandText" />
      </validationSuppressedCommandTextHashes>
    </defaultOptions>
    <defaultDataAccessTraceHandler throwOnValidationFailure="false" />
  </dataAccessTracing>
</configuration>
```

Each part of the section applies to a different scope:

| Part | Applies to |
| --- | --- |
| `isDbProviderFactoriesReplacementEnabled` attribute | Tracing through `DbProviderFactories` (see [Disabling Replacement](#disabling-replacement)) |
| `defaultOptions` element | `DataAccessTrace.DefaultOptions` |
| `defaultDataAccessTraceHandler` element | Every `DefaultDataAccessTraceHandler` (see [Trace Handler](#trace-handler)) |

#### Default Options

Each attribute and child element of the `defaultOptions` element corresponds to a property in [Tracing Options](#tracing-options), with the first letter in lowercase (for example, `isParameterValidationEnabled` for `IsParameterValidationEnabled`). Only the specified settings are applied; the others keep their default values.

- `parameterBindingMode` is the name of a `ParameterBindingMode` value, such as `Positional`.
- `longOpenConnectionThreshold` and `longRunningTransactionThreshold` are `TimeSpan` values (`hh:mm:ss`), and `openConnectionCountThreshold` is an integer.
- `sensitiveParameterNameKeywords` and `stackTraceExcludedNamespacePrefixes` are child elements with comma-separated list attributes: `values` replaces the defaults, and `additional` adds items to them.
- `validationSuppressedCommandTextHashes` and `validationSuppressedCallerMethods` are child elements that accept `<add>`, `<remove>`, and `<clear />` items. Each `<add>` item specifies `hash` or `method`, with an optional `reason` attribute.

The values can still be changed in code before calling `ReplaceDbProviderFactoriesWithTracingProviders()`.

#### Trace Handler

The `traceHandler` element inside the `defaultOptions` element specifies the trace handler of `DataAccessTrace.DefaultOptions`. `type` is the assembly-qualified name of a `DataAccessTraceHandler` subclass with a public parameterless constructor, and the other attributes set public properties of the handler, with the first letter in lowercase (for example, `logDirectory` for `LogDirectory`).

The `defaultDataAccessTraceHandler` element specifies the initial property values of every `DefaultDataAccessTraceHandler`, including instances created in code and instances of derived classes. To change only the handler of `DataAccessTrace.DefaultOptions`, specify the property in the `traceHandler` element instead; its attributes take precedence.

#### Disabling Replacement

To temporarily stop tracing through `DbProviderFactories` without changing code, set `isDbProviderFactoriesReplacementEnabled` to `false`. The default is `true`.

```xml
<dataAccessTracing isDbProviderFactoriesReplacementEnabled="false" />
```

When it is `false`, `ReplaceDbProviderFactoriesWithTracingProviders()` does not replace the registered provider factories, and `ConfiguredTracingProviderFactory` delegates directly to the wrapped provider. A `TracingProviderFactory` or `TracingDataSource` created in code is not affected.

## Custom Trace Handler

To customize how tracing events are handled, derive from `DataAccessTraceHandler` and override the methods you need. To keep the default output of `DefaultDataAccessTraceHandler` and change only part of it, derive from `DefaultDataAccessTraceHandler` instead.

```csharp
using System.Diagnostics;
using DataAccessTracing.Diagnostics;

public class MyTraceHandler : DataAccessTraceHandler
{
    protected override void OnConnectionOpened(ConnectionInfo info)
    {
        // Called when a connection is opened.
    }

    protected override void OnConnectionClosed(ConnectionInfo info)
    {
        // Called when a connection is closed.
    }

    protected override void OnCommandExecuting(CommandExecutionInfo info)
    {
        // Called before a command is executed.
    }

    protected override void OnCommandExecuted(CommandExecutionInfo info)
    {
        // Called after a command is executed.
        // For example, report slow commands by checking the execution time.
        if (info.Duration > TimeSpan.FromSeconds(10))
            Trace.WriteLine($"Slow command ({info.Duration}): {info.CommandText}");
    }

    protected override void OnCommandException(CommandExecutionInfo info)
    {
        // Called when command execution fails.
    }
}
```

`DataAccessTraceHandler` provides virtual methods for various tracing and diagnostic events. You only need to override the methods relevant to your application.

For reader executions, `CommandExecutionInfo.Duration` does not include the time spent reading rows; use `DataReaderInfo.Duration` in `OnDataReaderClosed` to check it.

When a trace handler is shared by multiple databases, use `ConnectionInfo.DataSource` and `ConnectionInfo.Database` to tell them apart. `CommandExecutionInfo` and `TransactionInfo` also provide `ConnectionInfo`. The values are those reported by the provider, so their content differs between providers.

Available events include:

| Method | Description |
|---|---|
| `OnConnectionOpened` | A connection is opened. |
| `OnConnectionClosed` | A connection is closed. |
| `OnBeginTransaction` | A transaction begins. |
| `OnCommitTransaction` | A transaction is committed. |
| `OnRollbackTransaction` | A transaction is rolled back. |
| `OnCommandExecuting` | Before a command is executed. |
| `OnCommandExecuted` | After a command is executed. |
| `OnCommandException` | A command execution fails. |
| `OnBatchExecuting` | Before a batch is executed. (.NET 8 or later) |
| `OnBatchExecuted` | After a batch is executed successfully. (.NET 8 or later) |
| `OnBatchException` | A batch execution fails. (.NET 8 or later) |
| `OnDataReaderClosed` | A data reader is closed. |
| `OnUnusedObjectDetected` | An object is detected as unused. |
| `OnDisposeLeakDetected` | An object is detected as not properly disposed. |
| `OnLongOpenConnectionDetected` | A connection remains open longer than the configured threshold. |
| `OnLongRunningTransactionDetected` | A transaction is not completed within the configured threshold. |
| `OnUncompletedTransactionDetected` | A transaction is disposed without calling commit or rollback. Not reported by `DefaultDataAccessTraceHandler`. |
| `OnTooManyOpenConnectionsDetected` | The number of open connections reaches the configured threshold. |
| `OnInvalidParameterDetected` | Invalid command parameters are detected. |
| `OnDiagnosticMessage` | The library reports a diagnostic message. |

By default, the batch executing and executed events call the corresponding command event for each command. The batch exception event calls `OnCommandException` for the first command only, or does not call it if the batch is empty. Override the batch methods to handle each batch as a whole instead.

Data adapter updates with `UpdateBatchSize` other than 1 are not traced; `OnCommandExecuting`, `OnCommandExecuted`, and `OnCommandException` are not called for those commands, and parameter validation is not performed for them.

## Exception Handling

When parameter validation is enabled and `DefaultDataAccessTraceHandler` is used, an `InvalidParameterException` is thrown if invalid parameters are detected.

The exception provides details about the command execution and the invalid parameters.

```csharp
try
{
    // Execute database operations.
}
catch (InvalidParameterException ex)
{
    var executionInfo = ex.ExecutionInfo;
    var invalidParameters = ex.InvalidParameters;
    var reason = ex.Reason;
}
```

To write validation problems to `System.Diagnostics.Trace` without throwing exceptions so that command execution continues, set `DefaultDataAccessTraceHandler.ThrowOnValidationFailure` to `false` (the default is `true`):

```csharp
DataAccessTrace.DefaultOptions.TraceHandler = new DefaultDataAccessTraceHandler
{
    ThrowOnValidationFailure = false
};
```

On .NET Framework, this can also be changed in the configuration file with the `throwOnValidationFailure` attribute of `defaultDataAccessTraceHandler` or `traceHandler` (see [Trace Handler](#trace-handler)). The property can also be changed while the application is running, for example by keeping a reference to the handler.

## Supported Frameworks

DataAccessTracing targets the following frameworks:

- .NET 8 or later
- .NET Standard 2.1
- .NET Framework 3.5 or later

Note that .NET Framework does not support .NET Standard 2.1.

## Known Issues

Some libraries, such as Dapper, behave differently when used with DataAccessTracing. See [Known Issues](docs/known-issues.md) for details and workarounds.

## Acknowledgements

The design and implementation of DataAccessTracing were inspired in part by [Glimpse](https://github.com/Glimpse/Glimpse), an open-source diagnostics platform for .NET.

Glimpse was a valuable technical reference for understanding ADO.NET provider wrapping and database connection monitoring techniques.

Glimpse is licensed under the [Apache License 2.0](https://www.apache.org/licenses/LICENSE-2.0).

## Documentation

This documentation was prepared with assistance from AI.

## License

DataAccessTracing is licensed under the [MIT License](LICENSE.txt).
