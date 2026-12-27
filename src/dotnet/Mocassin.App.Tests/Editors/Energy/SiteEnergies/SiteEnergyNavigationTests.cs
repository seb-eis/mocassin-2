// SPDX-License-Identifier: MIT

using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Matrix;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Model;
using Mocassin.Core.Units;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the parameterization site-energy descriptor/root discovery, the exact template-cell navigation, the
/// real Problems channel path, the read-only degradation, and the invalid-entry template-cell repair.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyNavigationTests
{
    [Fact]
    public Task ParameterizationRootAndCommandIncludeSiteEnergies() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);

                    Assert.NotNull(shell.Commands.Find("model.open.parameterization"));
                    var nodes = new ModelEditorExplorerNodeProvider(
                            ModelEditorDomains.AllParameterizations,
                            "parameterizations",
                            "Parameterizations",
                            "parameterizations",
                            "Edit parameterization templates and their template-owned site energies.")
                        .CreateNodes(entry)
                        .Single();
                    Assert.Contains(
                        nodes.ChildNodes,
                        node => node.Key == "model.parameterization"
                            && node.Path?.Domain == ModelEditorDomains.Parameterization);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Parameterization, Guid.Empty),
                        NavigationIntent.Activate));
                    var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.IsType<ParameterizationWorkspaceEditorViewModel>(document.Editor);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ParameterizationSiteEnergyPathOpensTemplateEditorAndFocusesCell() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
                    var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
                    var template = Assert.Single(entry.Project.Parameterizations);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(
                            ModelEditorDomains.Parameterization,
                            template.Id.Value,
                            $"siteEnergies/{oSite.Id.Value:D}/{oxygen.Value:D}/energyEv"),
                        NavigationIntent.FocusProperty));
                    var document = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    var workspaceEditor = Assert.IsType<ParameterizationWorkspaceEditorViewModel>(document.Editor);
                    HeadlessSession.Pump(window);
                    var detail = Assert.IsType<ParameterizationTemplateDetailViewModel>(workspaceEditor.Detail);

                    Assert.Equal(oSite.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
                    Assert.Equal(oxygen, detail.SiteEnergies.Matrix.ActiveParticleId);
                    var matrix = window.GetVisualDescendants().OfType<MatrixControl>().Single();
                    Assert.True(matrix.IsFocused);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ProblemsEditRejectedDiagnosticFocusesTheSiteEnergyCell() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
                    var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;

                    var template = Assert.Single(entry.Project.Parameterizations);
                    var rejected = entry.Session.EditCoordinator.Apply(
                        "Out of range",
                        (editor, project) => editor.UpdateParameterizationTemplate(
                            project,
                            template with
                            {
                                SiteEnergies = [new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(101))],
                            }));
                    Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Rejected, rejected.Outcome);

                    var problems = shell.Console.Channels.OfType<ProblemsChannelViewModel>().Single();
                    var item = Assert.Single(problems.Items, candidate =>
                        candidate.Code == ParameterizationDiagnosticCodes.InvalidEnergy
                        && candidate.Diagnostic.Path?.Domain == ModelEditorDomains.Parameterization);
                    await item.NavigateCommand.ExecuteAsync(null);
                    HeadlessSession.Pump(window);

                    var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    var workspaceEditor = Assert.IsType<ParameterizationWorkspaceEditorViewModel>(document.Editor);
                    var detail = Assert.IsType<ParameterizationTemplateDetailViewModel>(workspaceEditor.Detail);
                    Assert.Equal(oSite.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
                    Assert.Equal(oxygen, detail.SiteEnergies.Matrix.ActiveParticleId);
                    var matrix = window.GetVisualDescendants().OfType<MatrixControl>().Single();
                    Assert.True(matrix.IsFocused);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task ReadOnlyProblemsNavigationSelectsSiteAndReportsCellWithoutFocus()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var template = Assert.Single(entry.Project.Parameterizations);
        var invalid = entry.Project with
        {
            Parameterizations =
            [
                template with
                {
                    SiteEnergies = [new SiteEnergyValue(oSite.Id, oxygen, new EnergyEv(101))],
                },
            ],
        };
        var session = ProjectSession.CreateStandalone(invalid, entry.Path, isReadOnly: true);
        using var editor = SiteEnergyWorkspaceHost.Create(session, new RecordingClipboardService(), new FakeStorageService());

        Assert.True(editor.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                $"siteEnergies/{oSite.Id.Value:D}/{oxygen.Value:D}/energyEv"),
            NavigationIntent.FocusProperty));

        Assert.Equal(oSite.Id.Value, editor.Matrix.SelectedSiteId);
        Assert.True(editor.Matrix.Matrix.IsReadOnly);
        Assert.True(editor.Matrix.HasInvalidEntries);
        Assert.Contains("Read-only:", editor.Matrix.StatusMessage, StringComparison.Ordinal);
        Assert.NotNull(editor.Matrix.SelectedInvalidEntry);
        Assert.Equal(oSite.Id.Value, editor.Matrix.SelectedInvalidEntry!.Entry.SiteId!.Value.Value);
        Assert.Equal(oxygen, editor.Matrix.SelectedInvalidEntry.Entry.ParticleId);
    }

    [Fact]
    public async Task StaleAndMalformedPathsReturnPredictably()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = SiteEnergyWorkspaceHost.Create(entry.Session, new RecordingClipboardService(), new FakeStorageService());
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
        var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
        var template = Assert.Single(entry.Project.Parameterizations);
        var initialSite = editor.Matrix.SelectedSiteId;

        Assert.False(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.Parameterization, Guid.NewGuid()),
            NavigationIntent.SelectObject));
        Assert.Equal(template.Id, editor.SelectedTemplate!.Id);
        Assert.Equal(initialSite, editor.Matrix.SelectedSiteId);
        Assert.True(editor.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                template.Id.Value,
                "siteEnergies/not-a-guid"),
            NavigationIntent.FocusProperty));
        Assert.Equal(initialSite, editor.Matrix.SelectedSiteId);
        Assert.False(editor.TryNavigate(
            new ModelPath(
                ModelEditorDomains.Parameterization,
                Guid.NewGuid(),
                $"siteEnergies/{oSite.Id.Value:D}/{oxygen.Value:D}/energyEv"),
            NavigationIntent.FocusProperty));
        Assert.Equal(template.Id, editor.SelectedTemplate!.Id);
        Assert.Equal(initialSite, editor.Matrix.SelectedSiteId);
    }

    [Fact]
    public Task ForbiddenEntryRepairOpensParameterizationSiteEnergyEditor() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
                    var cerium = entry.Project.Particles.Single(particle => particle.Name == "Ce4+").Id;
                    var template = Assert.Single(entry.Project.Parameterizations);
                    var invalid = entry.Project with
                    {
                        Parameterizations =
                        [
                            template with
                            {
                                SiteEnergies =
                                [
                                    .. template.SiteEnergies,
                                    new SiteEnergyValue(oSite.Id, cerium, new EnergyEv(0.3)),
                                ],
                            },
                        ],
                    };
                    var session = ProjectSession.CreateStandalone(invalid, entry.Path);
                    var projectEntry = new ProjectWorkspaceEntry(session);
                    shell.Workspace.Add(projectEntry);
                    HeadlessSession.Pump(window);
                    using var editor = SiteEnergyWorkspaceHost.Create(session, new RecordingClipboardService(), new FakeStorageService());
                    editor.NavigationRequested += async (_, path) =>
                        await shell.Navigation.NavigateToAsync(path, NavigationIntent.SelectObject);

                    var forbidden = Assert.Single(
                        editor.Matrix.InvalidEntries,
                        item => item.Entry.Kind == SiteEnergyInvalidKind.Forbidden);
                    Assert.Equal("parameterization", forbidden.RepairPath!.Domain);
                    Assert.Equal(template.Id.Value, forbidden.RepairPath.ObjectId);
                    forbidden.OpenRepairCommand.Execute(null);
                    HeadlessSession.Pump(window);

                    var document = Assert.IsType<ModelEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    var workspaceEditor = Assert.IsType<ParameterizationWorkspaceEditorViewModel>(document.Editor);
                    var detail = Assert.IsType<ParameterizationTemplateDetailViewModel>(workspaceEditor.Detail);
                    Assert.Equal(template.Id, detail.SiteEnergies.SelectedTemplate!.Id);
                    Assert.Equal(oSite.Id.Value, detail.SiteEnergies.Matrix.SelectedSiteId);
                    Assert.Contains(
                        detail.SiteEnergies.Matrix.InvalidEntries,
                        item => item.Entry.Kind == SiteEnergyInvalidKind.Forbidden);
                }
                finally
                {
                    window.Close();
                }
            });
}
