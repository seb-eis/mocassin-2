// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateValidationProblemsTests
{
    [Fact]
    public async Task StructuralJobErrorsShowNodeSeverityAndSharedProblemsOpenCallback()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] };
        var project = entry.Project with { JobTemplates = [invalid] };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        var problemsOpened = false;
        using var editor = JobTemplateTestSupport.Editor(session, openProblems: () => problemsOpened = true);
        Assert.True(editor.IsRecoveryMode);
        var node = editor.TreeNodes.Single(candidate => candidate.Reference.Kind == JobTemplateNodeKind.Template);
        Assert.Equal("Error", node.Severity);
        editor.DiagnosticSummary.OpenProblemsCommand.Execute(null);
        Assert.True(problemsOpened);
        Assert.Contains("1 error", editor.DiagnosticSummary.SummaryText);
    }

    [Fact]
    public async Task CompiledDiagnosticsAppearInPreviewAndMapToCollectionConfigFields()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        var diagnostics = editor.ExpansionPreview.DiagnosticRows;
        Assert.NotEmpty(diagnostics);
        var configIds = template.Collections!.Value.SelectMany(c => c.Configs!.Value).Select(c => c.Id.Value).ToHashSet();
        Assert.Contains(diagnostics, row =>
            row.Diagnostic.Path is { Domain: "jobConfig" } path &&
            configIds.Contains(path.ObjectId));
    }


    [Fact]
    public async Task CompiledDiagnosticsStayInEditorPreviewWhileStructuralDiagnosticsUseSharedProblems()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        Assert.Contains(editor.ExpansionPreview.DiagnosticRows, row => row.Code == "JOB011");
        Assert.DoesNotContain(
            entry.Session.ValidationCoordinator.Diagnostics,
            diagnostic => diagnostic.Code is "JOB011" or "JOB012" or "JOB016");
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] };
        var project = entry.Project with { JobTemplates = [template, invalid] };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        Assert.Contains(
            session.ValidationCoordinator.Diagnostics,
            diagnostic => diagnostic.Code == "JOB001" && diagnostic.Path?.Domain == "jobTemplate");
        using var invalidEditor = JobTemplateTestSupport.Editor(session);
        Assert.True(invalidEditor.IsRecoveryMode);
        Assert.DoesNotContain(invalidEditor.ExpansionPreview.DiagnosticRows, row => row.Code == "JOB001");
    }

    [Fact]
    public async Task DiagnosticCodesAreAllRegistered()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
        await editor.CompileAsync();
        await editor.RefreshPreviewNowAsync();
        var registered = Mocassin.Core.Diagnostics.CoreDiagnosticCatalog.Descriptors
            .Select(static descriptor => descriptor.Code)
            .ToHashSet(StringComparer.Ordinal);
        var emitted = editor.ExpansionPreview.DiagnosticRows
            .Select(static row => row.Code)
            .Concat(editor.Compilation?.Diagnostics.Select(static diagnostic => diagnostic.Code) ?? [])
            .Where(static code => code.StartsWith("JOB", StringComparison.Ordinal) || code.StartsWith("PROJ", StringComparison.Ordinal))
            .ToArray();
        Assert.NotEmpty(emitted);
        Assert.All(emitted, code => Assert.Contains(code, registered));
    }

    [Fact]
    public async Task ProblemsNavigationSelectsTemplateCollectionConfigAndAppliesCoreRejection()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        Assert.True(editor.TryNavigate(
            new ModelPath("jobConfig", config.Id.Value, "dopings"),
            Mocassin.App.ViewModels.Navigation.NavigationIntent.FocusProperty));
        Assert.Equal(JobTemplateNodeRef.Config(config.Id), editor.SelectedNode);
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        detail.EditNameText = " ";
        var undo = entry.Session.Document.UndoStack.Length;
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.Contains("JOB007", detail.ErrorMessage);
    }
}
