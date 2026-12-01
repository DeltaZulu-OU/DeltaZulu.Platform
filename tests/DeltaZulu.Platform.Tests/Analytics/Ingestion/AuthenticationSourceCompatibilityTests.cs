using Dapper;
using DeltaZulu.Platform.Data.DuckDb;
using DeltaZulu.Platform.Data.DuckDb.Ingestion;
using DeltaZulu.Platform.Data.DuckDb.Sql;
using DeltaZulu.Platform.Domain.Analytics.Schema;
using DeltaZulu.Platform.Ingestion.Ndjson;
using DeltaZulu.Platform.Ingestion.PubSub;

namespace DeltaZulu.Platform.Tests.Analytics.Ingestion;

[TestClass]
public sealed class AuthenticationSourceCompatibilityTests
{
    // Synthetic source-shaped fixtures derived from Agent WindowsEventLogInput.ToDictionary
    // at e2aac89dafc2f8499e4e4d22ebed97cec75714fe. Not captured Agent output.
    // The common assertions describe authentication semantics, not Windows event codes.
    [TestMethod]
    [DataRow(4624, "LogonSuccess")]
    [DataRow(4625, "LogonFailure")]
    public async Task WindowsAgentShape_MapsToAuthentication(int eventId, string action)
    {
        using var factory = new DuckDbConnectionFactory("DataSource=:memory:");
        var applier = new SchemaApplier(factory);
        applier.ApplyStatements(new SchemaEmitter().EmitAll(
            rawTables: SchemaConventions.RawTables,
            internalTables: SchemaConventions.InternalTables,
            parserViews: SchemaConventions.ParserViews,
            canonicalViews: SchemaConventions.CanonicalViews));

        var raw = $$"""
            {"ProviderName":"Microsoft-Windows-Security-Auditing","EventId":{{eventId}},"Channel":"Security","RecordId":42,"MachineName":"test-host","TimeCreated":"2026-11-26T10:00:00Z","TargetUserName":"alice","IpAddress":"192.0.2.10","IpPort":"12345","LogonType":"3"}
            """;
        var envelope = new RawLogEnvelope("raw.security",
            new DateTimeOffset(2026, 11, 26, 10, 1, 0, TimeSpan.Zero),
            "Security", "Microsoft-Windows-Security-Auditing", "test-host", raw);
        var roundTrip = RawLogNdjsonCodec.Read(RawLogNdjsonCodec.Write([envelope]));
        using var subscriber = new DuckDbRawLogSubscriber(applier,
            new Dictionary<string, string> { ["raw.security"] = "bronze.windows_security_event" });
        await subscriber.HandleAsync(new RawLogBatch("fixture", "raw.security", roundTrip),
            TestContext.CancellationToken);

        Assert.AreEqual(1L, applier.QueryScalar("SELECT count(*) FROM bronze.windows_security_event"));
        Assert.AreEqual(1L, applier.QueryScalar("SELECT count(*) FROM golden.Authentication"));
        Assert.AreEqual(action, factory.GetConnection().ExecuteScalar<string>("SELECT ActionType FROM golden.Authentication"));
        Assert.AreEqual("alice", factory.GetConnection().ExecuteScalar<string>("SELECT AccountName FROM golden.Authentication"));
        Assert.AreEqual("test-host", factory.GetConnection().ExecuteScalar<string>("SELECT DeviceName FROM golden.Authentication"));
        Assert.AreEqual("192.0.2.10", factory.GetConnection().ExecuteScalar<string>("SELECT SourceIP FROM golden.Authentication"));
        Assert.AreEqual("42", factory.GetConnection().ExecuteScalar<string>("SELECT ReportId FROM golden.Authentication"));
    }

    [TestMethod]
    [DataRow("{\"EventId\":4624,\"EventID\":4625}", 0, null)]
    [DataRow("{\"EventId\":4624,\"EventID\":4624,\"RecordId\":42,\"EventRecordID\":42}", 1, "42")]
    [DataRow("{\"EventID\":4625,\"EventRecordID\":43}", 1, "43")]
    [DataRow("{\"EventId\":4624,\"RecordId\":42,\"EventRecordID\":43}", 1, null)]
    [DataRow("{\"EventId\":4624}", 1, null)]
    public void EventAndRecordIdAliases_RequireConsistency(string raw, int expectedRows, string? expectedRecordId)
    {
        using var factory = new DuckDbConnectionFactory("DataSource=:memory:");
        var applier = new SchemaApplier(factory);
        applier.ApplyStatements(new SchemaEmitter().EmitAll(
            rawTables: SchemaConventions.RawTables,
            internalTables: SchemaConventions.InternalTables,
            parserViews: SchemaConventions.ParserViews,
            canonicalViews: SchemaConventions.CanonicalViews));
        var connection = factory.GetConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO bronze.windows_security_event (ingest_time, raw_log) VALUES (TIMESTAMP '2026-11-25', ?)";
        var parameter = command.CreateParameter();
        parameter.Value = raw;
        command.Parameters.Add(parameter);
        command.ExecuteNonQuery();
        Assert.AreEqual(1L, applier.QueryScalar("SELECT count(*) FROM bronze.windows_security_event"));
        Assert.AreEqual((long)expectedRows, applier.QueryScalar("SELECT count(*) FROM golden.Authentication"));
        if (expectedRows == 1)
            Assert.AreEqual(expectedRecordId, connection.ExecuteScalar<string?>("SELECT ReportId FROM golden.Authentication"));
    }

    public TestContext TestContext { get; set; }
}
