// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Diagnostics;

/// <summary>
/// Per-project latest build-source diagnostics; switching projects changes displayed rows only.
/// </summary>
internal sealed class BuildDiagnosticsService : IBuildDiagnosticsService
{
    private readonly Dictionary<Guid, ImmutableArray<Diagnostic>> diagnosticsByProject = [];

    /// <inheritdoc />
    public event EventHandler<Guid>? Changed;

    /// <inheritdoc />
    public ImmutableArray<Diagnostic> GetDiagnostics(Guid projectId) =>
        diagnosticsByProject.TryGetValue(projectId, out var diagnostics)
            ? diagnostics
            : ImmutableArray<Diagnostic>.Empty;

    /// <inheritdoc />
    public void SetDiagnostics(Guid projectId, ImmutableArray<Diagnostic> diagnostics)
    {
        if (projectId == Guid.Empty)
        {
            return;
        }

        diagnosticsByProject[projectId] = diagnostics.IsDefault ? [] : diagnostics;
        Changed?.Invoke(this, projectId);
    }

    /// <inheritdoc />
    public void Clear(Guid projectId)
    {
        if (diagnosticsByProject.Remove(projectId))
        {
            Changed?.Invoke(this, projectId);
        }
    }
}
