// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Editors.Energy.Clusters;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Units;
using Mocassin.Packages.Energy;
using Mocassin.Symmetry.Energy;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the read-only 25A1 editor path.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyReadOnlyTests
{
    [Fact]
    public async Task AReadOnlySessionDisablesTheStableAndUnstableForms()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var session = ProjectSession.CreateStandalone(
            entry.Project,
            entry.Path,
            entry.LastWrittenUtc,
            isReadOnly: true);
        using var stable = new EnergyStableEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        Assert.True(stable.IsReadOnly);
        Assert.False(stable.Stable.CanApply);
        Assert.False(stable.Stable.Filters.CanMutate);
        Assert.False(stable.Stable.ApplyCommand.CanExecute(null));
        Assert.False(stable.Stable.Filters.AddCommand.CanExecute(null));
        Assert.False(stable.Stable.Filters.RemoveCommand.CanExecute(null));
        Assert.False(stable.Stable.Filters.DuplicateCommand.CanExecute(null));

        using var unstable = new EnergyUnstableEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator());
        var site = entry.Project.Structure.Sites.Single(
            candidate => candidate.Stability == Core.Model.Structure.SiteStability.Unstable);
        Assert.True(unstable.RequestSelection(site.Id.Value));
        var detail = Assert.IsType<UnstableEnvironmentDetailViewModel>(unstable.Detail);
        Assert.False(detail.CanApply);
        Assert.False(detail.Filters.CanMutate);
        Assert.False(unstable.AddCommand.CanExecute(null));
        Assert.False(detail.Filters.AddCommand.CanExecute(null));
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.Equal(
            EditApplyOutcome.ReadOnly,
            session.EditCoordinator.Apply(
                "Attempt edit",
                (editor, project) => editor.SetStableEnvironmentCutoff(project, new LengthAngstrom(2.8))).Outcome);

        using var clusters = new EnergyClustersEditorViewModel(
            session,
            new ShellRegionsViewModel(),
            new EnergyPreviewService(),
            new EnergyGeometryPreviewService(),
            new EnergyGeometryValidator(),
            TimeProvider.System,
            new InlineUiDispatcher(),
            new EnergyCompilePreviewSource(new EnergyCompilePreviewService()),
            new EnergyPreviewController(),
            new ProjectDocumentHasher());
        Assert.True(clusters.IsReadOnly);
        Assert.False(clusters.AddCommand.CanExecute(null));
        Assert.False(clusters.RemoveCommand.CanExecute(null));
        Assert.False(clusters.DuplicateCommand.CanExecute(null));
        var cluster = entry.Project.Model.Clusters.Single();
        Assert.True(clusters.RequestSelection(cluster.Id.Value));
        var clusterDetail = Assert.IsType<ClusterDetailViewModel>(clusters.Detail);
        Assert.False(clusterDetail.CanApply);
        Assert.False(clusterDetail.ApplyCommand.CanExecute(null));
        Assert.False(clusterDetail.AddOffsetCommand.CanExecute(null));
    }
}
