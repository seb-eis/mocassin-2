// SPDX-License-Identifier: MIT

namespace Mocassin.App.Tests.Editors.Build;

internal sealed class ThrowingBuildSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;

    public ThrowingBuildSource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner) => this.inner = inner;

    public IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> BuildAsync(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, CancellationToken cancellationToken = default) =>
        FailAsync();

    private static async IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> FailAsync()
    {
        await Task.Yield();
        if (Environment.TickCount >= 0)
        {
            throw new InvalidOperationException("request validation failed before the event stream started");
        }

        yield break;
    }

    public Mocassin.Packages.Jobs.Preview.LatticePreviewCompilation CompileModel(Mocassin.Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(Mocassin.Packages.Build.BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public Mocassin.Packages.Build.BuildTargetCheckResult CheckTarget(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, Mocassin.Core.Model.BuildTemplate? template, bool overwrite) => inner.CheckTarget(project, request, template, overwrite);
    public Task<Mocassin.Results.Packages.PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default) => inner.VerifyAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public Mocassin.Packages.Build.Deploy.PackageDeployValidationResult ValidateDeploy(Mocassin.Packages.Build.Deploy.PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<Mocassin.Packages.Build.Deploy.PackageDeployResult> DeployAsync(Mocassin.Packages.Build.Deploy.PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<Mocassin.Packages.Build.Deploy.HpcScriptResult> WriteHpcScriptsAsync(Mocassin.Packages.Build.Deploy.HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}

internal sealed class GatedActionSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;
    private bool gateInspect;

    public GatedActionSource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner) => this.inner = inner;

    public TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Exception? InspectException { get; set; }
    public Exception? VerifyException { get; set; }

    public void ArmInspect()
    {
        gateInspect = true;
        Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> BuildAsync(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, CancellationToken cancellationToken = default) => inner.BuildAsync(project, request, cancellationToken);
    public Mocassin.Packages.Jobs.Preview.LatticePreviewCompilation CompileModel(Mocassin.Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(Mocassin.Packages.Build.BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public Mocassin.Packages.Build.BuildTargetCheckResult CheckTarget(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, Mocassin.Core.Model.BuildTemplate? template, bool overwrite) => inner.CheckTarget(project, request, template, overwrite);
    public async Task<Mocassin.Results.Packages.PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default)
    {
        if (InspectException is not null)
        {
            throw InspectException;
        }

        if (gateInspect)
        {
            gateInspect = false;
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }

        return await inner.InspectAsync(path, cancellationToken).ConfigureAwait(false);
    }
    public async Task<Mocassin.Results.Packages.PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default)
    {
        if (VerifyException is not null)
        {
            throw VerifyException;
        }

        return await inner.VerifyAsync(path, cancellationToken).ConfigureAwait(false);
    }
    public Task<Mocassin.Results.Packages.PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public Mocassin.Packages.Build.Deploy.PackageDeployValidationResult ValidateDeploy(Mocassin.Packages.Build.Deploy.PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<Mocassin.Packages.Build.Deploy.PackageDeployResult> DeployAsync(Mocassin.Packages.Build.Deploy.PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<Mocassin.Packages.Build.Deploy.HpcScriptResult> WriteHpcScriptsAsync(Mocassin.Packages.Build.Deploy.HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}

internal sealed class PagedJobSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;
    private readonly int totalCount;

    public PagedJobSource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner, int totalCount)
    {
        this.inner = inner;
        this.totalCount = totalCount;
    }

    public List<int> RequestedOffsets { get; } = [];
    public List<int> RequestedCounts { get; } = [];
    public bool Throw { get; set; }

    public IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> BuildAsync(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, CancellationToken cancellationToken = default) => inner.BuildAsync(project, request, cancellationToken);
    public Mocassin.Packages.Jobs.Preview.LatticePreviewCompilation CompileModel(Mocassin.Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(Mocassin.Packages.Build.BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public Mocassin.Packages.Build.BuildTargetCheckResult CheckTarget(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, Mocassin.Core.Model.BuildTemplate? template, bool overwrite) => inner.CheckTarget(project, request, template, overwrite);
    public Task<Mocassin.Results.Packages.PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default) => inner.VerifyAsync(path, cancellationToken);
    public Task<Mocassin.Results.Packages.PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default)
    {
        if (Throw)
        {
            throw new IOException("paged read failed");
        }

        RequestedOffsets.Add(offset);
        RequestedCounts.Add(count);
        var take = Math.Max(0, Math.Min(count, totalCount - offset));
        var jobs = System.Collections.Immutable.ImmutableArray.CreateBuilder<Mocassin.Results.Packages.PackageJobInfo>();
        for (var index = 0; index < take; index++)
        {
            var id = offset + index + 1;
            jobs.Add(new Mocassin.Results.Packages.PackageJobInfo(
                id,
                "kmc",
                "Collection",
                "Config",
                300 + id,
                1,
                1,
                1,
                ""));
        }

        return Task.FromResult(new Mocassin.Results.Packages.PackageJobPage(offset, totalCount, jobs.ToImmutable()));
    }
    public Mocassin.Packages.Build.Deploy.PackageDeployValidationResult ValidateDeploy(Mocassin.Packages.Build.Deploy.PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<Mocassin.Packages.Build.Deploy.PackageDeployResult> DeployAsync(Mocassin.Packages.Build.Deploy.PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<Mocassin.Packages.Build.Deploy.HpcScriptResult> WriteHpcScriptsAsync(Mocassin.Packages.Build.Deploy.HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}


internal sealed class ScriptedBuildOutcomeSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;
    private readonly Mocassin.Packages.Build.BuildStatus status;
    private readonly string packagePath;
    private readonly Mocassin.Results.Packages.PackageVerificationReport verification;

    public ScriptedBuildOutcomeSource(
        Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner,
        Mocassin.Packages.Build.BuildStatus status,
        string packagePath,
        Mocassin.Results.Packages.PackageVerificationReport verification)
    {
        this.inner = inner;
        this.status = status;
        this.packagePath = packagePath;
        this.verification = verification;
    }

    public bool BlockVerification { get; init; }
    public int VerifyCalls { get; private set; }
    public TaskCompletionSource VerificationStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> BuildAsync(
        Mocassin.Core.Project.Project project,
        Mocassin.Packages.Build.BuildRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        yield return new Mocassin.Packages.Build.BuildStageStarted(Mocassin.Packages.Build.BuildStage.Publish);
        yield return new Mocassin.Packages.Build.BuildStageCompleted(Mocassin.Packages.Build.BuildStage.Publish, TimeSpan.FromMilliseconds(1));
        yield return new Mocassin.Packages.Build.BuildFinished(new Mocassin.Packages.Build.BuildResult(
            status,
            Mocassin.Packages.Build.BuildFailureKind.None,
            new Mocassin.Packages.Build.BuildIdentity(project.Metadata.ProjectId, "m", "d", "s", "p"),
            [],
            null,
            null,
            null,
            new Mocassin.Packages.SimulationPackage.PackageWriteResult(packagePath, new string('a', 64), 6, 1, 6, 3, []),
            [],
            TimeSpan.FromMilliseconds(1)));
        await Task.CompletedTask;
    }

    public Mocassin.Packages.Jobs.Preview.LatticePreviewCompilation CompileModel(Mocassin.Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(Mocassin.Packages.Build.BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public Mocassin.Packages.Build.BuildTargetCheckResult CheckTarget(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, Mocassin.Core.Model.BuildTemplate? template, bool overwrite) => inner.CheckTarget(project, request, template, overwrite);
    public Task<Mocassin.Results.Packages.PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public async Task<Mocassin.Results.Packages.PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default)
    {
        VerifyCalls++;
        if (BlockVerification)
        {
            VerificationStarted.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        }

        return verification;
    }
    public Task<Mocassin.Results.Packages.PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public Mocassin.Packages.Build.Deploy.PackageDeployValidationResult ValidateDeploy(Mocassin.Packages.Build.Deploy.PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<Mocassin.Packages.Build.Deploy.PackageDeployResult> DeployAsync(Mocassin.Packages.Build.Deploy.PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<Mocassin.Packages.Build.Deploy.HpcScriptResult> WriteHpcScriptsAsync(Mocassin.Packages.Build.Deploy.HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}
