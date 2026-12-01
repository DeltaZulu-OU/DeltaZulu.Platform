using DeltaZulu.Platform.Application.Governance.Services;
using DeltaZulu.Platform.Data.Sqlite.Governance;

namespace DeltaZulu.Platform.Tests.Governance.Integration;

[TestClass]
public sealed class IssueServiceTests : IDisposable
{
    private TestServiceProvider _host = null!;

    [TestInitialize]
    public void Setup() => _host = new TestServiceProvider();

    [TestCleanup]
    public void Teardown() => _host.Dispose();

    [TestMethod]
    public async Task CreateIssueAsync_PersistsIssue()
    {
        IssueId id;

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            var issue = await svc.CreateIssueAsync("REQ-001", "Tune sign-in detection", IssueType.DetectionRequest, ct: TestContext.CancellationToken);
            id = issue.Id;
            Assert.AreEqual(IssueStatus.New, issue.Status);
        }

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            var loaded = await svc.GetByIdAsync(id, TestContext.CancellationToken);
            Assert.IsNotNull(loaded);
            Assert.AreEqual("REQ-001", loaded.Key);
            Assert.AreEqual(IssueType.DetectionRequest, loaded.Type);
        }
    }

    [TestMethod]
    public async Task CreateFromExternalCaseAsync_PersistsIssueWithFlowIntelRef()
    {
        IssueId id;

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            var issue = await svc.CreateFromExternalCaseAsync(
                "CASE-001", "Investigate suspicious login",
                "flowintel", "FI-42", "https://flowintel.local/case/42", ct: TestContext.CancellationToken);
            id = issue.Id;
            Assert.AreEqual(IssueType.Case, issue.Type);
            Assert.IsNotNull(issue.ExternalCase);
            Assert.AreEqual("flowintel", issue.ExternalCase.System);
        }

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            var loaded = await svc.GetByIdAsync(id, TestContext.CancellationToken);
            Assert.IsNotNull(loaded);
            Assert.IsNotNull(loaded.ExternalCase);
            Assert.AreEqual("FI-42", loaded.ExternalCase.ExternalId);
            Assert.AreEqual("https://flowintel.local/case/42", loaded.ExternalCase.Url);
        }
    }

    [TestMethod]
    public async Task CreateFromExternalCaseAsync_TheHive_PersistsRef()
    {
        IssueId id;

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            var issue = await svc.CreateFromExternalCaseAsync(
                "CASE-002", "TheHive case",
                "thehive", "~987654", "https://thehive.local/cases/~987654/details", ct: TestContext.CancellationToken);
            id = issue.Id;
        }

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            var loaded = await svc.GetByIdAsync(id, TestContext.CancellationToken);
            Assert.IsNotNull(loaded);
            Assert.IsNotNull(loaded.ExternalCase);
            Assert.AreEqual("thehive", loaded.ExternalCase.System);
            Assert.AreEqual("~987654", loaded.ExternalCase.ExternalId);
        }
    }

    [TestMethod]
    public async Task LinkExternalCaseAsync_AddsRefToExistingIssue()
    {
        IssueId id;

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            var issue = await svc.CreateIssueAsync("REQ-010", "Request issue", IssueType.DetectionRequest, ct: TestContext.CancellationToken);
            id = issue.Id;
        }

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            await svc.LinkExternalCaseAsync(id, "flowintel", "FI-99", "https://flowintel.local/case/99", ct: TestContext.CancellationToken);
        }

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            var loaded = await svc.GetByIdAsync(id, TestContext.CancellationToken);
            Assert.IsNotNull(loaded);
            Assert.IsNotNull(loaded.ExternalCase);
            Assert.AreEqual("FI-99", loaded.ExternalCase.ExternalId);
        }
    }

    [TestMethod]
    [DataRow("Open")]
    [DataRow("Resolved")]
    public async Task GetByIdAsync_RejectsUnsupportedIssueStatus(string status)
    {
        var id = IssueId.New();
        using (var scope = _host.CreateScope())
        {
            var session = _host.Resolve<DapperSession>(scope);
            InsertUnsupportedStatusIssue(session, id, "UNSUPPORTED", status);
        }

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            await Assert.ThrowsExactlyAsync<ArgumentException>(async () =>
            {
                await svc.GetByIdAsync(id, TestContext.CancellationToken);
            });
        }
    }

    [TestMethod]
    public async Task ListAsync_ReturnsBothIssueTypes()
    {
        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            await svc.CreateIssueAsync("REQ-020", "A request", IssueType.DetectionRequest, ct: TestContext.CancellationToken);
            await svc.CreateFromExternalCaseAsync("CASE-020", "A case", "flowintel", "FI-1", ct: TestContext.CancellationToken);
        }

        using (var scope = _host.CreateScope())
        {
            var svc = _host.Resolve<IssueService>(scope);
            var list = await svc.ListAsync(TestContext.CancellationToken);
            Assert.HasCount(2, list);
            Assert.Contains(i => i.Type == IssueType.DetectionRequest, list);
            Assert.Contains(i => i.Type == IssueType.Case, list);
        }
    }

    private static void InsertUnsupportedStatusIssue(DapperSession session, IssueId id, string key, string status)
    {
        using var command = session.Connection.CreateCommand();
        command.Transaction = session.Transaction;
        command.CommandText = """
            INSERT INTO issues
                (id, key, title, type, status, created_at, updated_at)
            VALUES
                ($id, $key, $title, 'DetectionRequest', $status, $now, $now)
            """;
        command.Parameters.AddWithValue("$id", id.Value.ToString());
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$title", $"Unsupported {status} issue");
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        command.ExecuteNonQuery();
    }

    public void Dispose() => _host.Dispose();

    public TestContext TestContext { get; set; }
}