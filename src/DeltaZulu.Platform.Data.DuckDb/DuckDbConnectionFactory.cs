using Dapper;
using DuckDB.NET.Data;

namespace DeltaZulu.Platform.Data.DuckDb;

/// <summary>
/// Owns one lazily opened DuckDB session. Synchronous execution leases
/// serialize connection operations, including reader and transaction lifetimes.
/// Dedicated file-backed factories may operate concurrently on separate sessions.
/// </summary>
public sealed class DuckDbConnectionFactory : IDisposable
{
    private readonly string _connectionString;
    private readonly Lock _lock = new();
    private readonly IReadOnlyList<DuckDbAttachedDatabase> _attachedDatabases;
    private readonly IReadOnlyList<string> _startupSql;
    private DuckDBConnection? _connection;

    public DuckDbConnectionFactory(
        string connectionString = "DataSource=:memory:",
        IReadOnlyList<DuckDbAttachedDatabase>? attachedDatabases = null)
        : this(connectionString, startupSql: null, attachedDatabases)
    {
    }

    // Only controlled infrastructure and isolated fixtures may supply startup SQL.
    internal DuckDbConnectionFactory(
        string connectionString,
        IReadOnlyList<string>? startupSql,
        IReadOnlyList<DuckDbAttachedDatabase>? attachedDatabases = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        _connectionString = connectionString;
        // TimeZone is pinned because DuckDB reads OFFSETLESS timestamp text in the session
        // timezone: the same literal was measured yielding 12:00:00 under UTC and 17:00:00 under
        // America/New_York. CON-0001 makes KQL datetime UTC-only, so a session inheriting the
        // host's zone would silently shift every offsetless timestamp by the host's offset. The
        // default happened to be Etc/UTC on this machine, which is not something to depend on.
        _startupSql = startupSql ?? [
            "INSTALL inet;LOAD inet;",
            "SET TimeZone='UTC';"];
        _attachedDatabases = attachedDatabases ?? [];

        ValidateAttachedDatabases(_attachedDatabases);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _connection?.Dispose();
            _connection = null;
        }
    }

    /// <summary>
    /// Internal raw connection access for initialization and isolated test fixtures.
    /// Production commands must hold an execution lease for their full lifetime.
    /// </summary>
    internal DuckDBConnection GetConnection()
    {
        lock (_lock)
        {
            if (_connection is null)
            {
                var connection = new DuckDBConnection(_connectionString);

                try
                {
                    connection.Open();
                    ApplyStartupSql(connection, _startupSql);
                    AttachDatabases(connection, _attachedDatabases);
                    _connection = connection;
                }
                catch (Exception ex)
                {
                    connection.Dispose();
                    throw new InvalidOperationException("DuckDB connection initialization failed. See the inner exception for the failed startup step.", ex);
                }
            }

            return _connection;
        }
    }

    /// <summary>
    /// Holds the session lock until readers/transactions have been disposed.
    /// Leases are thread-affine; never await or transfer them between threads.
    /// </summary>
    internal ConnectionLease AcquireConnection()
    {
        _lock.Enter();
        try
        {
            return new ConnectionLease(_lock, GetConnection());
        }
        catch
        {
            _lock.Exit();
            throw;
        }
    }

    internal sealed class ConnectionLease(Lock gate, DuckDBConnection connection) : IDisposable
    {
        private bool _disposed;
        public DuckDBConnection Connection { get; } = connection;

        public void Dispose()
        {
            if (_disposed) return;
            gate.Exit();
            _disposed = true;
        }
    }

    private static void ApplyStartupSql(DuckDBConnection connection, IReadOnlyList<string> startupSql)
    {
        for (var index = 0; index < startupSql.Count; index++)
        {
            var sql = startupSql[index];
            if (string.IsNullOrWhiteSpace(sql))
            {
                continue;
            }

            try
            {
                connection.Execute(sql);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"DuckDB startup SQL statement at index {index} failed.", ex);
            }
        }
    }

    private static void AttachDatabases(
        DuckDBConnection connection,
        IReadOnlyList<DuckDbAttachedDatabase> attachedDatabases)
    {
        if (attachedDatabases.Count == 0)
        {
            return;
        }

        if (attachedDatabases.Any(static database => database.Type.Equals("sqlite", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                connection.Execute("INSTALL sqlite;LOAD sqlite;");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Failed to load DuckDB's SQLite extension required by attached SQLite databases.", ex);
            }
        }

        foreach (var database in attachedDatabases)
        {
            try
            {
                connection.Execute(BuildAttachSql(database));
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Failed to attach DuckDB database '{database.Alias}' with type '{database.Type}'.",
                    ex);
            }

            CreateAttachedViews(connection, database);
        }
    }

    internal static string BuildAttachSql(DuckDbAttachedDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        var alias = QuoteIdentifier(database.Alias);
        var path = QuoteStringLiteral(database.Path);
        var type = FormatDatabaseType(database.Type);
        var readOnly = database.ReadOnly ? ", READ_ONLY" : string.Empty;
        return $"ATTACH {path} AS {alias} (TYPE {type}{readOnly});";
    }

    private static void CreateAttachedViews(DuckDBConnection connection, DuckDbAttachedDatabase database)
    {
        foreach (var view in database.Views)
        {
            try
            {
                connection.Execute(BuildCreateViewSql(database, view));
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Failed to create DuckDB view '{view.TargetSchema}.{view.Name}' for attached database '{database.Alias}' table '{view.SourceSchema}.{view.SourceTable}'.",
                    ex);
            }
        }
    }

    internal static string BuildCreateViewSql(DuckDbAttachedDatabase database, DuckDbAttachedView view)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(view);

        var targetSchema = QuoteIdentifier(view.TargetSchema);
        var targetView = QuoteIdentifier(view.Name);
        var sourceAlias = QuoteIdentifier(database.Alias);
        var sourceSchema = QuoteIdentifier(view.SourceSchema);
        var sourceTable = QuoteIdentifier(view.SourceTable);

        return $"CREATE SCHEMA IF NOT EXISTS {targetSchema};" + Environment.NewLine
            + $"CREATE OR REPLACE VIEW {targetSchema}.{targetView} AS "
            + $"SELECT * FROM {sourceAlias}.{sourceSchema}.{sourceTable};";
    }

    private static void ValidateAttachedDatabases(IReadOnlyList<DuckDbAttachedDatabase> attachedDatabases)
    {
        var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var viewNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var database in attachedDatabases)
        {
            ArgumentNullException.ThrowIfNull(database);
            if (!aliases.Add(database.Alias))
            {
                throw new ArgumentException($"Duplicate attached DuckDB database alias '{database.Alias}'.", nameof(attachedDatabases));
            }

            foreach (var view in database.Views)
            {
                ArgumentNullException.ThrowIfNull(view);
                var viewKey = $"{view.TargetSchema}.{view.Name}";
                if (!viewNames.Add(viewKey))
                {
                    throw new ArgumentException($"Duplicate attached DuckDB view target '{viewKey}'.", nameof(attachedDatabases));
                }
            }
        }
    }

    private static string FormatDatabaseType(string type)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        if (type.Any(static character => !char.IsAsciiLetterOrDigit(character) && character != '_'))
        {
            throw new ArgumentException("Database type may only contain ASCII letters, digits, and underscores.", nameof(type));
        }

        return type;
    }

    internal static string QuoteIdentifier(string identifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);
        return $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    internal static string QuoteStringLiteral(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";
    }
}