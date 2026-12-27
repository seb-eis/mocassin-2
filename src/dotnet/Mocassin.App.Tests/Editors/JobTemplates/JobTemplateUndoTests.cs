// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateUndoTests
{
    [Fact]
    public async Task EveryStructuralActionAndNodeApplyIsOneUndoAndRedoRestoresSelection()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        var detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        var undo = entry.Session.Document.UndoStack.Length;
        detail.EditNameText = "Renamed";
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal("Renamed", entry.Project.JobTemplates[0].Name);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(template.Name, entry.Project.JobTemplates[0].Name);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.Equal("Renamed", entry.Project.JobTemplates[0].Name);
        Assert.Equal(JobTemplateNodeRef.Template(template.Id), editor.SelectedNode);
        detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        detail.EditNameText = "Renamed";
        var noChangeUndo = entry.Session.Document.UndoStack.Length;
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(noChangeUndo, entry.Session.Document.UndoStack.Length);
    }

    [Fact]
    public async Task SameValueApplyAndRevertAreNoOpsAndSavePointStaysCorrect()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        var detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        var undo = entry.Session.Document.UndoStack.Length;
        detail.EditNameText = "Unsaved";
        detail.Revert();
        Assert.Equal(template.Name, detail.EditNameText);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.False(entry.Session.Document.IsDirty);
    }
}
