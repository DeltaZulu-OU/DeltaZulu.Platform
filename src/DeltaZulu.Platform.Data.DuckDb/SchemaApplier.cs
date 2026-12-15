using Dapper;
using DeltaZulu.Platform.Data.Seeding;
using System.Text.Json;
using DeltaZulu.Platform.Data.DuckDb.DuckDb;
using DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Internal;
using DeltaZulu.Platform.Data.DuckDb.Ingestion;
using DeltaZulu.Platform.Data.DuckDb.Sql;
using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Data.DuckDb;

/// <summary>
/// <para>
/// Applies generated DDL to DuckDB and validates the resulting schema
/// against C# contracts via DESCRIBE.
/// </para>
/// <para>
/// This class is schema infrastructure, not application persistence. It uses
/// Dapper for fixed-shape execution and a native reader for ordered metadata. Dynamic KQL execution
/// remains in QueryRuntime because it requires DuckDB.NET readers and
/// provider-specific value handling.
/// </para>
/// </summary>
public sealed class SchemaApplier
{
    private readonly DuckDbConnectionFactory _connectionFactory;

    public SchemaApplier(DuckDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <summary>
    /// Apply the declared catalogue as one transaction and verify actual table
    /// shape before accepting it. Existing incompatible tables are never rebuilt.
    /// Validate internal-view shape and physical types; view nullability is not a table constraint.
    /// </summary>
    public int ApplyCatalog(
        IEnumerable<RawTableDef> rawTables,
        IEnumerable<InternalTableDef> internalTables,
        IEnumerable<ParserViewDef> parserViews,
        IEnumerable<CanonicalViewDef> canonicalViews,
        IEnumerable<InternalViewDef>? internalViews = null)
    {
        ArgumentNullException.ThrowIfNull(rawTables);
        ArgumentNullException.ThrowIfNull(internalTables);
        var raw = rawTables.ToArray();
        var tables = internalTables.ToArray();
        ArgumentNullException.ThrowIfNull(parserViews);
        ArgumentNullException.ThrowIfNull(canonicalViews);
        var parsers = parserViews.ToArray();
        var canonical = canonicalViews.ToArray();
        var internals = internalViews?.ToArray() ?? [];
        var emitter = new SchemaEmitter();
        var ddl = emitter.EmitAll(raw, tables, parsers, canonical, internals);

        using var lease = _connectionFactory.AcquireConnection();
        var connection = lease.Connection;
        using var transaction = connection.BeginTransaction();

        // Assess the existing declaration ledger before executing any DDL. A
        // catalogue with no ledger is a first application, not proof of parity.
        // Never overwrite the ledger to make an unapproved change appear current.
        var hasRecordedCatalogue = connection.ExecuteScalar<long>("""
            SELECT count(*) FROM duckdb_tables()
            WHERE database_name = current_database()
              AND lower(schema_name) = lower($Schema)
              AND lower(table_name) = lower($Name)
            """, new { InternalSchemaCatalog.SchemaProvenance.Schema, InternalSchemaCatalog.SchemaProvenance.Name },
            transaction: transaction) != 0;
        var recorder = new SchemaProvenanceRecorder(_connectionFactory, emitter);
        if (hasRecordedCatalogue)
        {
            ThrowIfInvalid(InternalSchemaCatalog.SchemaProvenance);
            var drift = new SchemaProvenanceDriftDetector(recorder, emitter)
                .DetectDrift(raw, tables, parsers, canonical, internals);
            new SchemaMigrationSafetyGuard().ThrowIfBlocked(new SchemaMigrationSafetyClassifier().Classify(drift));
        }

        foreach (var statement in ddl)
            connection.Execute(statement, transaction: transaction);

        foreach (var table in raw.Cast<SchemaObjectDef>().Concat(tables))
            ThrowIfInvalid(table);

        foreach (var view in internals)
            ThrowIfInvalid(view);

        if (tables.Any(t => t.QualifiedName.Equals(InternalSchemaCatalog.SchemaProvenance.QualifiedName,
            StringComparison.OrdinalIgnoreCase)))
        {
            var fingerprints = recorder.BuildFingerprints(raw, tables, parsers, canonical, internals);
            SchemaProvenanceRecorder.WriteFingerprints(connection, transaction, fingerprints,
                SchemaProvenanceRecorder.DefaultCatalogVersion);
        }
        transaction.Commit();
        return ddl.Count;
    }

    /// <summary>Ensure one declared physical table exists and matches its contract.</summary>
    public void EnsureTable(SchemaObjectDef table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table is not (RawTableDef or InternalTableDef))
            throw new ArgumentException("A physical table definition is required.", nameof(table));

        using var lease = _connectionFactory.AcquireConnection();
        var connection = lease.Connection;
        using var transaction = connection.BeginTransaction();
        connection.Execute($"CREATE SCHEMA IF NOT EXISTS {DuckDbConnectionFactory.QuoteIdentifier(table.Schema)}", transaction: transaction);
        connection.Execute(new SchemaEmitter().EmitCreateTable(table), transaction: transaction);
        ThrowIfInvalid(table);
        transaction.Commit();
    }

    private void ThrowIfInvalid(SchemaObjectDef definition)
    {
        var mismatches = Validate(definition);
        if (mismatches.Count > 0)
            throw new InvalidOperationException($"Schema drift in {definition.QualifiedName}: {string.Join("; ", mismatches.Select(static m => m.Message))}");
    }

    public long CountRows(SchemaObjectName table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return QueryDevelopmentScalar($"SELECT count(*) FROM {DuckDbSqlText.QuoteObjectName(table)}");
    }

    public void SetDefaultSchema(string schema)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        using var lease = _connectionFactory.AcquireConnection();
        lease.Connection.Execute($"SET schema = {DuckDbConnectionFactory.QuoteStringLiteral(schema)}");
    }

    /// <summary>Apply only the built-in development catalogue. No SQL is accepted from callers.</summary>
    public IReadOnlyList<DevelopmentSeedResult> SeedDevelopmentMedallionSources()
    {
        using var lease = _connectionFactory.AcquireConnection();
        var results = new List<DevelopmentSeedResult>();
        foreach (var batch in MockDataSeeder.GetMedallionSeedFixtureBatches())
        {
            var table = SchemaObjectName.FromSimpleName(batch.TableName);
            var existing = CountRows(table);
            if (existing >= batch.RowCount)
            {
                results.Add(new(table, existing, batch.RowCount, existing));
                continue;
            }

            ReplaceDevelopmentFixture(table, batch.Sql, clearExisting: existing > 0);
            results.Add(new(table, existing, batch.RowCount, CountRows(table)));
        }

        return results;
    }

    /// <summary>Replace a development-only fixture atomically; never used for production retention.</summary>
    internal void ReplaceDevelopmentFixture(SchemaObjectName table, string seedSql, bool clearExisting)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(seedSql);
        using var lease = _connectionFactory.AcquireConnection();
        var connection = lease.Connection;
        using var transaction = connection.BeginTransaction();
        if (clearExisting)
            connection.Execute($"DELETE FROM {DuckDbSqlText.QuoteObjectName(table)}", transaction: transaction);
        connection.Execute(seedSql, transaction: transaction);
        transaction.Commit();
    }

    /// <summary>
    /// Execute generated DDL statements in order. Throws on first failure.
    /// </summary>
    internal void ApplyStatements(IEnumerable<string> statements)
    {
        ArgumentNullException.ThrowIfNull(statements);

        using var lease = _connectionFactory.AcquireConnection();
        var conn = lease.Connection;
        foreach (var sql in statements.Where(static sql => !string.IsNullOrWhiteSpace(sql)))
        {
            conn.Execute(sql);
        }
    }

    /// <summary>
    /// Execute generated or development-only SQL.
    /// Production application features should not call this method directly.
    /// </summary>
    internal void ExecuteDevelopmentSql(string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        using var lease = _connectionFactory.AcquireConnection();
        var conn = lease.Connection;
        conn.Execute(sql);
    }

    /// <summary>
    /// Backward-compatible alias for development seeding paths.
    /// Prefer ExecuteDevelopmentSql in new code.
    /// </summary>
    internal void ExecuteRaw(string sql) => ExecuteDevelopmentSql(sql);

    /// <summary>Insert complete typed rows in one transaction, including all chunks.</summary>
    internal void AppendRows(SchemaObjectDef table, IReadOnlyList<IReadOnlyDictionary<string, object?>> rows,
        int maxRowsPerInsert, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRowsPerInsert);
        cancellationToken.ThrowIfCancellationRequested();
        if (rows.Count == 0) return;

        using var lease = _connectionFactory.AcquireConnection();
        var connection = lease.Connection;
        using var transaction = connection.BeginTransaction();
        for (var offset = 0; offset < rows.Count; offset += maxRowsPerInsert)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DuckDbInsertRows.Execute(connection, transaction, table, rows, offset,
                Math.Min(maxRowsPerInsert, rows.Count - offset));
        }
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }

    /// <summary>
    /// Execute a parameterized INSERT/UPDATE/DELETE statement. Production writers
    /// that embed caller-controlled string content (e.g. agent-reported heartbeat
    /// fields) must use this instead of ExecuteRaw/ExecuteDevelopmentSql, so that
    /// content is always bound as a parameter and never interpolated into SQL text.
    /// </summary>
    internal void ExecuteParameterized(string sql, object? param)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        using var lease = _connectionFactory.AcquireConnection();
        var conn = lease.Connection;
        conn.Execute(sql, param);
    }

    /// <summary>
    /// Query a single integer value for development/bootstrap verification.
    /// Production application features should not call this method directly.
    /// </summary>
    internal long QueryDevelopmentScalar(string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        using var lease = _connectionFactory.AcquireConnection();
        var conn = lease.Connection;
        return conn.ExecuteScalar<long>(sql);
    }

    /// <summary>
    /// Backward-compatible alias for existing bootstrap row-count checks.
    /// Prefer QueryDevelopmentScalar in new code.
    /// </summary>
    internal long QueryScalar(string sql) => QueryDevelopmentScalar(sql);

    /// <summary>
    /// Validate that a view or table matches the expected column contract.
    /// Check column order for tables and views, and physical nullability for tables.
    /// Returns a list of mismatches (empty = valid).
    /// </summary>
    public IReadOnlyList<SchemaMismatch> Validate(SchemaObjectDef expected)
    {
        ArgumentNullException.ThrowIfNull(expected);

        using var lease = _connectionFactory.AcquireConnection();
        var connection = lease.Connection;
        var validateNullability = expected is RawTableDef or InternalTableDef;
        var expectedKind = validateNullability ? "TABLE" : "VIEW";
        var actualKind = connection.ExecuteScalar<string>("""
            SELECT CASE
                WHEN EXISTS (SELECT 1 FROM duckdb_tables()
                    WHERE database_name = current_database()
                      AND lower(schema_name) = lower($Schema)
                      AND lower(table_name) = lower($Name)) THEN 'TABLE'
                WHEN EXISTS (SELECT 1 FROM duckdb_views()
                    WHERE database_name = current_database()
                      AND lower(schema_name) = lower($Schema)
                      AND lower(view_name) = lower($Name)) THEN 'VIEW'
                ELSE 'MISSING'
            END
            """, new { expected.Schema, expected.Name });
        if (!string.Equals(expectedKind, actualKind, StringComparison.Ordinal))
            return [new SchemaMismatch("OBJECT KIND", expectedKind, actualKind ?? "UNKNOWN",
                $"Object kind mismatch in {expected.QualifiedName}")];

        var database = connection.ExecuteScalar<string>("SELECT current_database()")
            ?? throw new InvalidOperationException("DuckDB returned no current catalogue name.");
        var actual = DescribeObject($"{DuckDbConnectionFactory.QuoteIdentifier(database)}.{DuckDbSqlText.QuoteObjectName(expected)}");
        var mismatches = new List<SchemaMismatch>();

        var canonicalTypes = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var ordinal = 0; ordinal < expected.Columns.Count; ordinal++)
        {
            var col = expected.Columns[ordinal];
            var declaredType = DuckDbSqlText.ColumnTypeSql(col);
            if (!actual.TryGetValue(col.Name, out var actualColumn))
            {
                mismatches.Add(new SchemaMismatch(col.Name, declaredType, "MISSING",
                    $"Column '{col.Name}' not found in {expected.QualifiedName}"));
                continue;
            }

            if (actualColumn.Ordinal != ordinal)
            {
                var expectedPosition = $"ORDINAL {ordinal + 1}";
                var actualPosition = $"ORDINAL {actualColumn.Ordinal + 1}";
                mismatches.Add(new SchemaMismatch(col.Name, expectedPosition, actualPosition,
                    $"Column '{col.Name}' order mismatch: expected position {ordinal + 1}, got {actualColumn.Ordinal + 1}"));
            }

            var actualType = actualColumn.ColumnType;
            if (!TypesCompatible(declaredType, actualType, canonicalTypes))
            {
                mismatches.Add(new SchemaMismatch(col.Name, declaredType, actualType,
                    $"Column '{col.Name}' type mismatch: expected {declaredType}, got {actualType}"));
            }

            if (validateNullability)
            {
                var expectedNullability = col.Nullable ? "YES" : "NO";
                if (!string.Equals(actualColumn.IsNullable, expectedNullability, StringComparison.Ordinal))
                {
                    var expectedConstraint = col.Nullable ? "NULL" : "NOT NULL";
                    var actualConstraint = actualColumn.IsNullable switch
                    {
                        "YES" => "NULL",
                        "NO" => "NOT NULL",
                        _ => "UNKNOWN"
                    };
                    mismatches.Add(new SchemaMismatch(col.Name, expectedConstraint, actualConstraint,
                        $"Column '{col.Name}' nullability mismatch: expected {expectedConstraint}, got {actualConstraint}"));
                }
            }
        }

        foreach (var (name, column) in actual)
        {
            if (!expected.Columns.Any(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                mismatches.Add(new SchemaMismatch(name, "NOT_EXPECTED", column.ColumnType,
                    $"Unexpected column '{name}' in {expected.QualifiedName}"));
            }
        }

        if (validateNullability)
        {
            var key = (expected as InternalTableDef)?.PrimaryKeyColumns ?? [];
            var json = lease.Connection.QuerySingleOrDefault<string>("""
                SELECT CAST(to_json(constraint_column_names) AS VARCHAR)
                FROM duckdb_constraints()
                WHERE database_name = current_database()
                  AND lower(schema_name) = lower($Schema)
                  AND lower(table_name) = lower($Name)
                  AND constraint_type = 'PRIMARY KEY'
                """, new { expected.Schema, expected.Name });
            var actualKey = json is null ? [] : JsonSerializer.Deserialize<string[]>(json) ?? [];
            if (!key.SequenceEqual(actualKey, StringComparer.OrdinalIgnoreCase))
                mismatches.Add(new SchemaMismatch("PRIMARY KEY", string.Join(", ", key),
                    string.Join(", ", actualKey), $"Primary-key mismatch in {expected.QualifiedName}"));
        }

        return mismatches;
    }

    /// <summary>
    /// Run DESCRIBE on a table or view and return column metadata by name.
    /// </summary>
    private Dictionary<string, DescribeRow> DescribeObject(string qualifiedName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(qualifiedName);

        using var lease = _connectionFactory.AcquireConnection();
        using var command = lease.Connection.CreateCommand();
        command.CommandText = $"DESCRIBE {qualifiedName}";
        using var reader = command.ExecuteReader();

        // Read DESCRIBE directly to retain its column sequence without relying
        // on dictionary enumeration or ordering of an outer SQL projection.
        var nameIndex = reader.GetOrdinal("column_name");
        var typeIndex = reader.GetOrdinal("column_type");
        var nullableIndex = reader.GetOrdinal("null");
        var result = new Dictionary<string, DescribeRow>(StringComparer.OrdinalIgnoreCase);
        var ordinal = 0;
        while (reader.Read())
        {
            var name = reader.GetString(nameIndex);
            var column = new DescribeRow(
                reader.GetString(typeIndex),
                reader.IsDBNull(nullableIndex) ? null : reader.GetString(nullableIndex),
                ordinal++);
            result.Add(name, column);
        }

        return result;
    }

    /// <summary>
    /// Compare the engine's canonical type names rather than maintaining an
    /// independent alias table. Resolve only declarations whose spelling differs
    /// from DESCRIBE; the cache is local to this validation call.
    /// </summary>
    private bool TypesCompatible(string declaredType, string actualType, Dictionary<string, string> canonicalTypes)
    {
        if (string.Equals(declaredType, actualType, StringComparison.Ordinal))
        {
            return true;
        }

        if (!canonicalTypes.TryGetValue(declaredType, out var canonicalType))
        {
            // The declaration is trusted schema metadata, just as in SchemaEmitter.
            // DuckDB resolves aliases and default decimal precision/scale.
            using var lease = _connectionFactory.AcquireConnection();
            canonicalType = lease.Connection.ExecuteScalar<string>($"SELECT typeof(CAST(NULL AS {declaredType}))")
                ?? throw new InvalidOperationException($"DuckDB returned no canonical type for '{declaredType}'.");
            canonicalTypes.Add(declaredType, canonicalType);
        }

        return string.Equals(canonicalType, actualType, StringComparison.Ordinal);
    }

    private sealed record DescribeRow(string ColumnType, string? IsNullable, int Ordinal);
}

/// <summary>
/// A single column-level mismatch between expected schema and actual DuckDB state.
/// </summary>
public sealed record SchemaMismatch(
    string ColumnName,
    string ExpectedType,
    string ActualType,
    string Message);

public sealed record DevelopmentSeedResult(SchemaObjectName Table, long ExistingRows, long ExpectedRows, long FinalRows);
