// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Compilation.Compiler;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using Mocassin.Packages.Projects;

namespace Mocassin.Packages.Jobs.Preview;

/// <summary>
/// The outcome of one explicit lattice-preview compilation.
/// </summary>
/// <remarks>
/// The compiled model is intentionally opaque outside this assembly: <see cref="Model"/> is internal so the app can
/// hold the handle without referencing <c>Mocassin.Compilation</c>. <see cref="IsSuccess"/> is the only success
/// predicate a caller needs. A failed compilation carries diagnostics and no model; it is never partially valid.
/// </remarks>
/// <param name="ModelSignature">The shared compiler signature on success, or <see langword="null"/> on failure.</param>
/// <param name="ProjectModelHash">The canonical model hash the compilation was built from, or <see langword="null"/>.</param>
/// <param name="Diagnostics">The validation and compiler diagnostics.</param>
public sealed record LatticePreviewCompilation(
    string? ModelSignature,
    string? ProjectModelHash,
    ImmutableArray<Diagnostic> Diagnostics)
{
    /// <summary>
    /// Gets the compiled model on success. The handle is opaque outside this assembly.
    /// </summary>
    internal CompiledModel? Model { get; init; }

    /// <summary>
    /// Gets a value indicating whether the compilation succeeded and carries a model.
    /// </summary>
    public bool IsSuccess => Model is not null && ModelSignature is not null;

    /// <summary>
    /// Gets the compiled P1 position count on success, or 0 when unavailable.
    /// </summary>
    public int PositionCount { get; init; }

    /// <summary>
    /// Creates a failed compilation with no model and no signature.
    /// </summary>
    /// <param name="diagnostics">The failure diagnostics.</param>
    /// <returns>The failed compilation.</returns>
    public static LatticePreviewCompilation Failed(ImmutableArray<Diagnostic> diagnostics) =>
        new(null, null, diagnostics.IsDefault ? ImmutableArray<Diagnostic>.Empty : diagnostics);
}

/// <summary>
/// The explicit compile + preview host used by the lattice doping editor.
/// </summary>
/// <remarks>
/// This is the only place that validates and compiles for a lattice preview. It composes the existing
/// <see cref="ProjectValidationService"/> and <see cref="ModelCompiler"/>; it adds no scientific logic and no second
/// compiler. <see cref="TryCreatePreview"/> and <see cref="TryCreateJobCountPreview"/> delegate exactly to
/// <see cref="ILatticePreviewService"/> and never compile. The service owns the preview LRU; this host is stateless.
/// </remarks>
public sealed class LatticePreviewHost
{
    private readonly ILatticePreviewService previewService;

    /// <summary>
    /// Initializes the host.
    /// </summary>
    /// <param name="previewService">The shared preview service that owns the generator path and cache.</param>
    public LatticePreviewHost(ILatticePreviewService previewService)
    {
        this.previewService = previewService ?? throw new ArgumentNullException(nameof(previewService));
    }

    /// <summary>
    /// Validates and compiles one project snapshot for a preview.
    /// </summary>
    /// <param name="project">The immutable project snapshot.</param>
    /// <param name="cancellationToken">The caller-owned cancellation token.</param>
    /// <returns>
    /// A successful compilation with an opaque model and the canonical model hash, or a failed compilation with
    /// validation/compiler diagnostics.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="project"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the request.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "The approved public seam is an injectable instance host.")]
    public LatticePreviewCompilation Compile(
        Project project,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();

        var validation = ProjectValidationService.Validate(project);
        if (validation.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
        {
            return LatticePreviewCompilation.Failed(validation);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = new ModelCompiler().Compile(project, cancellationToken: cancellationToken);
        if (!result.IsSuccess || result.Model is null)
        {
            return LatticePreviewCompilation.Failed(result.Diagnostics);
        }

        var diagnostics = new DiagnosticBag(result.Diagnostics);
        diagnostics.AddRange(validation.Where(static diagnostic =>
            diagnostic.Severity != DiagnosticSeverity.Error));
        return new LatticePreviewCompilation(
            result.Report.ModelSignature,
            ProjectHasher.Compute(project),
            diagnostics.Sorted)
        {
            Model = result.Model,
            PositionCount = result.Model.Structure.PositionCount,
        };
    }

    /// <summary>
    /// Creates a lattice preview from an already compiled handle through the shared preview service.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="compilation">The successful compilation handle.</param>
    /// <param name="request">The requested supercell.</param>
    /// <param name="dopings">The requested doping values.</param>
    /// <param name="diagnostics">The preview diagnostics.</param>
    /// <returns>The preview, or <see langword="null"/> on invalid user data or a failed compilation.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public LatticePreview? TryCreatePreview(
        Project project,
        LatticePreviewCompilation compilation,
        LatticeRequest request,
        ImmutableArray<DopingValue> dopings,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(request);

        if (compilation.Model is null)
        {
            diagnostics = compilation.Diagnostics;
            return null;
        }

        return previewService.TryCreatePreview(
            project,
            compilation.Model,
            request,
            dopings,
            out diagnostics);
    }

    /// <summary>
    /// Creates the simulation-scoped job-count preview through the shared preview service.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="jobTemplate">The template to inspect.</param>
    /// <param name="simulationId">The simulation that scopes the counts.</param>
    /// <param name="diagnostics">The job-count diagnostics.</param>
    /// <returns>The job-count preview, or <see langword="null"/> on invalid user data.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public JobCountPreview? TryCreateJobCountPreview(
        Project project,
        JobTemplate jobTemplate,
        SimulationId simulationId,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(jobTemplate);
        return previewService.TryCreateJobCountPreview(project, jobTemplate, simulationId, out diagnostics);
    }
}
