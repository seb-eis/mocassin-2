// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Lattice;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Ids;

namespace Mocassin.App.Tests.Editors.Lattice.Dopings;

/// <summary>
/// Pins the read-only doping path: edit commands and Apply disabled, the coordinator refusal, and the advisory
/// preview still available.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class DopingReadOnlyTests
{
    [Fact]
    public async Task ReadOnlySessionDisablesEveryDopingEditPathButKeepsThePreviewAvailable()
    {
        var entry = await LatticeTestSupport.LoadCeriaReductionAsync();
        var session = ProjectSession.CreateStandalone(
            entry.Project,
            entry.Path,
            entry.LastWrittenUtc,
            isReadOnly: true);
        using var editor = DopingTestSupport.Editor(session);
        var doping = entry.Project.Dopings.Single();
        Assert.True(editor.RequestSelection(doping.Id.Value));
        var detail = Assert.IsType<DopingDetailViewModel>(editor.Detail);

        Assert.True(editor.IsReadOnly);
        Assert.False(editor.AddCommand.CanExecute(null));
        Assert.False(editor.RemoveCommand.CanExecute(null));
        Assert.False(editor.DuplicateCommand.CanExecute(null));
        Assert.False(editor.MoveUpCommand.CanExecute(null));
        Assert.False(editor.MoveDownCommand.CanExecute(null));
        Assert.False(detail.CanApply);
        Assert.False(detail.ApplyCommand.CanExecute(null));
        Assert.False(detail.CanEditForm);
        var undoDepth = session.Document.UndoStack.Length;

        detail.Name = "Forbidden";
        detail.ApplyCommand.Execute(null);

        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
        Assert.False(session.Document.IsDirty);
        Assert.Equal("Reduce ceria", session.Project.Find(doping.Id)!.Name);

        var preview = editor.Auxiliary!.Preview;
        Assert.True(preview.CompileCommand.CanExecute(null));
        Assert.Single(preview.Fractions).FractionText = "0.01";
        await preview.CompileCommand.ExecuteAsync(null);
        Assert.True(preview.HasPreview, preview.StatusText);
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
        var doping = entry.Project.Dopings.Single();
        var undoDepth = session.Document.UndoStack.Length;

        var result = session.EditCoordinator.Apply(
            "Add doping",
            (editor, project) => editor.AddDoping(
                project,
                doping with { Id = DopingId.New(), Name = "Forbidden", Priority = 1 }));

        Assert.Equal(EditApplyOutcome.ReadOnly, result.Outcome);
        Assert.Equal(undoDepth, session.Document.UndoStack.Length);
        Assert.False(session.Document.IsDirty);
    }
}
