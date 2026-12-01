using System.Data.Common;
using System.Diagnostics;
using Dibix.Dapper;
using Dibix.Hosting.Abstractions.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Dibix.Hosting.Abstractions.Data
{
    internal sealed class ScopedDatabaseAccessorFactory : IDatabaseAccessorFactory
    {
        private readonly IDatabaseConnectionResolver _connectionResolver;
        private readonly ILogger _logger;

        public ScopedDatabaseAccessorFactory(IDatabaseConnectionResolver connectionResolver, CreateDatabaseLogger loggerFactory)
        {
            _connectionResolver = connectionResolver;
            _logger = loggerFactory();
        }

        public IDatabaseAccessor Create(DatabaseAccessorOptions options)
        {
            DbConnection connection = _connectionResolver.Resolve();
            return new LoggingDapperDatabaseAccessor(connection, options, _logger);
        }

        private sealed class LoggingDapperDatabaseAccessor : DapperDatabaseAccessor
        {
            private readonly ILogger _logger;
            private readonly Activity? _activity;

            public LoggingDapperDatabaseAccessor(DbConnection connection, DatabaseAccessorOptions options, ILogger logger) : base(connection, options)
            {
                _logger = logger;
                _activity = DatabaseAccessorDiagnostics.StartActivity();
            }

            protected override void OnInfoMessage(string message) => _logger.LogDebug($"[SQL] {message}");

            protected override void DisposeConnection()
            {
                // Disposal of the connection is responsibility of the consumer.
                // This is currently done by registering this as a scoped instance, that will be disposed after each request.
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);

                if (disposing)
                    _activity?.Dispose();
            }
        }
    }

    internal delegate ILogger CreateDatabaseLogger();
}