// SPDX-License-Identifier: MIT

using Mocassin.Core.Project;
using Mocassin.Packages.Build;
using Mocassin.Packages.Build.Deploy;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Results.Packages;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// Production adapter over the shared Packages/Results services.
/// </summary>
internal sealed class BuildWorkspaceSource : IBuildWorkspaceSource
{
    private readonly IBuildPipeline pipeline;
    private readonly JobTemplateWorkspaceService workspaceService;
    private readonly IMslPackageInspector inspector;
    private readonly IPackageVerifier verifier;
    private readonly IMslPackageJobReader jobReader;
    private readonly PackageDeploymentService deployment;

    /// <summary>
    /// Initializes the adapter.
    /// </summary>
    public BuildWorkspaceSource(
        IBuildPipeline? pipeline = null,
        JobTemplateWorkspaceService? workspaceService = null,
        IMslPackageInspector? inspector = null,
        IPackageVerifier? verifier = null,
        IMslPackageJobReader? jobReader = null,
        PackageDeploymentService? deployment = null)
    {
        this.pipeline = pipeline ?? new BuildPipeline();
        this.workspaceService = workspaceService ?? new JobTemplateWorkspaceService();
        this.inspector = inspector ?? new MslPackageInspector();
        this.verifier = verifier ?? new PackageVerifier();
        this.jobReader = jobReader ?? new MslPackageJobReader();
        this.deployment = deployment ?? new PackageDeploymentService();
    }

    /// <inheritdoc />
    public IAsyncEnumerable<BuildEvent> BuildAsync(
        Project project,
        BuildRequest request,
        CancellationToken cancellationToken = default) =>
        pipeline.BuildProjectAsync(project, request, cancellationToken);

    /// <inheritdoc />
    public LatticePreviewCompilation CompileModel(Project project, CancellationToken cancellationToken = default) =>
        workspaceService.Compile(project, cancellationToken);

    /// <inheritdoc />
    public long EstimatePackageBytes(BuildPreview preview) =>
        JobTemplateWorkspaceService.EstimatePackageBytes(preview);

    /// <inheritdoc />
    public BuildTargetCheckResult CheckTarget(
        Project project,
        BuildRequest request,
        Mocassin.Core.Model.BuildTemplate? buildTemplate,
        bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(request);
        return BuildTargetValidator.Inspect(request.ProjectPath, request.TargetPath, buildTemplate, overwrite);
    }

    /// <inheritdoc />
    public Task<PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) =>
        inspector.InspectAsync(path, cancellationToken);

    /// <inheritdoc />
    public Task<PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default) =>
        verifier.VerifyAsync(path, new PackageVerificationOptions(), cancellationToken);

    /// <inheritdoc />
    public Task<PackageJobPage> ReadJobsAsync(
        string path,
        int offset,
        int count,
        CancellationToken cancellationToken = default) =>
        jobReader.ReadJobsAsync(path, offset, count, cancellationToken);

    /// <inheritdoc />
    public PackageDeployValidationResult ValidateDeploy(PackageDeployRequest request) =>
        PackageDeploymentService.ValidateRequest(request);

    /// <inheritdoc />
    public Task<PackageDeployResult> DeployAsync(
        PackageDeployRequest request,
        CancellationToken cancellationToken = default) =>
        deployment.DeployAsync(request, cancellationToken);

    /// <inheritdoc />
    public Task<HpcScriptResult> WriteHpcScriptsAsync(
        HpcScriptRequest request,
        CancellationToken cancellationToken = default) =>
        deployment.WriteHpcScriptsAsync(request, cancellationToken);
}
