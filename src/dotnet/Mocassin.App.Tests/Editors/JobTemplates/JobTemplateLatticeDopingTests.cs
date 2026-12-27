// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Lattice;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateLatticeDopingTests
{
    [Fact]
    public async Task LatticeFieldsValidateAndShowPositionsAndEnergyTableMemoryLabel()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        Assert.Equal("Compile to preview.", detail.PreviewStatus);
        await editor.CompileAsync();
        detail.RefreshPreview();
        Assert.Equal("864", detail.TotalPositionsText);
        Assert.Contains("bytes", detail.EstimatedEnergyTableMemoryText);
        Assert.Contains("Estimated energy-table memory", detail.EnergyTableMemoryLabel);
        Assert.Contains("Preview ready", detail.PreviewStatus);
        Assert.Equal("Neutral", detail.NeutralityText.Contains("not", StringComparison.OrdinalIgnoreCase) ? "Not neutral" : "Neutral");
        detail.LatticeA = "0";
        detail.RefreshPreview();
        Assert.Contains("JOB004", detail.PreviewError);
        Assert.Equal("—", detail.TotalPositionsText);
    }

    [Fact]
    public async Task DopingTablePreviewShowsRequestedAppliedAndChargeBalanceAndCommitOneUndo()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        await editor.CompileAsync();
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        detail.RefreshPreview();
        Assert.Single(detail.Dopings);
        Assert.Contains(detail.PreviewDiagnosticRows, row => row.Code == "JOB011");
        Assert.All(detail.PreviewDiagnosticRows, row => Assert.NotNull(row.Diagnostic.Path));
        var row = detail.Dopings[0];
        row.FractionText = "0.05";
        detail.RefreshPreview();
        Assert.Equal("Pending apply", detail.PreviewPendingApplyText);
        Assert.StartsWith("ΔQ", detail.Dopings[0].ChargeContributionText);
        Assert.NotEqual("—", detail.Dopings[0].NeutralityContributionText);
        Assert.All(detail.PreviewDiagnosticRows, diagnostic =>
            Assert.Equal(config.Id.Value, diagnostic.Diagnostic.Path?.ObjectId));
        Assert.True(row.AppliedPrimary > 0);
        var undo = entry.Session.Document.UndoStack.Length;
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Equal(0.05, entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0].Dopings!.Value[0].Fraction);
    }

    [Fact]
    public async Task InvalidDopingFractionShowsJob005AndPreventsCommit()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var config = template.Collections!.Value[0].Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        detail.Dopings[0].FractionText = "2";
        detail.RefreshPreview();
        Assert.Contains("JOB005", detail.PreviewError);
        var undo = entry.Session.Document.UndoStack.Length;
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
        Assert.Contains("JOB005", detail.ErrorMessage);
    }


    [Fact]
    public async Task ImpossibleDopingShowsJob012NoPartialAndRemapsDiagnosticsToConfig()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        var primary = entry.Project.Find(DopingId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d9c07")))!;
        var consume = new Doping(
            DopingId.New(),
            "Consume oxygen",
            1,
            OccupationExchangeId.Create(Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d9c06")),
            null,
            ChargeCompensation: false);
        var impossibleConfig = config with
        {
            Dopings =
            [
                new DopingValue(consume.Id, 1.0),
                new DopingValue(primary.Id, 0.01),
            ],
        };
        var project = entry.Project with
        {
            Model = entry.Project.Model with { Dopings = [consume, primary with { Priority = 2 }] },
            JobTemplates =
            [
                template with
                {
                    Collections =
                    [
                        collection with
                        {
                            Configs = [impossibleConfig, .. collection.Configs!.Value.Skip(1)],
                        },
                        .. template.Collections!.Value.Skip(1),
                    ],
                },
            ],
        };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        await editor.CompileAsync();
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        detail.RefreshPreview();
        Assert.Contains(detail.PreviewDiagnosticRows, row => row.Code == "JOB012");
        Assert.All(detail.PreviewDiagnosticRows.Where(row => row.Code == "JOB012"), row =>
            Assert.Equal(config.Id.Value, row.Diagnostic.Path?.ObjectId));
        Assert.Equal("—", detail.ChargeBeforeText);
        Assert.Equal("—", detail.ChargeAfterText);
        Assert.All(detail.Dopings, row => Assert.Equal(0, row.AppliedPrimary));
    }


    [Fact]
    public async Task ConfigPreviewIsBlockedInRecoveryMode()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] };
        var source = new ScriptedJobTemplatePreviewSource(JobTemplateTestSupport.RealSource());
        var session = JobTemplateTestSupport.Standalone(
            entry.Project with { JobTemplates = [template, invalid] },
            entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var editor = JobTemplateTestSupport.Editor(session, source);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        detail.RefreshPreview();
        Assert.Contains("Recovery mode", detail.PreviewStatus, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("—", detail.TotalPositionsText);
        Assert.Equal("—", detail.EstimatedEnergyTableMemoryText);
        Assert.Equal("—", detail.ChargeBeforeText);
        Assert.Equal(0, source.ConfigPreviewCallCount);
    }

    [Fact]
    public async Task AddRemoveDopingRowsStageWithConfigFormAndCommitOneUndo()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var config = template.Collections!.Value[0].Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        detail.SelectedDoping = detail.Dopings[0];
        detail.RemoveDopingCommand.Execute(null);
        Assert.Empty(detail.Dopings);
        Assert.NotEmpty(detail.DopingOptions);
        detail.SelectedDopingToAdd = detail.DopingOptions[0];
        detail.AddDopingCommand.Execute(null);
        Assert.Single(detail.Dopings);
        var undo = entry.Session.Document.UndoStack.Length;
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        Assert.Single(entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0].Dopings!.Value);
    }
}
