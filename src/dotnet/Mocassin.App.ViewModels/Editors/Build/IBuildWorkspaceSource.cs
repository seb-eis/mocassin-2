// SPDX-License-Identifier: MIT

using Mocassin.Core.Project;
using Mocassin.Packages.Build;
using Mocassin.Packages.Build.Deploy;
using Mocassin.Packages.Jobs.Preview;
using Mocassin.Results.Packages;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// App-local seam over the shared build pipeline, compile/estimate, target check, package inspector/verifier/job
/// reader, and deploy/HPC services. View models never implement compile, preview, write, or deploy logic.
/// </summary>
internal interface IBuildWorkspaceSource
{
    /// <summary>Runs one build against the in-memory project snapshot and streams its events.</summary>
    public IAsyncEnumerable<BuildEvent> BuildAsync(Project project, BuildRequest request, CancellationToken cancellationToken = default);

    /// <summary>Validates and compiles the model-only snapshot for signature checks.</summary>
    public LatticePreviewCompilation CompileModel(Project project, CancellationToken cancellationToken = default);

    /// <summary>Computes the owner-approved GUI-advisory package-size estimate.</summary>
    public long EstimatePackageBytes(BuildPreview preview);

    /// <summary>Checks a candidate target path with the shared four-rule validator.</summary>
    public BuildTargetCheckResult CheckTarget(Project project, BuildRequest request, Mocassin.Core.Model.BuildTemplate? buildTemplate, bool overwrite);

    /// <summary>Inspects a package read-only.</summary>
    public Task<PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Verifies a package read-only.</summary>
    public Task<PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Reads one bounded page of denormalized job rows.</summary>
    public Task<PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default);

    /// <summary>Validates a local deploy request without writing.</summary>
    public PackageDeployValidationResult ValidateDeploy(PackageDeployRequest request);

    /// <summary>Copies a package and optional helpers to a local destination.</summary>
    public Task<PackageDeployResult> DeployAsync(PackageDeployRequest request, CancellationToken cancellationToken = default);

    /// <summary>Writes a scheduler helper and sorted job list next to a package.</summary>
    public Task<HpcScriptResult> WriteHpcScriptsAsync(HpcScriptRequest request, CancellationToken cancellationToken = default);
}
