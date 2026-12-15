using System.Globalization;
using DeltaZulu.Platform.Data.DuckDb.Sql;
using DeltaZulu.Platform.Domain.Analytics.Mapping;
using DeltaZulu.Platform.Domain.Analytics.Schema;
using static DeltaZulu.Platform.Domain.Analytics.Mapping.MapDsl;

namespace DeltaZulu.Platform.Tests.Analytics.DuckDbSql;

[TestClass]
public sealed class SchemaEmitterMappingTests
{
    [TestMethod]
    public void EmitParserView_JsonExistsFilter_EmitsDuckDbJsonExists()
    {
        var view = new ParserViewDef(
            "silver",
            "v_test_json_exists",
            "test-source",
            "TestEvent",
            new MappingQueryDef(
                "bronze.test_source",
                JsonExists(Col("raw_log"), "$.EventID"),
                [
                    Map("Timestamp", Lit(null)),
                    Map("RawEventId", JsonText(Col("raw_log"), "$.EventID"))
                ]),
            [
                new ColumnDef("Timestamp", DuckDbType.Timestamp, KustoType.DateTime),
                new ColumnDef("RawEventId", DuckDbType.Varchar, KustoType.String)
            ]);

        var sql = new SchemaEmitter().EmitParserView(view);

        Assert.Contains("json_exists(\"raw_log\", '$.EventID')", sql);
        Assert.Contains("json_extract_string(\"raw_log\", '$.EventID') AS \"RawEventId\"", sql);
    }

    [TestMethod]
    public void EmitParserView_JsonExistsFilter_EscapesPathLiteral()
    {
        var view = new ParserViewDef(
            "silver",
            "v_test_json_exists_escape",
            "test-source",
            "TestEvent",
            new MappingQueryDef(
                "bronze.test_source",
                JsonExists(Col("raw_log"), "$.weird'path"),
                [
                    Map("RawEventId", JsonText(Col("raw_log"), "$.EventID"))
                ]),
            [
                new ColumnDef("RawEventId", DuckDbType.Varchar, KustoType.String)
            ]);

        var sql = new SchemaEmitter().EmitParserView(view);

        Assert.Contains("json_exists(\"raw_log\", '$.weird''path')", sql);
    }

    [TestMethod]
    public void EmitParserView_NumericLiteralsUseInvariantCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var view = new ParserViewDef("silver", "numeric_probe", "test", "TestEvent",
                new MappingQueryDef("bronze.test_source", null, [Map("Value", Lit(12.5m))]),
                [new("Value", DuckDbType.Decimal, KustoType.Decimal)]);
            Assert.Contains("12.5 AS", new SchemaEmitter().EmitParserView(view));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [TestMethod]
    public void EmitParserView_TryCastProjection_EmitsDuckDbTryCast()
    {
        var view = new ParserViewDef(
            "silver",
            "v_test_try_cast",
            "test-source",
            "TestEvent",
            new MappingQueryDef(
                "bronze.test_source",
                null,
                [
                    Map("ProcessId", TryCast(JsonText(Col("raw_log"), "$.ProcessId"), DuckDbType.BigInt))
                ]),
            [
                new ColumnDef("ProcessId", DuckDbType.BigInt, KustoType.Long)
            ]);

        var sql = new SchemaEmitter().EmitParserView(view);

        Assert.Contains("TRY_CAST(json_extract_string(\"raw_log\", '$.ProcessId') AS BIGINT) AS \"ProcessId\"", sql);
    }
}