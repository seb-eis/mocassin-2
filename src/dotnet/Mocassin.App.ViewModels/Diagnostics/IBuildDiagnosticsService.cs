// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Diagnostics;

/// <summary>
/// Stores the latest completed preflight/build diagnostic set per open project for the Problems <c>build</c>
/// source.
/// </summary>
internal interface IBuildDiagnosticsService
{
    /// <summary>
    /// Gets the stored diagnostics for one project.
    /// </summary>
    /// <param name="projectId">The project identity.</param>
    /// <returns>The stored diagnostics, or an empty array.</returns>
    public ImmutableArray<Diagnostic> GetDiagnostics(Guid projectId);

    /// <summary>
    /// Replaces one project's stored build-source diagnostics.
    /// </summary>
    /// <param name="projectId">The project identity.</param>
    /// <param name="diagnostics">The latest completed preflight or build+verification diagnostics.</param>
    public void SetDiagnostics(Guid projectId, ImmutableArray<Diagnostic> diagnostics);

    /// <summary>
    /// Clears only one project's stored build-source diagnostics.
    /// </summary>
    /// <param name="projectId">The project identity.</param>
    public void Clear(Guid projectId);

    /// <summary>
    /// Occurs after one project's stored set changes.
    /// </summary>
    public event EventHandler<Guid>? Changed;
}
