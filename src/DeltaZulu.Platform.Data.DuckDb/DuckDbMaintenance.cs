using Dapper;

namespace DeltaZulu.Platform.Data.DuckDb;

/// <summary>
/// Explicit maintenance for a standalone native DuckDB database. This is not a
/// multi-store backup coordinator, DuckLake snapshot manager or retention policy.
/// </summary>
public sealed class DuckDbMaintenance(DuckDbConnectionFactory factory)
{
    /// <summary>Report current native catalogue health without exposing a SQL execution surface.</summary>
    public DuckDbMaintenanceStatus ReadStatus()
    {
        using var lease = factory.AcquireConnection();
        var conn = lease.Connection;
        var version = conn.ExecuteScalar<string>("SELECT version()")
            ?? throw new InvalidOperationException("DuckDB did not report an engine version.");
        var database = conn.ExecuteScalar<string>("SELECT current_database()")
            ?? throw new InvalidOperationException("DuckDB did not report a current database.");
        var tables = conn.ExecuteScalar<long>(
            "SELECT count(*) FROM duckdb_tables() WHERE database_name = current_database() AND NOT internal");
        var views = conn.ExecuteScalar<long>(
            "SELECT count(*) FROM duckdb_views() WHERE database_name = current_database() AND NOT internal");
        var databases = conn.ExecuteScalar<long>("SELECT count(*) FROM duckdb_databases() WHERE NOT internal");
        return new(version, database, tables, views, databases);
    }

    public void Checkpoint()
    {
        using var lease = factory.AcquireConnection();
        lease.Connection.Execute("CHECKPOINT");
    }

    /// <summary>
    /// Copy the native catalogue and committed data through DuckDB to a new file.
    /// No live database file is copied and no existing destination is overwritten.
    /// Sources with other attached databases are deliberately unsupported.
    /// </summary>
    public void CopyNativeDatabaseToNewFile(string destinationPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        var destination = Path.GetFullPath(destinationPath);
        if (File.Exists(destination) || Directory.Exists(destination) || File.Exists(destination + ".wal"))
            throw new IOException("The snapshot destination already exists.");
        if (!Directory.Exists(Path.GetDirectoryName(destination)))
            throw new DirectoryNotFoundException("The snapshot destination directory must exist.");

        using var lease = factory.AcquireConnection();
        var conn = lease.Connection;
        var source = conn.ExecuteScalar<string>("SELECT current_database()")
            ?? throw new InvalidOperationException("DuckDB did not report a current database.");
        if (conn.ExecuteScalar<long>(
                "SELECT count(*) FROM duckdb_databases() WHERE NOT internal") != 1 ||
            conn.ExecuteScalar<long>(
                "SELECT count(*) FROM duckdb_databases() WHERE database_name = current_database() AND type = 'duckdb'") != 1)
            throw new InvalidOperationException("Only a standalone native DuckDB database can be copied by this operation.");

        // Stage in the destination directory to keep the final publish a rename.
        var alias = "dz_snapshot_" + Guid.NewGuid().ToString("N");
        var staged = destination + "." + alias + ".partial";
        var quotedAlias = DuckDbConnectionFactory.QuoteIdentifier(alias);
        var attached = false;
        try
        {
            conn.Execute($"ATTACH {DuckDbConnectionFactory.QuoteStringLiteral(staged)} AS {quotedAlias}");
            attached = true;
            conn.Execute($"COPY FROM DATABASE {DuckDbConnectionFactory.QuoteIdentifier(source)} TO {quotedAlias}");
            conn.Execute($"CHECKPOINT {quotedAlias}");
            conn.Execute($"DETACH {quotedAlias}");
            attached = false;
            if (File.Exists(staged + ".wal"))
                throw new IOException("Snapshot still has a WAL after checkpoint and detach.");
            File.Move(staged, destination, overwrite: false);
        }
        finally
        {
            if (attached)
            {
                conn.Execute($"DETACH {quotedAlias}");
                attached = false;
            }
            if (!attached)
            {
                File.Delete(staged);
                File.Delete(staged + ".wal");
            }
        }
    }
}

/// <summary>Snapshot of the current native session catalogue; not a storage integrity or backup verdict.</summary>
public sealed record DuckDbMaintenanceStatus(string EngineVersion, string CurrentDatabase, long TableCount,
    long ViewCount, long DatabaseCount);
