using DeltaZulu.Platform.Domain.Analytics.Mapping;

namespace DeltaZulu.Platform.Domain.Analytics.Schema;
/// <summary>
/// A single column in a schema object. Carries both the Kusto type
/// (for editor and semantic analysis) and the DuckDB type (for SQL emission).
/// </summary>
public sealed record ColumnDef(
    string Name,
    DuckDbType DuckDbType,
    KustoType KustoType,
    bool Nullable = true,
    string? Description = null,
    DuckDbPhysicalType? PhysicalType = null,
    string? ProtonTypeOverride = null,
    LogicalFieldType? LogicalType = null)
{
    public DuckDbPhysicalType EffectiveDuckDbType
    {
        get
        {
            if (PhysicalType is null)
                return DuckDbPhysicalType.Scalar(DuckDbType);
            if (PhysicalType.Kind != DuckDbType)
                throw new InvalidOperationException($"Column '{Name}' has inconsistent DuckDB type declarations.");
            return PhysicalType;
        }
    }
}

/// <summary>
/// Base for all schema objects that have a schema, name, and column list.
/// </summary>
public abstract record SchemaObjectDef(
    string Schema,
    string Name,
    IReadOnlyList<ColumnDef> Columns,
    string? Description = null)
{
    /// <summary>
    /// Fully qualified name: schema.name
    /// </summary>
    public SchemaObjectName ObjectName => new(Schema, Name);
    public string QualifiedName => ObjectName.QualifiedName;
}

/// <summary>
/// A raw ingestion table (e.g. bronze.windows_sysmon_event).
/// Not user-queryable.
/// </summary>
public sealed record RawTableDef(
    string Schema,
    string Name,
    IReadOnlyList<ColumnDef> Columns,
    string SourceDescription,
    string? Description = null)
    : SchemaObjectDef(Schema, Name, Columns, Description);

/// <summary>
/// A normalized internal table (e.g. silver.device_process_events).
/// Write target for ingestion; not user-queryable.
/// </summary>
public sealed record InternalTableDef(
    string Schema,
    string Name,
    IReadOnlyList<ColumnDef> Columns,
    string? Description = null,
    IReadOnlyList<string>? PrimaryKeyColumns = null)
    : SchemaObjectDef(Schema, Name, Columns, Description);

/// <summary>
/// A source-specific parser view (e.g. silver.v_processevent_windows_sysmon_eid1).
/// Maps raw/internal data into the canonical column set for a public hunting view.
/// </summary>
public sealed record ParserViewDef(
    string Schema,
    string Name,
    string SourceName,
    string CanonicalTarget,
    MappingQueryDef Mapping,
    IReadOnlyList<ColumnDef> Columns,
    string? Description = null)
    : SchemaObjectDef(Schema, Name, Columns, Description);

/// <summary>
/// A public hunting view (e.g. golden.ProcessEvent).
/// UNION ALL over parser views. The only user-queryable surface.
/// </summary>
public sealed record CanonicalViewDef(
    string Schema,
    string Name,
    IReadOnlyList<SchemaObjectName> ParserSources,
    IReadOnlyList<ColumnDef> Columns,
    string? Description = null)
    : SchemaObjectDef(Schema, Name, Columns, Description)
{
    public CanonicalViewDef(string Schema, string Name, IReadOnlyList<string> ParserViews,
        IReadOnlyList<ColumnDef> Columns, string? Description = null)
        : this(Schema, Name, ParserViews.Select(SchemaObjectName.FromSimpleName).ToArray(), Columns, Description)
    {
    }

    // Existing editor and legacy consumers receive a derived display list,
    // never a second independently mutable reference list.
    public IReadOnlyList<string> ParserViews => ParserSources.Select(static source => source.QualifiedName).ToArray();
}

public enum InternalViewKind
{
    SourceLatest,
    AgentLatest,
    SourceHealthSummary,
    AgentHealthSummary,
    ObservedCollectionCoverage,
    OverviewSummary,
    SourceUtilization,
    SourceUtilizationByProfile,
    AgentUtilization
}

/// <summary>
/// A declared internal analytical view (e.g. internal.SourceLatest).
/// Not user-queryable; used for OLAP aggregation within the lake.
/// </summary>
public sealed record InternalViewDef(
    string Schema,
    string Name,
    InternalViewKind Kind,
    IReadOnlyList<ColumnDef> Columns,
    string? Description = null)
    : SchemaObjectDef(Schema, Name, Columns, Description);
