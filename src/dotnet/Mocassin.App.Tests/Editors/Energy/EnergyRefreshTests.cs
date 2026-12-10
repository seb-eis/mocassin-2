// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Editing;
using Mocassin.Core.Model.Particles;
using Mocassin.Core.Units;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the energy editors' response to foreign project changes.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyRefreshTests
{
    [Fact]
    public async Task ForeignStableCutoffEditReloadsACleanForm()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());

        entry.Session.EditCoordinator.Apply(
            "Change stable cutoff",
            (projectEditor, project) => projectEditor.SetStableEnvironmentCutoff(
                project,
                new LengthAngstrom(2.8)));

        Assert.Equal("2.8", editor.Stable.CutoffText);
        Assert.False(editor.Stable.HasUncommittedChanges);
    }

    [Fact]
    public async Task SavedDoesNotDiscardAnOpenDraft()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        editor.Stable.CutoffText = "3.0";

        entry.Session.EditCoordinator.NotifySaved();

        Assert.Equal("3.0", editor.Stable.CutoffText);
        Assert.True(editor.Stable.HasUncommittedChanges);
    }

    [Fact]
    public async Task StructureSiteEditRefreshesTheFormSiteOptions()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        var site = entry.Project.Structure.Sites.First(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Stable);

        entry.Session.EditCoordinator.Apply(
            "Rename site",
            (projectEditor, project) => projectEditor.UpdateCellSite(
                project,
                site with { Name = "O renamed" }));

        Assert.Contains(editor.Stable.DiagramSites, option => option.DisplayName == "O renamed");
    }

    [Fact]
    public async Task ParticleEditRefreshesTheStablePreview()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        editor.Stable.SelectedDiagramSite ??= editor.Stable.DiagramSites.First();
        editor.Stable.RefreshPreviewNow();
        var before = editor.Stable.Summary.MemoryText;
        var particle = new Particle(
            Mocassin.Core.Ids.ParticleId.New(),
            "Probe",
            "Pr",
            new Mocassin.Core.Units.ChargeElementary(1d),
            false);
        var set = entry.Project.Model.ParticleSets[0];

        entry.Session.EditCoordinator.Apply(
            "Add probe particle",
            (projectEditor, project) => projectEditor.AddParticle(project, particle));
        entry.Session.EditCoordinator.Apply(
            "Add probe to set",
            (projectEditor, project) => projectEditor.UpdateParticleSet(
                project,
                set with { ParticleIds = [.. set.ParticleIds, particle.Id] }));
        editor.Stable.RefreshPreviewNow();

        Assert.NotEqual(before, editor.Stable.Summary.MemoryText);
    }

    [Fact]
    public async Task ForeignUnstableEnvironmentEditMarksTheOpenDetailConflicted()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyUnstableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        var site = entry.Project.Structure.Sites.Single(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        Assert.True(editor.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(editor.Detail);
        detail.CutoffText = "1.7";
        var environment = entry.Project.FindEnvironment(site.Id)!;

        entry.Session.EditCoordinator.Apply(
            "Change unstable cutoff elsewhere",
            (projectEditor, project) => projectEditor.UpdateUnstableEnvironment(
                project,
                environment with { Cutoff = new LengthAngstrom(1.6) }));

        Assert.Equal("1.7", detail.CutoffText);
        Assert.False(string.IsNullOrWhiteSpace(detail.ConflictMessage));
    }


    [Fact]
    public async Task ForeignClusterEditMarksTheOpenDetailConflicted()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyClustersEditorViewModel(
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
        var cluster = entry.Project.Model.Clusters.Single();
        Assert.True(editor.RequestSelection(cluster.Id.Value));
        var detail = Assert.IsType<ClusterDetailViewModel>(editor.Detail);
        detail.Name = "Draft name";

        entry.Session.EditCoordinator.Apply(
            "Change cluster elsewhere",
            (projectEditor, project) => projectEditor.UpdateCluster(
                project,
                cluster with { Name = "Changed elsewhere" }));

        Assert.Equal("Draft name", detail.Name);
        Assert.False(string.IsNullOrWhiteSpace(detail.ConflictMessage));
    }

    [Fact]
    public async Task ReplacedDocumentRebuildsTheForm()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        using var editor = new EnergyStableEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        var replacement = entry.Project with
        {
            Model = entry.Project.Model with
            {
                StableEnvironment = new Mocassin.Core.Model.Energy.StableEnvironment(
                    new LengthAngstrom(3.1),
                    []),
            },
        };

        entry.Session.EditCoordinator.ReplaceDocument(new ProjectDocument(replacement), canEdit: true);

        Assert.Equal("3.1", editor.Stable.CutoffText);
        Assert.False(editor.Stable.HasUncommittedChanges);
    }
}
