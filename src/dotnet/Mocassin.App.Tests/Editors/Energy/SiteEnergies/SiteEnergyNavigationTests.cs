// SPDX-License-Identifier: MIT

using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Sets;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Matrix;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Energy;
using Mocassin.Core.Units;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the site-energy descriptor/root discovery, the exact `entry:` cell navigation, the real Problems
/// channel path, the read-only degradation, and the void-set Particle-sets repair.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyNavigationTests
{
    [Fact]
    public Task EnergyRootAndCommandIncludeSiteEnergies() =>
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

                    Assert.NotNull(shell.Commands.Find("model.open.siteEnergySet"));
                    var nodes = new ModelEditorExplorerNodeProvider(ModelEditorDomains.AllEnergy, "energy", "Energy", "energy", "Energy help")
                        .CreateNodes(entry)
                        .Single();
                    Assert.Contains(
                        nodes.ChildNodes,
                        node => node.Key == "model.siteEnergySet"
                            && node.Path?.Domain == ModelEditorDomains.SiteEnergySet);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.SiteEnergySet, Guid.Empty),
                        NavigationIntent.Activate));
                    Assert.IsType<EnergySiteEnergiesEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ExactEntryPathSelectsAndFocusesTheCell() =>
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

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(
                            ModelEditorDomains.SiteEnergyEntry,
                            oSite.Id.Value,
                            $"entry:{oxygen.Value:D}"),
                        NavigationIntent.FocusProperty));
                    var document = Assert.IsType<EnergySiteEnergiesEditorDocumentViewModel>(
                        shell.Documents.ActiveDocument);
                    HeadlessSession.Pump(window);

                    Assert.Equal(oSite.Id.Value, document.SiteEnergies.Matrix.SelectedSiteId);
                    Assert.Equal(oxygen, document.SiteEnergies.Matrix.ActiveParticleId);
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

                    var rejected = entry.Session.EditCoordinator.Apply(
                        "Out of range",
                        (editor, project) => editor.SetSiteEnergies(
                            project,
                            new SiteEnergySet(oSite.Id, [new SiteEnergyEntry(oxygen, new EnergyEv(101))])));
                    Assert.Equal(Mocassin.App.ViewModels.Editing.EditApplyOutcome.Rejected, rejected.Outcome);

                    var problems = shell.Console.Channels.OfType<ProblemsChannelViewModel>().Single();
                    var item = Assert.Single(problems.Items, candidate =>
                        candidate.Code == EnergyDiagnosticCodes.SiteEnergyOutOfRange
                        && candidate.Diagnostic.Path?.Domain == ModelEditorDomains.SiteEnergyEntry);
                    await item.NavigateCommand.ExecuteAsync(null);
                    HeadlessSession.Pump(window);

                    var document = Assert.IsType<EnergySiteEnergiesEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal(oSite.Id.Value, document.SiteEnergies.Matrix.SelectedSiteId);
                    Assert.Equal(oxygen, document.SiteEnergies.Matrix.ActiveParticleId);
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
        var invalid = entry.Project with
        {
            Model = entry.Project.Model with
            {
                SiteEnergies =
                [
                    new SiteEnergySet(oSite.Id, [new SiteEnergyEntry(oxygen, new EnergyEv(101))]),
                ],
            },
        };
        var session = ProjectSession.CreateStandalone(invalid, entry.Path, isReadOnly: true);
        using var editor = new EnergySiteEnergiesEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            new FakeStorageService());

        Assert.True(editor.TryNavigate(
            new ModelPath(
                ModelEditorDomains.SiteEnergyEntry,
                oSite.Id.Value,
                $"entry:{oxygen.Value:D}"),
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
        using var editor = new EnergySiteEnergiesEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new RecordingClipboardService(),
            new FakeStorageService());
        var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");

        Assert.False(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.SiteEnergySet, Guid.NewGuid()),
            NavigationIntent.SelectObject));
        Assert.True(editor.TryNavigate(
            new ModelPath(ModelEditorDomains.SiteEnergyEntry, oSite.Id.Value, "entry:not-a-guid"),
            NavigationIntent.FocusProperty));
        Assert.Equal(oSite.Id.Value, editor.Matrix.SelectedSiteId);
    }

    [Fact]
    public Task VoidSetCardLinksToParticleSets() =>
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
                    var set = entry.Project.Model.ParticleSets.First(candidate => candidate.Id == oSite.ParticleSetId);
                    var invalid = entry.Project with
                    {
                        Model = entry.Project.Model with
                        {
                            ParticleSets =
                            [
                                .. entry.Project.Model.ParticleSets.Where(candidate => candidate.Id != set.Id),
                                set with { ParticleIds = [.. set.ParticleIds, ParticleId.Void] },
                            ],
                        },
                    };
                    var session = ProjectSession.CreateStandalone(invalid, entry.Path);
                    var projectEntry = new ProjectWorkspaceEntry(session);
                    shell.Workspace.Add(projectEntry);
                    HeadlessSession.Pump(window);
                    using var editor = new EnergySiteEnergiesEditorViewModel(
                        session,
                        new ShellRegionsViewModel(),
                        new RecordingClipboardService(),
                        new FakeStorageService());
                    editor.NavigationRequested += async (_, path) =>
                        await shell.Navigation.NavigateToAsync(path, NavigationIntent.SelectObject);

                    var voidEntry = Assert.Single(
                        editor.Matrix.InvalidEntries,
                        item => item.Entry.Kind == SiteEnergyInvalidKind.VoidSet);
                    Assert.Equal("particleSet", voidEntry.RepairPath!.Domain);
                    Assert.Equal(set.Id.Value, voidEntry.RepairPath.ObjectId);
                    voidEntry.OpenRepairCommand.Execute(null);
                    HeadlessSession.Pump(window);

                    var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.IsType<ParticleSetsEditorViewModel>(document.Editor);
                }
                finally
                {
                    window.Close();
                }
            });
}
