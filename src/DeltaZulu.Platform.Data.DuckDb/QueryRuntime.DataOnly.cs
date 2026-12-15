using System.Globalization;
using System.Text.Json;
using DeltaZulu.Platform.Application.Analytics.Planning;
using DeltaZulu.Platform.Application.Analytics.Translation;
using DeltaZulu.Platform.Data.DuckDb.Sql;
using DeltaZulu.Platform.Domain.Analytics.Execution;
using DeltaZulu.Platform.Domain.Analytics.Policy;
using DuckDB.NET.Data;

namespace DeltaZulu.Platform.Data.DuckDb;

public sealed partial class QueryRuntime
{
    public QueryResult ExecuteDataOnly(string kql) => ExecuteDataOnly(kql, maxRows: null);

    public QueryResult ExecuteDataOnly(string kql, int? maxRows)
    {
        var diagnostics = new DiagnosticBag();
        var debugTrace = _developerMode ? new List<string>() : null;
        debugTrace?.Add($"Runtime start (data-only): plannerMaxIterations={_plannerMaxIterations}, timeoutSeconds={_timeoutSeconds}");

        var cacheKey = new CompileCacheKey(_emitterFactory.TargetDialect, kql, _catalog.CatalogVersion, _plannerMaxIterations, _defaultLimit, _policyEpoch, _compilerEpoch);
        if (_compileCacheCapacity > 0 && _compileCache.TryGetValue(cacheKey, out var cacheHit))
        {
            debugTrace?.Add($"Compile cache hit: catalogVersion={cacheKey.CatalogVersion}");
            return ExecuteSql(
                cacheHit.Sql,
                maxRows,
                diagnostics,
                debugTrace,
                plannerStatsJson: cacheHit.PlannerStatsJson,
                sqlShapeStatsJson: cacheHit.SqlShapeStatsJson,
                emitterStatsJson: cacheHit.EmitterStatsJson);
        }

        var translator = new KustoToRelational(_catalog, diagnostics);
        var relNode = translator.Translate(kql);
        debugTrace?.Add($"Translate complete: hasErrors={diagnostics.HasErrors}, relNode={(relNode is null ? "null" : relNode.GetType().Name)}");

        if (diagnostics.HasErrors || relNode is null)
        {
            return QueryResult.FromDiagnostics(diagnostics, debugTrace);
        }

        try
        {
            var plannerDecision = DecidePlannerExecution(relNode);
            debugTrace?.Add($"Planner gateway: decision={plannerDecision.Decision}, reason={plannerDecision.Reason}, joinCount={plannerDecision.JoinCount}, estimatedRows={plannerDecision.EstimatedRows?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}");
            if (plannerDecision.Decision == "run")
            {
                relNode = _planner.Plan(relNode, new PlannerContext(Enabled: true, MaxIterations: _plannerMaxIterations));
                debugTrace?.Add($"Planner complete: relNode={relNode.GetType().Name}");
            }
            else
            {
                debugTrace?.Add("Planner bypassed by gateway");
            }
        }
        catch (Exception ex)
        {
            diagnostics.AddError(
                DiagnosticPhase.Emit,
                "Failed during logical planning stage.",
                ex.Message,
                code: QueryDiagnosticCodes.PlannerFailed);

            return QueryResult.FromDiagnostics(diagnostics, debugTrace);
        }

        string? plannerStats = null;
        if (_developerMode && _planner is IPlannerTelemetry telemetry && telemetry.LastRunStats is not null)
        {
            plannerStats = JsonSerializer.Serialize(telemetry.LastRunStats);
        }

        string sql;
        string? sqlShapeStats;
        string? emitterStats;
        try
        {
            var emitted = _emitterFactory.Create(_defaultLimit, applyDefaultLimit: false).Emit(relNode);
            sql = emitted.Sql;
            var shape = SqlShapeMetrics.FromSql(sql);
            sqlShapeStats = JsonSerializer.Serialize(shape);
            emitterStats = emitted.EmitterStatsJson;
            debugTrace?.Add($"Emit complete: sqlLength={sql.Length}, cteStages={shape.CteStageCount}, selects={shape.SelectCount}, joins={shape.JoinCount}");
            debugTrace?.Add($"Emitter stats: {emitterStats}");
        }
        catch (Exception ex)
        {
            diagnostics.AddError(
                DiagnosticPhase.Emit,
                "Failed to generate SQL from query model.",
                ex.Message,
                code: QueryDiagnosticCodes.SqlEmitFailed);

            return QueryResult.FromDiagnostics(diagnostics, debugTrace);
        }

        try
        {
            using var lease = _connectionFactory.AcquireConnection();            var conn = lease.Connection;
            debugTrace?.Add("Execute start");
            var resultSql = PrepareResultSql(conn, sql, out var logicalTypes);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = resultSql;
            cmd.CommandTimeout = _timeoutSeconds;

            using var reader = cmd.ExecuteReader(System.Data.CommandBehavior.Default);

            var columns = ReadResultColumns(reader, logicalTypes);
            var columnData = ReadAllColumns(reader, maxRows, logicalTypes);
            var exposedSql = _developerMode ? sql : null;
            debugTrace?.Add($"Execute complete: rows={(columnData.Length == 0 ? 0 : columnData[0].Count)}, columns={columns.Count}");

            if (_compileCacheCapacity > 0)
            {
                var entry = new CompileCacheEntry(sql, plannerStats, sqlShapeStats, emitterStats);
                RememberCompileCache(cacheKey, entry);
                debugTrace?.Add("Compile cache store");
            }

            return QueryResult.FromData(columns, columnData, exposedSql, plannerStats, sqlShapeStats, debugTrace, diagnostics);
        }
        catch (DuckDBException ex)
        {
            diagnostics.AddError(
                DiagnosticPhase.Execute,
                NormalizeDuckDbError(ex.Message),
                BuildDeveloperDetail(sql, ex.Message),
                code: QueryDiagnosticCodes.ExecuteDuckDbFailed);

            return QueryResult.FromDiagnostics(diagnostics, debugTrace);
        }
        catch (Exception ex)
        {
            diagnostics.AddError(
                DiagnosticPhase.Execute,
                "An internal error occurred while executing the query.",
                BuildDeveloperDetail(sql, $"{ex.GetType().Name}: {ex.Message}"),
                code: QueryDiagnosticCodes.ExecuteUnhandledFailed);

            return QueryResult.FromDiagnostics(diagnostics, debugTrace);
        }
    }

    internal QueryStreamResult ExecuteStreamedDataOnly(string kql, Func<DuckDBDataReader, bool> onRow)
    {
        ArgumentNullException.ThrowIfNull(onRow);
        return ExecuteStreamedDataOnly(kql, (reader, logicalTypes) =>
        {
            // The public raw-reader callback does not receive logical metadata.
            // Validate projected nested JSON before handing it to that callback.
            for (var i = 0; i < logicalTypes.Count; i++)
            {
                if (DuckDbValueReader.GetPresentationType(logicalTypes[i]) is not null)
                {
                    _ = DuckDbValueReader.ReadValue(reader, i, logicalTypes[i]);
                }
            }

            return onRow(reader);
        });
    }

    internal QueryStreamResult ExecuteStreamedDataOnly(string kql, Func<DuckDBDataReader, IReadOnlyList<string>, bool> onRow)
    {
        ArgumentNullException.ThrowIfNull(onRow);

        var diagnostics = new DiagnosticBag();
        var debugTrace = _developerMode ? new List<string>() : null;
        debugTrace?.Add($"Runtime start (streamed data-only): plannerMaxIterations={_plannerMaxIterations}, timeoutSeconds={_timeoutSeconds}");

        var cacheKey = new CompileCacheKey(_emitterFactory.TargetDialect, kql, _catalog.CatalogVersion, _plannerMaxIterations, _defaultLimit, _policyEpoch, _compilerEpoch);
        string sql;
        string? plannerStats = null;
        string? sqlShapeStats;
        string? emitterStats;

        if (_compileCacheCapacity > 0 && _compileCache.TryGetValue(cacheKey, out var cacheHit))
        {
            sql = cacheHit.Sql;
            plannerStats = cacheHit.PlannerStatsJson;
            sqlShapeStats = cacheHit.SqlShapeStatsJson;
            debugTrace?.Add($"Compile cache hit: catalogVersion={cacheKey.CatalogVersion}");
        }
        else
        {
            var translator = new KustoToRelational(_catalog, diagnostics);
            var relNode = translator.Translate(kql);
            if (diagnostics.HasErrors || relNode is null)
            {
                return QueryStreamResult.FromDiagnostics(diagnostics, debugTrace);
            }

            var plannerDecision = DecidePlannerExecution(relNode);
            debugTrace?.Add($"Planner gateway: decision={plannerDecision.Decision}, reason={plannerDecision.Reason}, joinCount={plannerDecision.JoinCount}, estimatedRows={plannerDecision.EstimatedRows?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}");
            if (plannerDecision.Decision == "run")
            {
                relNode = _planner.Plan(relNode, new PlannerContext(Enabled: true, MaxIterations: _plannerMaxIterations));
            }

            if (_developerMode && plannerDecision.Decision == "run" && _planner is IPlannerTelemetry telemetry && telemetry.LastRunStats is not null)
            {
                plannerStats = JsonSerializer.Serialize(telemetry.LastRunStats);
            }

            var emitted = _emitterFactory.Create(_defaultLimit, applyDefaultLimit: false).Emit(relNode);
            sql = emitted.Sql;
            sqlShapeStats = JsonSerializer.Serialize(SqlShapeMetrics.FromSql(sql));
            emitterStats = emitted.EmitterStatsJson;

            if (_compileCacheCapacity > 0)
            {
                RememberCompileCache(cacheKey, new CompileCacheEntry(sql, plannerStats, sqlShapeStats, emitterStats));
            }
        }

        try
        {
            using var lease = _connectionFactory.AcquireConnection();            var conn = lease.Connection;
            var resultSql = PrepareResultSql(conn, sql, out var logicalTypes);
            using var cmd = conn.CreateCommand();
            cmd.CommandText = resultSql;
            cmd.CommandTimeout = _timeoutSeconds;

            List<ResultColumn> columns;
            var rowCount = 0;
            using (var reader = cmd.ExecuteReader(System.Data.CommandBehavior.SequentialAccess))
            {
                columns = ReadResultColumns(reader, logicalTypes);

                while (reader.Read())
                {
                    rowCount++;
                    if (!onRow(reader, logicalTypes))
                    {
                        break;
                    }
                }
            }

            var plannerMermaid = _developerMode
                ? TryExecuteExplainMermaid(sql, debugTrace)
                : null;

            return QueryStreamResult.FromData(
                columns,
                rowCount,
                _developerMode ? sql : null,
                plannerStats,
                sqlShapeStats,
                debugTrace,
                diagnostics,
                plannerMermaid);
        }
        catch (DuckDBException ex)
        {
            diagnostics.AddError(
                DiagnosticPhase.Execute,
                NormalizeDuckDbError(ex.Message),
                BuildDeveloperDetail(sql, ex.Message),
                code: QueryDiagnosticCodes.ExecuteDuckDbFailed);

            return QueryStreamResult.FromDiagnostics(
                diagnostics,
                debugTrace,
                generatedSql: _developerMode ? sql : null,
                plannerStatsJson: plannerStats,
                sqlShapeStatsJson: sqlShapeStats);
        }
        catch (Exception ex)
        {
            diagnostics.AddError(
                DiagnosticPhase.Execute,
                "An internal error occurred while executing the query.",
                BuildDeveloperDetail(sql, $"{ex.GetType().Name}: {ex.Message}"),
                code: QueryDiagnosticCodes.ExecuteUnhandledFailed);

            return QueryStreamResult.FromDiagnostics(
                diagnostics,
                debugTrace,
                generatedSql: _developerMode ? sql : null,
                plannerStatsJson: plannerStats,
                sqlShapeStatsJson: sqlShapeStats);
        }
    }

    private string? TryExecuteExplainMermaid(string sql, List<string>? debugTrace)
    {
        try
        {
            var explainSql = $"EXPLAIN (FORMAT MERMAID)\n{EnsureTerminatedSql(sql)}";
            using var lease = _connectionFactory.AcquireConnection();            var conn = lease.Connection;
            using var cmd = conn.CreateCommand();
            cmd.CommandText = explainSql;
            cmd.CommandTimeout = _timeoutSeconds;

            using var reader = cmd.ExecuteReader(System.Data.CommandBehavior.Default);
            var mermaidDefinitions = new List<string>();
            while (reader.Read())
            {
                for (var i = 0; i < reader.FieldCount; i++)
                {
                    if (reader.IsDBNull(i))
                    {
                        continue;
                    }

                    var text = reader.GetValue(i)?.ToString();
                    if (text is not null && IsMermaidDefinition(text))
                    {
                        mermaidDefinitions.Add(text.Trim());
                    }
                }
            }

            var mermaid = string.Join(Environment.NewLine, mermaidDefinitions).Trim();
            debugTrace?.Add(string.IsNullOrWhiteSpace(mermaid)
                ? "DuckDB EXPLAIN MERMAID returned no diagram."
                : $"DuckDB EXPLAIN MERMAID complete: length={mermaid.Length}");

            return string.IsNullOrWhiteSpace(mermaid) ? null : mermaid;
        }
        catch (DuckDBException ex)
        {
            debugTrace?.Add($"DuckDB EXPLAIN MERMAID failed: {NormalizeDuckDbError(ex.Message)}");
            return null;
        }
    }

    private static bool IsMermaidDefinition(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.TrimStart();
        return trimmed.StartsWith("flowchart ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("graph ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("sequenceDiagram", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("classDiagram", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("stateDiagram", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("erDiagram", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("journey", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("gantt", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("pie ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("mindmap", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("timeline", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("quadrantChart", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("requirementDiagram", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("gitGraph", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("C4Context", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("sankey-beta", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("xychart-beta", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("block-beta", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("packet-beta", StringComparison.OrdinalIgnoreCase);
    }

    private static string EnsureTerminatedSql(string sql)
    {
        var trimmed = sql.Trim();
        return trimmed.EndsWith(';') ? trimmed : trimmed + ";";
    }
}
