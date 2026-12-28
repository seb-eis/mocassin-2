// SPDX-License-Identifier: MIT

using System.Text.RegularExpressions;
using System.Xml.Linq;
using Mocassin.Architecture.Tests.TestSupport;

namespace Mocassin.Architecture.Tests.AppBoundaryChecks;

/// <summary>
/// Verifies the spec-27 Rendering assembly boundary, allowed package, project edges, and Views isolation.
/// </summary>
public sealed class RenderingBoundaryTests
{
    private static readonly string[] renderingForbidden =
    [
        "Mocassin.Core",
        "Mocassin.Symmetry",
        "Mocassin.Packages",
        "Mocassin.Compilation",
        "Avalonia",
        "Mocassin.App",
    ];

    private static readonly string[] viewsForbidden =
    [
        "Silk.NET.Vulkan",
        "VulkanDevicePool",
        "VulkanRenderBackend",
        "VulkanOffscreenRenderer",
        "VulkanPipelineResources",
        "VulkanBufferAllocation",
        "VulkanTargetResources",
        "VulkanMeshResources",
        "VulkanSceneResources",
        "VulkanNativeProbe",
        "VulkanDeviceSelection",
    ];

    [Fact]
    public void RenderingHasNoProjectReferencesAndOnlyTheAllowedVulkanPackage()
    {
        var project = LoadProject("Mocassin.Rendering");
        Assert.Empty(ReadElements(project, "ProjectReference"));
        var packages = ReadElements(project, "PackageReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(static value => value is not null)
            .Select(static value => value!)
            .Where(static value => !value.StartsWith("Microsoft.CodeAnalysis.PublicApiAnalyzers", StringComparison.Ordinal))
            .ToArray();
        Assert.Equal(["Silk.NET.Vulkan"], packages);
    }

    [Fact]
    public void RenderingSourcesHaveNoModelOrUiTokens()
    {
        var violations = ScanDirectory("Mocassin.Rendering", renderingForbidden);
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ViewsHasNoVulkanPackageOrNativeVulkanTypeTokens()
    {
        var project = LoadProject("Mocassin.App.Views");
        var packages = ReadElements(project, "PackageReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(static value => value is not null)
            .Select(static value => value!)
            .ToArray();
        Assert.DoesNotContain(packages, static value => value!.Contains("Vulkan", StringComparison.OrdinalIgnoreCase));
        var violations = ScanDirectory("Mocassin.App.Views", viewsForbidden);
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void RequiredApplicationEdgesReferenceRendering()
    {
        Assert.Contains("Mocassin.Rendering", ReadProjectReferences("Mocassin.App.ViewModels"));
        Assert.Contains("Mocassin.Rendering", ReadProjectReferences("Mocassin.App.Views"));
        Assert.Contains("Mocassin.Rendering", ReadProjectReferences("Mocassin.App"));
        Assert.DoesNotContain("Mocassin.App.Views", ReadProjectReferences("Mocassin.App.ViewModels"));
        Assert.DoesNotContain("Avalonia", ReadProjectReferences("Mocassin.App.ViewModels"));
    }

    [Fact]
    public void ScannerReportsPositiveControlViolation()
    {
        var source = "using Mocassin.Core.Model; using Avalonia; internal sealed class Seeded { }";
        var violations = ScanSource(source, "Seeded.cs", renderingForbidden);
        Assert.Contains(violations, violation => violation.Contains("Mocassin.Core", StringComparison.Ordinal));
        Assert.Contains(violations, violation => violation.Contains("Avalonia", StringComparison.Ordinal));
    }

    private static List<string> ScanDirectory(string projectName, string[] forbidden)
    {
        var root = RepositoryPaths.Combine("src", "dotnet", projectName);
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            violations.AddRange(ScanSource(File.ReadAllText(file), Path.GetRelativePath(RepositoryPaths.Root, file), forbidden));
        }

        return violations;
    }

    private static List<string> ScanSource(string source, string fileName, string[] forbidden)
    {
        var lines = source.Split('\n');
        var violations = new List<string>();
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var token in forbidden)
            {
                if (Regex.IsMatch(line, $@"(?<![\w.]){Regex.Escape(token)}(?![\w])", RegexOptions.CultureInvariant))
                {
                    violations.Add($"{fileName}({index + 1}): forbidden token '{token}'.");
                }
            }
        }

        return violations;
    }

    private static XDocument LoadProject(string projectName) =>
        XDocument.Load(RepositoryPaths.Combine("src", "dotnet", projectName, projectName + ".csproj"));

    private static IEnumerable<XElement> ReadElements(XDocument project, string name) =>
        project.Descendants().Where(element => element.Name.LocalName == name);

    private static List<string> ReadProjectReferences(string projectName) =>
        ReadElements(LoadProject(projectName), "ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(static value => value is not null)
            .Select(static value => Path.GetFileNameWithoutExtension(value!.Replace('\\', '/')))
            .ToList();
}
