using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Data.DuckDb.Sql;

internal static class DuckDbSqlText
{
    internal static string ColumnTypeSql(ColumnDef column) =>
        column.EffectiveDuckDbType.ToSql();

    /// <summary>
    /// Escape an identifier for DuckDB SQL.
    /// Only quotes when the name contains special characters, starts with a digit,
    /// or is empty.
    /// </summary>
    internal static string EscapeIdent(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "\"\"";
        }

        if (name.All(c => char.IsLetterOrDigit(c) || c == '_') && !char.IsDigit(name[0]))
        {
            return name;
        }

        return $"\"{name.Replace("\"", "\"\"")}\"";
    }

    /// <summary>
    /// Render schema-object identity from its declared components, never by
    /// splitting the display name. Each component can itself contain a dot.
    /// </summary>
    internal static string QuoteObjectName(SchemaObjectDef definition) => QuoteObjectName(definition.ObjectName);

    internal static string QuoteObjectName(SchemaObjectName name) =>
        $"{DuckDbConnectionFactory.QuoteIdentifier(name.Schema)}.{DuckDbConnectionFactory.QuoteIdentifier(name.Name)}";

    internal static string EscapeString(string s) => s.Replace("'", "''");

    internal static string IndentSql(string sql)
    {
        var normalized = sql.Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = normalized.Split('\n');
        return string.Join(
            Environment.NewLine,
            lines.Select(line => "    " + line));
    }
}