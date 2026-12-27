// SPDX-License-Identifier: MIT

using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins signature classification precedence, explicit compile/cancel/failure, stale diff banner and rebase entry,
/// model-change invalidation, and Incompatible diagnostics.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationWorkspaceSignatureTests
{
    [Fact]
    public async Task SignatureStatusesClassifyCurrentStaleUnknownAndIncompatibleWithTones()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        var template = Assert.Single(entry.Project.Parameterizations);
        Assert.True(workspace.RequestSelection(template.Id.Value));

        Assert.Equal(ParameterizationSignatureStatus.Unknown, workspace.GetSignatureStatus(template));
        Assert.Equal("Unknown", workspace.Table.Rows[0].Cells[1].Text);
        Assert.Equal(ModelCellTone.Neutral, workspace.Table.Rows[0].Cells[1].Tone);

        await ParameterizationTestSupport.CompileAsync(workspace);
        Assert.Equal(ParameterizationSignatureStatus.Current, workspace.GetSignatureStatus(template));
        Assert.Equal("Current", workspace.Table.Rows[0].Cells[1].Text);
        Assert.Equal(ModelCellTone.Success, workspace.Table.Rows[0].Cells[1].Tone);

        ChangeCell(entry.Session, 0.05);
        Assert.Equal(ParameterizationSignatureStatus.Unknown, workspace.GetSignatureStatus(template));
        Assert.Equal(ModelCellTone.Neutral, workspace.Table.Rows[0].Cells[1].Tone);
        Assert.True(workspace.ModelChangedBannerVisible);
        Assert.Equal(
            "The model changed; compile the model to compare templates.",
            workspace.ModelChangedBannerText);

        await ParameterizationTestSupport.CompileAsync(workspace);
        Assert.Equal(ParameterizationSignatureStatus.Stale, workspace.GetSignatureStatus(template));
        Assert.Equal("Stale", workspace.Table.Rows[0].Cells[1].Text);
        Assert.Equal(ModelCellTone.Warning, workspace.Table.Rows[0].Cells[1].Tone);

        var malformed = template with { Id = ParameterizationId.New(), ModelSignature = "not-hex" };
        var malformedProject = entry.Project with { Parameterizations = [malformed] };
        using var incompatible = ParameterizationTestSupport.Create(ParameterizationTestSupport.Standalone(malformedProject));
        Assert.Equal(ParameterizationSignatureStatus.Incompatible, incompatible.GetSignatureStatus(malformed));
        Assert.Equal("Incompatible", incompatible.Table.Rows[0].Cells[1].Text);
        Assert.Equal(ModelCellTone.Error, incompatible.Table.Rows[0].Cells[1].Tone);
    }

    [Fact]
    public async Task IncompatiblePrecedenceWinsOverUnknownBeforeCompile()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var site = entry.Project.Structure.Sites[0];
        var particle = entry.Project.Particles.First(candidate => candidate.Id != Mocassin.Core.Ids.ParticleId.Void).Id;
        var structural = template with
        {
            Id = ParameterizationId.New(),
            SiteEnergies = [new SiteEnergyValue(site.Id, particle, new EnergyEv(101))],
        };
        var malformed = template with { Id = ParameterizationId.New(), Name = "Malformed", ModelSignature = "ABC" };
        var project = entry.Project with { Parameterizations = [structural, malformed] };

        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project));

        Assert.False(workspace.IsCompiled);
        Assert.Equal(ParameterizationSignatureStatus.Incompatible, workspace.GetSignatureStatus(structural));
        Assert.Equal(ParameterizationSignatureStatus.Incompatible, workspace.GetSignatureStatus(malformed));
        Assert.All(workspace.Table.Rows, static row =>
        {
            Assert.Equal("Incompatible", row.Cells[1].Text);
            Assert.Equal(ModelCellTone.Error, row.Cells[1].Tone);
            Assert.Equal(ModelRowSeverity.Error, row.Severity);
        });
    }

    [Fact]
    public async Task CompileActionRunsOffThreadCancelsAndReportsFailuresWithoutMutation()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var project = entry.Project;
        var undo = entry.Session.Document.UndoStack.Length;
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            CompileHandler = (_, token) =>
            {
                started.TrySetResult(token);
                Task.Delay(Timeout.Infinite, token).GetAwaiter().GetResult();
                throw new InvalidOperationException("unreachable");
            },
        };
        using var cancelling = ParameterizationTestSupport.Create(entry, source);
        var task = cancelling.CompileCommand.ExecuteAsync(null);
        var compileToken = await started.Task;
        Assert.True(cancelling.IsCompiling);
        Assert.True(cancelling.CancelCompileCommand.CanExecute(null));

        cancelling.CancelCompileCommand.Execute(null);
        await task;

        Assert.True(compileToken.IsCancellationRequested);
        Assert.False(cancelling.IsCompiling);
        Assert.Equal("Cancelled.", cancelling.CompileStatusText);
        Assert.False(cancelling.IsCompiled);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.Same(project, entry.Project);

        var failureSource = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            CompileHandler = static (_, _) =>
                ParameterizationWorkspaceCompilation.Failed(
                [
                    new Diagnostic(
                        "CMP001",
                        DiagnosticSeverity.Error,
                        "Injected compiler failure.",
                        new ModelPath("model", Guid.Empty)),
                ]),
        };
        using var failing = ParameterizationTestSupport.Create(entry, failureSource);
        await failing.CompileCommand.ExecuteAsync(null);
        Assert.False(failing.IsCompiled);
        Assert.Equal("Compile failed.", failing.CompileStatusText);
        Assert.Contains("Injected compiler failure", failing.CompileDiagnosticsText, StringComparison.Ordinal);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.Same(project, entry.Project);
    }

    [Fact]
    public async Task CompileExceptionUsesRegisteredDiagnosticCodeWithoutMutation()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var project = entry.Project;
        var undo = entry.Session.Document.UndoStack.Length;
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource
        {
            CompileHandler = static (_, _) => throw new InvalidOperationException("Injected compiler exception."),
        };
        using var workspace = ParameterizationTestSupport.Create(entry, source);

        await workspace.CompileCommand.ExecuteAsync(null);

        Assert.False(workspace.IsCompiled);
        Assert.Equal("Compile failed.", workspace.CompileStatusText);
        var diagnostic = Assert.Single(workspace.CompileDiagnostics);
        Assert.Equal(Mocassin.Core.Project.ProjectDiagnosticCodes.InvalidDocument, diagnostic.Code);
        Assert.NotEqual("PRM000", diagnostic.Code);
        Assert.Contains("Injected compiler exception", workspace.CompileDiagnosticsText, StringComparison.Ordinal);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.Same(project, entry.Project);
    }

    [Fact]
    public async Task StaleBannerShowsDiffCountsAndOpensRebaseEntry()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var dialogs = new RecordingDialogService();
        using var workspace = ParameterizationTestSupport.Create(entry, dialogs: dialogs);
        await ParameterizationTestSupport.CompileAsync(workspace);
        ChangeCell(entry.Session, 0.05);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);

        Assert.True(detail.IsStale);
        Assert.True(detail.HasStaleDiff);
        Assert.Contains("matched", detail.StaleDiffText, StringComparison.Ordinal);
        Assert.Contains("added", detail.StaleDiffText, StringComparison.Ordinal);
        Assert.Contains("removed", detail.StaleDiffText, StringComparison.Ordinal);
        Assert.Contains(detail.StaleDiffText, detail.StaleBannerText, StringComparison.Ordinal);
        Assert.True(workspace.RebaseCommand.CanExecute(null));

        await workspace.RebaseCommand.ExecuteAsync(null);

        var request = Assert.Single(dialogs.RebaseRequests);
        Assert.Equal(template.Name, request.TemplateName);
        Assert.Equal(template.ModelSignature, request.OriginalSignature);
        Assert.Equal(workspace.CompiledModelSignature, request.TargetSignature);
        Assert.True(request.CanConfirm);
        Assert.Single(entry.Project.Parameterizations);
    }

    [Fact]
    public async Task ModelEditInvalidatesCompiledSessionWhileTemplateRenameValueEditAndSaveDoNot()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);

        detail.EditNameText = "Renamed template";
        var renamed = detail.Commit();
        Assert.Equal(EditApplyOutcome.Applied, renamed.Outcome);
        Assert.True(workspace.IsCompiled);
        Assert.Equal(ParameterizationSignatureStatus.Current, workspace.GetSignatureStatus(workspace.FindTemplate(template.Id)!));

        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        detail.SiteEnergies.SelectSite(site.Id.Value, oxygen, focus: false);
        Assert.True(detail.SiteEnergies.Matrix.Commit(detail.SiteEnergies.Matrix.Matrix.ActiveCell, "0.3").IsSuccess);
        Assert.True(workspace.IsCompiled);
        Assert.False(workspace.ModelChangedBannerVisible);

        entry.Session.Document.MarkSaved();
        entry.Session.EditCoordinator.NotifySaved();
        Assert.True(workspace.IsCompiled);
        Assert.Equal(ParameterizationSignatureStatus.Current, workspace.GetSignatureStatus(workspace.FindTemplate(template.Id)!));

        ChangeCell(entry.Session, 0.05);
        Assert.False(workspace.IsCompiled);
        Assert.True(workspace.ModelChangedBannerVisible);
        Assert.Equal(ParameterizationSignatureStatus.Unknown, workspace.GetSignatureStatus(workspace.FindTemplate(template.Id)!));
    }

    [Fact]
    public async Task IncompatibleStructuralAndMalformedSignatureTemplatesShowDiagnostics()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var site = entry.Project.Structure.Sites[0];
        var particle = entry.Project.Particles.First(candidate => candidate.Id != Mocassin.Core.Ids.ParticleId.Void).Id;
        var structural = template with
        {
            Id = ParameterizationId.New(),
            Name = "Structural",
            SiteEnergies = [new SiteEnergyValue(site.Id, particle, new EnergyEv(101))],
        };
        var malformed = template with
        {
            Id = ParameterizationId.New(),
            Name = "Malformed",
            ModelSignature = "short",
        };
        var project = entry.Project with { Parameterizations = [structural, malformed] };
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project));
        await ParameterizationTestSupport.CompileAsync(workspace);

        var structuralDetail = ParameterizationTestSupport.RequireDetail(workspace, structural.Id.Value);
        var malformedDetail = ParameterizationTestSupport.RequireDetail(workspace, malformed.Id.Value);

        Assert.True(structuralDetail.IsIncompatible);
        Assert.Contains("incompatible", structuralDetail.IncompatibleBannerText, StringComparison.OrdinalIgnoreCase);
        Assert.False(structuralDetail.CanRenameTemplate);
        Assert.False(workspace.CanEditTemplate(structural));
        Assert.Contains(
            structuralDetail.Completeness.Problems,
            problem => problem.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
        Assert.True(malformedDetail.IsIncompatible);
        Assert.Contains("incompatible", malformedDetail.IncompatibleBannerText, StringComparison.OrdinalIgnoreCase);
        Assert.False(workspace.CanEditTemplate(malformed));
        Assert.False(workspace.CanExecuteExportJson);
    }

    private static void ChangeCell(ProjectSession session, double delta)
    {
        var edit = session.EditCoordinator.Apply(
            "Change cell parameters",
            (editor, project) =>
            {
                var cell = project.Model.Structure.Cell;
                return editor.SetCellParameters(
                    project,
                    cell with
                    {
                        A = new LengthAngstrom(cell.A.Value + delta),
                        B = new LengthAngstrom(cell.B.Value + delta),
                        C = new LengthAngstrom(cell.C.Value + delta),
                    });
            });
        Assert.Equal(EditApplyOutcome.Applied, edit.Outcome);
    }
}
