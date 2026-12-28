// SPDX-License-Identifier: MIT

using System.Text.RegularExpressions;
using Mocassin.Architecture.Tests.TestSupport;

namespace Mocassin.Architecture.Tests.DocumentationChecks;

/// <summary>
/// Guards the viewer production sources against reintroducing missing-documentation suppressions or placeholder
/// single-word XML summaries.
/// </summary>
public sealed class ViewerXmlDocumentationTests
{
    private static readonly string[] viewerSourceDirectories =
    [
        Path.Combine("src", "dotnet", "Mocassin.Rendering"),
        Path.Combine("src", "dotnet", "Mocassin.Packages", "Visualization"),
        Path.Combine("src", "dotnet", "Mocassin.App.ViewModels", "Viewer"),
        Path.Combine("src", "dotnet", "Mocassin.App.Views", "Viewer"),
    ];

    private static readonly Regex cs1591Pragma = new(
        @"^\s*#\s*pragma\s+warning\s+disable\s+.*\bCS1591\b",
        RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex placeholderSummary = new(
        @"<summary>\s*([A-Za-z_][A-Za-z0-9_]*\.?)\s*</summary>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    [Fact]
    public void ViewerSourcesDoNotSuppressMissingXmlDocumentationWarnings()
    {
        var violations = ScanViewerSources(cs1591Pragma, "suppresses CS1591").ToList();

        Assert.True(
            violations.Count == 0,
            "Viewer code must not suppress CS1591; document the member instead:" + Environment.NewLine
            + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ViewerSourcesDoNotUsePlaceholderSingleWordSummaries()
    {
        var violations = ScanViewerSources(placeholderSummary, "uses a placeholder single-word XML summary").ToList();

        Assert.True(
            violations.Count == 0,
            "Viewer code must use substantive XML summaries instead of placeholders:" + Environment.NewLine
            + string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void DocumentationScannerReportsPositiveControls()
    {
        var pragmaSource = "#pragma warning disable CS1591\n";
        var placeholderSource = "/// <summary>Scene.</summary>\n";

        Assert.Matches(cs1591Pragma, pragmaSource);
        Assert.Matches(placeholderSummary, placeholderSource);
    }

    private static IEnumerable<string> ScanViewerSources(Regex pattern, string description)
    {
        var root = Path.Combine(RepositoryPaths.Root, "src", "dotnet");
        foreach (var relative in viewerSourceDirectories)
        {
            var directory = Path.Combine(RepositoryPaths.Root, relative);
            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                    file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                foreach (Match match in pattern.Matches(text))
                {
                    var line = text[..match.Index].Count(static character => character == '\n') + 1;
                    yield return $"{Path.GetRelativePath(root, file)}({line}): {description}";
                }
            }
        }
    }
}
