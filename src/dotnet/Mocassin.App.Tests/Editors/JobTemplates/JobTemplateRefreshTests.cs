// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.Core.Editing;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateRefreshTests
{
    [Fact]
    public async Task ForeignTemplateEditRefreshesTreeAndUsageWithoutConflictWhenClean()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        entry.Session.EditCoordinator.Apply(
            "Rename template elsewhere",
            (projectEditor, project) => projectEditor.UpdateJobTemplate(
                project,
                project.JobTemplates[0] with { Name = "Foreign rename" }));
        Assert.Contains(editor.TreeNodes, node => node.Name == "Foreign rename");
        var detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        Assert.Equal("Foreign rename", detail.EditNameText);
    }


    [Fact]
    public async Task ForeignEditMarksDirtyOpenFormConflictWhileCleanFormReloads()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.EditNameText = "Dirty local name";
        Assert.True(detail.HasUncommittedChanges);

        entry.Session.EditCoordinator.Apply(
            "Rename collection elsewhere",
            (projectEditor, project) =>
            {
                var target = project.JobTemplates[0];
                var source = target.Collections!.Value[0];
                var updated = target with
                {
                    Collections = [source with { Name = "Foreign collection name" }, .. target.Collections!.Value.Skip(1)],
                };
                return projectEditor.UpdateJobTemplate(project, updated);
            });
        Assert.True(detail.HasConflict);
        Assert.Equal("Dirty local name", detail.EditNameText);
        Assert.Equal("Foreign collection name", entry.Project.JobTemplates[0].Collections!.Value[0].Name);
        detail.RevertActionCommand.Execute(null);
        Assert.Equal("Foreign collection name", detail.EditNameText);
        Assert.False(detail.HasConflict);
    }

    [Fact]
    public async Task ReplacedProjectRebuildsPreservingValidSelectionOnly()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        await editor.CompileAsync();
        Assert.NotNull(editor.Compilation);

        var sameIdReplacement = entry.Project with
        {
            JobTemplates = [template with { Name = "Replaced name" }],
        };
        var sameIdDocument = new ProjectDocument(sameIdReplacement);
        entry.Session.Document = sameIdDocument;
        entry.Session.EditCoordinator.ReplaceDocument(sameIdDocument, canEdit: true);
        Assert.Null(editor.Compilation);
        Assert.Contains(editor.TreeNodes, node => node.Name == "Replaced name");
        Assert.Equal(JobTemplateNodeRef.Template(template.Id), editor.SelectedNode);

        var differentIdTemplate = template with { Id = Mocassin.Core.Ids.JobTemplateId.New(), Name = "Different id" };
        var differentIdReplacement = entry.Project with { JobTemplates = [differentIdTemplate] };
        var differentDocument = new ProjectDocument(differentIdReplacement);
        entry.Session.Document = differentDocument;
        entry.Session.EditCoordinator.ReplaceDocument(differentDocument, canEdit: true);
        Assert.Contains(editor.TreeNodes, node => node.Name == "Different id");
        Assert.Null(editor.SelectedNode);
        Assert.Null(editor.Detail);
    }

    [Fact]
    public async Task ModelEditShowsBannerClearsHandleAndRecompileRestoresPreview()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        await editor.CompileAsync();
        Assert.NotNull(editor.Compilation);
        entry.Session.EditCoordinator.Apply(
            "Rename structure",
            (projectEditor, project) => projectEditor.SetStructureName(project, "Changed structure"));
        Assert.Null(editor.Compilation);
        Assert.True(editor.ModelChangedBannerVisible);
        await editor.CompileAsync();
        Assert.NotNull(editor.Compilation);
        Assert.False(editor.ModelChangedBannerVisible);
        await editor.RefreshPreviewNowAsync();
        Assert.NotNull(editor.ExpansionPreview.Preview);
    }
}
