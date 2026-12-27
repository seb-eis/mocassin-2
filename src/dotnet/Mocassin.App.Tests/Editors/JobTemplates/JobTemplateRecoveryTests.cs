// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Editing;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Model.Jobs;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateRecoveryTests
{
    [Fact]
    public async Task MultiNodeInvalidTemplateStagesNodeRepairsAndCommitsAtomicallyInOneUndo()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations[0];
        var collectionA = new JobCollection(
            JobCollectionId.New(),
            "dup",
            simulation.Id,
            Configs: [new JobConfig(JobConfigId.New(), "bad", new LatticeRequest(0, 10, 10), Dopings: [])]);
        var collectionB = new JobCollection(
            JobCollectionId.New(),
            "dup",
            simulation.Id,
            Configs: [new JobConfig(JobConfigId.New(), "ok", new LatticeRequest(10, 10, 10), Dopings: [])]);
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [collectionA, collectionB] };
        var project = entry.Project with { JobTemplates = [invalid] };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collectionA.Id)));
        var collectionDetail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        collectionDetail.EditNameText = "alpha";
        collectionDetail.ApplyActionCommand.Execute(null);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(collectionA.Configs!.Value[0].Id)));
        var configDetail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        configDetail.LatticeA = "10";
        configDetail.ApplyActionCommand.Execute(null);
        var undo = session.Document.UndoStack.Length;
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Equal(undo + 1, session.Document.UndoStack.Length);
        var repaired = Assert.Single(session.Project.JobTemplates);
        Assert.Equal("alpha", repaired.Collections!.Value[0].Name);
        Assert.Equal(10, repaired.Collections!.Value[0].Configs!.Value[0].Lattice.A);
        Assert.True(session.EditCoordinator.Undo());
        Assert.Single(session.Project.JobTemplates);
    }

    [Fact]
    public async Task MultipleInvalidTemplatesRepairAndRemoveTogetherInOneRecoveryCommit()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations[0];
        var invalidA = new JobTemplate(JobTemplateId.New(), "Invalid A")
        {
            Collections =
            [
                new JobCollection(
                    JobCollectionId.New(),
                    "c",
                    simulation.Id,
                    Configs: [new JobConfig(JobConfigId.New(), "cfg", new LatticeRequest(10, 10, 10), Dopings: [])]),
            ],
        };
        var invalidB = new JobTemplate(JobTemplateId.New(), "Invalid B") { Collections = [] };
        var project = entry.Project with { JobTemplates = [invalidA, invalidB] };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(invalidA.Id)));
        var templateDetail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        templateDetail.EditNameText = "Valid A";
        templateDetail.ApplyActionCommand.Execute(null);
        Assert.True(editor.IsRecoveryMode);
        editor.SelectedTreeRow = editor.TreeNodes.Single(node => node.Reference == JobTemplateNodeRef.Template(invalidB.Id));
        editor.RemoveCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        var repaired = Assert.Single(session.Project.JobTemplates);
        Assert.Equal("Valid A", repaired.Name);
    }

    [Fact]
    public async Task BatchRemoveAllInvalidTemplatesClearsMultipleInvalidTemplatesInOneUndo()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var first = new JobTemplate(JobTemplateId.New(), "Invalid 1") { Collections = [] };
        var second = new JobTemplate(JobTemplateId.New(), "Invalid 2") { Collections = [] };
        var project = entry.Project with { JobTemplates = [first, second] };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        editor.StageRemoveInvalidCommand.Execute(null);
        Assert.True(editor.RecoverySessionHasChanges);
        var undo = session.Document.UndoStack.Length;
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.Equal(undo + 1, session.Document.UndoStack.Length);
        Assert.Empty(session.Project.JobTemplates);
        Assert.False(editor.IsRecoveryMode);
    }

    [Fact]
    public async Task BuildTemplateReferencedInvalidTemplateCanBeRepairedButDeleteIsBlocked()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var parameterization = new ParameterizationTemplate(
            ParameterizationId.New(),
            "Params",
            new string('a', 64),
            DateTimeOffset.UtcNow);
        var template = entry.Project.JobTemplates[0];
        var invalid = template with
        {
            Collections =
            [
                template.Collections!.Value[0] with
                {
                    Configs =
                    [
                        template.Collections!.Value[0].Configs!.Value[0] with
                        {
                            Lattice = new LatticeRequest(0, 10, 10),
                        },
                    ],
                },
            ],
        };
        var build = new BuildTemplate(BuildTemplateId.New(), "Build", invalid.Id, parameterization.Id, "out");
        var project = entry.Project with
        {
            Parameterizations = [parameterization],
            JobTemplates = [invalid],
            BuildTemplates = [build],
        };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(invalid.Id)));
        editor.RequestRemove();
        Assert.True(editor.HasBlockedDelete);
        Assert.Contains(build.Name, editor.BlockedDeleteMessage!);
        Assert.NotNull(editor.Detail);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(invalid.Collections!.Value[0].Configs!.Value[0].Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        detail.LatticeA = "10";
        detail.ApplyActionCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Single(session.Project.JobTemplates);
        Assert.Single(session.Project.BuildTemplates);
    }

    [Fact]
    public async Task UnrelatedStructuralErrorRejectsRecoveryAndNamesOwningDomain()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var trainingGround = entry.Project.JobTemplates[0];
        var site = entry.Project.Structure.Sites[0];
        var invalidModel = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Structure = entry.Project.Model.Structure with
                {
                    Sites = [site with { ParticleSetId = ParticleSetId.New() }],
                },
            },
            JobTemplates = [new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] }],
        };
        var session = await SessionAsync(invalidModel, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        editor.StageRemoveInvalidCommand.Execute(null);
        var undo = session.Document.UndoStack.Length;
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.HasRecoveryError);
        Assert.Equal(undo, session.Document.UndoStack.Length);
        Assert.Single(session.Project.JobTemplates);
        Assert.Contains("LAT001", editor.RecoveryError, StringComparison.Ordinal);
        Assert.Contains("occupationExchange", editor.RecoveryError, StringComparison.Ordinal);
        Assert.Contains("whole project", editor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("no edit commits", editor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RecoveryRejectsResidualInvalidTemplateWithDiagnosticsAndNoChange()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var first = new JobTemplate(JobTemplateId.New(), "Invalid 1") { Collections = [] };
        var second = new JobTemplate(JobTemplateId.New(), "Invalid 2") { Collections = [] };
        var project = entry.Project with { JobTemplates = [first, second] };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(first.Id)));
        editor.RemoveCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.HasRecoveryError);
        Assert.Equal(2, session.Project.JobTemplates.Length);
    }

    [Fact]
    public async Task RecoveryDiscardResetsOverlayAndUndoRestoresLoadedInvalidState()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] };
        var project = entry.Project with { JobTemplates = [invalid] };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        editor.StageRemoveInvalidCommand.Execute(null);
        Assert.True(editor.RecoverySessionHasChanges);
        editor.DiscardRecoveryCommand.Execute(null);
        Assert.False(editor.RecoverySessionHasChanges);
        editor.StageRemoveInvalidCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.Empty(session.Project.JobTemplates);
        Assert.True(session.EditCoordinator.Undo());
        Assert.Single(session.Project.JobTemplates);
        Assert.True(editor.IsRecoveryMode);
    }


    [Fact]
    public async Task RecoveryAddsMissingCollectionOrConfigToFixJob001Job003()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var simulation = entry.Project.Model.Simulations[0];
        var emptyTemplate = new JobTemplate(JobTemplateId.New(), "Empty template") { Collections = [] };
        var collectionB = new JobCollection(
            JobCollectionId.New(),
            "Has no config",
            simulation.Id,
            Configs: []);
        var noConfigTemplate = new JobTemplate(JobTemplateId.New(), "No config template")
        {
            Collections = [collectionB],
        };
        var project = entry.Project with { JobTemplates = [emptyTemplate, noConfigTemplate] };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);

        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(emptyTemplate.Id)));
        editor.AddCommand.Execute(null);
        var form = Assert.IsType<JobTemplateNewCollectionViewModel>(editor.Detail);
        Assert.True(form.CanApply);
        form.EditNameText = "Recovered";
        form.ApplyActionCommand.Execute(null);
        Assert.True(editor.RecoverySessionHasChanges);
        Assert.Equal("Recovered", Assert.Single(editor.FindCurrentTemplate(emptyTemplate.Id)!.Collections!.Value).Name);

        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collectionB.Id)));
        editor.AddCommand.Execute(null);
        Assert.Single(editor.FindCurrentTemplate(noConfigTemplate.Id)!.Collections!.Value[0].Configs!.Value);

        var undo = session.Document.UndoStack.Length;
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Equal(undo + 1, session.Document.UndoStack.Length);
        Assert.Equal(2, session.Project.JobTemplates.Length);
    }

    [Fact]
    public async Task RecoveryModeDisablesPreviewAndAllowsCompileOnlyAfterCommit()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] };
        var project = entry.Project with { JobTemplates = [invalid] };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        Assert.False(editor.CompileCommand.CanExecute(null));
        Assert.False(editor.RefreshPreviewCommand.CanExecute(null));
        await editor.CompileAsync();
        Assert.Null(editor.Compilation);
        Assert.Contains("Apply recovery", editor.CompileStatusText, StringComparison.Ordinal);
        await editor.RefreshPreviewNowAsync();
        Assert.Null(editor.ExpansionPreview.Preview);

        editor.StageRemoveInvalidCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.True(editor.CompileCommand.CanExecute(null));
        await editor.CompileAsync();
        Assert.NotNull(editor.Compilation);
    }

    [Fact]
    public async Task ForeignProjectReplacementDiscardsStagedRecoveryOverlay()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] };
        var project = entry.Project with { JobTemplates = [invalid] };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        editor.StageRemoveInvalidCommand.Execute(null);
        Assert.True(editor.RecoverySessionHasChanges);

        var replacement = entry.Project with
        {
            JobTemplates = [entry.Project.JobTemplates[0] with { Name = "Replacement sweep" }],
        };
        var replacementDocument = new ProjectDocument(replacement);
        session.Document = replacementDocument;
        session.EditCoordinator.ReplaceDocument(replacementDocument, canEdit: true);

        Assert.False(editor.RecoverySessionHasChanges);
        Assert.False(editor.IsRecoveryMode);
        Assert.Contains("discarded", editor.RecoveryMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(editor.TreeNodes, node => node.Name == "Replacement sweep");
        Assert.DoesNotContain(editor.TreeNodes, node => node.Name == "Invalid");
    }

    [Fact]
    public async Task RecoveryIdentityBlockerDisablesStagingForDuplicateIdsAndNullElements()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var duplicateProject = entry.Project with
        {
            JobTemplates = [template, template with { Name = "Duplicate id" }],
        };
        var duplicateSession = await SessionAsync(duplicateProject, entry.Path);
        using (var editor = JobTemplateTestSupport.Editor(duplicateSession))
        {
            Assert.True(editor.IsRecoveryMode);
            Assert.True(editor.HasRecoveryIdentityBlocker);
            Assert.False(editor.CanEditJobTemplates);
            Assert.Contains("duplicate", editor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
            Assert.False(editor.ApplyRecoveryCommand.CanExecute(null));
            Assert.False(editor.StageRemoveInvalidCommand.CanExecute(null));
            editor.StageTemplateUpdate(template with { Name = "Changed" });
            Assert.False(editor.RecoverySessionHasChanges);
            Assert.Contains("duplicate", editor.RecoveryError, StringComparison.OrdinalIgnoreCase);
            var undo = duplicateSession.Document.UndoStack.Length;
            await editor.ApplyRecoveryCommand.ExecuteAsync(null);
            Assert.Equal(undo, duplicateSession.Document.UndoStack.Length);
            Assert.Equal(2, duplicateSession.Project.JobTemplates.Length);
        }

        var nullProject = entry.Project with { JobTemplates = [template, null!] };
        var nullSession = await SessionAsync(nullProject, entry.Path);
        using var nullEditor = JobTemplateTestSupport.Editor(nullSession);
        Assert.True(nullEditor.IsRecoveryMode);
        Assert.True(nullEditor.HasRecoveryIdentityBlocker);
        Assert.False(nullEditor.CanEditJobTemplates);
        Assert.Contains("null", nullEditor.RecoveryBannerText, StringComparison.OrdinalIgnoreCase);
        Assert.False(nullEditor.ApplyRecoveryCommand.CanExecute(null));
    }


    [Fact]
    public async Task NormalEditingAfterRecoveryUsesSingleUndoPerNode()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] };
        var project = entry.Project with { JobTemplates = [invalid] };
        var session = await SessionAsync(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        editor.StageRemoveInvalidCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Empty(session.Project.JobTemplates);

        editor.NewTemplateCommand.Execute(null);
        var form = Assert.IsType<JobTemplateNewTemplateViewModel>(editor.Detail);
        form.EditNameText = "Fresh template";
        var undo = session.Document.UndoStack.Length;
        form.ApplyActionCommand.Execute(null);
        Assert.Equal(undo + 1, session.Document.UndoStack.Length);
        var created = Assert.Single(session.Project.JobTemplates);
        Assert.Equal("Fresh template", created.Name);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(created.Id)));
        var detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
        detail.EditNameText = "Renamed template";
        var renameUndo = session.Document.UndoStack.Length;
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(renameUndo + 1, session.Document.UndoStack.Length);
        Assert.Equal("Renamed template", session.Project.JobTemplates[0].Name);
    }

    private static async Task<ProjectSession> SessionAsync(ProjectModel project, string path)
    {
        var session = ProjectSession.CreateStandalone(project, path);
        await session.ValidationCoordinator.RevalidateAsync();
        return session;
    }
}
