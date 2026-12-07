// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Shell;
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
}
