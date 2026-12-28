// SPDX-License-Identifier: MIT

using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Commands;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.Packages.Build;
using Mocassin.App.ViewModels.Projects;

namespace Mocassin.App.ViewModels.Editors.Navigation;

/// <summary>
/// Registers the Build menu/palette commands and their F5, Shift+F5, and Ctrl+Shift+B gestures.
/// </summary>
internal sealed class BuildCommandRegistrar
{
    private readonly ICommandCatalog catalog;
    private readonly IProjectWorkspace workspace;
    private readonly IBuildWorkspaceOpener opener;
    private readonly IDialogService dialogs;
    private readonly DocumentCollectionViewModel documents;
    private readonly AsyncRelayCommand runCommand;
    private readonly RelayCommand cancelCommand;
    private readonly AsyncRelayCommand pickCommand;
    private bool registered;

    /// <summary>
    /// Initializes the registrar.
    /// </summary>
    public BuildCommandRegistrar(
        ICommandCatalog catalog,
        IProjectWorkspace workspace,
        IBuildWorkspaceOpener opener,
        IDialogService dialogs,
        DocumentCollectionViewModel documents)
    {
        this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        this.opener = opener ?? throw new ArgumentNullException(nameof(opener));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.documents = documents ?? throw new ArgumentNullException(nameof(documents));
        runCommand = new AsyncRelayCommand(RunAsync, () => workspace.ActiveProject is not null && !IsActiveBuildRunning());
        cancelCommand = new RelayCommand(Cancel, () => IsActiveBuildRunning());
        pickCommand = new AsyncRelayCommand(PickTemplateAsync, () => workspace.ActiveProject is not null);
        workspace.ActiveProjectChanged += (_, _) => NotifyCommands();
    }

    /// <summary>
    /// Registers the three build commands once.
    /// </summary>
    public void Register()
    {
        if (registered)
        {
            return;
        }

        catalog.Add(
            "build.run",
            "Build Package",
            "Build",
            MenuKind.Build,
            new KeyGestureDescriptor("F5"),
            runCommand,
            "Build: Build Package",
            "Build the active project's effective build recipe into an immutable .msl package.");
        catalog.Add(
            "build.cancel",
            "Cancel Build",
            "Build",
            MenuKind.Build,
            new KeyGestureDescriptor("F5", GestureModifier.Shift),
            cancelCommand,
            "Build: Cancel Build",
            "Cancel the active project's running build.");
        catalog.Add(
            "build.pickTemplate",
            "Pick Build Template…",
            "Build",
            MenuKind.Build,
            new KeyGestureDescriptor("B", GestureModifier.Primary | GestureModifier.Shift),
            pickCommand,
            "Build: Pick Build Template",
            "Choose a build template or project defaults for the active project.");
        registered = true;
    }

    private async Task RunAsync()
    {
        if (workspace.ActiveProject is null || IsActiveBuildRunning())
        {
            return;
        }

        var editor = await opener.OpenAsync(new BuildWorkspaceOpenRequest
        {
            Section = BuildWorkspaceSection.Build,
        }).ConfigureAwait(true);
        if (editor is null)
        {
            return;
        }

        editor.SelectSection(BuildWorkspaceSection.Build);
        await editor.BuildAsync().ConfigureAwait(true);
        NotifyCommands();
    }

    private void Cancel()
    {
        var editor = FindActiveBuildDocument();
        editor?.CancelBuild();
        NotifyCommands();
    }

    private async Task PickTemplateAsync()
    {
        var entry = workspace.ActiveProject;
        if (entry is null)
        {
            return;
        }

        var project = entry.Project;
        var templates = BuildEditBuilder.Templates(project);
        if (templates.Length == 0)
        {
            var editor = await opener.OpenAsync(new BuildWorkspaceOpenRequest
            {
                Section = BuildWorkspaceSection.BuildTemplate,
                FocusProperty = "templateList",
            }).ConfigureAwait(true);
            editor?.ShowTemplateListMessage(
                "No build templates yet — add a recipe selecting a job template and parameterization, or build with project defaults.");
            return;
        }

        var choices = new List<DialogChoice>();
        var jobTemplates = BuildEditBuilder.JobTemplates(project);
        var parameterizations = BuildEditBuilder.Parameterizations(project);
        foreach (var template in BuildEditBuilder.CanonicalTemplates(project))
        {
            var jobName = jobTemplates.FirstOrDefault(candidate => candidate.Id == template.JobTemplateId)?.Name
                ?? "(missing job template)";
            var parameterizationName = parameterizations.FirstOrDefault(candidate => candidate.Id == template.ParameterizationId)?.Name
                ?? "(missing parameterization)";
            choices.Add(new DialogChoice(
                template.Id.Value.ToString("D", CultureInfo.InvariantCulture),
                $"{template.Name} — {jobName} / {parameterizationName}"));
        }

        var projectDefaults = project with { BuildTemplates = [] };
        var defaultsResolution = BuildSelectionResolver.Resolve(projectDefaults, new BuildRequest
        {
            ProjectPath = entry.Path,
            Preview = true,
        });
        if (defaultsResolution.Selection is not null)
        {
            choices.Add(new DialogChoice("project-defaults", "Project defaults (no build template)"));
        }

        if (choices.Count == 0)
        {
            var editor = await opener.OpenAsync(new BuildWorkspaceOpenRequest
            {
                Section = BuildWorkspaceSection.Build,
            }).ConfigureAwait(true);
            editor?.SelectSection(BuildWorkspaceSection.Build);
            return;
        }

        var result = await dialogs.ChooseAsync(new ChoiceDialogRequest(
            "Pick Build Template",
            "Select a build template or project defaults for the active project.",
            choices)).ConfigureAwait(true);
        if (result.Kind != DialogResultKind.ChoiceSelected || string.IsNullOrWhiteSpace(result.ChoiceId))
        {
            return;
        }

        if (string.Equals(result.ChoiceId, "project-defaults", StringComparison.Ordinal))
        {
            await opener.OpenAsync(new BuildWorkspaceOpenRequest
            {
                SelectProjectDefaults = true,
                Section = BuildWorkspaceSection.Build,
            }).ConfigureAwait(true);
            return;
        }

        if (Guid.TryParse(result.ChoiceId, out var templateId))
        {
            await opener.OpenAsync(new BuildWorkspaceOpenRequest
            {
                TemplateId = templateId,
                Section = BuildWorkspaceSection.Build,
            }).ConfigureAwait(true);
        }
    }

    private BuildWorkspaceEditorViewModel? FindActiveBuildDocument()
    {
        var projectId = workspace.ActiveProject?.Id;
        if (projectId is null)
        {
            return null;
        }

        return documents.Documents
            .OfType<BuildWorkspaceDocumentViewModel>()
            .FirstOrDefault(document => document.Key.ScopeId == projectId)
            ?.Build;
    }

    private bool IsActiveBuildRunning() => FindActiveBuildDocument()?.IsBuilding == true;

    private void NotifyCommands()
    {
        runCommand.NotifyCanExecuteChanged();
        cancelCommand.NotifyCanExecuteChanged();
        pickCommand.NotifyCanExecuteChanged();
    }
}
