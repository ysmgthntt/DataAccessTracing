# DataAccessTracing

**DataAccessTracing** is a .NET library that provides tracing and diagnostics for ADO.NET operations.

It helps you understand how your application uses database connections and commands by tracing SQL execution, monitoring object lifetimes, and detecting potential programming mistakes.

## Features

- **SQL execution tracing**
  - Trace SQL commands executed through ADO.NET.
  - Retrieve command text with parameter values expanded.
  - Mask sensitive parameter values, such as passwords, in the expanded command text.
  - Measure command execution time and obtain the number of affected records.
  - Capture exceptions raised during command execution.

- **Connection and transaction tracing**
  - Monitor connection open and close operations.
  - Measure connection lifetime.
  - Detect connections that remain open longer than a specified threshold.
  - Trace transaction begin, commit, and rollback operations.

- **Object lifetime diagnostics**
  - Detect objects that are not disposed properly.
  - Detect objects that are created but never used.
  - Supports connections, transactions, commands, batches, data readers, data adapters, and command builders.

- **Parameter validation**
  - Detect parameters that are not referenced in the command text.
  - Detect duplicated parameter names.
  - Receive detailed information about invalid parameters.

- **Easy integration**
  - Wrap an existing `DbProviderFactory`, or a `DbDataSource` on .NET 8 or later.
  - On .NET Framework, replace the provider factories registered in `DbProviderFactories`.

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

When an invalid parameter is detected, the trace handler is notified through `OnInvalidParameterDetected`. The default handler throws an `InvalidParameterException`.

### Long Open Connection Detection

You can detect connections that remain open longer than a threshold, for example when `Close()` is never called after `Open()`.

```csharp
var options = new DataAccessTracingOptions
{
    LongOpenConnectionThreshold = TimeSpan.FromMinutes(5)
};
var factory = new TracingProviderFactory(SqlClientFactory.Instance, options);
```

To apply the threshold to all tracing-enabled provider factories, set `DataAccessTrace.DefaultOptions.LongOpenConnectionThreshold` before calling `ReplaceDbProviderFactoriesWithTracingProviders()`.

Detection is disabled by default (`TimeSpan.Zero`). When a connection is still open after the threshold has elapsed, the trace handler is notified once through `OnLongOpenConnectionDetected`. The notification is made on a thread pool thread, and `ConnectionInfo.Duration` contains the elapsed time so far. `ConnectionInfo.OpenMethod` contains the method that called `Open()` or `OpenAsync()`, which helps locate code that leaves the connection open.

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
| `ParameterBindingMode` | `Named` | How parameters are matched to placeholders for diagnostic expansion and validation: `Named`, `Positional` (`?` placeholders), or `OraclePositional` (Oracle-style `:name` placeholders). It does not change the provider's binding behavior. |
| `SensitiveParameterNameKeywords` | `password`, `pwd`, `secret`, `token`, etc. | Parameters whose names contain any of these keywords (ordinal, case-insensitive) have their values masked as `'***'` in `GetParameterExpandedCommandText()`. Set to an empty collection to disable masking. |
| `IsParameterInfoValueMaskingEnabled` | `false` | Whether the values of sensitive parameters are also masked in `ParameterInfo` returned by `GetParameters()`. |
| `StackTraceExcludedNamespacePrefixes` | `System.`, `Microsoft.` | Namespace prefixes skipped when determining the caller and creation methods from the stack trace (ordinal, case-sensitive). Set to an empty collection to exclude no prefixes. |
| `IsCallerMethodCaptureEnabled` | `true` | Whether the caller and creation methods are captured. Capturing builds a stack trace for each object creation and command execution; set to `false` to avoid this cost. |
| `LongOpenConnectionThreshold` | `TimeSpan.Zero` (disabled) | The time after which a connection that is still open is reported. See [Long Open Connection Detection](#long-open-connection-detection). |

The Default column shows the initial values of `DataAccessTrace.DefaultOptions`. These settings are used by tracing provider factories and data sources created without `DataAccessTracingOptions`, including the factories registered by `ReplaceDbProviderFactoriesWithTracingProviders()`. When only a trace handler is passed to the constructor, the other settings also come from `DataAccessTrace.DefaultOptions`.

To change the settings for all of them, set the properties of `DataAccessTrace.DefaultOptions` before calling `ReplaceDbProviderFactoriesWithTracingProviders()`. Setting them afterwards throws an `InvalidOperationException`.

```csharp
DataAccessTrace.DefaultOptions.IsCallerMethodCaptureEnabled = false;
DataAccessTrace.DefaultOptions.LongOpenConnectionThreshold = TimeSpan.FromMinutes(5);
DataAccessTrace.ReplaceDbProviderFactoriesWithTracingProviders();
```

A new `DataAccessTracingOptions` instance starts with the current values of `DataAccessTrace.DefaultOptions`, so only the properties you set differ from the defaults.

Options are copied when the tracing object is created, so later changes to the options instance do not affect it. A data source created by a tracing factory uses the factory's settings. Passing an untyped null as the second argument is ambiguous between the handler and options overloads; use a typed argument to select one.

## Custom Trace Handler

To customize how tracing events are handled, derive from `DataAccessTraceHandler` and override the methods you need. To keep the default output of `DefaultDataAccessTraceHandler` and change only part of it, derive from `DefaultDataAccessTraceHandler` instead.

```csharp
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
        // You can access execution details through info.
    }

    protected override void OnCommandException(CommandExecutionInfo info)
    {
        // Called when command execution fails.
    }
}
```

`DataAccessTraceHandler` provides virtual methods for various tracing and diagnostic events. You only need to override the methods relevant to your application.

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
| `OnInvalidParameterDetected` | Invalid command parameters are detected. |
| `OnDiagnosticMessage` | The library reports a diagnostic message. |

By default, the batch executing and executed events call the corresponding command event for each command. The batch exception event calls `OnCommandException` for the first command only, or does not call it if the batch is empty. Override the batch methods to handle each batch as a whole instead.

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

## Supported Frameworks

DataAccessTracing targets the following frameworks:

- .NET 8 or later
- .NET Standard 2.1
- .NET Framework 3.5 or later

Note that .NET Framework does not support .NET Standard 2.1.

## Acknowledgements

The design and implementation of DataAccessTracing were inspired in part by [Glimpse](https://github.com/Glimpse/Glimpse), an open-source diagnostics platform for .NET.

Glimpse was a valuable technical reference for understanding ADO.NET provider wrapping and database connection monitoring techniques.

Glimpse is licensed under the [Apache License 2.0](https://www.apache.org/licenses/LICENSE-2.0).

## Documentation

This documentation was prepared with assistance from AI.

## License

DataAccessTracing is licensed under the [MIT License](LICENSE.txt).
