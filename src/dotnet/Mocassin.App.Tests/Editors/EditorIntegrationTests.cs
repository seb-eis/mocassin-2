// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Dummies;
using Mocassin.App.ViewModels.Editors.Particles;
using Mocassin.App.ViewModels.Editors.Sets;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Structure;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Particles;
using Mocassin.App.Views.Editors.Sets;
using Mocassin.App.Views.Editors.Sites;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Editors.Dummies;
using Mocassin.App.Views.Editors.Structure;
using Mocassin.Core.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors;

/// <summary>
/// Registers and renders the particle/set editors: the Model menu and navigation open real documents, and the two
/// detail views realize their fields/lists.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EditorIntegrationTests
{
    [Fact]
    public Task TheModelMenuAndNavigationOpenTheParticleAndSetDocuments() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<Mocassin.App.Views.Shell.ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);

                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = await ProjectFixtures.LoadCeriaAsync();
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);

                    var particleCommand = shell.Commands.Find("model.open.particle");
                    var setCommand = shell.Commands.Find("model.open.particleSet");
                    var structureCommand = shell.Commands.Find("model.open.structure");
                    var siteCommand = shell.Commands.Find("model.open.cellSite");
                    var dummyCommand = shell.Commands.Find("model.open.cellDummyPosition");
                    Assert.NotNull(particleCommand);
                    Assert.NotNull(setCommand);
                    Assert.NotNull(structureCommand);
                    Assert.NotNull(siteCommand);
                    Assert.NotNull(dummyCommand);
                    Assert.True(particleCommand!.Command.CanExecute(null));
                    Assert.True(setCommand!.Command.CanExecute(null));
                    Assert.True(structureCommand!.Command.CanExecute(null));
                    Assert.True(siteCommand!.Command.CanExecute(null));
                    Assert.True(dummyCommand!.Command.CanExecute(null));

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Particle, Guid.Empty),
                        NavigationIntent.Activate));
                    var particleDocument = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.IsType<ParticlesEditorViewModel>(particleDocument.Editor);
                    HeadlessSession.Pump(window);
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<ListBox>(),
                        list => AutomationProperties.GetName(list) == "Model table rows");
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<GridSplitter>(),
                        splitter => AutomationProperties.GetName(splitter) == "Resize editor panes");
                    Assert.Null(window.GetVisualDescendants().OfType<TextBox>()
                        .FirstOrDefault(box => Avalonia.Automation.AutomationProperties.GetName(box) == "Bulk action value"));
                    Assert.DoesNotContain(
                        window.GetVisualDescendants().OfType<TextBlock>(),
                        block => block.Text?.Contains("Bulk set charge", StringComparison.Ordinal) == true);
                    Assert.Equal(
                        ["Add", "Remove", "Duplicate"],
                        window.GetVisualDescendants().OfType<Button>()
                            .Where(button => AutomationProperties.GetName(button) is
                                "Add model object" or "Remove selected model object" or "Duplicate selected model object")
                            .Select(static button => button.Content?.ToString()));

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.ParticleSet, Guid.Empty),
                        NavigationIntent.Activate));
                    var setDocument = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.IsType<ParticleSetsEditorViewModel>(setDocument.Editor);
                    HeadlessSession.Pump(window);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Structure, Guid.Empty),
                        NavigationIntent.Activate));
                    var structureDocument = Assert.IsType<StructureEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.IsType<StructureEditorViewModel>(structureDocument.Editor);
                    HeadlessSession.Pump(window);
                    Assert.NotNull(window.GetVisualDescendants().OfType<SpaceGroupEditorView>().FirstOrDefault());
                    Assert.NotNull(window.GetVisualDescendants().OfType<CellParametersView>().FirstOrDefault());
                    Assert.NotNull(window.GetVisualDescendants().OfType<StructureSummaryView>().FirstOrDefault());

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.CellSite, Guid.Empty),
                        NavigationIntent.Activate));
                    var siteDocument = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    var sitesEditor = Assert.IsType<SitesEditorViewModel>(siteDocument.Editor);
                    HeadlessSession.Pump(window);
                    Assert.True(sitesEditor.RequestSelection(entry.Project.Structure.Sites[0].Id.Value));
                    HeadlessSession.Pump(window);
                    Assert.NotNull(window.GetVisualDescendants().OfType<CellSiteDetailView>().FirstOrDefault());
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<TextBox>(),
                        box => AutomationProperties.GetName(box) == "Site name");
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<CheckBox>(),
                        box => AutomationProperties.GetName(box) == "Toggle P1 preview");
                    Assert.Contains(
                        window.GetVisualDescendants().OfType<ListBox>(),
                        list => AutomationProperties.GetName(list) == "P1 orbit rows");
                    Assert.False(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.CellSite, Guid.NewGuid()),
                        NavigationIntent.SelectObject));

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.CellDummyPosition, Guid.Empty),
                        NavigationIntent.Activate));
                    var dummyDocument = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    var dummiesEditor = Assert.IsType<DummiesEditorViewModel>(dummyDocument.Editor);
                    HeadlessSession.Pump(window);
                    Assert.True(dummiesEditor.RequestSelection(
                        entry.Project.Structure.DummyPositions[0].Id.Value));
                    HeadlessSession.Pump(window);
                    Assert.NotNull(window.GetVisualDescendants().OfType<DummyPositionDetailView>().FirstOrDefault());
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task TheBlockedDeleteDependentsAndShowUsagesAreBoundInTheDocumentView()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                var layout = new ShellRegionsViewModel();
                using var editor = new ParticlesEditorViewModel(entry.Session, layout);
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.Particles, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1000, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var set = entry.Project.Model.ParticleSets.First(candidate => candidate.ParticleIds.Length > 0);
                    Assert.True(editor.RequestSelection(set.ParticleIds[0].Value));
                    editor.RemoveCommand.Execute(null);
                    HeadlessSession.Pump(window);

                    Assert.True(editor.HasBlockedDelete);
                    Assert.NotEmpty(editor.SelectedUsages);
                    Assert.NotNull(view.GetVisualDescendants().OfType<Button>()
                        .SingleOrDefault(button => AutomationProperties.GetName(button)
                            == "Show the selected object's usages"));
                    var dependents = view.GetVisualDescendants().OfType<ItemsControl>()
                        .SingleOrDefault(control => AutomationProperties.GetName(control)
                            == "Blocked-delete dependents");
                    Assert.NotNull(dependents);
                    var go = dependents!.GetVisualDescendants().OfType<Button>()
                        .FirstOrDefault(button => AutomationProperties.GetName(button) == "Navigate to dependent");
                    Assert.NotNull(go);

                    ModelPath? requested = null;
                    document.NavigationRequested += (_, path) => requested = path;
                    go!.Command?.Execute(go.CommandParameter);
                    Assert.NotNull(requested);
                    Assert.Equal(editor.SelectedUsages[0].Reference.ObjectId, requested!.ObjectId);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task TheParticleAndSetDetailViewsRealizeTheirControls()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        await HeadlessSession.DispatchAsync(
            () =>
            {
                var layout = new ShellRegionsViewModel();
                using var particles = new ParticlesEditorViewModel(entry.Session, layout);
                Assert.True(particles.RequestSelection(entry.Project.Particles[0].Id.Value));
                var particleDetail = Assert.IsType<ParticleDetailViewModel>(particles.Detail);
                var particleView = new ParticleDetailView { DataContext = particleDetail };
                var particleWindow = new Window { Width = 800, Height = 600, Content = particleView };
                particleWindow.Show();
                HeadlessSession.Pump(particleWindow);
                try
                {
                    Assert.NotNull(particleView.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => box.Name == "name"));
                    Assert.NotNull(particleView.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => box.Name == "symbol"));
                    Assert.NotNull(particleView.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => box.Name == "charge"));
                    Assert.NotNull(particleView.GetVisualDescendants().OfType<CheckBox>()
                        .Single(box => box.Name == "isVacancy"));
                }
                finally
                {
                    particleWindow.Close();
                }

                using var sets = new ParticleSetsEditorViewModel(entry.Session, layout);
                var set = entry.Project.Model.ParticleSets[0];
                Assert.True(sets.RequestSelection(set.Id.Value));
                var setDetail = Assert.IsType<ParticleSetDetailViewModel>(sets.Detail);
                var setView = new ParticleSetDetailView { DataContext = setDetail };
                var setWindow = new Window { Width = 1100, Height = 760, Content = setView };
                setWindow.Show();
                HeadlessSession.Pump(setWindow);
                try
                {
                    var source = setView.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => list.Name == "ProjectParticles");
                    var target = setView.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => list.Name == "Members");
                    Assert.Equal(setDetail.ProjectParticles.Count, source.ItemCount);
                    Assert.Equal(setDetail.Members.Count, target.ItemCount);
                    Assert.True(DragDrop.GetAllowDrop(target));
                    Assert.Equal(setDetail.OccupationChips.Count, setDetail.Members.Count);
                }
                finally
                {
                    setWindow.Close();
                }
            });
    }
}
