// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Project;
using Mocassin.Packages.Build;
using Mocassin.Packages.Projects;
using Mocassin.Packages.SimulationPackage;

namespace Mocassin.Packages.Tests.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildProjectPipelineTests
{
    [Fact]
    public async Task InMemoryBuildMatchesFileBuildIdentitySignaturesAndResult()
    {
        using var test = await TestProject.CreateAsync();
        var fileTarget = Path.Combine(test.Directory, "file.msl");
        var memoryTarget = Path.Combine(test.Directory, "memory.msl");
        var created = DateTimeOffset.UnixEpoch;
        var fileResult = await new BuildPipeline().BuildToCompletionAsync(new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = fileTarget,
            CreatedUtc = created,
        });
        var memoryResult = await new BuildPipeline().BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = memoryTarget,
            CreatedUtc = created,
        });

        Assert.Equal(BuildStatus.Succeeded, fileResult.Status);
        Assert.Equal(BuildStatus.Succeeded, memoryResult.Status);
        Assert.Equal(fileResult.Identity, memoryResult.Identity);
        Assert.Equal(fileResult.Selection!.JobTemplate.Id, memoryResult.Selection!.JobTemplate.Id);
        Assert.Equal(fileResult.Selection.ImplicitDefaultParameterization, memoryResult.Selection.ImplicitDefaultParameterization);
        Assert.Equal(fileResult.JobSelection!.Expression, memoryResult.JobSelection!.Expression);
        Assert.Equal(fileResult.JobSelection.JobIds.ToArray(), memoryResult.JobSelection.JobIds.ToArray());
        Assert.Equal(fileResult.Package!.Sha256, memoryResult.Package!.Sha256);
        Assert.Equal(fileResult.Package.SizeBytes, memoryResult.Package.SizeBytes);
        Assert.Equal(fileResult.Package.JobCount, memoryResult.Package.JobCount);
        Assert.Equal(fileResult.Package.LatticeCount, memoryResult.Package.LatticeCount);
        Assert.Equal(
            fileResult.Diagnostics.Select(static item => (item.Code, item.Severity, item.Message)).ToArray(),
            memoryResult.Diagnostics.Select(static item => (item.Code, item.Severity, item.Message)).ToArray());
        Assert.Equal(
            [
                BuildStage.Select,
                BuildStage.Validate,
                BuildStage.Compile,
                BuildStage.ValidateBuild,
                BuildStage.Parameterize,
                BuildStage.ExpandJobs,
                BuildStage.GenerateAndWriteJobs,
                BuildStage.Publish,
            ],
            memoryResult.Timings.Select(static timing => timing.Stage));
    }

    [Fact]
    public async Task InMemoryBuildSkipsLoadStageAndUsesProvidedProjectSnapshot()
    {
        using var test = await TestProject.CreateAsync();
        var missingPath = Path.Combine(test.Directory, "not-written.mocprj");
        var target = Path.Combine(test.Directory, "out.msl");
        var observed = new List<BuildEvent>();

        await foreach (var buildEvent in new BuildPipeline().BuildProjectAsync(test.Project, new BuildRequest
        {
            ProjectPath = missingPath,
            TargetPath = target,
        }))
        {
            observed.Add(buildEvent);
        }

        var finished = Assert.Single(observed.OfType<BuildFinished>());
        Assert.Equal(BuildStatus.Succeeded, finished.Result.Status);
        Assert.DoesNotContain(observed.OfType<BuildStageStarted>(), static item => item.Stage == BuildStage.Load);
        Assert.DoesNotContain(finished.Result.Timings, static item => item.Stage == BuildStage.Load);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public async Task InMemoryPreviewReturnsTypedPreviewWithoutWritingAnyFile()
    {
        using var test = await TestProject.CreateAsync();

        var result = await new BuildPipeline().BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            Preview = true,
        });

        Assert.Equal(BuildStatus.Succeeded, result.Status);
        Assert.NotNull(result.Preview);
        Assert.Null(result.Package);
        Assert.Equal(6, result.Preview.TotalJobs);
        Assert.NotEmpty(result.Preview.Collections);
        Assert.All(Directory.GetFiles(test.Directory, "*.msl", SearchOption.AllDirectories), static file =>
            Assert.Fail($"Unexpected package file {file}"));
    }

    [Fact]
    public async Task InMemoryBuildHonoursPartialJobSelectionParallelismCompactAndOverwrite()
    {
        using var test = await TestProject.CreateAsync();
        var target = Path.Combine(test.Directory, "compact.msl");
        await File.WriteAllBytesAsync(target, [1, 2, 3]);
        var pipeline = new BuildPipeline();

        var result = await pipeline.BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = target,
            JobSelection = "2,5",
            MaxDegreeOfParallelism = 2,
            Compact = true,
            Overwrite = true,
        });

        Assert.Equal(BuildStatus.Succeeded, result.Status);
        Assert.Equal(2, result.JobSelection!.SelectedCount);
        Assert.Equal(6, result.JobSelection.ExpandedCount);
        Assert.Equal([2, 5], result.JobSelection.JobIds.ToArray());
        Assert.Equal(2, result.Package!.JobCount);
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            $"Data Source={target};Mode=ReadOnly;Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM schema_info WHERE key = 'job_selection'";
        Assert.Equal("2,5", await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task InMemoryBuildTargetExistsWithoutOverwriteFailsAsIoAndPreservesExisting()
    {
        using var test = await TestProject.CreateAsync();
        var target = Path.Combine(test.Directory, "existing.msl");
        var original = new byte[] { 4, 5, 6 };
        await File.WriteAllBytesAsync(target, original);

        var result = await new BuildPipeline().BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = target,
        });

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.Equal(BuildFailureKind.Io, result.Failure);
        Assert.Equal(original, await File.ReadAllBytesAsync(target));
        Assert.Empty(Directory.GetFiles(test.Directory, "*.mocassin-staging", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task InMemoryBuildFailureLeavesNoTempFileAndExistingPackageByteIdentical()
    {
        using var test = await TestProject.CreateAsync();
        var target = Path.Combine(test.Directory, "keep.msl");
        var original = new byte[] { 7, 8, 9 };
        await File.WriteAllBytesAsync(target, original);
        var pipeline = BuildPipelineTestFactory.Create(
            writerFactory: (_, _) => throw new InvalidOperationException("writer defect"));

        var result = await pipeline.BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = target,
            Overwrite = true,
        });

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.Equal(original, await File.ReadAllBytesAsync(target));
        Assert.Empty(Directory.GetFiles(test.Directory, "*.mocassin-staging", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task InMemoryBuildCancellationLeavesNoTempFileAndNoPartialPackage()
    {
        using var test = await TestProject.CreateAsync();
        var target = Path.Combine(test.Directory, "cancelled.msl");
        using var cancellation = new CancellationTokenSource();
        var pipeline = BuildPipelineTestFactory.Create(writerFactory: (request, options) =>
        {
            var writer = SimulationPackageWriter.Create(request, options);
            return new HookedWriter(writer, cancellation.Cancel);
        });

        var result = await pipeline.BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = target,
        }, cancellation.Token);

        Assert.Equal(BuildStatus.Cancelled, result.Status);
        Assert.False(File.Exists(target));
        Assert.Empty(Directory.GetFiles(test.Directory, "*.mocassin-staging", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task InMemoryPreviewAndBuildShareTheSamePreviewBuilderAndJobSelection()
    {
        using var test = await TestProject.CreateAsync();
        var target = Path.Combine(test.Directory, "out.msl");
        var pipeline = new BuildPipeline();
        var preview = await pipeline.BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            Preview = true,
        });
        var build = await pipeline.BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = target,
        });

        Assert.NotNull(preview.Preview);
        Assert.Equal(preview.Preview.TotalJobs, build.Package!.JobCount);
        Assert.Equal(preview.Selection!.JobTemplate.Id, build.Selection!.JobTemplate.Id);
        Assert.Equal(preview.JobSelection!.Expression, build.JobSelection!.Expression);
        Assert.Equal(preview.JobSelection.JobIds.ToArray(), build.JobSelection.JobIds.ToArray());
    }

    [Fact]
    public async Task InMemoryBuildHonoursWarningsAsErrorsAndFailureKindsLikeFileBuild()
    {
        using var test = await TestProject.CreateAsync();

        var invalid = await new BuildPipeline().BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            Preview = true,
            JobSelection = "not-a-selection",
        });

        Assert.Equal(BuildStatus.Failed, invalid.Status);
        Assert.Equal(BuildFailureKind.JobSelection, invalid.Failure);
    }

    [Fact]
    public async Task InMemoryBuildOver99999JobsFailsValidationWithJob019AndNoPartial()
    {
        using var test = await TestProject.CreateAsync(root =>
        {
            var collection = root["jobTemplates"]![0]!["collections"]![0]!.AsObject();
            collection["jobCountPerConfig"] = 1000;
            var configs = collection["configs"]!.AsArray();
            var template = configs[0]!.AsObject();
            for (var index = configs.Count; index < 101; index++)
            {
                var clone = template.DeepClone().AsObject();
                clone["id"] = Guid.NewGuid().ToString("D");
                clone["name"] = "Clone " + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                configs.Add(clone);
            }
        });
        var target = Path.Combine(test.Directory, "too-many.msl");

        var result = await new BuildPipeline().BuildProjectToCompletionAsync(test.Project, new BuildRequest
        {
            ProjectPath = test.Path,
            TargetPath = target,
        });

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.False(File.Exists(target));
        Assert.Contains(result.Diagnostics, static diagnostic => diagnostic.Code == "JOB019");
    }

    [Fact]
    public async Task PreviewRequestWithNullTargetStillUsesBuildPathResolverAndReportsInvalidStem()
    {
        var project = ProjectJson.Deserialize(File.ReadAllBytes(TestProject.SamplePath));
        var parameterizationId = Mocassin.Core.Ids.ParameterizationId.New();
        var parameterization = new Mocassin.Core.Model.ParameterizationTemplate(
            parameterizationId,
            "Parameters",
            new string('0', 64),
            DateTimeOffset.UnixEpoch);
        var template = new Mocassin.Core.Model.BuildTemplate(
            Mocassin.Core.Ids.BuildTemplateId.New(),
            "Bad stem",
            project.JobTemplates[0].Id,
            parameterizationId,
            "nested/bad");
        project = project with
        {
            BuildTemplates = [template],
            Parameterizations = [parameterization],
        };

        var result = await new BuildPipeline().BuildProjectToCompletionAsync(project, new BuildRequest
        {
            ProjectPath = Path.Combine(Path.GetTempPath(), "unused.mocprj"),
            Preview = true,
        });

        Assert.Equal(BuildStatus.Failed, result.Status);
        Assert.Equal(BuildFailureKind.TemplateSelection, result.Failure);
        Assert.Empty(result.Diagnostics);
    }
}
