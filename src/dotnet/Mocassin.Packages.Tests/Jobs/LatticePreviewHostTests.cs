// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Project;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Projects;

namespace Mocassin.Packages.Tests.Jobs;

[Trait("Tier", "PR-fast")]
public sealed class LatticePreviewHostTests
{
    [Fact]
    public async Task CompileReturnsTheSharedSignatureAndAnOpaqueModelForAValidProject()
    {
        var project = await LoadAsync("samples", "lattice", "ceria-reduction.mocprj");
        var host = new LatticePreviewHost(new LatticePreviewService());

        var compilation = host.Compile(project);

        Assert.True(compilation.IsSuccess);
        Assert.NotNull(compilation.ModelSignature);
        Assert.NotNull(compilation.Model);
        Assert.Equal(ProjectHasher.Compute(project), compilation.ProjectModelHash);
        Assert.DoesNotContain(
            compilation.Diagnostics,
            static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task SuccessfulCompileCarriesValidationWarnings()
    {
        var project = await LoadAsync("samples", "lattice", "ceria-reduction.mocprj");
        var warningProject = project with
        {
            Model = project.Model with
            {
                Simulations =
                [
                    new KineticSimulation
                    {
                        Id = SimulationId.New(),
                        Name = "Outside the recommended band",
                        TemperatureK = 50.0,
                    },
                ],
            },
        };
        var host = new LatticePreviewHost(new LatticePreviewService());

        var compilation = host.Compile(warningProject);

        Assert.True(compilation.IsSuccess);
        Assert.Contains(
            compilation.Diagnostics,
            static diagnostic =>
                diagnostic.Code == SimulationDiagnosticCodes.TemperatureOutsideRecommendedBand);
    }

    [Fact]
    public async Task CompileReturnsValidationDiagnosticsAndNoModelForAnInvalidProject()
    {
        var project = await LoadAsync("samples", "lattice", "ceria-reduction.mocprj");
        var doping = project.Dopings.Single() with { PrimaryExchangeId = OccupationExchangeId.New() };
        var invalid = project with
        {
            Model = project.Model with { Dopings = [doping] },
        };
        var host = new LatticePreviewHost(new LatticePreviewService());

        var compilation = host.Compile(invalid);

        Assert.False(compilation.IsSuccess);
        Assert.Null(compilation.Model);
        Assert.Contains(
            compilation.Diagnostics,
            static diagnostic => diagnostic.Code == LatticeDiagnosticCodes.UnknownExchange);
    }

    [Fact]
    public async Task FailedCompilationCannotCreateAPreview()
    {
        var project = await LoadAsync("samples", "lattice", "ceria-reduction.mocprj");
        var service = new ThrowingPreviewService();
        var host = new LatticePreviewHost(service);
        var failed = LatticePreviewCompilation.Failed(
            [new Diagnostic("LAT007", DiagnosticSeverity.Error, "Unknown exchange.")]);

        var preview = host.TryCreatePreview(
            project,
            failed,
            new LatticeRequest(1, 1, 1),
            [],
            out var diagnostics);

        Assert.Null(preview);
        Assert.Equal(0, service.Calls);
        Assert.Contains(diagnostics, static diagnostic => diagnostic.Code == "LAT007");
    }

    [Fact]
    public async Task TryCreatePreviewDelegatesToTheSharedServiceAndEchoesTheRequest()
    {
        var project = await LoadAsync("samples", "lattice", "ceria-reduction.mocprj");
        var service = new LatticePreviewService();
        var host = new LatticePreviewHost(service);
        var compilation = host.Compile(project);
        var request = new LatticeRequest(10, 10, 10);
        DopingValue[] dopings = [new(project.Dopings.Single().Id, 0.01)];

        var preview = host.TryCreatePreview(project, compilation, request, [.. dopings], out var diagnostics);

        Assert.NotNull(preview);
        Assert.Empty(diagnostics);
        Assert.Equal(request, preview.Request);
        Assert.Equal(dopings, preview.Dopings.ToArray());
        var direct = service.TryCreatePreview(project, compilation.Model!, request, [.. dopings], out _);
        Assert.NotNull(direct);
        Assert.Equal(direct!.Report.ToDopingInfo(), preview.Report.ToDopingInfo());
    }

    [Fact]
    public async Task TryCreateJobCountPreviewDelegatesToTheSharedService()
    {
        var project = await LoadAsync("samples", "jobs", "ceria-temperature-sweep.mocprj");
        var host = new LatticePreviewHost(new LatticePreviewService());
        var template = project.JobTemplates.Single();
        var simulationId = template.Collections!.Value[0].SimulationId;

        var preview = host.TryCreateJobCountPreview(project, template, simulationId, out var diagnostics);

        Assert.NotNull(preview);
        Assert.Empty(diagnostics);
        Assert.Equal(12, preview.DefaultJobCount);
        Assert.Equal(6, preview.EffectiveJobCount);
        Assert.Equal(6, preview.TotalJobs);
    }

    private static async Task<Project> LoadAsync(params string[] parts)
    {
        var path = RepositoryPaths.Combine(parts);
        var result = await new ProjectStore(options: new ProjectStoreOptions { ValidateOnLoad = false })
            .LoadAsync(path);
        Assert.NotNull(result.Project);
        return result.Project!;
    }

    private sealed class ThrowingPreviewService : ILatticePreviewService
    {
        public int Calls { get; private set; }

        public LatticePreview? TryCreatePreview(
            Project project,
            Mocassin.Compilation.Compiler.CompiledModel model,
            LatticeRequest request,
            ImmutableArray<DopingValue> dopings,
            out ImmutableArray<Diagnostic> diagnostics)
        {
            Calls++;
            throw new InvalidOperationException("A failed compilation must not call the preview service.");
        }

        public JobCountPreview? TryCreateJobCountPreview(
            Project project,
            JobTemplate jobTemplate,
            SimulationId simulationId,
            out ImmutableArray<Diagnostic> diagnostics)
        {
            Calls++;
            throw new InvalidOperationException("A failed compilation must not call the preview service.");
        }
    }
}
