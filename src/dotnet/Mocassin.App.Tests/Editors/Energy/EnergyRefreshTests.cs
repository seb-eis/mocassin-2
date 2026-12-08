// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Editing;
using Mocassin.Core.Units;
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
