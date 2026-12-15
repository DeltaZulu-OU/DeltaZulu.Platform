using DeltaZulu.Platform.Data.DuckDb;
using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Tests.Analytics.Schema;

[TestClass]
public sealed class DuckDbMaintenanceTests
{
    [TestMethod]
    public void ReadStatus_ReportsNativeCatalogueAndAdditionalDatabaseCount()
    {
        using var factory = new DuckDbConnectionFactory("DataSource=:memory:", startupSql: []);
        var applier = new SchemaApplier(factory);
        var maintenance = new DuckDbMaintenance(factory);
        var before = maintenance.ReadStatus();
        Assert.IsFalse(string.IsNullOrWhiteSpace(before.EngineVersion));
        Assert.IsFalse(string.IsNullOrWhiteSpace(before.CurrentDatabase));
        Assert.AreEqual(1L, before.DatabaseCount);
        applier.ExecuteDevelopmentSql("CREATE TABLE status_probe (id INTEGER)");
        applier.ExecuteDevelopmentSql("CREATE VIEW status_view AS SELECT id FROM status_probe");
        applier.ExecuteDevelopmentSql("ATTACH ':memory:' AS status_extra");

        var after = maintenance.ReadStatus();
        Assert.AreEqual(before.CurrentDatabase, after.CurrentDatabase);
        Assert.AreEqual(before.TableCount + 1, after.TableCount);
        Assert.AreEqual(before.ViewCount + 1, after.ViewCount);
        Assert.AreEqual(2L, after.DatabaseCount);
    }

    [TestMethod]
    public void NativeSnapshot_ReopensAndRestoresIntoNewFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "dz-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var live = Path.Combine(root, "live.duckdb");
        var backup = Path.Combine(root, "backup.duckdb");
        var restored = Path.Combine(root, "restored.duckdb");
        try
        {
            var definition = new InternalTableDef("schema_probe", "evidence",
                [new("id", DuckDbType.Integer, KustoType.Int, Nullable: false),
                 new("text", DuckDbType.Varchar, KustoType.String)]);
            using (var factory = new DuckDbConnectionFactory("DataSource=" + live, startupSql: []))
            {
                var applier = new SchemaApplier(factory);
                applier.EnsureTable(definition);
                applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.evidence VALUES (1, 'original')");
                var maintenance = new DuckDbMaintenance(factory);
                maintenance.Checkpoint();
                maintenance.CopyNativeDatabaseToNewFile(backup);
                Assert.ThrowsExactly<IOException>(() => maintenance.CopyNativeDatabaseToNewFile(backup));
                applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.evidence VALUES (2, 'later')");
            }
            using (var factory = new DuckDbConnectionFactory("DataSource=" + backup, startupSql: []))
            {
                var applier = new SchemaApplier(factory);
                Assert.AreEqual(1L, applier.CountRows(definition.ObjectName));
                Assert.IsEmpty(applier.Validate(definition));
                new DuckDbMaintenance(factory).CopyNativeDatabaseToNewFile(restored);
            }
            using (var factory = new DuckDbConnectionFactory("DataSource=" + restored, startupSql: []))
            {
                var applier = new SchemaApplier(factory);
                Assert.AreEqual(1L, applier.CountRows(definition.ObjectName));
                Assert.AreEqual(1L, applier.QueryDevelopmentScalar(
                    "SELECT count(*) FROM schema_probe.evidence WHERE id = 1 AND text = 'original'"));
                Assert.IsEmpty(applier.Validate(definition));
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void NativeSnapshot_RejectsMultipleAttachedDatabases()
    {
        using var factory = new DuckDbConnectionFactory("DataSource=:memory:", startupSql: []);
        var applier = new SchemaApplier(factory);
        applier.ExecuteDevelopmentSql("ATTACH ':memory:' AS other_db");
        var destination = Path.Combine(Path.GetTempPath(), "dz-rejected-" + Guid.NewGuid().ToString("N") + ".duckdb");
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            new DuckDbMaintenance(factory).CopyNativeDatabaseToNewFile(destination));
        Assert.IsFalse(File.Exists(destination));
    }
}
