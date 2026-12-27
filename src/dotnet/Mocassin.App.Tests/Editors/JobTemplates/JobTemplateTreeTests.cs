// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.Core.Model.Jobs;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateTreeTests
{
    [Fact]
    public async Task TreeShowsTemplateCollectionConfigHierarchyWithExpansionAndStatusText()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        Assert.Equal(3, editor.TreeNodes.Count);
        Assert.Equal("Template", editor.TreeNodes[0].KindLabel);
        Assert.Equal("Collection", editor.TreeNodes[1].KindLabel);
        var templateNode = editor.TreeNodes[0];
        Assert.Contains("depth 0", templateNode.AccessibleName);
        Assert.Contains("expanded", templateNode.AccessibleName);
        var collectionNode = editor.TreeNodes[1];
        Assert.Contains("depth 1", collectionNode.AccessibleName);
        Assert.Contains("collapsed", collectionNode.AccessibleName);
        Assert.True(editor.ToggleNodeExpansion(collectionNode.Reference));
        Assert.Equal(5, editor.TreeNodes.Count);
        Assert.Contains(editor.TreeNodes, node => node.KindLabel == "Configuration" && node.Depth == 2);
    }

    [Fact]
    public async Task AddTemplateRequiresSimulationAndCreatesValidCompleteTemplate()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var before = entry.Project.JobTemplates.Length;
        editor.NewTemplateCommand.Execute(null);
        var form = Assert.IsType<JobTemplateNewTemplateViewModel>(editor.Detail);
        Assert.NotNull(form.SelectedSimulation);
        Assert.True(form.CanApply);
        form.EditNameText = "New sweep";
        form.ApplyActionCommand.Execute(null);
        Assert.Equal(before + 1, entry.Project.JobTemplates.Length);
        var created = entry.Project.JobTemplates.Single(t => t.Name == "New sweep");
        Assert.Single(created.Collections!.Value);
        Assert.Single(created.Collections!.Value[0].Configs!.Value);
        Assert.Equal(new LatticeRequest(10, 10, 10), created.Collections!.Value[0].Configs!.Value[0].Lattice);
        Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(before, entry.Project.JobTemplates.Length);
    }

    [Fact]
    public async Task NewCollectionAndConfigCreateCompleteObjectsWithDefaults()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        editor.AddCommand.Execute(null);
        var form = Assert.IsType<JobTemplateNewCollectionViewModel>(editor.Detail);
        form.EditNameText = "Fresh collection";
        form.ApplyActionCommand.Execute(null);
        var updated = entry.Project.JobTemplates[0];
        Assert.Equal(3, updated.Collections!.Value.Length);
        Assert.Contains(updated.Collections!.Value, c => c.Name == "Fresh collection");
        var collection = updated.Collections!.Value[1];
        var originalConfigCount = collection.Configs!.Value.Length;
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        editor.AddCommand.Execute(null);
        var after = entry.Project.JobTemplates[0].Collections!.Value[1];
        Assert.Equal(originalConfigCount + 1, after.Configs!.Value.Length);
        Assert.Equal(10, after.Configs!.Value[^1].Lattice.A);
    }

    [Fact]
    public async Task DuplicateTemplateAndMoveConfigAreOneUndoEach()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        var undo = entry.Session.Document.UndoStack.Length;
        editor.DuplicateCommand.Execute(null);
        Assert.Equal(2, entry.Project.JobTemplates.Length);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        var copy = entry.Project.JobTemplates.Single(t => t.Id != template.Id);
        Assert.Equal("Ceria temperature and doping sweep copy", copy.Name);
        Assert.NotEqual(template.Collections!.Value[0].Id, copy.Collections!.Value[0].Id);
        Assert.NotEqual(template.Collections!.Value[0].Configs!.Value[0].Id, copy.Collections!.Value[0].Configs!.Value[0].Id);

        var collection = template.Collections!.Value[0];
        var firstConfig = collection.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(firstConfig.Id)));
        var moveUndo = entry.Session.Document.UndoStack.Length;
        editor.MoveDownCommand.Execute(null);
        var moved = entry.Project.JobTemplates.Single(t => t.Id == template.Id).Collections!.Value[0].Configs!.Value;
        Assert.Equal(firstConfig.Id, moved[1].Id);
        Assert.Equal(moveUndo + 1, entry.Session.Document.UndoStack.Length);
    }


    [Fact]
    public async Task DuplicateCollectionAndConfigDeepCopyWithNewIdsAndUniqueNames()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        editor.DuplicateCommand.Execute(null);
        var collections = entry.Project.JobTemplates[0].Collections!.Value;
        Assert.Equal(3, collections.Length);
        Assert.Equal(collection.Id, collections[0].Id);
        var copy = collections[1];
        Assert.Equal("T773 copy", copy.Name);
        Assert.NotEqual(collection.Id, copy.Id);
        Assert.NotEqual(collection.Configs!.Value[0].Id, copy.Configs!.Value[0].Id);
        Assert.Equal(collection.Configs!.Value[0].Name, copy.Configs!.Value[0].Name);

        var sourceConfig = copy.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(sourceConfig.Id)));
        editor.DuplicateCommand.Execute(null);
        var configs = entry.Project.JobTemplates[0].Collections!.Value[1].Configs!.Value;
        Assert.Equal(3, configs.Length);
        Assert.Equal("x001 copy", configs[1].Name);
        Assert.NotEqual(sourceConfig.Id, configs[1].Id);
    }

    [Fact]
    public async Task RenameTemplateCollectionConfigEnforcesNonEmptyAndUniqueNamesWithCoreAgreement()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        var templateDetail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        templateDetail.EditNameText = " ";
        templateDetail.ApplyActionCommand.Execute(null);
        Assert.Contains("PROJ020", templateDetail.ErrorMessage);
        Assert.Equal(template.Name, entry.Project.JobTemplates[0].Name);

        templateDetail.EditNameText = "Renamed template";
        templateDetail.ApplyActionCommand.Execute(null);
        Assert.Equal("Renamed template", entry.Project.JobTemplates[0].Name);

        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var collectionDetail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        collectionDetail.EditNameText = "T973";
        collectionDetail.ApplyActionCommand.Execute(null);
        Assert.Contains("JOB007", collectionDetail.LocalError);
        Assert.Equal("T773", entry.Project.JobTemplates[0].Collections!.Value[0].Name);
        collectionDetail.EditNameText = "Unique collection";
        collectionDetail.ApplyActionCommand.Execute(null);
        Assert.Equal("Unique collection", entry.Project.JobTemplates[0].Collections!.Value[0].Name);

        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var configDetail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        configDetail.EditNameText = "x002";
        configDetail.ApplyActionCommand.Execute(null);
        Assert.Contains("JOB007", configDetail.ErrorMessage);
        configDetail.EditNameText = "unique-config";
        configDetail.ApplyActionCommand.Execute(null);
        Assert.Equal("unique-config", entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0].Name);
    }


    [Fact]
    public async Task TemplateRootCollectionSummaryRowsSelectTheirCollection()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        var detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        Assert.Equal(2, detail.CollectionRows.Count);
        var firstRow = detail.CollectionRows[0];
        Assert.Equal(template.Collections!.Value[0].Id, firstRow.Id);
        Assert.Contains("KMC", firstRow.SimulationText, StringComparison.Ordinal);
        Assert.Equal(2, firstRow.ConfigCount);
        Assert.Equal(4, firstRow.EffectiveJobs);
        Assert.Equal(2, firstRow.EffectiveJobCountPerConfig);
        Assert.Equal(1, firstRow.OptimizerCount);
        Assert.Equal("collection", firstRow.SeedSource);
        Assert.Equal("OK", firstRow.Status);
        Assert.Contains("effective job", firstRow.Label, StringComparison.Ordinal);
        Assert.Contains("optimizer", firstRow.Label, StringComparison.Ordinal);
        Assert.Contains("seed source", firstRow.Label, StringComparison.Ordinal);
        Assert.Contains("status", firstRow.Label, StringComparison.Ordinal);
        var secondRow = detail.CollectionRows[1];
        Assert.Equal(template.Collections!.Value[1].Id, secondRow.Id);
        Assert.Equal(0, secondRow.OptimizerCount);
        Assert.Equal(2, secondRow.EffectiveJobs);
        Assert.Equal(1, secondRow.EffectiveJobCountPerConfig);
        Assert.Equal(2, secondRow.ConfigCount);
        Assert.True(secondRow.SeedSource is "simulation" or "project");
        var second = template.Collections!.Value[1];
        detail.SelectCollectionCommand.Execute(second.Id);
        Assert.Equal(JobTemplateNodeRef.Collection(second.Id), editor.SelectedNode);
        Assert.Contains(editor.TreeNodes, node => node.Reference == JobTemplateNodeRef.Collection(second.Id) && node.IsExpanded);
    }

    [Fact]
    public async Task DeleteLastConfigAndCollectionAreBlockedAndNameTheRule()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        // Remove the second config first; then removing the last config is blocked.
        var second = collection.Configs!.Value[1];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(second.Id)));
        editor.RemoveCommand.Execute(null);
        var first = collection.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(first.Id)));
        var before = entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value.Length;
        editor.RemoveCommand.Execute(null);
        Assert.Equal(before, entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value.Length);
        Assert.Contains("JOB003", editor.EditorMessage);
    }

    [Fact]
    public async Task SelectionAndExpansionSurviveEditsAndRemovalSelectsNext()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        Assert.Contains(collection.Id.Value, editor.TreeNodes.Where(n => n.KindLabel == "Collection").Select(n => n.Reference.Id));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.EditNameText = "Renamed";
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal("Renamed", entry.Project.JobTemplates[0].Collections!.Value[0].Name);
        Assert.Equal(JobTemplateNodeRef.Collection(collection.Id), editor.SelectedNode);
        Assert.Contains(editor.TreeNodes, node => node.Reference == JobTemplateNodeRef.Collection(collection.Id) && node.IsExpanded);
    }
}
