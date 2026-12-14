
using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Domain.Analytics.Mapping;
#region Expression tree for parser view mappings

public abstract record ExprDef;

public sealed record ColumnExpr(string Name) : ExprDef;
public sealed record LiteralExpr(object? Value) : ExprDef;
public sealed record JsonTextExpr(ExprDef JsonColumn, string Path) : ExprDef;
public sealed record JsonExistsExpr(ExprDef JsonColumn, string Path) : ExprDef;
public sealed record RegexExtractExpr(ExprDef Input, string Pattern, int Group) : ExprDef;
public sealed record CastExpr(ExprDef Input, DuckDbType TargetType) : ExprDef;
public sealed record TryCastExpr(ExprDef Input, DuckDbType TargetType) : ExprDef;
/// <summary>Accept a zone-free clock only when its source field explicitly defines UTC.</summary>
public sealed record ObservedTimestampExpr(ExprDef Input, bool SourceDefinesUtc) : ExprDef
{
    public const string Clock = @"[0-9]{4}-[0-9]{2}-[0-9]{2}[T ]([01][0-9]|2[0-3]):[0-5][0-9]:[0-5][0-9]([.][0-9]{1,9})?";
    public const string Zone = @"(Z|[+-]((0[0-9]|1[0-3]):?[0-5][0-9]|14:?00))";
}
public sealed record IsNullExpr(ExprDef Input, bool Negated = false) : ExprDef;
public sealed record CaseExpr(IReadOnlyList<CaseBranch> Branches, ExprDef Else) : ExprDef;
public sealed record FunctionExpr(string Name, IReadOnlyList<ExprDef> Args) : ExprDef;
public sealed record BinaryExpr(ExprDef Left, BinaryOp Op, ExprDef Right) : ExprDef;

public sealed record CaseBranch(ExprDef When, ExprDef Then);

public enum BinaryOp
{
    Eq, Neq, Lt, Lte, Gt, Gte, And, Or
}

#endregion Expression tree for parser view mappings

#region Projection and query model

public sealed record ProjectionDef(string TargetColumn, ExprDef Expression)
{
    public bool SilverOnly { get; init; }
}

public sealed record MappingQueryDef(
    SchemaObjectName Source,
    ExprDef? Filter,
    IReadOnlyList<ProjectionDef> Projections)
{
    public MappingQueryDef(string SourceObject, ExprDef? Filter, IReadOnlyList<ProjectionDef> Projections)
        : this(SchemaObjectName.FromSimpleName(SourceObject), Filter, Projections)
    {
    }

    public string SourceObject => Source.QualifiedName;
}

#endregion Projection and query model

#region Builder helpers for concise mapping authoring

public static class MapDsl
{
    public static ColumnExpr Col(string name) => new(name);

    public static LiteralExpr Lit(object? value) => new(value);

    public static JsonTextExpr JsonText(ExprDef col, string path) => new(col, path);

    public static JsonExistsExpr JsonExists(ExprDef col, string path) => new(col, path);

    public static RegexExtractExpr RegexExtract(ExprDef input, string pattern, int group) => new(input, pattern, group);

    public static CastExpr Cast(ExprDef input, DuckDbType type) => new(input, type);

    public static TryCastExpr TryCast(ExprDef input, DuckDbType type) => new(input, type);

    public static FunctionExpr Fn(string name, params ExprDef[] args) => new(name, args);

    public static ProjectionDef Map(string target, ExprDef expr) => new(target, expr);

    public static BinaryExpr Eq(ExprDef left, ExprDef right) => new(left, BinaryOp.Eq, right);

    public static BinaryExpr And(ExprDef left, ExprDef right) => new(left, BinaryOp.And, right);

    public static BinaryExpr Or(ExprDef left, ExprDef right) => new(left, BinaryOp.Or, right);

    public static CaseExpr LookupCase(ExprDef input, IReadOnlyDictionary<string, string> lookup, bool caseInsensitive = false)
    {
        var effectiveInput = caseInsensitive ? Fn("UPPER", input) : input;
        var branches = lookup
            .Select(kvp => new CaseBranch(
                Eq(effectiveInput, Lit(caseInsensitive ? kvp.Key.ToUpperInvariant() : kvp.Key)),
                Lit(kvp.Value)))
            .ToList();
        return new CaseExpr(branches, Lit(null));
    }

    public static ProjectionDef MapResolved(string fieldName, ExprDef rawExpr, IReadOnlyDictionary<string, string> lookup, bool caseInsensitive = false) =>
        Map(fieldName + "_resolved", LookupCase(rawExpr, lookup, caseInsensitive));

    public static ProjectionDef[] MapWithResolved(string fieldName, ExprDef rawExpr, IReadOnlyDictionary<string, string> lookup, bool caseInsensitive = false) =>
        [Map(fieldName, rawExpr), MapResolved(fieldName, rawExpr, lookup, caseInsensitive)];
}

#endregion Builder helpers for concise mapping authoring