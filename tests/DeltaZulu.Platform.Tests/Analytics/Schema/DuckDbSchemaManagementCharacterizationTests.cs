using DeltaZulu.Platform.Data.DuckDb;
using DeltaZulu.Platform.Data.DuckDb.Sql;
using DeltaZulu.Platform.Domain.Analytics.Schema;
using DuckDB.NET.Data;

namespace DeltaZulu.Platform.Tests.Analytics.Schema;

/// <summary>
/// Characterizes the existing embedded provider before changing schema management.
/// Assertions documenting defects must be inverted or replaced when the associated
/// correction is implemented. No extension download or production database is needed.
/// </summary>
[TestClass]
public sealed class DuckDbSchemaManagementCharacterizationTests
{
    [TestMethod]
    public void PhysicalDecimalOverride_IsEmittedButIgnoredByValidator()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "decimal_probe",
            [new("amount", DuckDbType.Decimal, KustoType.Decimal,
                DuckDbTypeOverride: "DECIMAL(18,2)")]);

        applier.ApplyStatements([new SchemaEmitter().EmitCreateTable(table)]);

        Assert.AreEqual("DECIMAL(18,2)", ReadScalar(factory,
            "SELECT data_type FROM duckdb_columns() WHERE schema_name = 'schema_probe' AND table_name = 'decimal_probe' AND column_name = 'amount'"));

        // F01: matching physical declaration is incorrectly reported as a mismatch.
        var mismatches = applier.Validate(table);
        Assert.HasCount(1, mismatches);
        Assert.AreEqual("amount", mismatches[0].ColumnName);
        Assert.AreEqual("DECIMAL", mismatches[0].ExpectedType);
        Assert.AreEqual("DECIMAL(18,2)", mismatches[0].ActualType);
    }

    [TestMethod]
    public void RequiredTableColumn_IsEmittedAsNullable()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = RequiredTable("nullability_probe");

        applier.ApplyStatements([new SchemaEmitter().EmitCreateTable(table)]);

        // F02: observe physical metadata and actual constraint behaviour.
        Assert.AreEqual(true, ReadScalar(factory,
            "SELECT is_nullable FROM duckdb_columns() WHERE schema_name = 'schema_probe' AND table_name = 'nullability_probe' AND column_name = 'required_value'"));
        applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.nullability_probe VALUES (NULL)");
        Assert.AreEqual(1L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM schema_probe.nullability_probe WHERE required_value IS NULL"));
    }

    [TestMethod]
    public void Validator_DoesNotDetectRequiredColumnNullabilityDrift()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = RequiredTable("drift_probe");

        // Deliberately create a nullable table independently of the emitter.
        applier.ExecuteDevelopmentSql("CREATE TABLE schema_probe.drift_probe (required_value INTEGER)");

        Assert.AreEqual(true, ReadScalar(factory,
            "SELECT is_nullable FROM duckdb_columns() WHERE schema_name = 'schema_probe' AND table_name = 'drift_probe' AND column_name = 'required_value'"));

        // F03: this is invalid under the declared table contract, yet passes validation.
        Assert.IsEmpty(applier.Validate(table));
    }

    [TestMethod]
    public void NumericAlias_IsDecimalNotDouble()
    {
        using var factory = CreateFactory();

        // F04: establish the engine's semantics, independent of the private
        // NormalizeType implementation and the existing decimal-override defect.
        Assert.AreEqual("DECIMAL(18,3)", ReadScalar(factory, "SELECT typeof(CAST(1 AS NUMERIC))"));
        Assert.AreEqual("DOUBLE", ReadScalar(factory, "SELECT typeof(CAST(1 AS DOUBLE))"));
        Assert.AreEqual("DECIMAL(18,2)", ReadScalar(factory, "SELECT typeof(CAST(1 AS NUMERIC(18,2)))"));
    }

    [TestMethod]
    public void DottedSchemaName_IsSplitInsteadOfPreservingObjectIdentity()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        applier.ExecuteDevelopmentSql("CREATE SCHEMA \"probe.segment\"");
        var table = new InternalTableDef("probe.segment", "identity_probe",
            [new("value", DuckDbType.Integer, KustoType.Int)]);
        var ddl = new SchemaEmitter().EmitCreateTable(table);

        // F05: a dot in one schema identifier is rendered as a qualification separator.
        StringAssert.Contains(ddl, "probe.segment.identity_probe");
        Assert.ThrowsExactly<DuckDBException>(() => applier.ApplyStatements([ddl]));
        Assert.AreEqual(0L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM duckdb_tables() WHERE schema_name = 'probe.segment' AND table_name = 'identity_probe'"));
    }

    [TestMethod]
    public void ReservedColumnName_IsNotQuoted()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "reserved_probe",
            [new("select", DuckDbType.Integer, KustoType.Int)]);
        var ddl = new SchemaEmitter().EmitCreateTable(table);

        // F06: SQL keyword is emitted as an ordinary unquoted identifier.
        StringAssert.Contains(ddl, "select INTEGER");
        Assert.ThrowsExactly<DuckDBException>(() => applier.ApplyStatements([ddl]));
        Assert.AreEqual(0L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM duckdb_tables() WHERE schema_name = 'schema_probe' AND table_name = 'reserved_probe'"));
    }

    [TestMethod]
    public void Validator_AcceptsMatchingIntegerTable()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "control_probe",
            [new("value", DuckDbType.Integer, KustoType.Int)]);
        applier.ApplyStatements([new SchemaEmitter().EmitCreateTable(table)]);
        Assert.IsEmpty(applier.Validate(table));
    }

    private static InternalTableDef RequiredTable(string name) =>
        new("schema_probe", name, [new("required_value", DuckDbType.Integer, KustoType.Int, Nullable: false)]);

    private static DuckDbConnectionFactory CreateFactory() =>
        new("DataSource=:memory:", ["CREATE SCHEMA schema_probe"]);

    private static object? ReadScalar(DuckDbConnectionFactory factory, string sql)
    {
        using var command = factory.GetConnection().CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
