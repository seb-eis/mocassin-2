// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Covers the 24B save-point rule: every transition edit is one undo entry, and undo/redo compares by value so a
/// save point reached by undoing back to the saved project stays clean.
/// </summary>
[Trait("Tier", "PR-medium")]
public sealed class TransitionUndoTests
{
    [Fact]
    public async Task UndoAndRedoAcrossTransitionEditsRestoreTheValues()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var coordinator = entry.Session.EditCoordinator;
        var originalName = entry.Project.Chains.Single().Name;
        var chain = entry.Project.Chains.Single();
        var renamed = chain with { Name = "Renamed chain" };

        var edit = coordinator.Apply(
            "Rename chain",
            (editor, project) => editor.UpdateTransitionChain(project, renamed));
        Assert.Equal(EditApplyOutcome.Applied, edit.Outcome);
        Assert.Equal("Renamed chain", entry.Session.Project.Chains.Single().Name);
        Assert.True(coordinator.CanUndo);

        Assert.True(coordinator.Undo());
        Assert.Equal(originalName, entry.Session.Project.Chains.Single().Name);
        Assert.True(coordinator.CanRedo);

        Assert.True(coordinator.Redo());
        Assert.Equal("Renamed chain", entry.Session.Project.Chains.Single().Name);
    }

    [Fact]
    public async Task UndoingBackToTheSavePointClearsDirtyAndRedoMakesItDirtyAgain()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var coordinator = entry.Session.EditCoordinator;
        entry.Session.Document.MarkSaved();
        coordinator.NotifySaved();
        Assert.False(entry.Session.Document.IsDirty);

        var chain = entry.Project.Chains.Single();
        var renamed = chain with { Name = "Renamed chain" };
        var edit = coordinator.Apply(
            "Rename chain",
            (editor, project) => editor.UpdateTransitionChain(project, renamed));
        Assert.Equal(EditApplyOutcome.Applied, edit.Outcome);
        Assert.True(entry.Session.Document.IsDirty);

        Assert.True(coordinator.Undo());
        Assert.False(entry.Session.Document.IsDirty);

        Assert.True(coordinator.Redo());
        Assert.True(entry.Session.Document.IsDirty);

        Assert.True(coordinator.Undo());
        Assert.False(entry.Session.Document.IsDirty);
    }
}
