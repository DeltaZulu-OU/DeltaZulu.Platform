using DeltaZulu.Platform.Data.DuckDb;
using DeltaZulu.Platform.Data.DuckDb.Ingestion;
using DeltaZulu.Platform.Ingestion.PubSub;

namespace DeltaZulu.Platform.Tests.Analytics.Ingestion;

[TestClass]
public sealed class DuckDbRawLogSubscriberTests
{
    [TestMethod]
    public async Task HandleAsync_InsertsRawLogBatchIntoMappedBronzeTable()
    {
        using var factory = new DuckDbConnectionFactory("DataSource=:memory:");
        var applier = new SchemaApplier(factory);
        applier.ExecuteRaw("""
CREATE SCHEMA IF NOT EXISTS bronze;
CREATE TABLE bronze.test_raw (
    ingest_time TIMESTAMP,
    source_name VARCHAR,
    provider VARCHAR,
    host VARCHAR,
    raw_log JSON,
    raw_text VARCHAR
);
""");

        var subscriber = new DuckDbRawLogSubscriber(
            applier,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
                ["raw.test"] = "bronze.test_raw"
            },
            maxRowsPerInsert: 1);

        await subscriber.HandleAsync(new RawLogBatch(
            "batch-1",
            "raw.test",
            [
                new RawLogEnvelope(
                    "raw.test",
                    new DateTimeOffset(2026, 06, 22, 10, 00, 00, TimeSpan.Zero),
                    "test-source",
                    "test-provider",
                    "test-host",
                    "{\"EventID\":\"1\"}"),
                new RawLogEnvelope(
                    "raw.test",
                    new DateTimeOffset(2026, 06, 22, 10, 01, 00, TimeSpan.Zero),
                    "test-source",
                    "test-provider",
                    "test-host",
                    "{\"EventID\":\"2\"}")
            ]), TestContext.CancellationToken);

        Assert.AreEqual(2L, applier.QueryScalar("SELECT count(*) FROM bronze.test_raw"));
    }

    [TestMethod]
    public async Task HandleAsync_InvalidLaterChunkRollsBackEntireBatch()
    {
        using var factory = new DuckDbConnectionFactory("DataSource=:memory:", startupSql: []);
        var applier = new SchemaApplier(factory);
        var table = new DeltaZulu.Platform.Domain.Analytics.Schema.RawTableDef(
            "bronze", "test_raw",
            DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Medallion.Bronze.BronzeSourceTables.SourceRecordColumns,
            "Test source");
        applier.EnsureTable(table);
        using var subscriber = new DuckDbRawLogSubscriber(applier,
            new Dictionary<string, string> { ["raw.test"] = "bronze.test_raw" }, maxRowsPerInsert: 1);

        var valid = new RawLogEnvelope("raw.test", DateTimeOffset.UtcNow, "test", "provider", "host", "{}");
        var invalid = valid with { RawLog = "invalid-json" };

        await Assert.ThrowsExactlyAsync<DuckDB.NET.Data.DuckDBException>(async () =>
            await subscriber.HandleAsync(new RawLogBatch("batch-1", "raw.test", [valid, invalid]),
                TestContext.CancellationToken));

        Assert.AreEqual(0L, applier.CountRows(table.ObjectName));
        await subscriber.HandleAsync(new RawLogBatch("batch-2", "raw.test", [valid, valid]),
            TestContext.CancellationToken);
        Assert.AreEqual(2L, applier.CountRows(table.ObjectName));
    }

    public TestContext TestContext { get; set; }
}
