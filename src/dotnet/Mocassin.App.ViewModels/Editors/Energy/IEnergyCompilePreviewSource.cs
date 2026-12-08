// SPDX-License-Identifier: MIT

using Mocassin.Core.Project;
using Mocassin.Packages.Energy;

namespace Mocassin.App.ViewModels.Editors.Energy;

/// <summary>
/// The app-local seam over the Packages compile preview.
/// </summary>
internal interface IEnergyCompilePreviewSource
{
    /// <summary>
    /// Creates the compiled summary for one project snapshot.
    /// </summary>
    public EnergyCompilePreview Create(Project project, CancellationToken cancellationToken = default);
}
