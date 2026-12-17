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

## Getting Started

By default, trace information is written to `System.Diagnostics.Trace`. For example, you can see it in the Visual Studio Output window while debugging.

### .NET

Wrap an existing provider factory with `TracingProviderFactory`. The following example uses `Microsoft.Data.SqlClient`.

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

On .NET 8 or later, you can also wrap a `DbDataSource` with `TracingDataSource`.

### .NET Framework

Call `ReplaceDbProviderFactoriesWithTracingProviders()` before obtaining a factory from `DbProviderFactories`. The registered provider factories are replaced with tracing-enabled wrappers.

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

You can also enable tracing without changing code by registering `ConfiguredTracingProviderFactory` in the configuration file.

## Documentation

See the [README on GitHub](https://github.com/ysmgthntt/DataAccessTracing#readme) for configuration, custom trace handlers, the configuration file on .NET Framework, and [known issues](https://github.com/ysmgthntt/DataAccessTracing/blob/main/docs/known-issues.md).

## Supported Frameworks

- .NET 8 or later
- .NET Standard 2.1
- .NET Framework 3.5 or later

## License

DataAccessTracing is licensed under the [MIT License](https://github.com/ysmgthntt/DataAccessTracing/blob/main/LICENSE.txt).
