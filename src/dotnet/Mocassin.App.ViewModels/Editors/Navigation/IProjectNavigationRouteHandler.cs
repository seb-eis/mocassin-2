// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Editors.Navigation;

/// <summary>
/// Handles a project-domain property before the fallback Project Overview routing.
/// </summary>
internal interface IProjectNavigationRouteHandler
{
    public bool CanHandle(ModelPath path);

    public Task<DocumentViewModel?> CreateAsync(
        ModelPath path,
        NavigationIntent intent,
        CancellationToken cancellationToken);
}
