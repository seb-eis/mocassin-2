// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Commands;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Viewer.Document;

/// <summary>
/// Registers the Model-menu Show: 3D Viewer command.
/// </summary>
internal sealed class ViewerCommandRegistrar
{
    private readonly ICommandCatalog catalog;
    private readonly INavigationService navigation;
    private readonly IProjectWorkspace workspace;
    private readonly AsyncRelayCommand command;
    private bool registered;

    /// <summary>
    /// Initializes the registrar.
    /// </summary>
    public ViewerCommandRegistrar(
        ICommandCatalog catalog,
        INavigationService navigation,
        IProjectWorkspace workspace)
    {
        this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        command = new AsyncRelayCommand(OpenAsync, () => workspace.ActiveProject is not null);
    }

    /// <summary>
    /// Registers the command once.
    /// </summary>
    public void Register()
    {
        if (registered)
        {
            return;
        }

        catalog.Add(
            "model.open.viewer",
            "3D Viewer",
            "Model",
            MenuKind.Model,
            gesture: null,
            command,
            "Show: 3D Viewer",
            "Open the 3D crystal and parameterization viewer for the active project.");
        workspace.ActiveProjectChanged += (_, _) => command.NotifyCanExecuteChanged();
        registered = true;
    }

    private async Task OpenAsync()
    {
        if (workspace.ActiveProject is not { } project)
        {
            return;
        }

        await navigation.NavigateToAsync(
            new ModelPath("viewer", project.Id),
            NavigationIntent.Activate).ConfigureAwait(true);
    }
}
