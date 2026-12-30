// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace Mocassin.Results.Tests.Packages.Provenance;

/// <summary>
/// Verifies that the regenerated package fixture READMEs quote the current sidecar hash, summary signatures,
/// payload sizes, and rule counts.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class PackageFixtureReadmeTests
{
    [Theory]
    [InlineData("step-11-amend-2", "step-11-amend-2.msl", "step-11-amend-2.sha256")]
    [InlineData("step-13-centered", "step-13-centered.msl", "step-13-centered.sha256")]
    [InlineData("step-13-populated", "step-13-populated.msl", "step-13-populated.sha256")]
    [InlineData("step-14-ceria-10x10x10", "step-14-ceria-10x10x10.msl", "step-14-ceria-10x10x10.sha256")]
    [InlineData(
        "step-14-multi-centre-cluster",
        "step-14-multi-centre-cluster.msl",
        "step-14-multi-centre-cluster.sha256")]
    public void ReadmeMatchesThePackageMetadata(string fixture, string packageFile, string hashFile)
    {
        var directory = RepositoryPaths.Combine("tests", "contracts", "packages", fixture);
        var readme = File.ReadAllText(Path.Combine(directory, "README.md"));
        var packagePath = Path.Combine(directory, packageFile);
        var recordedHash = File.ReadAllText(Path.Combine(directory, hashFile))
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        var actualHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(packagePath)));

        Assert.Equal(recordedHash, actualHash);
        Assert.Contains(recordedHash, readme, StringComparison.Ordinal);
        AssertTableSize(readme, packageFile, new FileInfo(packagePath).Length);

        var summaryPath = Path.Combine(directory, "package-summary-v1.json");
        AssertTableSize(readme, "package-summary-v1.json", new FileInfo(summaryPath).Length);
        using var summary = JsonDocument.Parse(File.ReadAllText(summaryPath));
        var model = summary.RootElement.GetProperty("models")[0];
        var signature = model.GetProperty("signature").GetString()!;
        var modelSignature = model.GetProperty("modelSignature").GetString()!;
        var latticeSignature = summary.RootElement
            .GetProperty("lattices")[0]
            .GetProperty("signature")
            .GetString()!;
        Assert.Contains($"**Model signature:** `{signature}`", readme, StringComparison.Ordinal);
        Assert.Contains($"**Model identity:** `{modelSignature}`", readme, StringComparison.Ordinal);
        Assert.Contains($"**Lattice signature:** `{latticeSignature}`", readme, StringComparison.Ordinal);
        var ruleCount = model.GetProperty("ruleCount").GetInt32();
        Assert.Matches($@"\b{ruleCount}\s+abstract\s+rules?\b", readme);

        var payloadDirectory = Path.Combine(directory, "payloads");
        var indexPath = Path.Combine(payloadDirectory, "index.json");
        AssertTableSize(readme, "payloads/index.json", new FileInfo(indexPath).Length);
        using var index = JsonDocument.Parse(File.ReadAllText(indexPath));
        foreach (var entry in index.RootElement.GetProperty("payloads").EnumerateArray())
        {
            var relativePath = entry.GetProperty("path").GetString()!;
            AssertTableSize(readme, $"payloads/{relativePath}", entry.GetProperty("rawBytes").GetInt32());
        }
    }

    private static void AssertTableSize(string readme, string fileName, long expectedBytes)
    {
        var line = readme
            .Split('\n')
            .FirstOrDefault(candidate =>
                candidate.Contains($"`{fileName}`", StringComparison.Ordinal) &&
                candidate.Contains(" bytes", StringComparison.Ordinal));
        Assert.False(
            string.IsNullOrEmpty(line),
            $"README has no file-table row with a byte size for '{fileName}'.");
        var expected = $"{expectedBytes.ToString("N0", CultureInfo.InvariantCulture)} bytes";
        Assert.Contains(expected, line, StringComparison.Ordinal);
    }
}
