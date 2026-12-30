// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Structure;
using Mocassin.Core.Symmetry;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Tests.Parameterization;
using Mocassin.Packages.Visualization;

namespace Mocassin.Packages.Tests.Visualization;

/// <summary>
/// Read-only visualization snapshot service over real compiled/parameterized/lattice samples.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class ViewerModelServiceTests
{
    private readonly ViewerModelService service = new();

    [Fact]
    public void CeriaSnapshotApplyAndDefaultValues()
    {
        var project = ParameterizationTestSupport.LoadProject(ParameterizationTestSupport.Ceria);
        var template = project.Parameterizations.Single();
        var request = new ViewerModelRequest(project, template.Id.Value, new ViewerOccupancyRequest.Default());
        var before = ProjectCanonicalizer.ToCanonicalJson(project);

        var result = service.Create(request);
        var repeated = service.Create(request);

        Assert.True(result.IsModelCompiled);
        Assert.NotNull(result.Snapshot);
        Assert.Equal(36, result.Snapshot!.Positions.Length);
        Assert.Equal(3, result.Snapshot.Sites.Length);
        Assert.True(result.IsEnergyOverlayAvailable);
        Assert.NotNull(result.Energy);
        Assert.NotNull(result.Lattice);
        Assert.Equal(ViewerOccupancyKind.Default, result.Lattice!.Kind);
        Assert.Equal(36, result.Lattice.Particles.Length);
        Assert.False(result.UsesDefaultOccupancy);
        Assert.Equal(result.Snapshot.ModelHash, repeated.Snapshot!.ModelHash);
        Assert.Equal(result.Snapshot.ModelSignature, repeated.Snapshot.ModelSignature);
        Assert.Equal(before, ProjectCanonicalizer.ToCanonicalJson(project));
    }

    [Fact]
    public void InvalidUnrelatedTemplateDoesNotBlockGeometryOrSelectedTemplate()
    {
        var project = ParameterizationTestSupport.LoadProject(ParameterizationTestSupport.Ceria);
        var template = project.Parameterizations.Single();
        var invalidTemplate = new ParameterizationTemplate(
            ParameterizationId.New(),
            string.Empty,
            "stale-signature",
            DateTimeOffset.UnixEpoch);
        var invalidJob = new JobTemplate(JobTemplateId.New(), "Broken job template");
        var modified = project with
        {
            Parameterizations = [.. project.Parameterizations, invalidTemplate],
            JobTemplates = [invalidJob],
        };

        var result = service.Create(new ViewerModelRequest(
            modified,
            template.Id.Value,
            new ViewerOccupancyRequest.Default()));

        Assert.True(result.IsModelCompiled);
        Assert.NotNull(result.Snapshot);
        Assert.NotNull(result.Energy);
        Assert.True(result.IsEnergyOverlayAvailable);
        Assert.NotNull(result.Lattice);
    }

    [Fact]
    public void StaleSelectedTemplateDisablesOverlayButKeepsGeometryAndOccupancy()
    {
        var project = ParameterizationTestSupport.LoadProject(ParameterizationTestSupport.Ceria);
        var template = project.Parameterizations.Single();
        var stale = template with { ModelSignature = "stale-signature" };
        var modified = project with { Parameterizations = [stale] };

        var result = service.Create(new ViewerModelRequest(
            modified,
            stale.Id.Value,
            new ViewerOccupancyRequest.Default()));

        Assert.True(result.IsModelCompiled);
        Assert.NotNull(result.Snapshot);
        Assert.Null(result.Energy);
        Assert.False(result.IsEnergyOverlayAvailable);
        Assert.NotNull(result.Lattice);
        Assert.False(result.UsesDefaultOccupancy);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public void InvalidModelReturnsFailureResultAndDefaultFallback()
    {
        var project = ParameterizationTestSupport.LoadProject(ParameterizationTestSupport.Ceria);
        var invalid = project with
        {
            Model = project.Model with
            {
                Structure = project.Structure with
                {
                    SpaceGroup = new SpaceGroupRef(999, AxisSetting.None, OriginChoice.None),
                },
            },
        };

        var result = service.Create(new ViewerModelRequest(
            invalid,
            null,
            new ViewerOccupancyRequest.JobLattice(JobTemplateId.New(), 0, 0, 0)));

        Assert.False(result.IsModelCompiled);
        Assert.Null(result.Snapshot);
        Assert.Null(result.Energy);
        Assert.Null(result.Lattice);
        Assert.True(result.UsesDefaultOccupancy);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void JobLatticeGenerationWorksAlongsideParameterizationSelection()
    {
        var project = ParameterizationTestSupport.LoadProject("samples/jobs/ceria-temperature-sweep.mocprj");
        var template = project.JobTemplates.Single();
        var result = service.Create(new ViewerModelRequest(
            project,
            null,
            new ViewerOccupancyRequest.JobLattice(template.Id, 0, 0, 0)));

        Assert.True(result.IsModelCompiled);
        Assert.NotNull(result.Snapshot);
        Assert.NotNull(result.Energy);
        Assert.NotNull(result.Lattice);
        Assert.Equal(ViewerOccupancyKind.JobLattice, result.Lattice!.Kind);
        Assert.True(result.Lattice.Particles.Length > 0);
        Assert.False(result.UsesDefaultOccupancy);

        var invalid = service.Create(new ViewerModelRequest(
            project,
            null,
            new ViewerOccupancyRequest.JobLattice(template.Id, 99, 0, 0)));
        Assert.NotNull(invalid.Lattice);
        Assert.Equal(ViewerOccupancyKind.Default, invalid.Lattice!.Kind);
        Assert.True(invalid.UsesDefaultOccupancy);
        Assert.NotNull(invalid.Snapshot);
    }

    [Fact]
    public void FailedNonDefaultOccupancyReturnsDefaultBuildingBlockLatticeMatchingDefaultRequest()
    {
        var project = ParameterizationTestSupport.LoadProject(ParameterizationTestSupport.Ceria);
        var baseline = service.Create(new ViewerModelRequest(
            project,
            null,
            new ViewerOccupancyRequest.Default()));
        Assert.NotNull(baseline.Lattice);

        var failedJob = service.Create(new ViewerModelRequest(
            project,
            null,
            new ViewerOccupancyRequest.JobLattice(JobTemplateId.New(), 0, 0, 0)));
        var failedPreview = service.Create(new ViewerModelRequest(
            project,
            null,
            new ViewerOccupancyRequest.PreviewLattice(
                new LatticeRequest(0, 0, 0),
                ImmutableArray<DopingValue>.Empty)));

        foreach (var result in new[] { failedJob, failedPreview })
        {
            Assert.True(result.IsModelCompiled);
            Assert.NotNull(result.Snapshot);
            Assert.True(result.UsesDefaultOccupancy);
            Assert.NotNull(result.Lattice);
            Assert.Equal(ViewerOccupancyKind.Default, result.Lattice!.Kind);
            Assert.Equal(1, result.Lattice.SizeA);
            Assert.Equal(1, result.Lattice.SizeB);
            Assert.Equal(1, result.Lattice.SizeC);
            Assert.Equal(baseline.Lattice!.PositionCount, result.Lattice.PositionCount);
            Assert.Equal(baseline.Lattice.Particles.ToArray(), result.Lattice.Particles.ToArray());
            Assert.Contains(result.Warnings, warning => warning.Contains("default occupancy", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void DopingPreviewOccupancyMatchesSharedPreviewGenerator()
    {
        var project = ParameterizationTestSupport.LoadProject(ParameterizationTestSupport.Ceria);
        var compiled = new ModelCompiler().Compile(project).Model!;
        var latticeRequest = new LatticeRequest(2, 1, 1);
        var dopings = ImmutableArray<DopingValue>.Empty;
        var result = service.Create(new ViewerModelRequest(
            project,
            null,
            new ViewerOccupancyRequest.PreviewLattice(latticeRequest, dopings)));

        Assert.True(result.IsModelCompiled);
        Assert.NotNull(result.Lattice);
        Assert.Equal(ViewerOccupancyKind.PreviewLattice, result.Lattice!.Kind);
        var direct = SupercellGenerator.Generate(
            project,
            compiled,
            latticeRequest,
            dopings,
            LatticePreviewSeed.Value.AsSpan(),
            new ModelPath("project", project.Metadata.ProjectId, "latticePreview/lattice"),
            new ModelPath("project", project.Metadata.ProjectId, "latticePreview/dopings"));
        Assert.True(direct.IsSuccess);
        Assert.Equal(direct.Lattice!.Particles.ToArray(), result.Lattice.Particles.ToArray());
        var preview = new LatticePreviewService().TryCreatePreview(
            project,
            compiled,
            latticeRequest,
            dopings,
            out var previewDiagnostics);
        Assert.NotNull(preview);
        Assert.DoesNotContain(previewDiagnostics, diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Equal(preview!.Report.TotalPositions, result.Lattice.Particles.Length);
    }
}
