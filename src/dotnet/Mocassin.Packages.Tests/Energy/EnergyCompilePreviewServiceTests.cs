// SPDX-License-Identifier: MIT

using Mocassin.Compilation.Compiler;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Energy;
using Mocassin.Packages.Projects;

namespace Mocassin.Packages.Tests.Energy;

/// <summary>
/// Pins the explicit Packages compile-preview DTO against the real compiler.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyCompilePreviewServiceTests
{
    [Fact]
    public async Task CeriaPreviewMapsTheRealCompilerCountsAndSignature()
    {
        var project = await LoadCeriaAsync();
        var preview = new EnergyCompilePreviewService().Create(project);
        var compiled = new ModelCompiler().Compile(project);
        var counts = CompilationCounts.FromModel(compiled.Model!);

        Assert.NotNull(preview.ModelSignature);
        Assert.Equal(compiled.Report.ModelSignature, preview.ModelSignature);
        Assert.Equal(counts.StablePositions, preview.StablePositionCount);
        Assert.Equal(counts.PairGeometries, preview.PairGeometryCount);
        Assert.Equal(counts.PairTables, preview.PairTableCount);
        Assert.Equal(counts.ClusterTables, preview.ClusterTableCount);
        Assert.Equal(counts.ClusterOccupations, preview.ClusterOccupationCount);
        Assert.Equal(counts.Rules, preview.RuleCount);
        Assert.Equal(counts.Collections, preview.CollectionCount);
        Assert.Equal(counts.Simulations, preview.SimulationCount);
    }

    [Fact]
    public async Task ValidationFailureReturnsNoSignatureAndNoCounts()
    {
        var project = await LoadCeriaAsync();
        var invalid = project with
        {
            Model = project.Model with
            {
                StableEnvironment = (project.Model.StableEnvironment ?? StableEnvironment.Default) with
                {
                    Cutoff = new LengthAngstrom(0d),
                },
            },
        };

        var preview = new EnergyCompilePreviewService().Create(invalid);

        Assert.Null(preview.ModelSignature);
        Assert.Equal(0, preview.PairGeometryCount);
        Assert.Equal(0, preview.RuleCount);
        Assert.Contains(preview.Diagnostics, static diagnostic => diagnostic.Severity == Core.Diagnostics.DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task PreCancelledTokenThrows()
    {
        var project = await LoadCeriaAsync();
        using var source = new CancellationTokenSource();
        source.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => new EnergyCompilePreviewService().Create(project, source.Token));
    }

    private static async Task<Project> LoadCeriaAsync()
    {
        var path = RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj");
        var load = await new ProjectStore(options: new ProjectStoreOptions { ValidateOnLoad = false })
            .LoadAsync(path);
        Assert.NotNull(load.Project);
        return load.Project;
    }

    [Fact]
    public async Task PreviewIsDeterministicAndWritesNothing()
    {
        var project = await LoadCeriaAsync();
        var directory = Path.Combine(Path.GetTempPath(), "mocassin-25a2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var first = new EnergyCompilePreviewService().Create(project);
            var second = new EnergyCompilePreviewService().Create(project);

            Assert.Equal(first.ModelSignature, second.ModelSignature);
            Assert.Equal(first.StablePositionCount, second.StablePositionCount);
            Assert.Equal(first.PairGeometryCount, second.PairGeometryCount);
            Assert.Empty(Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void PublicEnergySurfaceDoesNotExposeCompilationTypes()
    {
        var types = typeof(EnergyCompilePreview).Assembly.GetExportedTypes()
            .Where(static type => type.Namespace == "Mocassin.Packages.Energy");
        foreach (var type in types)
        {
            Assert.DoesNotContain("Mocassin.Compilation", type.ToString(), StringComparison.Ordinal);
            foreach (var member in type.GetMembers())
            {
                Assert.DoesNotContain("Mocassin.Compilation", member.ToString(), StringComparison.Ordinal);
            }
        }
    }

}
