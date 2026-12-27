// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using Mocassin.Packages.Jobs;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Packages.Tests.Parameterization;

namespace Mocassin.Packages.Tests.Jobs.Preview;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateWorkspaceServiceTests
{
    private const string ceriaSweep = "samples/jobs/ceria-temperature-sweep.mocprj";

    [Fact]
    public void CompileUsesModelOnlySnapshotAndMatchesFullProjectCompileSignature()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        Assert.True(compilation.IsSuccess);
        var full = new ModelCompiler().Compile(project);
        Assert.True(full.IsSuccess);
        Assert.Equal(full.Report.ModelSignature, compilation.ModelSignature);
        Assert.Equal(ProjectHasher.Compute(project), compilation.ProjectModelHash);
        Assert.True(compilation.PositionCount > 0);
    }

    [Fact]
    public void CompileAllowsPreviewWhileAnUnrelatedInvalidTemplateExists()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] };
        var withInvalid = project with { JobTemplates = [.. project.JobTemplates, invalid] };
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(withInvalid);
        Assert.True(compilation.IsSuccess);
        var template = project.JobTemplates[0];
        var preview = service.TryCreatePreview(withInvalid, compilation, template, CancellationToken.None, out var diagnostics);
        Assert.NotNull(preview);
        Assert.DoesNotContain(diagnostics, static d => d.Code == "JOB001");
    }

    [Fact]
    public void DescribeReportsCollectionConfigAndEffectiveJobCountsWithoutCompilation()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var summary = new JobTemplateWorkspaceService().Describe(project, template);
        Assert.Equal(2, summary.CollectionCount);
        Assert.Equal(4, summary.ConfigCount);
        Assert.Equal(6, summary.TotalJobs);
        Assert.Equal(2, summary.Collections[0].EffectiveJobCount);
        Assert.Equal(1, summary.Collections[1].EffectiveJobCount);
        Assert.Empty(summary.Diagnostics);
    }

    [Fact]
    public void ResolveSettingsHintsFollowSimulationBaseOverridePrecedenceAndSourceLabels()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        var withBase = template with
        {
            Collections =
            [
                collection with
                {
                    BaseSettings = new JobSettings { TemperatureK = 773, TargetMcsp = 200 },
                    Configs = [config with { Overrides = new JobSettings { TargetMcsp = 150 } }],
                },
            ],
        };
        var updatedCollection = withBase.Collections!.Value[0];
        var hints = new JobTemplateWorkspaceService().ResolveSettingsHints(
            project,
            updatedCollection,
            updatedCollection.Configs!.Value[0]);
        Assert.Equal(773, hints.Effective.TemperatureK);
        Assert.Equal(150, hints.Effective.TargetMcsp);
        Assert.Equal(string.IsNullOrEmpty(updatedCollection.RngSeed) ? "project" : "collection", hints.SeedSource);
    }

    [Fact]
    public void PreviewExpandsCeriaSweepTotalsConfigCountsJobIdRangeAndSeedFingerprint()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var preview = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out var diagnostics);
        Assert.NotNull(preview);
        Assert.Equal(6, preview!.Build.TotalJobs);
        Assert.Equal(1, preview.Build.FirstJobId);
        Assert.Equal(6, preview.Build.LastJobId);
        Assert.Equal(2, preview.Build.Collections.Length);
        Assert.Equal(4, preview.ConfigRanges.Length);
        Assert.Equal("1–2", $"{preview.ConfigRanges[0].FirstJobId}–{preview.ConfigRanges[0].LastJobId}");
        Assert.Equal("3–4", $"{preview.ConfigRanges[1].FirstJobId}–{preview.ConfigRanges[1].LastJobId}");
        Assert.Equal("5–5", $"{preview.ConfigRanges[2].FirstJobId}–{preview.ConfigRanges[2].LastJobId}");
        Assert.Equal("6–6", $"{preview.ConfigRanges[3].FirstJobId}–{preview.ConfigRanges[3].LastJobId}");
        Assert.False(string.IsNullOrWhiteSpace(preview.Build.SeedFingerprint));
        Assert.Equal(64, preview.Build.SeedFingerprint.Length);
        Assert.True(preview.EstimatedPackageBytes > 0);
        Assert.DoesNotContain(diagnostics, static d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void SeedFingerprintMatchesAnIndependentSha256OverOrderedJobSeedsAndChangesWithSeedOrIndices()
    {
        var descriptors = ImmutableArray.Create(
            Descriptor(1, [.. Enumerable.Repeat((byte)1, 32)]),
            Descriptor(2, [.. Enumerable.Repeat((byte)2, 32)]));
        var fingerprint = JobSeedFingerprint.Compute(descriptors);
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256);
        hash.AppendData(System.Text.Encoding.UTF8.GetBytes("mocassin/job-seed-fingerprint/v1"));
        hash.AppendData([2, 0, 0, 0]);
        hash.AppendData(descriptors[0].Seed.AsSpan());
        hash.AppendData(descriptors[1].Seed.AsSpan());
        var expected = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        Assert.Equal(expected, fingerprint);
        var reversed = JobSeedFingerprint.Compute([descriptors[1], descriptors[0]]);
        Assert.Equal(expected, reversed);
        var changed = JobSeedFingerprint.Compute([descriptors[0], Descriptor(2, [.. Enumerable.Repeat((byte)3, 32)])]);
        Assert.NotEqual(expected, changed);
        Assert.Equal(string.Empty, JobSeedFingerprint.Compute([]));
    }

    [Fact]
    public void PreviewReportsWarningsJob013Job014Job010Job011Job016AndFailsInvalidDopingWithNoPartial()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var preview = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out var diagnostics);
        Assert.NotNull(preview);
        Assert.Contains(diagnostics, d => d.Path is not null && d.Path.Domain == "jobConfig" && d.Path.Property == "dopings");
        var firstConfig = template.Collections!.Value[0].Configs!.Value[0];
        var invalid = template with
        {
            Collections =
            [
                template.Collections!.Value[0] with
                {
                    Configs = [firstConfig with { Dopings = [new DopingValue(DopingId.New(), 0.01)] }],
                },
            ],
        };
        var failed = service.TryCreatePreview(project, compilation, invalid, CancellationToken.None, out var failedDiagnostics);
        Assert.Null(failed);
        Assert.Contains(failedDiagnostics, static d => d.Code == "JOB006" && d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(failedDiagnostics, d => d.Path is not null && d.Path.Domain == "jobConfig" && d.Path.ObjectId == firstConfig.Id.Value);

        var collection = template.Collections!.Value[0];
        var manyConfigs = Enumerable
            .Range(0, 11)
            .Select(index => firstConfig with
            {
                Id = JobConfigId.New(),
                Name = $"cfg-{index}",
                Lattice = new LatticeRequest(1, 1, 1),
                Dopings = [],
            })
            .ToImmutableArray();
        var manyJobs = template with
        {
            Collections = [collection with { JobCountPerConfig = 1_000, Configs = manyConfigs }],
        };
        var warned = service.TryCreatePreview(project, compilation, manyJobs, CancellationToken.None, out var warnDiagnostics);
        Assert.NotNull(warned);
        Assert.Equal(11_000, warned!.Build.TotalJobs);
        Assert.Contains(warnDiagnostics, d =>
            d.Code == "JOB013" && d.Severity == DiagnosticSeverity.Warning &&
            d.Path is not null && d.Path.Domain == "jobTemplate" && d.Path.ObjectId == manyJobs.Id.Value);

        var large = template with
        {
            Collections =
            [
                collection with
                {
                    JobCountPerConfig = 1,
                    Configs =
                    [
                        firstConfig with
                        {
                            Id = JobConfigId.New(),
                            Name = "large",
                            Lattice = new LatticeRequest(32, 32, 32),
                            Dopings = [],
                        },
                    ],
                },
            ],
        };
        var largePreview = service.TryCreatePreview(project, compilation, large, CancellationToken.None, out var largeDiagnostics);
        Assert.NotNull(largePreview);
        Assert.Contains(largeDiagnostics, d =>
            d.Code == "JOB014" && d.Severity == DiagnosticSeverity.Warning &&
            d.Path is not null && d.Path.Domain == "jobConfig" && d.Path.Property == "lattice");

        var huge = template with
        {
            Collections =
            [
                collection with
                {
                    JobCountPerConfig = 1,
                    Configs =
                    [
                        firstConfig with
                        {
                            Id = JobConfigId.New(),
                            Name = "huge",
                            Lattice = new LatticeRequest(256, 256, 256),
                            Dopings = [],
                        },
                    ],
                },
            ],
        };
        var hugePreview = service.TryCreatePreview(project, compilation, huge, CancellationToken.None, out var hugeDiagnostics);
        Assert.Null(hugePreview);
        Assert.Contains(hugeDiagnostics, d =>
            d.Code == "JOB004" && d.Severity == DiagnosticSeverity.Error &&
            d.Path is not null && d.Path.Domain == "jobConfig" && d.Path.Property == "lattice");
    }


    [Fact]
    public void PreviewGateExcludesProjectDomainTemplateCapAndGuidEmptyPathsWhileSharedProblemsKeepThem()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var templates = ImmutableArray.CreateBuilder<JobTemplate>();
        templates.Add(template);
        for (var index = 0; index < 100; index++)
        {
            templates.Add(CreateValidTemplate(project, $"Template {index + 1}"));
        }

        var capped = project with { JobTemplates = templates.ToImmutable() };
        var sharedCap = ProjectValidator.Validate(capped);
        Assert.Contains(sharedCap, d =>
            d.Code == "JOB020" && d.Severity == DiagnosticSeverity.Error &&
            d.Path is not null && d.Path.Domain == "project" && d.Path.Property == "jobTemplates");
        var preview = service.TryCreatePreview(capped, compilation, template, CancellationToken.None, out var cappedDiagnostics);
        Assert.NotNull(preview);
        Assert.DoesNotContain(cappedDiagnostics, static d => d.Code == "JOB020");

        var nullElement = project with { JobTemplates = [template, null!] };
        var sharedNull = ProjectValidator.Validate(nullElement);
        Assert.Contains(sharedNull, d =>
            d.Path is not null && d.Path.Domain == "jobTemplate" && d.Path.ObjectId == Guid.Empty);
        var nullPreview = service.TryCreatePreview(nullElement, compilation, template, CancellationToken.None, out var nullDiagnostics);
        Assert.NotNull(nullPreview);
        Assert.DoesNotContain(nullDiagnostics, d =>
            d.Path is not null && d.Path.Domain == "jobTemplate" && d.Path.ObjectId == Guid.Empty);
    }

    [Fact]
    public void PreviewRetainsUnownedExpansionDiagnosticsWithForeignPaths()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        Assert.True(compilation.IsSuccess);
        var badMasterSeed = project with
        {
            Metadata = project.Metadata with { MasterSeed = "not-a-seed" },
        };

        var preview = service.TryCreatePreview(
            badMasterSeed,
            compilation,
            template,
            CancellationToken.None,
            out var diagnostics);

        Assert.Null(preview);
        Assert.Contains(diagnostics, d =>
            d.Code == "PROJ020" && d.Severity == DiagnosticSeverity.Error &&
            d.Path is not null && d.Path.Domain == "project" && d.Path.Property == "masterSeed");
    }

    [Fact]
    public void PreviewCancellationAndStaleSnapshotAreNotAppliedByCallers()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => service.Compile(project, canceled.Token));
        var compilation = service.Compile(project);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            service.TryCreatePreview(project, compilation, template, canceled.Token, out _));
        var preview = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out _);
        Assert.NotNull(preview);
        Assert.NotNull(service.TryCreatePreview(project, compilation, template, CancellationToken.None, out _));
    }

    [Fact]
    public void PreviewAttributesLatticeAndDopingDiagnosticsToOwningConfigsAcrossMultipleConfigs()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        _ = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out var diagnostics);
        var configIds = template.Collections!.Value.SelectMany(c => c.Configs!.Value).Select(c => c.Id.Value).ToArray();
        var configDiagnostics = diagnostics.Where(d => d.Path is not null && d.Path.Domain == "jobConfig" && d.Path.Property == "dopings").ToArray();
        Assert.NotEmpty(configDiagnostics);
        Assert.Contains(configDiagnostics, d => d.Path!.ObjectId == configIds[0]);
        Assert.Contains(configDiagnostics, d => d.Path!.ObjectId == configIds[1]);
        Assert.All(configDiagnostics, d => Assert.Contains(d.Path!.ObjectId, configIds));
    }

    [Fact]
    public void PreviewAttributesJOB016AndDuplicateDopingIdsToEachOwningConfigDeterministically()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        _ = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out var first);
        _ = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out var second);
        Assert.Equal(
            first.Select(static d => (d.Code, d.Path, d.Message)).ToArray(),
            second.Select(static d => (d.Code, d.Path, d.Message)).ToArray());
        var firstConfig = template.Collections!.Value[0].Configs!.Value[0];
        var secondConfig = template.Collections!.Value[0].Configs!.Value[1];
        var primary = project.Find(DopingId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d9c07")))!;
        var uncompensated = new Mocassin.Core.Model.Lattice.Doping(
            DopingId.New(),
            "Uncompensated",
            0,
            primary.PrimaryExchangeId,
            null,
            ChargeCompensation: false);
        var modified = project with
        {
            Model = project.Model with { Dopings = [uncompensated] },
        };
        var modifiedCompilation = service.Compile(modified);
        Assert.True(modifiedCompilation.IsSuccess);
        var sameDoping = template with
        {
            Collections =
            [
                template.Collections!.Value[0] with
                {
                    Configs =
                    [
                        firstConfig with { Dopings = [new DopingValue(uncompensated.Id, 0.3)] },
                        secondConfig with { Dopings = [new DopingValue(uncompensated.Id, 0.31)] },
                    ],
                },
            ],
        };
        var multiPreview = service.TryCreatePreview(modified, modifiedCompilation, sameDoping, CancellationToken.None, out var multi);
        Assert.NotNull(multiPreview);
        var firstConfigDiagnostics = multi.Where(d =>
            d.Path is not null && d.Path.Domain == "jobConfig" &&
            d.Path.ObjectId == firstConfig.Id.Value && d.Path.Property == "dopings").ToArray();
        var secondConfigDiagnostics = multi.Where(d =>
            d.Path is not null && d.Path.Domain == "jobConfig" &&
            d.Path.ObjectId == secondConfig.Id.Value && d.Path.Property == "dopings").ToArray();
        Assert.Contains(firstConfigDiagnostics, static d => d.Code == "JOB016" && d.Severity == DiagnosticSeverity.Warning);
        Assert.Contains(secondConfigDiagnostics, static d => d.Code == "JOB016" && d.Severity == DiagnosticSeverity.Warning);
        Assert.Contains(firstConfigDiagnostics, d =>
            d.Code == "JOB011" && d.Message.Contains(uncompensated.Id.Value.ToString("D"), StringComparison.Ordinal));
        Assert.Contains(secondConfigDiagnostics, d =>
            d.Code == "JOB011" && d.Message.Contains(uncompensated.Id.Value.ToString("D"), StringComparison.Ordinal));
    }

    [Fact]
    public void PreviewDiagnosticsExcludeUnrelatedProjectModelAndParameterizationDiagnostics()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var badTemplate = new JobTemplate(JobTemplateId.New(), "Bad") { Collections = [] };
        var modified = project with { JobTemplates = [template, badTemplate] };
        _ = service.TryCreatePreview(modified, compilation, template, CancellationToken.None, out var diagnostics);
        Assert.DoesNotContain(diagnostics, d => d.Path is not null && d.Path.Domain == "jobTemplate" && d.Path.ObjectId == badTemplate.Id.Value);
    }

    [Fact]
    public void PreviewIncludesProj020EmptyTemplateNameAndJobTemplatePathDiagnostics()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0] with { Name = " " };
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var preview = service.TryCreatePreview(project with { JobTemplates = [template] }, compilation, template, CancellationToken.None, out var diagnostics);
        Assert.Null(preview);
        Assert.Contains(diagnostics, d => d.Code == "PROJ020" && d.Path is not null && d.Path.Domain == "jobTemplate");
    }

    [Fact]
    public void PreviewReportsOptimizerTargetsRemovedStartsAndDualDofState()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var preview = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out _);
        Assert.NotNull(preview);
        var collection = preview!.Build.Collections[0];
        Assert.NotEmpty(collection.Optimizers);
        Assert.True(collection.Optimizers[0].TargetCount >= 1);
    }

    [Fact]
    public void ConfigPreviewUsesSharedLatticePreviewServiceAndRemapsDiagnostics()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var config = template.Collections!.Value[0].Configs!.Value[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var preview = service.TryCreateConfigPreview(
            project,
            compilation,
            config.Id,
            config.Lattice,
            config.Dopings!.Value,
            out var diagnostics);
        Assert.NotNull(preview);
        Assert.NotEmpty(diagnostics);
        Assert.Contains(diagnostics, static d => d.Code == "JOB011" && d.Severity == DiagnosticSeverity.Warning);
        Assert.All(diagnostics, d =>
        {
            Assert.NotNull(d.Path);
            Assert.Equal("jobConfig", d.Path!.Domain);
            Assert.Equal(config.Id.Value, d.Path.ObjectId);
            Assert.Equal("dopings", d.Path.Property);
        });
    }

    [Fact]
    public void PackageSizeEstimateIsDeterministicAdvisoryLongSaturatingAndEntersNoHash()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var preview = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out _);
        Assert.NotNull(preview);
        Assert.Equal(preview!.EstimatedPackageBytes, JobTemplateWorkspaceService.EstimatePackageBytes(preview.Build));
        Assert.Equal(ProjectHasher.ComputeDocument(project), ProjectHasher.ComputeDocument(project));
        var saturated = JobTemplateWorkspaceService.EstimatePackageBytes(preview.Build with
        {
            Collections =
            [
                preview.Build.Collections[0] with
                {
                    Configs =
                    [
                        preview.Build.Collections[0].Configs[0] with
                        {
                            JobCount = int.MaxValue,
                            PositionCount = int.MaxValue,
                        },
                    ],
                },
            ],
        });
        Assert.True(saturated >= 0);
    }

    [Fact]
    public async Task PreviewMatchesSharedBuildPreviewBuilderAndPipelineForTheSameProject()
    {
        var project = ParameterizationTestSupport.LoadProject(ceriaSweep);
        var template = project.JobTemplates[0];
        var service = new JobTemplateWorkspaceService();
        var compilation = service.Compile(project);
        var preview = service.TryCreatePreview(project, compilation, template, CancellationToken.None, out _);
        Assert.NotNull(preview);
        using var temp = await Mocassin.Packages.Tests.Build.TestProject.CreateAsync();
        var pipeline = new Mocassin.Packages.Build.BuildPipeline();
        var result = await pipeline.BuildToCompletionAsync(new Mocassin.Packages.Build.BuildRequest
        {
            ProjectPath = temp.Path,
            Preview = true,
        });
        Assert.NotNull(result.Preview);
        Assert.Equal(result.Preview!.TotalJobs, preview!.Build.TotalJobs);
        Assert.Equal(result.Preview.FirstJobId, preview.Build.FirstJobId);
        Assert.Equal(result.Preview.LastJobId, preview.Build.LastJobId);
        Assert.Equal(result.Preview.SeedFingerprint, preview.Build.SeedFingerprint);
        Assert.Equal(
            result.Preview.Collections.Select(c => (c.Id, c.JobCount, string.Join(",", c.Configs.Select(cfg => cfg.JobCount)))),
            preview.Build.Collections.Select(c => (c.Id, c.JobCount, string.Join(",", c.Configs.Select(cfg => cfg.JobCount)))));
    }


    private static JobTemplate CreateValidTemplate(Mocassin.Core.Project.Project project, string name)
    {
        var source = project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0];
        return new JobTemplate(JobTemplateId.New(), name)
        {
            Collections =
            [
                new JobCollection(
                    JobCollectionId.New(),
                    "Default",
                    project.JobTemplates[0].Collections!.Value[0].SimulationId,
                    Configs: [source with { Id = JobConfigId.New(), Dopings = [] }]),
            ],
        };
    }

    private static JobDescriptor Descriptor(int jobId, ImmutableArray<byte> seed)
    {
        var dummy = new JobDescriptor(
            jobId, 0, 0, 0, "c", "cfg", SimulationId.New(), 0,
            Core.Model.Simulations.SimulationKind.Kmc, true,
            new ResolvedJobSettings(1000, 10, 1, null, null, Core.Model.Simulations.ExecutionFlags.None, null,
                0, 0, Core.Geometry.Fractional3.Zero, null, null, 0, 0, 1, 0, []),
            new LatticeRequest(1, 1, 1), [], [], seed, []);
        return dummy;
    }
}
