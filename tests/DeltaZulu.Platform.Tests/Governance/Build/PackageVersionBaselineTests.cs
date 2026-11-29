using System.Xml.Linq;

namespace DeltaZulu.Platform.Tests.Governance.Build;

[TestClass]
public sealed class PackageVersionBaselineTests
{
    [TestMethod]
    public void CentralPackageVersions_ArePinnedAndNonFloating()
    {
        var repoRoot = FindRepositoryRoot();
        var packagesFile = Path.Combine(repoRoot.FullName, "Directory.Packages.props");
        var document = XDocument.Load(packagesFile);

        var packageVersions = document.Descendants("PackageVersion")
            .Select(element => new {
                Include = (string?)element.Attribute("Include") ?? string.Empty,
                Version = (string?)element.Attribute("Version") ?? string.Empty,
            })
            .ToList();

        Assert.IsNotEmpty(packageVersions, "The shared package baseline must contain explicit PackageVersion items.");

        foreach (var package in packageVersions)
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(package.Include), "PackageVersion items must name a package.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(package.Version), $"PackageVersion '{package.Include}' must specify a pinned version.");
            Assert.IsFalse(IsFloatingVersion(package.Version), $"PackageVersion '{package.Include}' uses floating version '{package.Version}'. Pin an exact version in Directory.Packages.props.");
        }
    }

    [TestMethod]
    public void ProjectPackageReferences_DoNotOverrideCentralBaseline()
    {
        var repoRoot = FindRepositoryRoot();
        var projectFiles = Directory.EnumerateFiles(repoRoot.FullName, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();

        Assert.IsNotEmpty(projectFiles, "Expected repository project files to validate.");

        foreach (var projectFile in projectFiles)
        {
            var document = XDocument.Load(projectFile);
            var projectRelativePath = Path.GetRelativePath(repoRoot.FullName, projectFile);

            foreach (var packageReference in document.Descendants("PackageReference"))
            {
                var include = (string?)packageReference.Attribute("Include") ?? string.Empty;
                var versionAttribute = (string?)packageReference.Attribute("Version");
                var versionElement = packageReference.Elements("Version").FirstOrDefault()?.Value;

                Assert.IsTrue(string.IsNullOrWhiteSpace(versionAttribute), $"{projectRelativePath} PackageReference '{include}' must not use a Version attribute; pin it in Directory.Packages.props.");
                Assert.IsTrue(string.IsNullOrWhiteSpace(versionElement), $"{projectRelativePath} PackageReference '{include}' must not use a Version element; pin it in Directory.Packages.props.");
            }
        }
    }

    [TestMethod]
    public void RestorePolicy_UsesPackageLocksAndCiLockedMode()
    {
        var repoRoot = FindRepositoryRoot();
        var buildPropsPath = Path.Combine(repoRoot.FullName, "Directory.Build.props");
        var workflowsDirectory = Path.Combine(repoRoot.FullName, ".github", "workflows");

        var buildProps = XDocument.Load(buildPropsPath);
        var restorePackagesWithLockFile = buildProps.Descendants("RestorePackagesWithLockFile")
            .Select(element => element.Value.Trim())
            .SingleOrDefault();

        Assert.AreEqual("true", restorePackagesWithLockFile, "Directory.Build.props must require package lock files for every project.");

        Assert.IsTrue(Directory.Exists(workflowsDirectory), "Expected a GitHub Actions workflows directory to validate locked restore policy.");

        var workflowFiles = Directory.EnumerateFiles(workflowsDirectory, "*.yml", SearchOption.TopDirectoryOnly)
            .Concat(Directory.EnumerateFiles(workflowsDirectory, "*.yaml", SearchOption.TopDirectoryOnly))
            .Where(File.Exists)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.IsNotEmpty(workflowFiles, "Expected at least one GitHub Actions workflow to validate locked restore policy.");

        var restoreUsesLockedMode = workflowFiles
            .Select(path => File.ReadAllText(path))
            .Any(workflow => workflow.Contains("dotnet restore", StringComparison.Ordinal)
                && workflow.Contains("--locked-mode", StringComparison.Ordinal));

        Assert.IsTrue(restoreUsesLockedMode, "At least one GitHub Actions workflow must run dotnet restore with --locked-mode.");
    }

    [TestMethod]
    public void PackageLockFiles_ExistForEveryProject()
    {
        var repoRoot = FindRepositoryRoot();
        var projectFiles = Directory.EnumerateFiles(repoRoot.FullName, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();

        foreach (var projectFile in projectFiles)
        {
            var lockFile = Path.Combine(Path.GetDirectoryName(projectFile)!, "packages.lock.json");
            Assert.IsTrue(File.Exists(lockFile), $"{Path.GetRelativePath(repoRoot.FullName, projectFile)} must have a packages.lock.json for locked restores.");
        }
    }

    [TestMethod]
    public void ApplicationLayer_DoesNotReferenceWebLayer()
    {
        var repoRoot = FindRepositoryRoot();
        var applicationProjectPath = Path.Combine(repoRoot.FullName, "src", "DeltaZulu.Platform.Application", "DeltaZulu.Platform.Application.csproj");
        var document = XDocument.Load(applicationProjectPath);

        var projectReferences = document.Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include") ?? string.Empty)
            .ToList();

        Assert.DoesNotContain(reference => reference.Contains("Platform.Web", StringComparison.OrdinalIgnoreCase), projectReferences,
            "The Application layer must not reference the Web layer.");
    }

    [TestMethod]
    [DataRow("12.4.1", false)]
    [DataRow("[12.4.1]", false)]
    [DataRow("12.*", true)]
    [DataRow("[12.4.1,13.0.0)", true)]
    [DataRow("[12.4.1,)", true)]
    [DataRow("(12.4.1)", true)]
    [DataRow("[]", true)]
    public void VersionPolicy_AcceptsExactNuGetSyntaxButRejectsRanges(string version, bool expected)
        => Assert.AreEqual(expected, IsFloatingVersion(version));

    [TestMethod]
    public void KustoVersion_EnforcesAcceptedVersionSpan()
    {
        var packages = XDocument.Load(Path.Combine(FindRepositoryRoot().FullName, "Directory.Packages.props"));
        var version = packages.Descendants("PackageVersion")
            .Single(element => (string?)element.Attribute("Include") == "Microsoft.Azure.Kusto.Language");
        Assert.AreEqual("[12.4.1]", (string?)version.Attribute("Version"));
    }

    private static bool IsFloatingVersion(string version)
    {
        // A single inclusive NuGet version, [v], is an exact constraint, not a range.
        if (version.Length > 2 && version[0] == '[' && version[^1] == ']')
        {
            version = version[1..^1];
        }

        return string.IsNullOrWhiteSpace(version)
            || version.Contains('*', StringComparison.Ordinal)
            || version.Contains('[', StringComparison.Ordinal)
            || version.Contains(']', StringComparison.Ordinal)
            || version.Contains('(', StringComparison.Ordinal)
            || version.Contains(')', StringComparison.Ordinal)
            || version.Contains(',', StringComparison.Ordinal);
    }

    private static DirectoryInfo FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Directory.Packages.props"))
                && File.Exists(Path.Combine(directory.FullName, "DeltaZulu.Platform.slnx")))
            {
                return directory;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}