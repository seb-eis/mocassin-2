// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Mocassin.App.Tests.Editors.JobTemplates;
using Mocassin.App.Tests.Editors.Lattice;
using Mocassin.App.Tests.Editors.Parameterization;
using Mocassin.App.Tests.Editors.Lattice.Dopings;
using Mocassin.App.Tests.Editors.Simulations;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Dummies;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Editors.Particles;
using Mocassin.App.ViewModels.Editors.Sets;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Editors.Transitions.Chains;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Editors.Transitions.Mmc;
using Mocassin.App.ViewModels.Editors.Transitions.StateChangeGroups;
using Mocassin.App.ViewModels.Editors.Transitions.StateChanges;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Composition;
using Mocassin.App.Views.Editors;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;
using Mocassin.Symmetry.Structure;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors.ListActions;

/// <summary>
/// Pins the frozen Package B list-action contract: every list owner exposes the same ordered action set the visible
/// row renders, Show usages stays toolbar-only, and the domain surfaces keep their documented order.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EditorListActionContractTests
{
    private static readonly string[] mainLabels = ["Add", "Remove", "Duplicate"];

    [Fact]
    public async Task EveryListOwnerMatchesTheFrozenOrderAndSet()
    {
        var ceria = await ProjectFixtures.LoadCeriaAsync();
        var layout = new ShellRegionsViewModel();
        using (var particles = new ParticlesEditorViewModel(ceria.Session, layout))
        {
            AssertActions(particles.ListActions, mainLabels);
        }

        using (var sets = new ParticleSetsEditorViewModel(ceria.Session, layout))
        {
            AssertActions(sets.ListActions, mainLabels);
        }

        using (var sites = new SitesEditorViewModel(
                   ceria.Session,
                   layout,
                   new StructurePreviewService(),
                   new StructureValidator()))
        {
            AssertActions(sites.ListActions, mainLabels);
        }

        using (var dummies = new DummiesEditorViewModel(ceria.Session, layout))
        {
            AssertActions(dummies.ListActions, mainLabels);
        }

        using (var states = new StateChangeEditorViewModel(ceria.Session, layout))
        {
            AssertActions(states.ListActions, mainLabels);
        }

        using (var groups = new StateChangeGroupEditorViewModel(ceria.Session, layout))
        {
            AssertActions(groups.ListActions, mainLabels);
        }

        using (var chains = new TransitionChainEditorViewModel(
                   ceria.Session,
                   layout,
                   new TransitionPreviewService()))
        {
            AssertActions(chains.ListActions, mainLabels);
        }

        using (var kinetic = new KineticTransitionEditorViewModel(
                   ceria.Session,
                   layout,
                   new TransitionPreviewService(),
                   new TransitionPathValidator()))
        {
            AssertActions(kinetic.ListActions, mainLabels);
        }

        using (var metropolis = new MetropolisTransitionEditorViewModel(
                   ceria.Session,
                   layout,
                   new TransitionPreviewService(),
                   new TransitionPathValidator()))
        {
            AssertActions(metropolis.ListActions, mainLabels);
        }

        using (var unstable = new EnergyUnstableEditorViewModel(
                   ceria.Session,
                   layout,
                   new EnergyPreviewService(),
                   new EnergyGeometryPreviewService(),
                   new EnergyGeometryValidator()))
        {
            AssertActions(unstable.ListActions, mainLabels);
        }

        using (var clusters = CreateClusterEditor(ceria))
        {
            AssertActions(clusters.ListActions, mainLabels);
            if (ceria.Project.Model.Clusters.IsDefaultOrEmpty == false)
            {
                var cluster = ceria.Project.Model.Clusters.Single();
                Assert.True(clusters.RequestSelection(cluster.Id.Value));
                var detail = Assert.IsType<ClusterDetailViewModel>(clusters.Detail);
                AssertActions(detail.ListActions, ["Add", "Remove", "Duplicate", "Move up", "Move down"]);
            }
        }

        var lattice = await LatticeTestSupport.LoadCeriaReductionAsync();
        using (var buildingBlock = new DefaultBuildingBlockEditorViewModel(lattice.Session, layout))
        {
            AssertActions(buildingBlock.ListActions, mainLabels);
        }

        using (var exchanges = new OccupationExchangeEditorViewModel(lattice.Session, layout))
        {
            AssertActions(exchanges.ListActions, mainLabels);
        }

        using (var doping = DopingTestSupport.Editor(lattice))
        {
            AssertActions(doping.ListActions, ["Add", "Remove", "Duplicate", "Move up", "Move down"]);
        }

        var jobSample = await SimulationTestSupport.LoadJobSampleAsync();
        using (var simulations = SimulationTestSupport.Editor(jobSample))
        {
            AssertActions(simulations.ListActions, mainLabels);
        }

        using (var jobTemplates = JobTemplateTestSupport.Editor(jobSample))
        {
            AssertActions(jobTemplates.ListActions, ["Add", "Remove", "Duplicate", "Move up", "Move down"]);
        }

        var parameterizationEntry = await ProjectFixtures.LoadCeriaAsync();
        using (var workspace = ParameterizationTestSupport.Create(parameterizationEntry))
        {
            AssertActions(workspace.ListActions, mainLabels);
        }

        var filters = new EnergyFilterTableViewModel(true);
        AssertActions(filters.ListActions, mainLabels);

        var transitions = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = transitions.Project.Chains.Single();
        var chainDetail = new TransitionChainDetailViewModel(
            chain,
            transitions.Project,
            new TransitionPreviewService());
        AssertActions(chainDetail.ListActions, ["Add", "Remove", "Move up", "Move down"]);

        using (var kmcDetail = new KineticTransitionDetailViewModel(
                   transitions.Project.KineticTransitions.Single(),
                   transitions.Project,
                   new TransitionPreviewService(),
                   new TransitionPathValidator()))
        {
            AssertActions(kmcDetail.ListActions, ["Add", "Insert", "Remove", "Derive", "Refresh"]);
        }

        var set = ceria.Project.Model.ParticleSets.First();
        var setDetail = new ParticleSetDetailViewModel(set, ceria.Project);
        AssertActions(setDetail.SourceListActions, ["Add to set"]);
        AssertActions(setDetail.ListActions, ["Remove", "Move up", "Move down"]);

        var group = transitions.Project.StateChangeGroups.First();
        var groupDetail = new StateChangeGroupDetailViewModel(group, transitions.Project);
        AssertActions(groupDetail.SourceListActions, ["Add to group"]);
        AssertActions(groupDetail.ListActions, ["Remove", "Move up", "Move down"]);
        Assert.DoesNotContain(
            setDetail.ListActions.Concat(setDetail.SourceListActions),
            action => action.Label == "Show usages");
    }

    [Fact]
    public Task VisibleRowsRenderTheSameOrderedListActions() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var particles = new ParticlesEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var (particleView, particleWindow) = Show(
                    new ModelEditorDocumentViewModel(ModelEditorDomains.Particles, particles));
                try
                {
                    Assert.Equal(
                        particles.ListActions.Select(static action => action.Label),
                        particleView.ActionButtons.Select(static button => button.Content?.ToString()));
                }
                finally
                {
                    particleWindow.Close();
                }

                var lattice = await LatticeTestSupport.LoadCeriaReductionAsync();
                using var doping = DopingTestSupport.Editor(lattice);
                var (dopingView, dopingWindow) = Show(
                    new ModelEditorDocumentViewModel(ModelEditorDomains.DopingsEditor, doping));
                try
                {
                    Assert.Equal(
                        doping.ListActions.Select(static action => action.Label),
                        dopingView.ActionButtons.Select(static button => button.Content?.ToString()));
                    Assert.Equal(
                        ["Add model object", "Remove selected model object", "Duplicate selected model object",
                            "Move selected model object up", "Move selected model object down"],
                        dopingView.ActionButtons.Select(AutomationProperties.GetName));
                }
                finally
                {
                    dopingWindow.Close();
                }
            });

    private static (ModelEditorDocumentView View, Window Window) Show(ModelEditorDocumentViewModel document)
    {
        var view = new ModelEditorDocumentView { DataContext = document };
        var window = new Window { Width = 1100, Height = 800, Content = view };
        window.Show();
        HeadlessSession.Pump(window);
        return (view, window);
    }

    private static void AssertActions(
        IReadOnlyList<EditableListAction> actions,
        string[] labels)
    {
        Assert.Equal(labels, actions.Select(static action => action.Label));
        Assert.All(actions, action =>
        {
            Assert.False(string.IsNullOrWhiteSpace(action.Id));
            Assert.False(string.IsNullOrWhiteSpace(action.HelpText));
            Assert.NotNull(action.Command);
        });
        Assert.Equal(actions.Count, actions.Select(static action => action.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(actions, action => action.Label == "Show usages");
    }

    private static EnergyClustersEditorViewModel CreateClusterEditor(ProjectWorkspaceEntry entry) =>
        new(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator(),
            TimeProvider.System,
            new InlineUiDispatcher(),
            new EnergyCompilePreviewSource(new EnergyCompilePreviewService()),
            new EnergyPreviewController(),
            new ProjectDocumentHasher());
}
