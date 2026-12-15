using DeltaZulu.Platform.Data.DuckDb;
using DeltaZulu.Platform.Data.DuckDb.Sql;
using DeltaZulu.Platform.Data.DuckDb.DuckDb;
using DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Internal;
using DeltaZulu.Platform.Domain.Analytics.Schema;
using DuckDB.NET.Data;

namespace DeltaZulu.Platform.Tests.Analytics.Schema;

/// <summary>
/// Characterization and regression coverage for schema management.
/// Corrected behavior is asserted directly; remaining defect observations are
/// retained until their correction. No extension download or production database is needed.
/// </summary>
[TestClass]
public sealed class DuckDbSchemaManagementCharacterizationTests
{
    [TestMethod]
    public void PhysicalDecimalOverride_IsEmittedAndAcceptedByValidator()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "decimal_probe",
            [new("amount", DuckDbType.Decimal, KustoType.Decimal,
                PhysicalType: DuckDbPhysicalType.Decimal(18, 2))]);

        applier.ApplyStatements([new SchemaEmitter().EmitCreateTable(table)]);

        Assert.AreEqual("DECIMAL(18,2)", ReadScalar(factory,
            "SELECT data_type FROM duckdb_columns() WHERE schema_name = 'schema_probe' AND table_name = 'decimal_probe' AND column_name = 'amount'"));

        // F01 regression: validate the effective physical declaration.
        Assert.IsEmpty(applier.Validate(table));
    }

    [TestMethod]
    [DataRow("DECIMAL(18,3)")]
    [DataRow("DECIMAL(19,2)")]
    [DataRow("DOUBLE")]
    public void Validator_RejectsDecimalOverrideDrift(string storedType)
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "decimal_drift",
            [new("amount", DuckDbType.Decimal, KustoType.Decimal,
                PhysicalType: DuckDbPhysicalType.Decimal(18, 2))]);

        applier.ExecuteDevelopmentSql($"CREATE TABLE schema_probe.decimal_drift (amount {storedType})");

        var mismatches = applier.Validate(table);
        Assert.HasCount(1, mismatches);
        Assert.AreEqual("amount", mismatches[0].ColumnName);
        Assert.AreEqual("DECIMAL(18,2)", mismatches[0].ExpectedType);
        Assert.AreEqual(storedType, mismatches[0].ActualType);
    }

    [TestMethod]
    [DataRow("NUMERIC", 3)]
    [DataRow("NUMERIC(18, 2)", 2)]
    [DataRow("decimal(18, 2)", 2)]
    public void Validator_AcceptsEquivalentDecimalDeclarations(string storedDeclaration, int scale)
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "decimal_alias",
            [new("amount", DuckDbType.Decimal, KustoType.Decimal,
                PhysicalType: DuckDbPhysicalType.Decimal(18, scale))]);

        applier.ExecuteDevelopmentSql($"CREATE TABLE schema_probe.decimal_alias (amount {storedDeclaration})");
        Assert.IsEmpty(applier.Validate(table));
    }

    [TestMethod]
    public void Validator_AcceptsDefaultDecimalDeclaration()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "decimal_default",
            [new("amount", DuckDbType.Decimal, KustoType.Decimal)]);

        applier.ApplyStatements([new SchemaEmitter().EmitCreateTable(table)]);
        Assert.IsEmpty(applier.Validate(table));
    }

    [TestMethod]
    public void Validator_DoesNotTreatNumericAsDouble()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "numeric_drift",
            [new("amount", DuckDbType.Decimal, KustoType.Decimal,
                PhysicalType: DuckDbPhysicalType.Decimal(18, 3))]);

        applier.ExecuteDevelopmentSql("CREATE TABLE schema_probe.numeric_drift (amount DOUBLE)");
        var mismatches = applier.Validate(table);
        Assert.HasCount(1, mismatches);
        Assert.AreEqual("DECIMAL(18,3)", mismatches[0].ExpectedType);
        Assert.AreEqual("DOUBLE", mismatches[0].ActualType);
    }

    [TestMethod]
    public void Validator_ReportsEffectiveTypeForMissingColumn()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "missing_decimal",
            [new("id", DuckDbType.Integer, KustoType.Int),
             new("amount", DuckDbType.Decimal, KustoType.Decimal,
                 PhysicalType: DuckDbPhysicalType.Decimal(18, 2))]);

        applier.ExecuteDevelopmentSql("CREATE TABLE schema_probe.missing_decimal (id INTEGER)");
        var mismatches = applier.Validate(table);
        Assert.HasCount(1, mismatches);
        Assert.AreEqual("amount", mismatches[0].ColumnName);
        Assert.AreEqual("DECIMAL(18,2)", mismatches[0].ExpectedType);
        Assert.AreEqual("MISSING", mismatches[0].ActualType);
    }

    [TestMethod]
    public void RequiredTableColumn_EnforcesNotNull()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = RequiredTable("nullability_probe");

        applier.ApplyStatements([new SchemaEmitter().EmitCreateTable(table)]);

        // F02: observe physical metadata and actual constraint behaviour.
        Assert.AreEqual(false, ReadScalar(factory,
            "SELECT is_nullable FROM duckdb_columns() WHERE schema_name = 'schema_probe' AND table_name = 'nullability_probe' AND column_name = 'required_value'"));
        Assert.ThrowsExactly<DuckDBException>(() =>
            applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.nullability_probe VALUES (NULL)"));
        Assert.AreEqual(0L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM schema_probe.nullability_probe"));
        applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.nullability_probe VALUES (42)");
        Assert.AreEqual(1L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM schema_probe.nullability_probe"));
        Assert.IsEmpty(applier.Validate(table));
    }

    [TestMethod]
    public void NullableTableColumn_PreservesNull()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new RawTableDef("schema_probe", "nullable_probe",
            [new("optional_value", DuckDbType.Integer, KustoType.Int)], "Test fixture");

        applier.ApplyStatements([new SchemaEmitter().EmitCreateTable(table)]);
        applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.nullable_probe VALUES (NULL)");
        Assert.AreEqual(1L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM schema_probe.nullable_probe WHERE optional_value IS NULL"));
        Assert.IsEmpty(applier.Validate(table));
    }

    [TestMethod]
    [DataRow(false, true, "NOT NULL", "NULL")]
    [DataRow(true, false, "NULL", "NOT NULL")]
    public void Validator_DetectsTableNullabilityDrift(bool declaredNullable, bool storedNullable,
        string expectedConstraint, string storedConstraint)
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "drift_probe",
            [new("required_value", DuckDbType.Integer, KustoType.Int, Nullable: declaredNullable)]);

        var constraint = storedNullable ? "" : " NOT NULL";
        applier.ExecuteDevelopmentSql($"CREATE TABLE schema_probe.drift_probe (required_value INTEGER{constraint})");

        // F03: detect both weakening and unintended strengthening of the contract.
        var mismatches = applier.Validate(table);
        Assert.HasCount(1, mismatches);
        Assert.AreEqual("required_value", mismatches[0].ColumnName);
        Assert.AreEqual(expectedConstraint, mismatches[0].ExpectedType);
        Assert.AreEqual(storedConstraint, mismatches[0].ActualType);
        StringAssert.Contains(mismatches[0].Message, "nullability mismatch");
    }

    [TestMethod]
    public void Validator_DoesNotTreatViewMetadataAsTableConstraints()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = RequiredTable("view_source");
        var view = new InternalViewDef("schema_probe", "view_probe",
            InternalViewKind.SourceLatest, table.Columns);

        applier.EnsureTable(table);
        applier.ExecuteDevelopmentSql("CREATE VIEW schema_probe.view_probe AS SELECT required_value FROM schema_probe.view_source");
        // DuckDB may describe a view output as nullable even if its underlying
        // table enforces NOT NULL. View semantic contracts are qualified separately.
        Assert.IsEmpty(applier.Validate(view));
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
    public void SchemaObjectIdentity_PreservesDotsAndEmbeddedQuotes()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("probe.segment", "table.part",
            [new("column\"part", DuckDbType.Integer, KustoType.Int)]);
        var emitter = new SchemaEmitter();

        applier.ApplyStatements(emitter.EmitAll([], [table], [], []));

        Assert.AreEqual(1L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM duckdb_tables() WHERE schema_name = 'probe.segment' AND table_name = 'table.part'"));
        Assert.AreEqual(1L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM duckdb_columns() WHERE schema_name = 'probe.segment' AND table_name = 'table.part' AND column_name = 'column\"part'"));
        Assert.IsEmpty(applier.Validate(table));
    }

    [TestMethod]
    public void ReservedSchemaTableAndColumnNames_AreQuoted()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("select", "order",
            [new("from", DuckDbType.Integer, KustoType.Int)]);
        var emitter = new SchemaEmitter();

        applier.ApplyStatements(emitter.EmitAll([], [table], [], []));
        applier.ExecuteDevelopmentSql("INSERT INTO \"select\".\"order\" VALUES (42)");

        Assert.AreEqual(42L, applier.QueryDevelopmentScalar("SELECT \"from\" FROM \"select\".\"order\""));
        Assert.IsEmpty(applier.Validate(table));
    }

    [TestMethod]
    public void InternalViewIdentity_PreservesDeclaredComponents()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var view = InternalSchemaCatalog.SourceLatest with { Schema = "probe.segment", Name = "view.part" };
        applier.ApplyCatalog([], [InternalSchemaCatalog.SourceObservations], [], [], [view]);

        Assert.AreEqual(0L, applier.CountRows(view.ObjectName));
        Assert.AreEqual(1L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM duckdb_views() WHERE schema_name = 'probe.segment' AND view_name = 'view.part'"));
    }

    [TestMethod]
    public void ParserAndCanonicalViews_QuoteReservedSourceAndColumnNames()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var column = new ColumnDef("select", DuckDbType.Integer, KustoType.Int);
        var table = new InternalTableDef("schema_probe", "order", [column]);
        var mapping = new DeltaZulu.Platform.Domain.Analytics.Mapping.MappingQueryDef(
            "schema_probe.order", null,
            [DeltaZulu.Platform.Domain.Analytics.Mapping.MapDsl.Map("select",
                DeltaZulu.Platform.Domain.Analytics.Mapping.MapDsl.Col("select"))]);
        var parser = new ParserViewDef("schema_probe", "where", "test", "group", mapping, [column]);
        var canonical = new CanonicalViewDef("schema_probe", "group", ["schema_probe.where"], [column]);
        var emitter = new SchemaEmitter();

        applier.ApplyStatements(emitter.EmitAll([], [table], [parser], [canonical]));
        applier.ExecuteDevelopmentSql("INSERT INTO \"schema_probe\".\"order\" VALUES (42)");

        Assert.AreEqual(42L, applier.QueryDevelopmentScalar("SELECT \"select\" FROM \"schema_probe\".\"group\""));
        Assert.IsEmpty(applier.Validate(parser));
        Assert.IsEmpty(applier.Validate(canonical));
    }

    [TestMethod]
    public void Validator_DetectsReorderedSameTypeTableColumns()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var expected = new InternalTableDef("schema_probe", "order_probe",
            [new("tenant_id", DuckDbType.Varchar, KustoType.String),
             new("agent_id", DuckDbType.Varchar, KustoType.String)]);

        applier.ExecuteDevelopmentSql("CREATE TABLE schema_probe.order_probe (agent_id VARCHAR, tenant_id VARCHAR)");

        var mismatches = applier.Validate(expected);
        Assert.HasCount(2, mismatches);
        Assert.AreEqual("tenant_id", mismatches[0].ColumnName);
        Assert.AreEqual("ORDINAL 1", mismatches[0].ExpectedType);
        Assert.AreEqual("ORDINAL 2", mismatches[0].ActualType);
        Assert.AreEqual("agent_id", mismatches[1].ColumnName);
        Assert.AreEqual("ORDINAL 2", mismatches[1].ExpectedType);
        Assert.AreEqual("ORDINAL 1", mismatches[1].ActualType);
    }

    [TestMethod]
    public void Validator_DetectsReorderedViewColumns()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var expected = new InternalViewDef("schema_probe", "order_view",
            InternalViewKind.SourceLatest,
            [new("first_value", DuckDbType.Integer, KustoType.Int),
             new("second_value", DuckDbType.Integer, KustoType.Int)]);

        applier.ExecuteDevelopmentSql("CREATE VIEW schema_probe.order_view AS SELECT 2 AS second_value, 1 AS first_value");

        var mismatches = applier.Validate(expected);
        Assert.HasCount(2, mismatches);
        Assert.AreEqual("ORDINAL 2", mismatches[0].ActualType);
        Assert.AreEqual("ORDINAL 1", mismatches[1].ActualType);
    }

    [TestMethod]
    public void Validator_AcceptsMatchingOrderWithCaseInsensitiveNames()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var expected = new InternalTableDef("schema_probe", "case_probe",
            [new("FirstValue", DuckDbType.Integer, KustoType.Int),
             new("SecondValue", DuckDbType.Integer, KustoType.Int)]);

        applier.ExecuteDevelopmentSql("CREATE TABLE schema_probe.case_probe (firstvalue INTEGER, secondvalue INTEGER)");
        Assert.IsEmpty(applier.Validate(expected));
    }

    [TestMethod]
    public void Validator_ReportsMissingExtraAndDisplacedColumns()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var expected = new InternalTableDef("schema_probe", "shape_probe",
            [new("first_value", DuckDbType.Integer, KustoType.Int),
             new("missing_value", DuckDbType.Integer, KustoType.Int)]);

        applier.ExecuteDevelopmentSql("CREATE TABLE schema_probe.shape_probe (extra_value INTEGER, first_value INTEGER)");

        var mismatches = applier.Validate(expected);
        Assert.HasCount(3, mismatches);
        Assert.Contains(m => m.ColumnName == "first_value" && m.ActualType == "ORDINAL 2", mismatches);
        Assert.Contains(m => m.ColumnName == "missing_value" && m.ActualType == "MISSING", mismatches);
        Assert.Contains(m => m.ColumnName == "extra_value" && m.ExpectedType == "NOT_EXPECTED", mismatches);
    }

    [TestMethod]
    public void TypedNullProjection_PreservesPhysicalDecimalAndTimestampTypes()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var source = new InternalTableDef("schema_probe", "typed_null_source",
            [new("id", DuckDbType.Integer, KustoType.Int)]);
        var columns = new ColumnDef[]
        {
            new("amount", DuckDbType.Decimal, KustoType.Decimal,
                PhysicalType: DuckDbPhysicalType.Decimal(18, 2)),
            new("observed_at", DuckDbType.Timestamp, KustoType.DateTime,
                PhysicalType: DuckDbPhysicalType.Timestamp(LogicalTimestampPrecision.Nanoseconds))
        };
        var mapping = new DeltaZulu.Platform.Domain.Analytics.Mapping.MappingQueryDef(
            "schema_probe.typed_null_source", null,
            [new("amount", new DeltaZulu.Platform.Domain.Analytics.Mapping.LiteralExpr(null)),
             new("observed_at", new DeltaZulu.Platform.Domain.Analytics.Mapping.LiteralExpr(null))]);
        var view = new ParserViewDef("schema_probe", "typed_null_view", "test", "test", mapping, columns);

        applier.ApplyStatements(new SchemaEmitter().EmitAll([], [source], [view], []));
        applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.typed_null_source VALUES (1)");

        Assert.IsEmpty(applier.Validate(view));
        Assert.AreEqual("DECIMAL(18,2)", ReadScalar(factory, "SELECT typeof(amount) FROM schema_probe.typed_null_view"));
        Assert.AreEqual("TIMESTAMP_NS", ReadScalar(factory, "SELECT typeof(observed_at) FROM schema_probe.typed_null_view"));
        Assert.AreEqual(1L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM schema_probe.typed_null_view WHERE amount IS NULL AND observed_at IS NULL"));
    }

    [TestMethod]
    public void PhysicalType_RejectsInvalidDecimalParametersAndConflictingKind()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => DuckDbPhysicalType.Decimal(39, 2));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => DuckDbPhysicalType.Decimal(18, 19));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => DuckDbPhysicalType.Decimal(18, -1));
        var column = new ColumnDef("value", DuckDbType.Integer, KustoType.Int,
            PhysicalType: DuckDbPhysicalType.Decimal(18, 2));
        Assert.ThrowsExactly<InvalidOperationException>(() => column.EffectiveDuckDbType.ToSql());
    }

    [TestMethod]
    public void StructuredMappingSources_PreserveDottedComponents()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var column = new ColumnDef("value", DuckDbType.Integer, KustoType.Int);
        var table = new InternalTableDef("probe.segment", "table.part", [column]);
        var mapping = new DeltaZulu.Platform.Domain.Analytics.Mapping.MappingQueryDef(
            table.ObjectName, null,
            [new("value", new DeltaZulu.Platform.Domain.Analytics.Mapping.ColumnExpr("value"))]);
        var parser = new ParserViewDef("probe.segment", "parser.part", "test", "test", mapping, [column]);
        var canonical = new CanonicalViewDef("probe.segment", "canonical.part",
            new SchemaObjectName[] { parser.ObjectName }, [column]);

        applier.ApplyStatements(new SchemaEmitter().EmitAll([], [table], [parser], [canonical]));
        applier.ExecuteDevelopmentSql("INSERT INTO \"probe.segment\".\"table.part\" VALUES (42)");

        Assert.AreEqual(42L, applier.QueryDevelopmentScalar("SELECT value FROM \"probe.segment\".\"canonical.part\""));
        Assert.IsEmpty(applier.Validate(canonical));
    }

    [TestMethod]
    public void SchemaFingerprint_DistinguishesPhysicalTypeOrderAndNullability()
    {
        var amount = new ColumnDef("amount", DuckDbType.Decimal, KustoType.Decimal,
            PhysicalType: DuckDbPhysicalType.Decimal(18, 2));
        var id = new ColumnDef("id", DuckDbType.Integer, KustoType.Int);
        var table = new InternalTableDef("schema_probe", "fingerprint", [id, amount]);
        var baseline = SchemaFingerprint.FromInternalTable(table);
        Assert.AreEqual(baseline, SchemaFingerprint.FromInternalTable(table));
        Assert.AreNotEqual(baseline.SchemaHash, SchemaFingerprint.FromInternalTable(
            table with { Columns = [id, amount with { PhysicalType = DuckDbPhysicalType.Decimal(18, 3) }] }).SchemaHash);
        Assert.AreNotEqual(baseline.SchemaHash, SchemaFingerprint.FromInternalTable(
            table with { Columns = [amount, id] }).SchemaHash);
        Assert.AreNotEqual(baseline.SchemaHash, SchemaFingerprint.FromInternalTable(
            table with { Columns = [id with { Nullable = false }, amount] }).SchemaHash);
    }

    [TestMethod]
    public void SchemaFingerprint_DistinguishesComponentBoundariesAndLiteralWhitespace()
    {
        var first = new InternalTableDef("a.b", "c", [new("value", DuckDbType.Integer, KustoType.Int)]);
        var second = first with { Schema = "a", Name = "b.c" };
        var firstHash = SchemaFingerprint.FromInternalTable(first);
        var secondHash = SchemaFingerprint.FromInternalTable(second);
        Assert.AreNotEqual(firstHash.ObjectName, secondHash.ObjectName);
        Assert.AreNotEqual(firstHash.SchemaHash, secondHash.SchemaHash);

        var view = new InternalViewDef("schema_probe", "literal_probe", InternalViewKind.SourceLatest,
            [new("value", DuckDbType.Varchar, KustoType.String)]);
        Assert.AreNotEqual(SchemaFingerprint.FromInternalView(view, "SELECT 'a b' AS value").SchemaHash,
            SchemaFingerprint.FromInternalView(view, "SELECT 'a  b' AS value").SchemaHash);
    }

    [TestMethod]
    public void ApplyCatalog_RejectsDriftAndRollsBackNewObjects()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        applier.ExecuteDevelopmentSql("CREATE TABLE schema_probe.existing (value VARCHAR)");
        var existing = new InternalTableDef("schema_probe", "existing",
            [new("value", DuckDbType.Integer, KustoType.Int)]);
        var additional = RequiredTable("new_table");

        var error = Assert.ThrowsExactly<InvalidOperationException>(() =>
            applier.ApplyCatalog([], [additional, existing], [], []));
        StringAssert.Contains(error.Message, "Schema drift");
        Assert.AreEqual(0L, applier.QueryDevelopmentScalar(
            "SELECT count(*) FROM duckdb_tables() WHERE schema_name = 'schema_probe' AND table_name = 'new_table'"));
        Assert.AreEqual("VARCHAR", ReadScalar(factory,
            "SELECT data_type FROM duckdb_columns() WHERE schema_name = 'schema_probe' AND table_name = 'existing'"));
    }

    [TestMethod]
    public void ApplyCatalog_ReappliesMatchingSchemaWithoutLosingData()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = RequiredTable("catalog_probe");
        applier.ApplyCatalog([], [table], [], []);
        applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.catalog_probe VALUES (42)");
        applier.ApplyCatalog([], [table], [], []);
        Assert.AreEqual(1L, applier.CountRows(table.ObjectName));
        Assert.IsEmpty(applier.Validate(table));
    }

    [TestMethod]
    public void TypedInsert_UsesFieldNamesAndRollsBackIncompleteRows()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = new InternalTableDef("schema_probe", "typed_insert",
            [new("tenant_id", DuckDbType.Varchar, KustoType.String, Nullable: false),
             new("agent_id", DuckDbType.Varchar, KustoType.String, Nullable: false)]);
        applier.EnsureTable(table);

        IReadOnlyDictionary<string, object?> row = new Dictionary<string, object?>
        {
            ["agent_id"] = "agent",
            ["tenant_id"] = "tenant"
        };
        applier.AppendRows(table, [row], 1);
        Assert.AreEqual("tenant:agent", ReadScalar(factory,
            "SELECT tenant_id || ':' || agent_id FROM schema_probe.typed_insert"));

        IReadOnlyDictionary<string, object?> incomplete = new Dictionary<string, object?>
        {
            ["tenant_id"] = "tenant",
            ["other"] = "wrong"
        };
        Assert.ThrowsExactly<ArgumentException>(() => applier.AppendRows(table, [row, incomplete], 1));
        Assert.AreEqual(1L, applier.CountRows(table.ObjectName));
    }

    [TestMethod]
    public void SharedSession_ConcurrentBatchesRemainSeparate()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = RequiredTable("concurrent_probe");
        applier.EnsureTable(table);

        Parallel.For(0, 32, i =>
        {
            IReadOnlyDictionary<string, object?> row = new Dictionary<string, object?>
            {
                ["required_value"] = i
            };
            applier.AppendRows(table, [row], 1);
            _ = applier.CountRows(table.ObjectName);
        });

        Assert.AreEqual(32L, applier.CountRows(table.ObjectName));
        Assert.AreEqual(32L, applier.QueryDevelopmentScalar(
            "SELECT count(DISTINCT required_value) FROM schema_probe.concurrent_probe"));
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

    [TestMethod]
    public void CompositePrimaryKey_IsEmittedValidatedAndFingerprinted()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var receipt = InternalSchemaCatalog.BronzeStreamReceipts;
        applier.EnsureTable(receipt);
        Assert.IsEmpty(applier.Validate(receipt));
        var changed = receipt with { PrimaryKeyColumns = ["event_id", "topic"] };
        Assert.HasCount(1, applier.Validate(changed));
        Assert.AreNotEqual(SchemaFingerprint.FromInternalTable(receipt).SchemaHash,
            SchemaFingerprint.FromInternalTable(changed).SchemaHash);
        Assert.ThrowsExactly<ArgumentException>(() => new SchemaEmitter().EmitCreateTable(
            receipt with { PrimaryKeyColumns = ["missing"] }));
        applier.ExecuteDevelopmentSql("CREATE TABLE internal.receipt_without_key (topic VARCHAR NOT NULL, partition_id INTEGER NOT NULL, stream_offset BIGINT NOT NULL, event_id VARCHAR NOT NULL)");
        Assert.HasCount(1, applier.Validate(receipt with { Name = "receipt_without_key" }));
    }

    [TestMethod]
    public void ApplyCatalog_RecordsInternalViewProvenanceInTheSameTransaction()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = InternalSchemaCatalog.SourceObservations;
        var view = InternalSchemaCatalog.SourceLatest;
        var tables = new[] { InternalSchemaCatalog.SchemaProvenance, table };
        applier.ApplyCatalog([], tables, [], [], [view]);

        var recorder = new SchemaProvenanceRecorder(factory);
        Assert.HasCount(3, recorder.ReadRecordedProvenance());
        var detector = new SchemaProvenanceDriftDetector(recorder);
        var matching = detector.DetectDrift([], tables, [], [], [view]);
        Assert.IsTrue(matching.All(d => d.Status == SchemaProvenanceDriftStatus.Unchanged));
        var changed = view with { Columns = [.. view.Columns, new("additional", DuckDbType.Varchar, KustoType.String)] };
        Assert.AreEqual(SchemaProvenanceDriftStatus.ChangedObject,
            detector.DetectDrift([], tables, [], [], [changed]).Single(d => d.ObjectName == view.QualifiedName).Status);
        Assert.ThrowsExactly<SchemaMigrationSafetyException>(() => applier.ApplyCatalog([],
            [InternalSchemaCatalog.SchemaProvenance, table with { Columns = [new("wrong", DuckDbType.Varchar, KustoType.String)] }],
            [], [], [changed]));
        Assert.IsTrue(detector.DetectDrift([], tables, [], [], [view]).All(d => d.Status == SchemaProvenanceDriftStatus.Unchanged));
    }

    [TestMethod]
    public void InternalViews_UseDeclaredKindsWithoutRawSqlInDomain()
    {
        var emitter = new SchemaEmitter();
        var views = InternalSchemaCatalog.InternalViews;
        Assert.AreEqual(Enum.GetValues<InternalViewKind>().Length, views.Count);
        Assert.AreEqual(views.Count, views.Select(v => v.Kind).Distinct().Count());
        foreach (var view in views)
            Assert.Contains("CREATE OR REPLACE VIEW", emitter.EmitInternalView(view));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() =>
            emitter.EmitInternalView(views[0] with { Kind = (InternalViewKind)int.MaxValue }));
    }

    [TestMethod]
    public void ApplicationBoundary_DoesNotExposeRawSqlOrNativeReaders()
    {
        var methods = typeof(SchemaApplier).GetMethods();
        var restricted = new[] { "ApplyStatements", "ExecuteDevelopmentSql", "ExecuteRaw",
            "ExecuteParameterized", "QueryDevelopmentScalar", "QueryScalar", "ReplaceDevelopmentFixture" };
        Assert.IsFalse(methods.Any(m => restricted.Contains(m.Name)));
        Assert.IsFalse(typeof(QueryRuntime).GetMethods().Any(m =>
            m.GetParameters().Any(p => p.ParameterType == typeof(Func<DuckDBDataReader, bool>))));
        Assert.IsFalse(typeof(DuckDbConnectionFactory).GetConstructors().Any(c =>
            c.GetParameters().Any(p => p.ParameterType == typeof(IReadOnlyList<string>))));
    }

    [TestMethod]
    public void DevelopmentSeed_UsesBuiltInCatalogueAndSkipsExistingCompleteFixtures()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        applier.ApplyCatalog(SchemaConventions.RawTables, [], [], []);
        var first = applier.SeedDevelopmentMedallionSources();
        Assert.HasCount(3, first);
        Assert.AreEqual(500L, first.Sum(x => x.FinalRows));
        Assert.IsTrue(first.All(x => x.ExistingRows == 0 && x.FinalRows == x.ExpectedRows));
        var second = applier.SeedDevelopmentMedallionSources();
        Assert.IsTrue(second.All(x => x.ExistingRows == x.ExpectedRows && x.FinalRows == x.ExpectedRows));
    }

    [TestMethod]
    public void Validator_RejectsMissingObjectAndWrongObjectKind()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var expected = new InternalTableDef("schema_probe", "kind_probe",
            [new("value", DuckDbType.Integer, KustoType.Int)]);
        var missing = applier.Validate(expected);
        Assert.HasCount(1, missing);
        Assert.AreEqual("MISSING", missing[0].ActualType);

        applier.ExecuteDevelopmentSql("CREATE VIEW schema_probe.kind_probe AS SELECT 42 AS value");
        var wrongKind = applier.Validate(expected);
        Assert.HasCount(1, wrongKind);
        Assert.AreEqual("TABLE", wrongKind[0].ExpectedType);
        Assert.AreEqual("VIEW", wrongKind[0].ActualType);
    }

    [TestMethod]
    public void Validator_RejectsUnexpectedPrimaryKey()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var expected = RequiredTable("unexpected_key");
        applier.ExecuteDevelopmentSql("CREATE TABLE schema_probe.unexpected_key (required_value INTEGER PRIMARY KEY)");
        var mismatches = applier.Validate(expected);
        Assert.HasCount(1, mismatches);
        Assert.AreEqual("PRIMARY KEY", mismatches[0].ColumnName);
        Assert.IsEmpty(mismatches[0].ExpectedType);
        Assert.AreEqual("required_value", mismatches[0].ActualType);
    }

    [TestMethod]
    public void ApplyCatalog_ActiveCatalogueReappliesWithoutDroppingDataOrProvenance()
    {
        using var factory = new DuckDbConnectionFactory("DataSource=:memory:", startupSql: []);
        var applier = new SchemaApplier(factory);
        int Apply() => applier.ApplyCatalog(SchemaConventions.RawTables, SchemaConventions.InternalTables,
            SchemaConventions.ParserViews, SchemaConventions.CanonicalViews, SchemaConventions.InternalViews);
        var ddlCount = Apply();

        var expectedCount = SchemaConventions.RawTables.Count + SchemaConventions.InternalTables.Count +
            SchemaConventions.ParserViews.Count + SchemaConventions.CanonicalViews.Count +
            SchemaConventions.InternalViews.Count;
        var recorder = new SchemaProvenanceRecorder(factory);
        var before = recorder.ReadRecordedProvenance();
        Assert.HasCount(expectedCount, before);
        Assert.AreEqual(500L, applier.SeedDevelopmentMedallionSources().Sum(r => r.FinalRows));

        Assert.AreEqual(ddlCount, Apply());
        CollectionAssert.AreEqual(before.ToArray(), recorder.ReadRecordedProvenance().ToArray());
        Assert.AreEqual(500L, SchemaConventions.RawTables.Sum(t => applier.CountRows(t.ObjectName)));
        foreach (var view in SchemaConventions.CanonicalViews.Cast<SchemaObjectDef>().Concat(SchemaConventions.InternalViews))
            Assert.IsEmpty(applier.Validate(view), view.QualifiedName);

        var drift = new SchemaProvenanceDriftDetector(recorder).DetectDrift(SchemaConventions.RawTables,
            SchemaConventions.InternalTables, SchemaConventions.ParserViews, SchemaConventions.CanonicalViews,
            SchemaConventions.InternalViews);
        Assert.HasCount(expectedCount, drift);
        Assert.IsTrue(drift.All(d => d.Status == SchemaProvenanceDriftStatus.Unchanged));
    }

    [TestMethod]
    public void ApplyCatalog_BlocksChangedViewAndPreservesPreviousDefinitionAndLedger()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var table = RequiredTable("guard_source");
        var column = new ColumnDef("value", DuckDbType.Integer, KustoType.Int);
        var mapping = new DeltaZulu.Platform.Domain.Analytics.Mapping.MappingQueryDef(
            table.ObjectName, null,
            [new("value", new DeltaZulu.Platform.Domain.Analytics.Mapping.LiteralExpr(1))]);
        var view = new ParserViewDef("schema_probe", "guard_view", "test", "test", mapping, [column]);
        var tables = new[] { InternalSchemaCatalog.SchemaProvenance, table };
        applier.ApplyCatalog([], tables, [view], []);
        applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.guard_source VALUES (42)");

        var recorder = new SchemaProvenanceRecorder(factory);
        var before = recorder.ReadRecordedProvenance().ToArray();
        var changed = view with { Mapping = mapping with
        {
            Projections = [new("value", new DeltaZulu.Platform.Domain.Analytics.Mapping.LiteralExpr(2))]
        } };
        var additional = RequiredTable("guard_additional");
        var blocked = Assert.ThrowsExactly<SchemaMigrationSafetyException>(() =>
            applier.ApplyCatalog([], [.. tables, additional], [changed], []));
        Assert.IsTrue(blocked.Report.ShouldBlock);
        Assert.IsTrue(blocked.Report.UnsafeAssessments.Any(a => a.ObjectName == view.QualifiedName &&
            a.DriftStatus == SchemaProvenanceDriftStatus.ChangedObject));
        Assert.AreEqual(1L, applier.QueryDevelopmentScalar("SELECT value FROM schema_probe.guard_view"));
        Assert.AreEqual("MISSING", applier.Validate(additional).Single().ActualType);
        CollectionAssert.AreEqual(before, recorder.ReadRecordedProvenance().ToArray());
    }

    [TestMethod]
    public void ApplyCatalog_AllowsAdditionsButBlocksOmissionOfRecordedObjects()
    {
        using var factory = CreateFactory();
        var applier = new SchemaApplier(factory);
        var first = RequiredTable("guard_first");
        var second = RequiredTable("guard_second");
        var ledger = InternalSchemaCatalog.SchemaProvenance;
        applier.ApplyCatalog([], [ledger, first], [], []);
        applier.ExecuteDevelopmentSql("INSERT INTO schema_probe.guard_first VALUES (7)");

        applier.ApplyCatalog([], [ledger, first, second], [], []);
        Assert.IsEmpty(applier.Validate(second));
        var recorder = new SchemaProvenanceRecorder(factory);
        var before = recorder.ReadRecordedProvenance().ToArray();
        var blocked = Assert.ThrowsExactly<SchemaMigrationSafetyException>(() =>
            applier.ApplyCatalog([], [ledger, second], [], []));
        Assert.IsTrue(blocked.Report.UnsafeAssessments.Any(a => a.ObjectName == first.QualifiedName &&
            a.DriftStatus == SchemaProvenanceDriftStatus.MissingObject));
        Assert.AreEqual(1L, applier.CountRows(first.ObjectName));
        CollectionAssert.AreEqual(before, recorder.ReadRecordedProvenance().ToArray());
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
