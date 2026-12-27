// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateSmokeTests
{
    [Fact]
    public async Task EditorLoadsTreeSelectsNodeAndPreviews()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        Assert.False(string.IsNullOrEmpty(editor.EmptyStateMessage));
        Assert.Equal(3, editor.TreeNodes.Count);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        await editor.CompileAsync();
        Assert.NotNull(editor.Compilation);
        await editor.RefreshPreviewNowAsync();
        Assert.NotNull(editor.ExpansionPreview.Preview);
        Assert.Equal("6", editor.ExpansionPreview.TotalJobsText);
        Assert.Equal("1–6", editor.ExpansionPreview.JobIdRangeText);
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        var config = collection.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        Assert.Equal("864", detail.TotalPositionsText);
        Assert.Contains("Preview ready", detail.PreviewStatus);
    }
}
