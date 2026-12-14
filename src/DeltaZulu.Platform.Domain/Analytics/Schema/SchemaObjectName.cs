namespace DeltaZulu.Platform.Domain.Analytics.Schema;

/// <summary>Two-part object identity. Dots and quotes within a component are data.</summary>
public sealed record SchemaObjectName
{
    public SchemaObjectName(string schema, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Schema = schema;
        Name = name;
    }

    public string Schema { get; }
    public string Name { get; }

    /// <summary>Display/provenance identity, unambiguous even for dotted components.</summary>
    public string QualifiedName => $"{DisplayComponent(Schema)}.{DisplayComponent(Name)}";

    private static string DisplayComponent(string part) =>
        part.All(static ch => char.IsAsciiLetterOrDigit(ch) || ch == '_')
            ? part
            : $"\"{part.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    /// <summary>Import an existing simple schema.name reference. Never interpret SQL text.</summary>
    public static SchemaObjectName FromSimpleName(string qualifiedName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(qualifiedName);
        var parts = qualifiedName.Split('.');
        if (parts.Length != 2 || parts.Any(static part => part.Length == 0 ||
            part.Any(static ch => !char.IsAsciiLetterOrDigit(ch) && ch != '_')))
            throw new ArgumentException("Expected a simple schema.name reference; use structured components for other names.", nameof(qualifiedName));
        return new(parts[0], parts[1]);
    }

    public override string ToString() => QualifiedName;
}
