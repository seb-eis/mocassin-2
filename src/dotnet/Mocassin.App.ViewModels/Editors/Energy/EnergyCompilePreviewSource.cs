// SPDX-License-Identifier: MIT

using Mocassin.Core.Project;
using Mocassin.Packages.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The production adapter over <see cref="EnergyCompilePreviewService"/>.
/// </summary>
internal sealed class EnergyCompilePreviewSource : IEnergyCompilePreviewSource
{
    private readonly EnergyCompilePreviewService service;

    /// <summary>
    /// Initializes the adapter.
    /// </summary>
    public EnergyCompilePreviewSource(EnergyCompilePreviewService service)
    {
        this.service = service ?? throw new ArgumentNullException(nameof(service));
    }

    /// <inheritdoc />
    public EnergyCompilePreview Create(Project project, CancellationToken cancellationToken = default) =>
        service.Create(project, cancellationToken);
}
