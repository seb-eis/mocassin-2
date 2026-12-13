// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Lattice;

namespace Mocassin.App.Tests.Editors.Lattice;

/// <summary>
/// Pins the read-only exchange path: commands disabled, pickers disabled, and the coordinator refusal.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class OccupationExchangeReadOnlyTests
{
    [Fact]
    public async Task ReadOnlySessionDisablesEveryExchangeEditPath()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var session = ProjectSession.CreateStandalone(
            entry.Project,
            entry.Path,
            entry.LastWrittenUtc,
            isReadOnly: true);
        using var editor = new OccupationExchangeEditorViewModel(session, new ShellRegionsViewModel());
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        Assert.True(editor.RequestSelection(exchange.Id.Value));
        var detail = Assert.IsType<OccupationExchangeDetailViewModel>(editor.Detail);

        Assert.True(editor.IsReadOnly);
        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.False(editor.RemoveCommand.CanExecute(null));
        Assert.False(editor.DuplicateCommand.CanExecute(null));
        Assert.False(detail.CanApply);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.False(detail.CanEditForm);
        var undoDepth = session.Document.UndoStack.Length;

        detail.Name = "Forbidden";
        detail.ApplyCommand.Execute(null);

        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
        Assert.False(session.Document.IsDirty);
        Assert.Equal("Ce4+ -> Ce3+", session.Project.Find(exchange.Id)!.Name);
    }

    [Fact]
    public async Task ForcedApplyReturnsReadOnlyAndLeavesUndoUntouched()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var session = ProjectSession.CreateStandalone(
            entry.Project,
            entry.Path,
            entry.LastWrittenUtc,
            isReadOnly: true);
        var exchange = LatticeTestSupport.CeriumExchange(entry.Project);
        var undoDepth = session.Document.UndoStack.Length;

        var result = session.EditCoordinator.Apply(
            "Add occupation exchange",
            (editor, project) => editor.AddOccupationExchange(
                project,
                new OccupationExchange(
                    OccupationExchangeId.New(),
                    "Forbidden",
                    exchange.SiteId,
                    exchange.SourceParticleId,
                    exchange.TargetParticleId)));

        Assert.Equal(EditApplyOutcome.ReadOnly, result.Outcome);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
        Assert.False(session.Document.IsDirty);
    }
}
