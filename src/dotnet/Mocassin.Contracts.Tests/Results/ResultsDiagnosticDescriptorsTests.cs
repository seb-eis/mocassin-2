// SPDX-License-Identifier: MIT

using Mocassin.Contracts.Results;
using Mocassin.Core.Diagnostics;

namespace Mocassin.Contracts.Tests.Results;

/// <summary>
/// Verifies the Contracts-owned <c>RES</c> diagnostic descriptors.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ResultsDiagnosticDescriptorsTests
{
    [Fact]
    public void DescriptorSetContainsRes001ToRes012()
    {
        var descriptors = ResultsDiagnosticDescriptors.All;

        Assert.Equal(12, descriptors.Length);
        Assert.Equal(
            Enumerable.Range(1, 12).Select(static index => $"RES{index:000}"),
            descriptors.Select(static descriptor => descriptor.Code));
    }

    [Fact]
    public void AllDescriptorsAreErrorsWithStableMetadata()
    {
        foreach (var descriptor in ResultsDiagnosticDescriptors.All)
        {
            Assert.Equal(DiagnosticSeverity.Error, descriptor.DefaultSeverity);
            Assert.StartsWith("Step 20 — ", descriptor.Owner, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Title));
            Assert.False(string.IsNullOrWhiteSpace(descriptor.Help));
            Assert.Equal("#" + descriptor.Code.ToLowerInvariant(), descriptor.DocumentationAnchor);
        }
    }

    [Fact]
    public void CodesMatchTheDescriptorSet()
    {
        Assert.Equal(
            ResultsDiagnosticDescriptors.All.Select(static descriptor => descriptor.Code).Distinct(),
            ResultsDiagnosticDescriptors.All.Select(static descriptor => descriptor.Code));
        Assert.Equal(12, ResultsDiagnosticDescriptors.All.Select(static descriptor => descriptor.Code).Distinct().Count());
        Assert.Equal(ResultsDiagnosticCodes.StateDecode, ResultsDiagnosticDescriptors.All[0].Code);
        Assert.Equal(ResultsDiagnosticCodes.MmcfeData, ResultsDiagnosticDescriptors.All[^1].Code);
    }

    [Fact]
    public void DescriptorsAreImmutableAndOrdinalSorted()
    {
        var descriptors = ResultsDiagnosticDescriptors.All;

        Assert.True(descriptors is { IsDefault: false });
        Assert.Equal(
            descriptors.OrderBy(static descriptor => descriptor.Code, StringComparer.Ordinal),
            descriptors);
    }
}
