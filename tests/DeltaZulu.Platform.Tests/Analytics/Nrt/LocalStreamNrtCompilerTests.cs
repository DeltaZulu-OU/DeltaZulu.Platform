using DeltaZulu.Platform.Application.Analytics.Nrt;
using DeltaZulu.Platform.Domain.Analytics.Catalog;
using DeltaZulu.Platform.Domain.Analytics.QueryModel;
using DeltaZulu.Platform.Domain.Analytics.Schema;

namespace DeltaZulu.Platform.Tests.Analytics.Nrt;

[TestClass]
public sealed class LocalStreamNrtCompilerTests
{
    private static LocalStreamNrtCompiler CreateCompiler()
    {
        var catalog = new ApprovedViewCatalog();
        catalog.RegisterAll(SchemaConventions.CanonicalViews);
        return new LocalStreamNrtCompiler(catalog);
    }

    [TestMethod]
    [DataRow("ProcessEvent")]
    [DataRow("ProcessEvent | where FileName == 'cmd.exe'")]
    [DataRow("ProcessEvent | where FileName != 'cmd.exe' and ProcessId == 42")]
    [DataRow("ProcessEvent | where FileName == 'cmd.exe' or FileName == 'powershell.exe' | project FileName")]
    public void SupportedPlan_Compiles(string kql)
    {
        var (plan, errors) = CreateCompiler().Compile(kql);
        Assert.IsNotNull(plan, string.Join("; ", errors));
        Assert.AreEqual(0, errors.Count);
    }

    [TestMethod]
    [DataRow("ProcessEvent | take 20", "LimitNode")]
    [DataRow("ProcessEvent | summarize count()", "AggregateNode")]
    [DataRow("ProcessEvent | where FileName contains 'cmd'", "predicate")]
    [DataRow("ProcessEvent | where ProcessId > 0", "predicate")]
    [DataRow("ProcessEvent | extend NewName = FileName", "ExtendNode")]
    public void UnsupportedPlan_IsRejected(string kql, string expected)
    {
        var (plan, errors) = CreateCompiler().Compile(kql);
        Assert.IsNull(plan);
        Assert.IsTrue(errors.Any(e => e.Contains(expected, StringComparison.Ordinal)),
            string.Join("; ", errors));
    }

    [TestMethod]
    public void CompiledFilterAndProjection_EvaluateCanonicalRow()
    {
        var (plan, errors) = CreateCompiler().Compile("ProcessEvent | where FileName == 'cmd.exe' and ProcessId == 42 | project FileName");
        Assert.IsNotNull(plan, string.Join("; ", errors));
        var row = new Dictionary<string, object?> { ["FileName"] = "cmd.exe", ["ProcessId"] = 42L };
        var output = LocalStreamNrtEvaluator.Evaluate(plan, "ProcessEvent", row);
        Assert.IsNotNull(output);
        Assert.HasCount(1, output);
        Assert.AreEqual("cmd.exe", output["FileName"]);
        row["FileName"] = "CMD.EXE";
        Assert.IsNull(LocalStreamNrtEvaluator.Evaluate(plan, "ProcessEvent", row));
        Assert.IsNull(LocalStreamNrtEvaluator.Evaluate(plan, "OtherView", row));
    }

    [TestMethod]
    public void EvaluatorRejectsMissingOrIncompatibleCanonicalField()
    {
        var (plan, errors) = CreateCompiler().Compile("ProcessEvent | where ProcessId == 42");
        Assert.IsNotNull(plan, string.Join("; ", errors));
        Assert.ThrowsExactly<InvalidOperationException>(() => LocalStreamNrtEvaluator.Evaluate(
            plan, "ProcessEvent", new Dictionary<string, object?>()));
        Assert.ThrowsExactly<InvalidOperationException>(() => LocalStreamNrtEvaluator.Evaluate(
            plan, "ProcessEvent", new Dictionary<string, object?> { ["ProcessId"] = "42" }));
    }

    [TestMethod]
    public void EvaluatorDistinguishesNullNumericValueFromNullString()
    {
        var row = new Dictionary<string, object?> { ["ProcessId"] = null, ["FileName"] = null };
        var (eq, eqErrors) = CreateCompiler().Compile("ProcessEvent | where ProcessId == 42");
        var (ne, neErrors) = CreateCompiler().Compile("ProcessEvent | where ProcessId != 42");
        var (str, strErrors) = CreateCompiler().Compile("ProcessEvent | where FileName == 'cmd.exe'");
        Assert.IsNotNull(eq, string.Join("; ", eqErrors));
        Assert.IsNotNull(ne, string.Join("; ", neErrors));
        Assert.IsNotNull(str, string.Join("; ", strErrors));
        Assert.IsNull(LocalStreamNrtEvaluator.Evaluate(eq, "ProcessEvent", row));
        Assert.AreSame(row, LocalStreamNrtEvaluator.Evaluate(ne, "ProcessEvent", row));
        Assert.ThrowsExactly<InvalidOperationException>(() => LocalStreamNrtEvaluator.Evaluate(str, "ProcessEvent", row));
    }

    [TestMethod]
    [DataRow("UnknownView")]
    [DataRow("ProcessEvent | where UnknownColumn == 42")]
    public void InvalidBinding_IsRejected(string kql)
    {
        var (plan, errors) = CreateCompiler().Compile(kql);
        Assert.IsNull(plan);
        Assert.IsTrue(errors.Count > 0);
    }
}
