using DeltaZulu.Platform.Domain.Analytics.Mapping;
using DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Medallion.Golden;
using DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Medallion.Silver.Lookups;
using static DeltaZulu.Platform.Domain.Analytics.Mapping.MapDsl;

namespace DeltaZulu.Platform.Domain.Analytics.Schema.Definitions.Medallion.Silver;

/// <summary>
/// <para>Active Phase 1A Silver parser contributors.</para>
/// <para>
/// All active contributors keep source-specific interpretation in Silver:
/// selectors, event-time extraction, tolerant optional conversions, and Golden
/// projections are declared per source/event shape.
/// </para>
/// </summary>
public static class SilverParserContributors
{
    public static readonly ParserViewDef DnsServerQueryEvent = CreateParser(
     schema: "silver",
     name: "v_dns_server_query_event",
     sourceName: "Windows DNS Server EVTX query event",
     canonicalTarget: "Dns",
     sourceObject: "bronze.dns_server_event",
     filter: WindowsDnsServerEvtxQuerySelector(),
     columns: GoldenEventContracts.DnsColumns,
     projections:
     [
        ..EventTimeProjections("$.TimeCreated", alternatePath: "$.EventTime"),

        Map("DeviceName", Col("host")),

        Map("ActionType", Lit("DnsQuery")),

        Map("QueryName", Fn(
            "COALESCE",
            JsonText(Col("raw_log"), "$.QueryName"),
            JsonText(Col("raw_log"), "$.QNAME"))),

        Map("QueryType", Fn(
            "COALESCE",
            JsonText(Col("raw_log"), "$.QueryType"),
            JsonText(Col("raw_log"), "$.QTYPE"))),

        Map("ResponseCode", Fn(
            "COALESCE",
            JsonText(Col("raw_log"), "$.ResponseCode"),
            JsonText(Col("raw_log"), "$.RCODE"))),

        Map("ResponseName", Fn(
            "COALESCE",
            JsonText(Col("raw_log"), "$.ResponseName"),
            JsonText(Col("raw_log"), "$.AnswerName"))),

        Map("ResponseIP", Fn(
            "COALESCE",
            JsonText(Col("raw_log"), "$.ResponseIP"),
            JsonText(Col("raw_log"), "$.ResponseIp"),
            JsonText(Col("raw_log"), "$.AnswerIP"))),

        Map("SrcIpAddr", Fn(
            "COALESCE",
            JsonText(Col("raw_log"), "$.ClientIp"),
            JsonText(Col("raw_log"), "$.ClientIP"),
            JsonText(Col("raw_log"), "$.SourceIp"),
            JsonText(Col("raw_log"), "$.SourceIP"))),

        Map("SrcPortNumber", TryCast(Fn(
            "COALESCE",
            JsonText(Col("raw_log"), "$.ClientPort"),
            JsonText(Col("raw_log"), "$.SourcePort")), DuckDbType.Integer)),

        Map("Protocol", JsonText(Col("raw_log"), "$.Protocol")),

        Map("ReportId", WindowsRecordId()),

        Map("AdditionalFields", Col("raw_log"))
     ],
     description: "Windows DNS Server EVTX-style query contributor for Dns.");

    public static readonly ParserViewDef DnsWindowsSysmonEid22 = CreateParser(
        schema: "silver",
        name: "v_dns_windows_sysmon_eid22",
        sourceName: "Windows Sysmon Event ID 22",
        canonicalTarget: "Dns",
        sourceObject: "bronze.windows_sysmon_event",
        filter: EventIdEquals("22"),
        columns: GoldenEventContracts.DnsColumns,
        projections:
        [
            ..EventTimeProjections("$.UtcTime", sourceDefinesUtc: true),
            Map("DeviceName", Col("host")),
            Map("ActionType", Lit("DnsQuery")),
            Map("QueryName", JsonText(Col("raw_log"), "$.QueryName")),
            Map("QueryType", Lit(null)),
            Map("ResponseCode", JsonText(Col("raw_log"), "$.QueryStatus")),
            Map("ResponseName", JsonText(Col("raw_log"), "$.QueryResults")),
            Map("ResponseIP", Lit(null)),
            Map("SrcIpAddr", Lit(null)),
            Map("SrcPortNumber", Lit(null)),
            Map("Protocol", Lit(null)),
            Map("ReportId", WindowsRecordId()),
            Map("AdditionalFields", Col("raw_log"))
        ],
        description: "Sysmon Event ID 22 contributor for Dns.");

    public static readonly ParserViewDef NetworkSessionWindowsSecurityEid5156 = CreateParser(
        schema: "silver",
        name: "v_networksession_windows_security_eid5156",
        sourceName: "Windows Security Event ID 5156",
        canonicalTarget: "NetworkSession",
        sourceObject: "bronze.windows_security_event",
        filter: EventIdEquals("5156"),
        columns: GoldenEventContracts.NetworkSessionColumns,
        projections:
        [
            ..EventTimeProjections("$.TimeCreated"),
            Map("DeviceName", Col("host")),
            Map("ActionType", Lit("ConnectionAllowed")),
            Map("LocalIP", JsonText(Col("raw_log"), "$.SourceAddress")),
            Map("LocalPort", TryCast(JsonText(Col("raw_log"), "$.SourcePort"), DuckDbType.Integer)),
            Map("RemoteIP", JsonText(Col("raw_log"), "$.DestAddress")),
            Map("RemotePort", TryCast(JsonText(Col("raw_log"), "$.DestPort"), DuckDbType.Integer)),
            Map("Protocol", JsonText(Col("raw_log"), "$.Protocol")),
            Map("RemoteUrl", Lit(null)),
            Map("LocalIPType", Lit(null)),
            Map("RemoteIPType", Lit(null)),
            Map("InitiatingProcessFileName", RegexExtract(JsonText(Col("raw_log"), "$.Application"), @"[^\\]+$", 0)),
            Map("InitiatingProcessFolderPath", JsonText(Col("raw_log"), "$.Application")),
            Map("InitiatingProcessId", Lit(null)),
            Map("InitiatingProcessCommandLine", Lit(null)),
            Map("InitiatingProcessAccountName", Lit(null)),
            Map("InitiatingProcessSHA256", Lit(null)),
            Map("ReportId", WindowsRecordId())
        ],
        description: "Windows Security 5156 contributor for NetworkSession.");

    public static readonly ParserViewDef NetworkSessionWindowsSysmonEid3 = CreateParser(
        schema: "silver",
        name: "v_networksession_windows_sysmon_eid3",
        sourceName: "Windows Sysmon Event ID 3",
        canonicalTarget: "NetworkSession",
        sourceObject: "bronze.windows_sysmon_event",
        filter: EventIdEquals("3"),
        columns: GoldenEventContracts.NetworkSessionColumns,
        projections:
        [
            ..EventTimeProjections("$.UtcTime", sourceDefinesUtc: true),
            Map("DeviceName", Col("host")),
            Map("ActionType", Lit("ConnectionSuccess")),
            Map("LocalIP", JsonText(Col("raw_log"), "$.SourceIp")),
            Map("LocalPort", TryCast(JsonText(Col("raw_log"), "$.SourcePort"), DuckDbType.Integer)),
            Map("RemoteIP", JsonText(Col("raw_log"), "$.DestinationIp")),
            Map("RemotePort", TryCast(JsonText(Col("raw_log"), "$.DestinationPort"), DuckDbType.Integer)),
            Map("Protocol", JsonText(Col("raw_log"), "$.Protocol")),
            Map("RemoteUrl", JsonText(Col("raw_log"), "$.DestinationHostname")),
            Map("LocalIPType", Lit(null)),
            Map("RemoteIPType", Lit(null)),
            Map("InitiatingProcessFileName", RegexExtract(JsonText(Col("raw_log"), "$.Image"), @"[^\\]+$", 0)),
            Map("InitiatingProcessFolderPath", JsonText(Col("raw_log"), "$.Image")),
            Map("InitiatingProcessId", TryCast(JsonText(Col("raw_log"), "$.ProcessId"), DuckDbType.BigInt)),
            Map("InitiatingProcessCommandLine", Lit(null)),
            Map("InitiatingProcessAccountName", JsonText(Col("raw_log"), "$.User")),
            Map("InitiatingProcessSHA256", JsonText(Col("raw_log"), "$.Hashes")),
            Map("ReportId", WindowsRecordId())
        ],
        description: "Sysmon Event ID 3 contributor for NetworkSession.");

    public static readonly ParserViewDef ProcessEventWindowsSecurityEid4688 = CreateParser(
        schema: "silver",
        name: "v_processevent_windows_security_eid4688",
        sourceName: "Windows Security Event ID 4688",
        canonicalTarget: "ProcessEvent",
        sourceObject: "bronze.windows_security_event",
        filter: EventIdEquals("4688"),
        columns: GoldenEventContracts.ProcessEventColumns,
        projections:
        [
            ..EventTimeProjections("$.TimeCreated"),
            Map("DeviceId", Lit(null)),
            Map("DeviceName", Col("host")),
            Map("ActionType", Lit("ProcessCreated")),
            Map("FileName", RegexExtract(JsonText(Col("raw_log"), "$.NewProcessName"), @"[^\\]+$", 0)),
            Map("FolderPath", JsonText(Col("raw_log"), "$.NewProcessName")),
            Map("SHA256", Lit(null)),
            Map("ProcessId", TryCast(JsonText(Col("raw_log"), "$.NewProcessId"), DuckDbType.BigInt)),
            Map("ProcessCommandLine", JsonText(Col("raw_log"), "$.CommandLine")),
            Map("AccountName", JsonText(Col("raw_log"), "$.SubjectUserName")),
            Map("InitiatingProcessFileName", RegexExtract(JsonText(Col("raw_log"), "$.ParentProcessName"), @"[^\\]+$", 0)),
            Map("InitiatingProcessCommandLine", Lit(null)),
            Map("ReportId", WindowsRecordId()),
            Map("AdditionalFields", Col("raw_log"))
        ],
        description: "Windows Security 4688 contributor for ProcessEvent.");

    public static readonly ParserViewDef ProcessEventWindowsSysmonEid1 = CreateParser(
                            schema: "silver",
        name: "v_processevent_windows_sysmon_eid1",
        sourceName: "Windows Sysmon Event ID 1",
        canonicalTarget: "ProcessEvent",
        sourceObject: "bronze.windows_sysmon_event",
        filter: EventIdEquals("1"),
        columns: GoldenEventContracts.ProcessEventColumns,
        projections:
        [
            ..EventTimeProjections("$.UtcTime", sourceDefinesUtc: true),
            Map("DeviceId", Lit(null)),
            Map("DeviceName", Col("host")),
            Map("ActionType", Lit("ProcessCreated")),
            Map("FileName", RegexExtract(JsonText(Col("raw_log"), "$.Image"), @"[^\\]+$", 0)),
            Map("FolderPath", JsonText(Col("raw_log"), "$.Image")),
            Map("SHA256", JsonText(Col("raw_log"), "$.Hashes")),
            Map("ProcessId", TryCast(JsonText(Col("raw_log"), "$.ProcessId"), DuckDbType.BigInt)),
            Map("ProcessCommandLine", JsonText(Col("raw_log"), "$.CommandLine")),
            Map("AccountName", JsonText(Col("raw_log"), "$.User")),
            Map("InitiatingProcessFileName", RegexExtract(JsonText(Col("raw_log"), "$.ParentImage"), @"[^\\]+$", 0)),
            Map("InitiatingProcessCommandLine", JsonText(Col("raw_log"), "$.ParentCommandLine")),
            Map("ReportId", WindowsRecordId()),
            Map("AdditionalFields", Col("raw_log"))
        ],
        description: "Sysmon Event ID 1 contributor for ProcessEvent.");

    public static readonly ParserViewDef AuthenticationWindowsSecurityEid4624 = CreateParser(
        schema: "silver",
        name: "v_authentication_windows_security_eid4624",
        sourceName: "Windows Security Event ID 4624",
        canonicalTarget: "Authentication",
        sourceObject: "bronze.windows_security_event",
        filter: EventIdEquals("4624"),
        columns: GoldenEventContracts.AuthenticationColumns,
        projections:
        [
            ..EventTimeProjections("$.TimeCreated"),
            Map("DeviceName", Col("host")),
            Map("ActionType", Lit("LogonSuccess")),
            Map("EventId", WindowsEventId()),
            Map("AccountName", JsonText(Col("raw_log"), "$.TargetUserName")),
            Map("AccountDomain", JsonText(Col("raw_log"), "$.TargetDomainName")),
            Map("SubjectUserName", JsonText(Col("raw_log"), "$.SubjectUserName")),
            Map("SubjectDomainName", JsonText(Col("raw_log"), "$.SubjectDomainName")),
            ..MapWithResolved("SubjectUserSid", JsonText(Col("raw_log"), "$.SubjectUserSid"), WellKnownSidLookup.Values, caseInsensitive: true),
            ..MapWithResolved("TargetUserSid", JsonText(Col("raw_log"), "$.TargetUserSid"), WellKnownSidLookup.Values, caseInsensitive: true),
            ..MapWithResolved("LogonType", JsonText(Col("raw_log"), "$.LogonType"), WindowsLogonTypeLookup.Values),
            Map("Status", Lit(null)),
            Map("Status_resolved", Lit(null)),
            Map("SubStatus", Lit(null)),
            Map("SubStatus_resolved", Lit(null)),
            Map("SourceIP", Fn("COALESCE", JsonText(Col("raw_log"), "$.IpAddress"), JsonText(Col("raw_log"), "$.SourceNetworkAddress"))),
            Map("SourcePort", Fn("COALESCE", JsonText(Col("raw_log"), "$.IpPort"), JsonText(Col("raw_log"), "$.SourcePort"))),
            Map("WorkstationName", JsonText(Col("raw_log"), "$.WorkstationName")),
            Map("AuthenticationPackageName", JsonText(Col("raw_log"), "$.AuthenticationPackageName")),
            Map("FailureReason", Lit(null)),
            Map("FailureReason_resolved", Lit(null)),
            Map("ReportId", WindowsRecordId()),
            Map("AdditionalFields", Col("raw_log"))
        ],
        description: "Windows Security 4624 contributor for Authentication.");

    public static readonly ParserViewDef AuthenticationWindowsSecurityEid4625 = CreateParser(
        schema: "silver",
        name: "v_authentication_windows_security_eid4625",
        sourceName: "Windows Security Event ID 4625",
        canonicalTarget: "Authentication",
        sourceObject: "bronze.windows_security_event",
        filter: EventIdEquals("4625"),
        columns: GoldenEventContracts.AuthenticationColumns,
        projections:
        [
            ..EventTimeProjections("$.TimeCreated"),
            Map("DeviceName", Col("host")),
            Map("ActionType", Lit("LogonFailure")),
            Map("EventId", WindowsEventId()),
            Map("AccountName", JsonText(Col("raw_log"), "$.TargetUserName")),
            Map("AccountDomain", JsonText(Col("raw_log"), "$.TargetDomainName")),
            Map("SubjectUserName", JsonText(Col("raw_log"), "$.SubjectUserName")),
            Map("SubjectDomainName", JsonText(Col("raw_log"), "$.SubjectDomainName")),
            ..MapWithResolved("SubjectUserSid", JsonText(Col("raw_log"), "$.SubjectUserSid"), WellKnownSidLookup.Values, caseInsensitive: true),
            ..MapWithResolved("TargetUserSid", JsonText(Col("raw_log"), "$.TargetUserSid"), WellKnownSidLookup.Values, caseInsensitive: true),
            ..MapWithResolved("LogonType", JsonText(Col("raw_log"), "$.LogonType"), WindowsLogonTypeLookup.Values),
            ..MapWithResolved("Status", JsonText(Col("raw_log"), "$.Status"), NtStatusLookup.Values, caseInsensitive: true),
            ..MapWithResolved("SubStatus", JsonText(Col("raw_log"), "$.SubStatus"), NtStatusLookup.Values, caseInsensitive: true),
            Map("SourceIP", Fn("COALESCE", JsonText(Col("raw_log"), "$.IpAddress"), JsonText(Col("raw_log"), "$.SourceNetworkAddress"))),
            Map("SourcePort", Fn("COALESCE", JsonText(Col("raw_log"), "$.IpPort"), JsonText(Col("raw_log"), "$.SourcePort"))),
            Map("WorkstationName", JsonText(Col("raw_log"), "$.WorkstationName")),
            Map("AuthenticationPackageName", JsonText(Col("raw_log"), "$.AuthenticationPackageName")),
            ..MapWithResolved("FailureReason", JsonText(Col("raw_log"), "$.FailureReason"), MessageResourceIdLookup.Values),
            Map("ReportId", WindowsRecordId()),
            Map("AdditionalFields", Col("raw_log"))
        ],
        description: "Windows Security 4625 contributor for Authentication.");

    private static ParserViewDef CreateParser(
        string schema,
        string name,
        string sourceName,
        string canonicalTarget,
        string sourceObject,
        ExprDef filter,
        IReadOnlyList<ColumnDef> columns,
        IReadOnlyList<ProjectionDef> projections,
        string description) =>
        new(
            Schema: schema,
            Name: name,
            SourceName: sourceName,
            CanonicalTarget: canonicalTarget,
            Mapping: new MappingQueryDef(
                SourceObject: sourceObject,
                Filter: filter,
                Projections: projections),
            Columns: [..columns, new("TimestampNullReason", DuckDbType.Varchar, KustoType.String)],
            Description: description);

    private static ExprDef EventIdEquals(string eventId) =>
        Eq(WindowsEventId(), Lit(eventId));

    private static ExprDef WindowsEventId() =>
        ConsistentAlias("$.EventId", "$.EventID");

    private static ExprDef WindowsRecordId() =>
        ConsistentAlias("$.RecordId", "$.EventRecordID");

    // A conflicting pair does not establish an event type or a record identity.
    // The original Bronze evidence remains intact; do not silently pick a winner.
    private static ExprDef ConsistentAlias(string primaryPath, string alternatePath)
    {
        var primary = JsonText(Col("raw_log"), primaryPath);
        var alternate = JsonText(Col("raw_log"), alternatePath);
        return new CaseExpr(
            [new CaseBranch(new BinaryExpr(primary, BinaryOp.Neq, alternate), Lit(null))],
            Fn("COALESCE", primary, alternate));
    }

    private static ProjectionDef[] EventTimeProjections(string path, bool sourceDefinesUtc = false, string? alternatePath = null)
    {
        var payload = Col("raw_log");
        ExprDef raw = JsonText(payload, path);
        ExprDef supplied = JsonExists(payload, path);
        ExprDef observed = new ObservedTimestampExpr(raw, sourceDefinesUtc);
        if (alternatePath is not null)
        {
            var alternate = JsonText(payload, alternatePath);
            supplied = Or(supplied, JsonExists(payload, alternatePath));
            observed = Fn("COALESCE", observed, new ObservedTimestampExpr(alternate, sourceDefinesUtc));
            raw = Fn("COALESCE", raw, alternate);
        }

        var unavailable = new IsNullExpr(observed);
        var branches = new List<CaseBranch>
        {
            new(And(new IsNullExpr(raw), supplied), Lit("Null")),
            new(new IsNullExpr(raw), Lit("Missing"))
        };
        if (!sourceDefinesUtc)
        {
            // A valid local clock with no offset is distinguishable from a
            // malformed value. Never use this diagnostic probe as event time.
            var localProbe = new ObservedTimestampExpr(raw, SourceDefinesUtc: true);
            branches.Add(new(And(unavailable, new IsNullExpr(localProbe, Negated: true)), Lit("MissingOffset")));
        }
        branches.Add(new(unavailable, Lit("Invalid")));
        var reason = new CaseExpr(branches, Lit(null));
        return [Map("Timestamp", observed), Map("TimestampNullReason", reason) with { SilverOnly = true }];
    }

    private static ExprDef WindowsDnsServerEvtxQuerySelector() =>
            Or(
                EventIdEquals("256"),
                EventIdEquals("257"));
}