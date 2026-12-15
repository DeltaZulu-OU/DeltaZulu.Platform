using Dapper;
using DeltaZulu.LocalStream;
using DeltaZulu.Platform.Data.DuckDb;
using DeltaZulu.Platform.Data.DuckDb.Ingestion;
using DeltaZulu.Platform.Ingestion.PubSub;

namespace DeltaZulu.Platform.Tests.Analytics.Ingestion;

[TestClass]
public sealed class LocalStreamBronzeWriterTests
{
    [TestMethod]
    public async Task Consumer_RestartAfterLakeCommitBeforeCheckpointDoesNotDuplicate()
    {
        var root = Path.Combine(Path.GetTempPath(), "dz-restart-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            LocalStreamHost CreateHost() => new(new LocalStreamOptions
            {
                StoragePath = Path.Combine(root, "stream"),
                Topics = { new TopicOptions { Name = "agent.raw" } },
                Subscriptions = { new SubscriptionOptions { Id = "lake.bronze", Topic = "agent.raw", Required = true } }
            });
            var connectionString = "DataSource=" + Path.Combine(root, "lake.db");
            var routes = new Dictionary<string, string> { ["raw.test"] = "bronze.test_raw" };
            await using (var host = CreateHost())
            {
                await host.StartAsync();
                using var factory = new DuckDbConnectionFactory(connectionString, startupSql: []);
                new SchemaApplier(factory).ExecuteRaw("CREATE SCHEMA bronze; CREATE TABLE bronze.test_raw (ingest_time TIMESTAMP, source_name VARCHAR, provider VARCHAR, host VARCHAR, raw_log JSON, raw_text VARCHAR);");
                using var writer = new LocalStreamBronzeWriter(factory, routes);
                var publisher = new LocalStreamRawLogPublisher(host, "agent.raw");
                var payload = new RawLogEnvelope("raw.test", DateTimeOffset.UtcNow, "test", "provider", "host", "  {}  ", " \t original event \r\n");
                await publisher.PublishAsync(new RawLogBatch("batch-1", payload.Channel, [payload]));
                var reader = host.CreateConsumer<RawLogEnvelope>("lake.bronze");
                var count = 0;
                await foreach (var entry in reader.ReadAsync("agent.raw"))
                {
                    await writer.WriteAsync(entry);
                    count++;
                    // Deliberately leave the checkpoint uncommitted.
                }
                Assert.AreEqual(1, count);
            }
            await using (var host = CreateHost())
            {
                await host.StartAsync();
                using var factory = new DuckDbConnectionFactory(connectionString, startupSql: []);
                using var writer = new LocalStreamBronzeWriter(factory, routes);
                var consumer = new LocalStreamBronzeConsumer(host, writer, "agent.raw", "lake.bronze");
                Assert.AreEqual(1, await consumer.DrainOnceAsync());
                Assert.AreEqual(0, await consumer.DrainOnceAsync());
                Assert.AreEqual(1L, new SchemaApplier(factory).QueryScalar("SELECT count(*) FROM bronze.test_raw"));
                Assert.AreEqual(" \t original event \r\n", factory.GetConnection().QuerySingle<string>("SELECT raw_text FROM bronze.test_raw"));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task NativeSnapshot_RestoredReceiptsDeduplicateRetainedStreamReplay()
    {
        var root = Path.Combine(Path.GetTempPath(), "dz-restore-replay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            LocalStreamHost CreateHost() => new(new LocalStreamOptions
            {
                StoragePath = Path.Combine(root, "stream"),
                Topics = { new TopicOptions { Name = "agent.raw" } },
                Subscriptions = { new SubscriptionOptions { Id = "lake.bronze", Topic = "agent.raw", Required = true } }
            });
            var live = "DataSource=" + Path.Combine(root, "live.duckdb");
            var snapshot = Path.Combine(root, "snapshot.duckdb");
            var restored = Path.Combine(root, "restored.duckdb");
            var routes = new Dictionary<string, string> { ["raw.test"] = "bronze.test_raw" };
            var first = new RawLogEnvelope("raw.test", DateTimeOffset.UtcNow, "test", "provider", "host", "{\"n\":1}", " \t first event \r\n");
            var second = first with { RawLog = "{\"n\":2}", RawText = "second event" };
            var table = new DeltaZulu.Platform.Domain.Analytics.Schema.RawTableDef(
                "bronze", "test_raw",
                DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Medallion.Bronze.BronzeSourceTables.SourceRecordColumns,
                "Restore replay fixture");

            await using (var host = CreateHost())
            {
                await host.StartAsync();
                using var factory = new DuckDbConnectionFactory(live, startupSql: []);
                var applier = new SchemaApplier(factory);
                applier.EnsureTable(table);
                using var writer = new LocalStreamBronzeWriter(factory, routes);
                var publisher = new LocalStreamRawLogPublisher(host, "agent.raw");
                await publisher.PublishAsync(new RawLogBatch("batch-1", first.Channel, [first]));
                var reader = host.CreateConsumer<RawLogEnvelope>("lake.bronze");
                await foreach (var entry in reader.ReadAsync("agent.raw"))
                    await writer.WriteAsync(entry);

                // Neither record has an advanced stream checkpoint. The snapshot
                // contains the first occurrence and its matching durable receipt.
                new DuckDbMaintenance(factory).CopyNativeDatabaseToNewFile(snapshot);
                await publisher.PublishAsync(new RawLogBatch("batch-2", second.Channel, [second]));
                await foreach (var entry in reader.ReadAsync("agent.raw"))
                    await writer.WriteAsync(entry);
                Assert.AreEqual(2L, applier.CountRows(table.ObjectName));
            }

            using (var factory = new DuckDbConnectionFactory("DataSource=" + snapshot, startupSql: []))
            {
                var applier = new SchemaApplier(factory);
                Assert.AreEqual(1L, applier.CountRows(table.ObjectName));
                Assert.AreEqual(1L, applier.QueryDevelopmentScalar("SELECT count(*) FROM internal.bronze_stream_receipts"));
                new DuckDbMaintenance(factory).CopyNativeDatabaseToNewFile(restored);
            }

            await using (var host = CreateHost())
            {
                await host.StartAsync();
                using var factory = new DuckDbConnectionFactory("DataSource=" + restored, startupSql: []);
                using var writer = new LocalStreamBronzeWriter(factory, routes);
                var consumer = new LocalStreamBronzeConsumer(host, writer, "agent.raw", "lake.bronze");
                // The first retained record is already in the restored database;
                // the second must be persisted. Neither may be lost or duplicated.
                Assert.AreEqual(2, await consumer.DrainOnceAsync());
                Assert.AreEqual(0, await consumer.DrainOnceAsync());
                var applier = new SchemaApplier(factory);
                Assert.AreEqual(2L, applier.CountRows(table.ObjectName));
                Assert.AreEqual(2L, applier.QueryDevelopmentScalar("SELECT count(*) FROM internal.bronze_stream_receipts"));
                var texts = factory.GetConnection().Query<string>("SELECT raw_text FROM bronze.test_raw ORDER BY CAST(json_extract(raw_log, '$.n') AS INTEGER)").ToArray();
                CollectionAssert.AreEqual(new[] { first.RawText, second.RawText }, texts);
                Assert.IsEmpty(applier.Validate(table));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task WriteAsync_InvalidJsonRollsBackAndAllowsRetry()
    {
        using var factory = new DuckDbConnectionFactory("DataSource=:memory:", startupSql: []);
        var applier = new SchemaApplier(factory);
        applier.ExecuteRaw("CREATE SCHEMA bronze; CREATE TABLE bronze.test_raw (ingest_time TIMESTAMP, source_name VARCHAR, provider VARCHAR, host VARCHAR, raw_log JSON, raw_text VARCHAR);");
        using var writer = new LocalStreamBronzeWriter(factory, new Dictionary<string, string> { ["raw.test"] = "bronze.test_raw" });
        StreamRecord<RawLogEnvelope> Entry(string json, long offset) => new()
        {
            Topic = "agent.raw", Partition = 0, Offset = offset, EventId = $"event-{offset}",
            PublishedUtc = DateTimeOffset.UtcNow, Headers = new Dictionary<string, string>(),
            Payload = new RawLogEnvelope("raw.test", DateTimeOffset.UtcNow, "test", "provider", "host", json)
        };
        await writer.WriteAsync(Entry("{}", 0));
        await Assert.ThrowsExactlyAsync<DuckDB.NET.Data.DuckDBException>(
            async () => await writer.WriteAsync(Entry("invalid-json", 1)));
        Assert.AreEqual(1L, applier.QueryScalar("SELECT count(*) FROM bronze.test_raw"));
        Assert.AreEqual(1L, applier.QueryScalar("SELECT count(*) FROM internal.bronze_stream_receipts"));
        await writer.WriteAsync(Entry("{}", 1));
        Assert.AreEqual(2L, applier.QueryScalar("SELECT count(*) FROM bronze.test_raw"));
        Assert.AreEqual(2L, applier.QueryScalar("SELECT count(*) FROM internal.bronze_stream_receipts"));
    }

    [TestMethod]
    public async Task WriteAsync_ReplayAfterReopenDoesNotDuplicateOccurrence()
    {
        var root = Path.Combine(Path.GetTempPath(), "dz-receipts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var connectionString = "DataSource=" + Path.Combine(root, "lake.db");
            var routes = new Dictionary<string, string> { ["raw.test"] = "bronze.test_raw" };
            var payload = new RawLogEnvelope("raw.test", DateTimeOffset.UtcNow, "test", "provider", "host", "{}");
            var entry = new StreamRecord<RawLogEnvelope>
            {
                Topic = "agent.raw", Partition = 0, Offset = 0, EventId = "event-1",
                PublishedUtc = DateTimeOffset.UtcNow, Headers = new Dictionary<string, string>(), Payload = payload
            };
            using (var factory = new DuckDbConnectionFactory(connectionString, startupSql: []))
            {
                var applier = new SchemaApplier(factory);
                applier.ExecuteRaw("CREATE SCHEMA bronze; CREATE TABLE bronze.test_raw (ingest_time TIMESTAMP, source_name VARCHAR, provider VARCHAR, host VARCHAR, raw_log JSON, raw_text VARCHAR);");
                using var writer = new LocalStreamBronzeWriter(factory, routes);
                await writer.WriteAsync(entry);
            }
            using (var factory = new DuckDbConnectionFactory(connectionString, startupSql: []))
            {
                using var writer = new LocalStreamBronzeWriter(factory, routes);
                await writer.WriteAsync(entry);
                await writer.WriteAsync(new StreamRecord<RawLogEnvelope>
                {
                    Topic = entry.Topic, Partition = 0, Offset = 1, EventId = "event-2",
                    PublishedUtc = entry.PublishedUtc, Headers = entry.Headers, Payload = payload
                });
                var applier = new SchemaApplier(factory);
                Assert.AreEqual(2L, applier.QueryScalar("SELECT count(*) FROM bronze.test_raw"));
                Assert.AreEqual(2L, applier.QueryScalar("SELECT count(*) FROM internal.bronze_stream_receipts"));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
