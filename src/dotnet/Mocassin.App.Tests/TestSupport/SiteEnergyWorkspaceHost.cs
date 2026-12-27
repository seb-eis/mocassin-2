// SPDX-License-Identifier: MIT

using CommunityToolkit.Mvvm.Input;
using Mocassin.App.Composition;
using Mocassin.App.ViewModels.Dialogs;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Packages.Parameterization;
using Mocassin.Packages.Projects;

namespace Mocassin.App.Tests.TestSupport;

/// <summary>
/// Builds the real parameterization workspace for the hosted site-energy section and forwards the compact
/// section/workspace properties the site-energy tests exercise.
/// </summary>
internal sealed class SiteEnergyWorkspaceHost : IDisposable
{
    private SiteEnergyWorkspaceHost(ProjectSession session, IClipboardService? clipboard, IStorageService? storage)
    {
        var options = new ProjectStoreOptions();
        var service = new ParameterizationWorkspaceService(options);
        var exchange = new ParameterizationTemplateExchange(options);
        Workspace = new ParameterizationWorkspaceEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new ParameterizationWorkspaceSource(service, exchange),
            clipboard ?? new RecordingClipboardService(),
            storage ?? new FakeStorageService(),
            new RecordingDialogService(),
            new InlineUiDispatcher(),
            new ProjectModelHasher());
        var first = (session.Project.Parameterizations.IsDefault
                ? []
                : session.Project.Parameterizations)
            .FirstOrDefault(static template => template is not null);
        if (first is not null)
        {
            Workspace.RequestSelection(first.Id.Value);
        }
    }

    /// <summary>Gets the workspace editor.</summary>
    public ParameterizationWorkspaceEditorViewModel Workspace { get; }

    /// <summary>Gets the project session.</summary>
    public ProjectSession Session => Workspace.Session;

    /// <summary>Gets the detail (when a template is selected).</summary>
    public ParameterizationTemplateDetailViewModel Detail =>
        (ParameterizationTemplateDetailViewModel)Workspace.Detail!;

    /// <summary>Gets the hosted site-energy section.</summary>
    public SiteEnergiesSectionViewModel SiteEnergies => Detail.SiteEnergies;

    /// <summary>Gets the site-energy matrix state.</summary>
    public SiteEnergyMatrixViewModel Matrix => SiteEnergies.Matrix;

    /// <summary>Gets the site table state.</summary>
    public ModelTableViewModel Table => SiteEnergies.Table;

    /// <summary>Gets the non-null project templates.</summary>
    public IReadOnlyList<ParameterizationTemplate> Templates =>
        Workspace.Session.Project.Parameterizations.IsDefault
            ? []
            : Workspace.Session.Project.Parameterizations.Where(static template => template is not null).ToArray();

    /// <summary>Gets or sets the selected parameterization template by selecting its workspace row.</summary>
    public ParameterizationTemplate? SelectedTemplate
    {
        get => Detail.SiteEnergies.SelectedTemplate;
        set
        {
            if (value is not null)
            {
                _ = Workspace.RequestSelection(value.Id.Value);
            }
        }
    }

    /// <summary>Gets the workspace diagnostic summary.</summary>
    public Mocassin.App.ViewModels.Editors.Diagnostics.ModelDiagnosticSummaryViewModel DiagnosticSummary =>
        Workspace.DiagnosticSummary;

    /// <summary>Gets the workspace read-only state.</summary>
    public bool IsReadOnly => Workspace.IsReadOnly;

    /// <summary>Gets a value indicating whether a template is selected.</summary>
    public bool HasTemplate => Workspace.Detail is ParameterizationTemplateDetailViewModel detail &&
        detail.SiteEnergies.HasTemplate;

    /// <summary>Gets a value indicating whether reference sites exist.</summary>
    public bool HasSites => Workspace.Detail is ParameterizationTemplateDetailViewModel detail &&
        detail.SiteEnergies.HasSites;

    /// <summary>Gets a value indicating whether used particles exist.</summary>
    public bool HasUsedParticles => Workspace.Detail is ParameterizationTemplateDetailViewModel detail &&
        detail.SiteEnergies.HasUsedParticles;

    /// <summary>Gets a value indicating whether the particle-sets hint is needed.</summary>
    public bool NeedsParticleSetsHint => Workspace.Detail is ParameterizationTemplateDetailViewModel detail &&
        detail.SiteEnergies.NeedsParticleSetsHint;

    /// <summary>Gets the open-sites command.</summary>
    public IRelayCommand OpenSitesCommand => SiteEnergies.OpenSitesCommand;

    /// <summary>Gets the open-particle-sets command.</summary>
    public IRelayCommand OpenParticleSetsCommand => SiteEnergies.OpenParticleSetsCommand;

    /// <summary>Gets the workspace show-usages command.</summary>
    public System.Windows.Input.ICommand ShowUsagesCommand => Workspace.ShowUsagesCommand;

    /// <summary>Occurs when a navigation path is requested.</summary>
    public event EventHandler<ModelPath>? NavigationRequested
    {
        add => Workspace.NavigationRequested += value;
        remove => Workspace.NavigationRequested -= value;
    }

    /// <summary>Creates the host with the default test boundaries.</summary>
    public static SiteEnergyWorkspaceHost Create(
        ProjectSession session,
        IClipboardService? clipboard = null,
        IStorageService? storage = null) =>
        new(session, clipboard, storage);

    /// <summary>Navigates through the workspace.</summary>
    public bool TryNavigate(ModelPath path, Mocassin.App.ViewModels.Navigation.NavigationIntent intent) =>
        Workspace.TryNavigate(path, intent);

    /// <summary>Selects a template row or a site row depending on the identifier.</summary>
    public bool RequestSelection(Guid objectId)
    {
        if (Workspace.FindTemplate(objectId) is not null)
        {
            return Workspace.RequestSelection(objectId);
        }

        if (Workspace.Detail is ParameterizationTemplateDetailViewModel detail &&
            Session.Project.Structure.Sites.Any(site => site.Id.Value == objectId))
        {
            return detail.SiteEnergies.SelectSite(objectId, null, focus: false);
        }

        return false;
    }

    /// <summary>Creates the workspace inspector summary.</summary>
    public object CreateInspector() => Workspace.CreateInspector();

    /// <inheritdoc />
    public void Dispose() => Workspace.Dispose();
}
