// SPDX-License-Identifier: MIT

using Mocassin.Core.Project;
using Mocassin.Packages.Energy.Internal;

namespace Mocassin.Packages.Energy;

/// <summary>
/// The explicit compiled-model preview used by the energy cost panel.
/// </summary>
public sealed class EnergyCompilePreviewService
{
    /// <summary>
    /// Validates and compiles one project snapshot.
    /// </summary>
    /// <param name="project">The immutable project snapshot.</param>
    /// <param name="cancellationToken">The caller-owned cancellation token.</param>
    /// <returns>The compiled summary; a validation/compiler failure carries a null signature and diagnostics.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled the request.</exception>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "The approved public seam is an injectable instance service.")]
    public EnergyCompilePreview Create(
        Project project,
        CancellationToken cancellationToken = default) =>
        CompilePreviewRunner.Create(project, cancellationToken);
}
