using System.Data.Common;
using DataAccessTracing;
using ILoggerSample;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// Use the output directory as the content root so that appsettings.json is found
// regardless of the current directory (e.g. "dotnet run --project samples/ILoggerSample").
HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});

// Log levels, the JSON formatter, and scopes are configured in the "Logging" section of appsettings.json.
// Attach the TraceId and SpanId of the current Activity to every log entry.
builder.Logging.Configure(options =>
    options.ActivityTrackingOptions = ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId);

builder.Services.AddSingleton<LoggerTraceHandler>();
builder.Services.AddSingleton(services => new DataAccessTracingOptions
{
    TraceHandler = services.GetRequiredService<LoggerTraceHandler>(),
    IsParameterValidationEnabled = true,
});
builder.Services.AddSingleton<DbProviderFactory>(services =>
    new TracingProviderFactory(SqliteFactory.Instance, services.GetRequiredService<DataAccessTracingOptions>()));
builder.Services.AddSingleton<UserRepository>();
builder.Services.AddHostedService<SampleWorker>();

using IHost host = builder.Build();
await host.RunAsync();
