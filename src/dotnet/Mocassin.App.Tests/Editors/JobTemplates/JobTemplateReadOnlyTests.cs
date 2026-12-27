// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Projects;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateReadOnlyTests
{
    [Fact]
    public async Task ReadOnlyDisablesEditsButAllowsCompilePreviewAndNavigation()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        using var editor = JobTemplateTestSupport.Editor(session);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.IsReadOnly);
        Assert.False(editor.NewTemplateCommand.CanExecute(null));
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        var detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        Assert.False(detail.CanEditForm);
        Assert.False(detail.ApplyActionCommand.CanExecute(null));
        Assert.True(editor.CompileCommand.CanExecute(null));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        Assert.NotNull(editor.ExpansionPreview.Preview);
    }

    [Fact]
    public async Task ForcedOperationsReturnReadOnlyAndLeaveUndoDirtyUntouched()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var session = ProjectSession.CreateStandalone(entry.Project, entry.Path, isReadOnly: true);
        var undo = session.Document.UndoStack.Length;
        using var editor = JobTemplateTestSupport.Editor(session);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        var detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        detail.EditNameText = "Forbidden";
        var result = detail.Commit();
        Assert.Equal(EditApplyOutcome.ReadOnly, result.Outcome);
        Assert.Equal(undo, session.Document.UndoStack.Length);
        Assert.False(session.Document.IsDirty);
        editor.AddCommand.Execute(null);
        Assert.False(session.Document.IsDirty);
    }
}
