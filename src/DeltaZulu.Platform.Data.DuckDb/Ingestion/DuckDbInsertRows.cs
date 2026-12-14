using System.Data;
using System.Globalization;
using System.Text;
using Dapper;
using DeltaZulu.Platform.Data.DuckDb.Sql;
using DeltaZulu.Platform.Domain.Analytics.Schema;
using DuckDB.NET.Data;

namespace DeltaZulu.Platform.Data.DuckDb.Ingestion;

/// <summary>One parameterised insert path for declared physical tables. Field
/// identity is explicit; catalogue column order cannot silently swap values.</summary>
internal static class DuckDbInsertRows
{
    internal static void Execute(DuckDBConnection connection, IDbTransaction transaction,
        SchemaObjectDef table, IReadOnlyList<IReadOnlyDictionary<string, object?>> rows,
        int offset, int count)
    {
        if (table is not (RawTableDef or InternalTableDef))
            throw new ArgumentException("Insert target must be a physical table.", nameof(table));
        if (count == 0) return;

        var parameters = new DynamicParameters();
        var sql = new StringBuilder("INSERT INTO ");
        sql.Append(DuckDbSqlText.QuoteObjectName(table)).Append(" (")
            .Append(string.Join(", ", table.Columns.Select(static c => DuckDbConnectionFactory.QuoteIdentifier(c.Name))))
            .Append(") VALUES ");
        var index = 0;
        for (var i = 0; i < count; i++)
        {
            var row = rows[offset + i];
            if (row.Count != table.Columns.Count)
                throw new ArgumentException($"Row field count differs from {table.QualifiedName}.");
            if (i > 0) sql.Append(", ");
            sql.Append('(');
            for (var j = 0; j < table.Columns.Count; j++)
            {
                if (j > 0) sql.Append(", ");
                var column = table.Columns[j];
                if (!row.TryGetValue(column.Name, out var value))
                    throw new ArgumentException($"Row is missing '{column.Name}' in {table.QualifiedName}.");
                if (value is null && !column.Nullable)
                    throw new ArgumentException($"Required field '{column.Name}' in {table.QualifiedName} is null.");
                var parameter = "p" + (index++).ToString(CultureInfo.InvariantCulture);
                parameters.Add(parameter, value);
                // JSON is bound as text and explicitly cast. Alert timestamp text
                // retains its existing round-trip format until DB02 is resolved.
                if (column.DuckDbType == DuckDbType.Json ||
                    (column.DuckDbType == DuckDbType.Timestamp && value is string))
                    sql.Append("CAST($").Append(parameter).Append(" AS ")
                        .Append(column.EffectiveDuckDbType.ToSql()).Append(')');
                else
                    sql.Append('$').Append(parameter);
            }
            sql.Append(')');
        }
        connection.Execute(sql.ToString(), parameters, transaction);
    }
}
