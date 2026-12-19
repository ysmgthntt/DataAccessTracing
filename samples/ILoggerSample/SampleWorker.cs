using System.Data.Common;
using System.Diagnostics;
using DataAccessTracing.Diagnostics;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ILoggerSample
{
    /// <summary>
    /// Runs a few simulated requests against <see cref="UserRepository"/> and then stops the application.
    /// </summary>
    public sealed class SampleWorker : BackgroundService
    {
        private readonly UserRepository _repository;
        private readonly IConfiguration _configuration;
        private readonly ILogger<SampleWorker> _logger;
        private readonly IHostApplicationLifetime _lifetime;

        public SampleWorker(UserRepository repository, IConfiguration configuration, ILogger<SampleWorker> logger, IHostApplicationLifetime lifetime)
        {
            _repository = repository;
            _configuration = configuration;
            _logger = logger;
            _lifetime = lifetime;
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try
            {
                // An in-memory SQLite database exists only while at least one connection is open.
                // This connection is not created through the tracing factory, so it is not reported as unused.
                using var keepAlive = new SqliteConnection(_configuration.GetConnectionString("Sample"));
                keepAlive.Open();

                HandleRequest("Setup", () =>
                {
                    _repository.CreateSchema();
                    _repository.AddUser("Alice", "s3cr3t");
                });

                HandleRequest("FindUser", () =>
                {
                    List<long> ids = _repository.FindIdsByName("Alice");
                    _logger.LogInformation("Found {UserCount} user(s).", ids.Count);
                });

                HandleRequest("UnusedCommand", _repository.CreateUnusedCommand);

                HandleRequest("UnreferencedParameter", () =>
                {
                    try
                    {
                        _repository.CountUsersWithUnreferencedParameter();
                    }
                    catch (InvalidParameterException ex)
                    {
                        _logger.LogInformation("Caught expected validation exception: {Message}", ex.Message);
                    }
                });

                HandleRequest("MissingTable", () =>
                {
                    try
                    {
                        _repository.QueryMissingTable();
                    }
                    catch (DbException ex)
                    {
                        // The exception and command text are already logged by LoggerTraceHandler (TraceCommandExceptions),
                        // so only the message is logged here to avoid logging the exception twice.
                        _logger.LogInformation("Caught expected database exception: {Message}", ex.Message);
                    }
                });
            }
            finally
            {
                _lifetime.StopApplication();
            }

            return Task.CompletedTask;

            // Simulates an incoming request; in ASP.NET Core, the framework creates the Activity and scope for each request.
            // Every log entry written inside, including those from LoggerTraceHandler, carries the RequestName scope
            // and the TraceId/SpanId of the Activity. Detections raised later on a timer (e.g. long open connections)
            // carry those of the request that opened the connection, because the timer captures the execution context.
            // Dispose leaks detected by a finalizer carry neither.
            void HandleRequest(string requestName, Action action)
            {
                using var activity = new Activity(requestName);
                activity.Start();
                using IDisposable? scope = _logger.BeginScope("Request: {RequestName}", requestName);
                action();
            }
        }
    }
}
