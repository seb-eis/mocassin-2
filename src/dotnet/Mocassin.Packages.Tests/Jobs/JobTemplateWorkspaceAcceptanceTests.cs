// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Tests.Parameterization;

namespace Mocassin.Packages.Tests.Jobs;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateWorkspaceAcceptanceTests
{
    private const string ceriaSweep = "samples/jobs/ceria-temperature-sweep.mocprj";

    [Fact]
    public void CeriaKmcTemplateWithDopingSweepPreviewsCorrectCountsJobIdsChargeBalanceAndFingerprint()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        Assert.True(compilation.IsSuccess);
        var preview = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out var diagnostics);
        Assert.NotNull(preview);
        Assert.Equal(6, preview!.Build.TotalJobs);
        Assert.Equal(1, preview.Build.FirstJobId);
        Assert.Equal(6, preview.Build.LastJobId);
        Assert.Equal(2, preview.Build.Collections.Length);
        Assert.All(preview.Build.Collections, static c => Assert.Equal("kmc", c.Kind));
        Assert.All(preview.Build.Collections.SelectMany(static c => c.Configs), static cfg => Assert.True(cfg.PositionCount > 0));
        Assert.NotEqual(string.Empty, preview.Build.SeedFingerprint);
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void EditingSeedSettingsLatticeAndOptimizersChangesPreviewWithoutChangingModelHash()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        Assert.True(compilation.IsSuccess);
        var first = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out _);
        Assert.NotNull(first);

        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        var editedConfig = config with
        {
            Lattice = new LatticeRequest(2, 2, 2),
        };
        var editedCollection = collection with
        {
            JobCountPerConfig = 3,
            RngSeed = "edited-seed-text",
            BaseSettings = new JobSettings { TemperatureK = 812, TargetMcsp = 250 },
            Configs = [editedConfig, .. collection.Configs!.Value.Skip(1)],
        };
        var editedTemplate = template with
        {
            Collections = [editedCollection, .. template.Collections!.Value.Skip(1)],
        };
        var updated = new ProjectEditor().UpdateJobTemplate(project, editedTemplate);
        Assert.True(updated.IsSuccess, string.Join(" | ", updated.Diagnostics.Select(static d => $"{d.Code}: {d.Message}")));
        var editedProject = updated.Project;
        var edited = service.TryCreatePreview(
            editedProject,
            compilation,
            editedTemplate,
            CancellationToken.None,
            out var diagnostics);

        Assert.NotNull(edited);
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(ProjectHasher.Compute(project), ProjectHasher.Compute(editedProject));
        Assert.NotEqual(first!.Build.SeedFingerprint, edited!.Build.SeedFingerprint);
        Assert.True(edited.Build.TotalJobs > first.Build.TotalJobs);
        Assert.NotEqual(
            first.Build.Collections[0].Configs[0].PositionCount,
            edited.Build.Collections[0].Configs[0].PositionCount);
        Assert.Contains(diagnostics, d =>
            d.Path is not null && d.Path.Domain == "jobConfig" && d.Path.Property == "dopings");
    }

    [Fact]
    public void InvalidCompensationFailsPreviewWithoutPartialResultAndDiagnosticsMatchValidation()
    {
        var (project, _) = ParameterizationTestSupport.LoadAndCompile(ceriaSweep);
        var template = project.JobTemplates[0];
        var config = template.Collections!.Value[0].Configs!.Value[0];
        var primary = project.Find(DopingId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d9c07")))!;
        var consumeOxygen = new Mocassin.Core.Model.Lattice.Doping(
            DopingId.New(),
            "Consume oxygen",
            1,
            OccupationExchangeId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d9c06")),
            null,
            ChargeCompensation: false);
        var impossible = config with
        {
            Dopings =
            [
                new DopingValue(consumeOxygen.Id, 1.0),
                new DopingValue(primary.Id, 0.01),
            ],
        };
        var changed = project with
        {
            Model = project.Model with
            {
                Dopings =
                [
                    consumeOxygen,
                    primary with { Priority = 2 },
                ],
            },
            JobTemplates =
            [
                template with
                {
                    Collections =
                    [
                        template.Collections!.Value[0] with
                        {
                            Configs = [impossible, .. template.Collections!.Value[0].Configs!.Value.Skip(1)],
                        },
                        .. template.Collections!.Value.Skip(1),
                    ],
                },
            ],
        };
        var editedTemplate = changed.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(changed);
        Assert.True(compilation.IsSuccess);

        var preview = service.TryCreatePreview(
            changed,
            compilation,
            editedTemplate,
            CancellationToken.None,
            out var diagnostics);

        Assert.Null(preview);
        Assert.Contains(diagnostics, d =>
            d.Code == JobDiagnosticCodes.InvalidCompensation &&
            d.Severity == DiagnosticSeverity.Error &&
            d.Path is not null && d.Path.Domain == "jobConfig" &&
            d.Path.ObjectId == config.Id.Value && d.Path.Property == "dopings");
        Assert.DoesNotContain(diagnostics, static d => d.Code == "JOB012" && d.Severity != DiagnosticSeverity.Error);
    }
}
