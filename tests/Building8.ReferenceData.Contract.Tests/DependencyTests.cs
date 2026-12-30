using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Building8.ReferenceData.Contract.Tests;

public sealed class DependencyTests
{
    private const string Prefix = "Building8.ReferenceData.";
    private const string Solution = Prefix + "slnx";

    private static readonly string Root = FindRoot();
    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, Solution))) return dir.FullName;
        throw new DirectoryNotFoundException(Solution);
    }

    private static readonly Dictionary<string, string> Projects =
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Append(Path.Combine(Root, "samples", "SampleBranches", "SampleBranches.csproj"))
            .ToDictionary(path => ShortName(Path.GetFileNameWithoutExtension(path)));

    private static string ShortName(string name) =>
        name.StartsWith(Prefix, StringComparison.Ordinal) ? name[Prefix.Length..] : name;

    [Fact]
    public void ReadmeBadgesMatchTheSourceBuild()
    {
        var props = XDocument.Load(Path.Combine(Root, "Directory.Build.props"));
        var readme = File.ReadAllText(Path.Combine(Root, "README.md"));
        string Property(string name) => props.Descendants(name).Single().Value;
        void CheckBadge(string file, string value)
        {
            var svg = XDocument.Load(Path.Combine(Root, "docs", "images", file));
            XNamespace ns = "http://www.w3.org/2000/svg";
            Assert.Contains(value, svg.Descendants(ns + "text").Select(t => t.Value));
            Assert.Contains($"{value}](docs/images/{file})", readme);
        }

        CheckBadge("source-version.svg", "v" + Property("Version"));
        CheckBadge("runtime.svg", ".NET " + Version.Parse(Property("TargetFramework")["net".Length..]).Major);
        CheckBadge("licence.svg", Property("PackageLicenseExpression"));
        foreach (var workflow in new[] { "verify.yml", "nightly.yml" })
        {
            Assert.True(File.Exists(Path.Combine(Root, ".github", "workflows", workflow)));
            Assert.Contains($"/actions/workflows/{workflow}/badge.svg?branch=main", readme);
        }
    }

    [Fact]
    public void CompositionRootsAreTheOnlyProductionExecutables()
    {
        var solution = XDocument.Load(Path.Combine(Root, Solution));
        var included = solution.Descendants("Project")
            .Select(p => Path.GetFullPath((string)p.Attribute("Path")!, Root)).ToHashSet();
        string[] expected = ["Abstractions", "Engine", "Storage.Sqlite", "OpenDepreciation", "Api", "Mcp", "Host", "Cli"];
        foreach (var name in expected)
            Assert.Contains(name, Projects.Keys);

        foreach (var (name, path) in Projects)
        {
            Assert.Contains(path, included);
            Assert.Equal(Path.GetFileNameWithoutExtension(path), Path.GetFileName(Path.GetDirectoryName(path)));
            var executable = name is "Host" or "Cli";
            var project = XDocument.Load(path);
            Assert.Equal(executable, project.Descendants("OutputType").Any(e => e.Value == "Exe"));
            Assert.Equal(!executable && name != "SampleBranches",
                project.Descendants("IsPackable").Any(e => e.Value == "true"));
            Assert.All(project.Descendants("PackageReference"), p =>
            {
                Assert.Null(p.Attribute("Version"));
                Assert.Null(p.Element("Version"));
            });
        }
    }

    [Fact]
    public void CheckDirectReferencesAndRestoredTransitiveDependencies()
    {
        var datasets = Directory.EnumerateFiles(Path.Combine(Root, "src", "Datasets"), "*.csproj", SearchOption.AllDirectories)
            .Select(path => ShortName(Path.GetFileNameWithoutExtension(path))).ToHashSet();

        foreach (var (name, path) in Projects)
        {
            // Each allowed set includes the permitted transitive closure as well as direct projects.
            string[] allowed = name switch
            {
                "Abstractions" => [],
                "Engine" or "Storage.Sqlite" or "SampleBranches" => ["Abstractions"],
                "Api" or "Mcp" => ["Abstractions", "Engine"],
                "Host" => ["Abstractions", "Engine", "Storage.Sqlite", "Api", "Mcp", "SampleBranches", .. datasets],
                "Cli" => ["Abstractions", "Engine", "Storage.Sqlite", "SampleBranches", .. datasets],
                _ when datasets.Contains(name) => ["Abstractions"],
                _ => throw new InvalidDataException($"Undeclared project {name}.")
            };
            var directory = Path.GetDirectoryName(path)!;
            foreach (var reference in XDocument.Load(path).Descendants("ProjectReference"))
            {
                var target = (string)reference.Attribute("Include")!;
                Assert.Contains(Path.GetFullPath(target, directory), allowed.Select(id => Projects[id]));
            }

            using var file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "packages.lock.json")));
            foreach (var framework in file.RootElement.GetProperty("dependencies").EnumerateObject())
            foreach (var dependency in framework.Value.EnumerateObject())
            {
                if (dependency.Value.GetProperty("type").GetString() == "Project")
                {
                    Assert.Contains(dependency.Name, allowed.Select(id => Path.GetFileNameWithoutExtension(Projects[id])),
                        StringComparer.OrdinalIgnoreCase);
                }
                else
                {
                    Assert.False(dependency.Name.StartsWith("Building8.", StringComparison.OrdinalIgnoreCase)
                        || dependency.Name.StartsWith("Volo.Abp.", StringComparison.OrdinalIgnoreCase)
                        || dependency.Name.Equals("SampleBranches", StringComparison.OrdinalIgnoreCase),
                        $"Unexpected package {dependency.Name} in {name}.");
                }
            }
        }
    }

    [Fact]
    public void SharedCodeDoesNotRecognizeEitherDataset()
    {
        var adapterLanguage = new Regex(
            @"\b(ato|anzsic|OpenDepreciation|effectiveLife|crossReference|lifeYears|cappedLifeAvailable|effective_lives|effective_life_history|branchCode|weeklyHours|SampleBranches)\b|sample\.(branches|effective-life)|au\.ato\.effective-life",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (var project in new[] { "Abstractions", "Engine", "Storage.Sqlite", "Api", "Mcp" })
        {
            var folder = Path.GetDirectoryName(Projects[project])!;
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                if (Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar)[0] is "obj" or "bin")
                    continue;
                var match = adapterLanguage.Match(File.ReadAllText(file));
                Assert.False(match.Success, $"Found dataset-specific term '{match.Value}' in {file}.");
            }
        }
    }
}
