// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;
using System.Collections.Immutable;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.Views.Documents;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Ids;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateFormTests
{
    [Fact]
    public async Task SettingsFormsUseExpressionsBlankInheritAndPreserveExplicitZeroAndFlagsNone()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.Settings.TemperatureText = "2 * 400";
        detail.Settings.TargetMcspText = string.Empty;
        detail.Settings.MinSuccessRateText = "0";
        detail.Settings.OverrideFlags = true;
        detail.Settings.FlagNoSaving = false;
        detail.Settings.FlagUseFastExp = true;
        Assert.True(detail.CanApply);
        detail.ApplyActionCommand.Execute(null);
        var committed = entry.Project.JobTemplates[0].Collections!.Value[0];
        Assert.Equal(800, committed.BaseSettings!.TemperatureK);
        Assert.Null(committed.BaseSettings.TargetMcsp);
        Assert.Equal(0, committed.BaseSettings.MinSuccessRate);
        Assert.Equal(ExecutionFlags.UseFastExp, committed.BaseSettings.Flags);
    }

    [Fact]
    public async Task InheritedHintsRefreshFromSimulationBaseAndOverride()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        Assert.Contains("773", detail.Settings.TemperatureInheritedText);
        detail.Settings.TemperatureText = "900";
        detail.ApplyActionCommand.Execute(null);
        detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        detail.Settings.TargetMcspText = "222";
        detail.ApplyActionCommand.Execute(null);
        var committed = entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0];
        Assert.Equal(900, committed.Overrides!.TemperatureK);
        Assert.Equal(222, committed.Overrides.TargetMcsp);
    }

    [Fact]
    public async Task InstructionIsMultilineHelpExplainsLimitationAndEmptyBecomesInherit()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0] with { BaseSettings = new JobSettings { Instruction = "inherited" } };
        var project = entry.Project with
        {
            JobTemplates = [template with { Collections = [collection, template.Collections!.Value[1]] }],
        };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        using var editor2 = JobTemplateTestSupport.Editor(session);
        var config = collection.Configs!.Value[0];
        Assert.True(editor2.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor2.Detail);
        Assert.Contains("cannot override", detail.Settings.InstructionHelpText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("inherited", detail.Settings.InstructionInheritedText);
        detail.Settings.Instruction = string.Empty;
        detail.Settings.TemperatureText = "750";
        detail.ApplyActionCommand.Execute(null);
        var committed = session.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0];
        Assert.Null(committed.Overrides!.Instruction);
    }

    [Fact]
    public async Task ExtensionsAreReadOnlyPreservedOnApply()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var extension = new JobExtension("mmcfe", System.Text.Json.JsonElement.Parse("{\"alphaCount\":5}"));
        var modified = projectWithCollection(entry.Project, template, collection with
        {
            BaseSettings = new JobSettings { Extensions = [extension] },
        });
        var session = JobTemplateTestSupport.Standalone(modified, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        Assert.Equal("1 configured", detail.Settings.ExtensionsSummary);
        detail.Settings.TemperatureText = "810";
        detail.ApplyActionCommand.Execute(null);
        var committed = session.Project.JobTemplates[0].Collections!.Value[0].BaseSettings!;
        Assert.Single(committed.Extensions!.Value);
        Assert.Equal("mmcfe", committed.Extensions!.Value[0].Id);
    }

    [Fact]
    public async Task KindMismatchCollectionListsIncompatibleConfigsAndStagedClearCommitsAtomically()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        var mmc = new MetropolisSimulation { Id = Mocassin.Core.Ids.SimulationId.New(), Name = "MMC", TransitionIds = [] };
        var project = entry.Project with
        {
            Model = entry.Project.Model with
            {
                Simulations = [.. entry.Project.Model.Simulations, mmc],
            },
            JobTemplates =
            [
                template with
                {
                    Collections =
                    [
                        collection with
                        {
                            Configs =
                            [
                                config with { Overrides = new JobSettings { PreRunMcsp = 200 } },
                                collection.Configs!.Value[1],
                            ],
                        },
                        template.Collections!.Value[1],
                    ],
                },
            ],
        };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.SelectedSimulation = detail.SimulationOptions.Single(option => option.Id == mmc.Id);
        Assert.True(detail.HasIncompatibleConfigs);
        Assert.Contains(config.Name, detail.IncompatibleConfigs);
        Assert.False(detail.CanApply);
        detail.ClearIncompatibleConfigOverridesCommand.Execute(null);
        Assert.True(detail.CanApply);
        detail.ApplyActionCommand.Execute(null);
        var committed = session.Project.JobTemplates[0].Collections!.Value[0];
        Assert.Equal(mmc.Id, committed.SimulationId);
        Assert.Null(committed.Configs!.Value[0].Overrides);
    }


    [Fact]
    public async Task NewTemplateFormDisablesApplyWithoutSimulationAndSimulationPickerShowsKind()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var emptySimulations = entry.Project with
        {
            Model = entry.Project.Model with { Simulations = [] },
            JobTemplates = [],
        };
        var emptySession = JobTemplateTestSupport.Standalone(emptySimulations, entry.Path);
        using (var emptyEditor = JobTemplateTestSupport.Editor(emptySession))
        {
            emptyEditor.NewTemplateCommand.Execute(null);
            var form = Assert.IsType<JobTemplateNewTemplateViewModel>(emptyEditor.Detail);
            Assert.Empty(form.SimulationOptions);
            Assert.Null(form.SelectedSimulation);
            Assert.False(form.CanApply);
            Assert.False(form.ApplyActionCommand.CanExecute(null));
        }

        var mmc = new MetropolisSimulation { Id = SimulationId.New(), Name = "MMC run", TransitionIds = [] };
        var withTwoKinds = entry.Project with
        {
            Model = entry.Project.Model with { Simulations = [.. entry.Project.Model.Simulations, mmc] },
        };
        var session = await Revalidated(withTwoKinds, entry.Path);
        using var editor = JobTemplateTestSupport.Editor(session);
        editor.NewTemplateCommand.Execute(null);
        var picker = Assert.IsType<JobTemplateNewTemplateViewModel>(editor.Detail);
        Assert.Contains(picker.SimulationOptions, option => option.Kind == SimulationKind.Kmc);
        Assert.Contains(picker.SimulationOptions, option => option.Kind == SimulationKind.Mmc && option.Name == "MMC run");
    }

    [Fact]
    public async Task UncheckingFixedNormalizationClearsAndCommitsInheritForCollectionAndConfigPreview()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];

        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var collectionDetail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        collectionDetail.Settings.UseFixedNormalization = true;
        collectionDetail.Settings.NormalizationEnergyText = "1.25";
        collectionDetail.ApplyActionCommand.Execute(null);
        var committedCollection = entry.Project.JobTemplates[0].Collections!.Value[0];
        Assert.Equal(1.25, committedCollection.BaseSettings!.NormalizationEnergyEv);

        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        collectionDetail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        collectionDetail.Settings.UseFixedNormalization = false;
        Assert.Equal(string.Empty, collectionDetail.Settings.NormalizationEnergyText);
        collectionDetail.Settings.NormalizationEnergyText = "9";
        collectionDetail.ApplyActionCommand.Execute(null);
        committedCollection = entry.Project.JobTemplates[0].Collections!.Value[0];
        Assert.Null(committedCollection.BaseSettings!.NormalizationEnergyEv);
        Assert.Null(
            editor.Source.ResolveSettingsHints(editor.ProjectSnapshot, committedCollection, null)
                .Effective.NormalizationEnergyEv);

        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var configDetail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        configDetail.Settings.UseFixedNormalization = true;
        configDetail.Settings.NormalizationEnergyText = "2";
        configDetail.ApplyActionCommand.Execute(null);
        var committedConfig = entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0];
        Assert.Equal(2, committedConfig.Overrides!.NormalizationEnergyEv);

        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        configDetail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        configDetail.Settings.UseFixedNormalization = false;
        Assert.Equal(string.Empty, configDetail.Settings.NormalizationEnergyText);
        configDetail.ApplyActionCommand.Execute(null);
        committedCollection = entry.Project.JobTemplates[0].Collections!.Value[0];
        committedConfig = committedCollection.Configs!.Value[0];
        Assert.Null(committedConfig.Overrides?.NormalizationEnergyEv);
        Assert.Null(
            editor.Source.ResolveSettingsHints(editor.ProjectSnapshot, committedCollection, committedConfig)
                .Effective.NormalizationEnergyEv);

        await editor.CompileAsync();
        Assert.NotNull(editor.Compilation);
        configDetail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        configDetail.RefreshPreview();
        Assert.Contains("Preview ready", configDetail.PreviewStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FlagsOverrideToggleDistinguishesInheritFromExplicitNoneRoundTrip()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.Settings.OverrideFlags = true;
        detail.Settings.FlagNoSaving = false;
        detail.Settings.FlagUseFastExp = false;
        detail.ApplyActionCommand.Execute(null);
        var committed = entry.Project.JobTemplates[0].Collections!.Value[0].BaseSettings!;
        Assert.True(committed.Flags.HasValue);
        Assert.Equal(ExecutionFlags.None, committed.Flags.Value);
        Assert.Equal(773d, committed.TemperatureK);

        detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        Assert.True(detail.Settings.OverrideFlags);
        detail.Settings.OverrideFlags = false;
        detail.ApplyActionCommand.Execute(null);
        committed = entry.Project.JobTemplates[0].Collections!.Value[0].BaseSettings!;
        Assert.Null(committed.Flags);
        Assert.Equal(773d, committed.TemperatureK);
    }

    [Fact]
    public async Task ConfigOverridesAndCollectionBaseSettingsStageApplyOneUndoAndRevert()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var config = template.Collections!.Value[0].Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        detail.EditNameText = "Staged only";
        detail.Settings.TargetMcspText = "321";
        var undoBefore = entry.Session.Document.UndoStack.Length;
        detail.RevertActionCommand.Execute(null);
        Assert.Equal(undoBefore, entry.Session.Document.UndoStack.Length);
        Assert.Equal(config.Name, detail.EditNameText);
        Assert.Equal("150", detail.Settings.TargetMcspText);

        detail.EditNameText = "Committed rename";
        detail.Settings.TargetMcspText = "321";
        detail.ApplyActionCommand.Execute(null);
        Assert.Equal(undoBefore + 1, entry.Session.Document.UndoStack.Length);
        var committed = entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0];
        Assert.Equal("Committed rename", committed.Name);
        Assert.Equal(321, committed.Overrides!.TargetMcsp);
    }

    [Fact]
    public async Task NewConfigAddsDefaultLatticeOneUndoSelectsAndFocusesName()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var before = collection.Configs!.Value.Length;
        var undo = entry.Session.Document.UndoStack.Length;
        editor.AddCommand.Execute(null);
        var committed = entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value;
        Assert.Equal(before + 1, committed.Length);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        var created = committed[^1];
        Assert.Equal(new LatticeRequest(10, 10, 10), created.Lattice);
        Assert.Equal(JobTemplateNodeRef.Config(created.Id), editor.SelectedNode);
        Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
    }


    [Fact]
    public async Task ExtensionsAreReadOnlyPreservedAndClearRepairRemovesJOB018Layer()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var validExtension = new JobExtension("mmcfe", System.Text.Json.JsonElement.Parse("{\"alphaCount\":5}"));
        var invalidExtensions = ImmutableArray.Create<JobExtension>(validExtension, null!);
        var modified = projectWithCollection(entry.Project, template, collection with
        {
            BaseSettings = new JobSettings { Extensions = invalidExtensions },
        });
        var session = JobTemplateTestSupport.Standalone(modified, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        Assert.Contains("2 configured", detail.Settings.ExtensionsSummary, StringComparison.Ordinal);
        Assert.Contains("1 null/invalid", detail.Settings.ExtensionsSummary, StringComparison.Ordinal);
        Assert.True(detail.Settings.HasExtensionsDiagnostics);
        Assert.Contains("JOB018", detail.Settings.ExtensionsDiagnosticsText, StringComparison.Ordinal);
        Assert.True(detail.Settings.ClearExtensionsCommand.CanExecute(null));
        var undoBefore = session.Document.UndoStack.Length;

        detail.ApplyActionCommand.Execute(null);
        Assert.False(editor.RecoverySessionHasChanges);
        Assert.Contains("JOB018", detail.LocalError, StringComparison.Ordinal);
        Assert.Equal(undoBefore, session.Document.UndoStack.Length);

        detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        detail.Settings.ClearExtensionsCommand.Execute(null);
        Assert.Contains("Clear extensions staged", detail.Settings.ExtensionsSummary, StringComparison.Ordinal);
        Assert.False(detail.Settings.HasExtensionsDiagnostics);
        detail.ApplyActionCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Equal(undoBefore + 1, session.Document.UndoStack.Length);
        var committedLayer = session.Project.JobTemplates[0].Collections!.Value[0].BaseSettings;
        Assert.True(committedLayer is null || committedLayer.Extensions is null);
        await session.ValidationCoordinator.RevalidateAsync();
        Assert.DoesNotContain(
            session.ValidationCoordinator.Diagnostics,
            static diagnostic => diagnostic.Code == "JOB018");

        var readOnly = Mocassin.App.ViewModels.Projects.ProjectSession.CreateStandalone(
            modified,
            entry.Path,
            isReadOnly: true);
        await readOnly.ValidationCoordinator.RevalidateAsync();
        using var readOnlyEditor = JobTemplateTestSupport.Editor(readOnly);
        Assert.True(readOnlyEditor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var readOnlyDetail = Assert.IsType<JobTemplateCollectionDetailViewModel>(readOnlyEditor.Detail);
        Assert.Contains("1 null/invalid", readOnlyDetail.Settings.ExtensionsSummary, StringComparison.Ordinal);
        Assert.True(readOnlyDetail.Settings.HasExtensionsDiagnostics);
        Assert.False(readOnlyDetail.Settings.ClearExtensionsCommand.CanExecute(null));
    }

    [Fact]
    public async Task ClearExtensionsRepairAppliesToConfigurationOverrides()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        var duplicate = new JobExtension("dup", System.Text.Json.JsonElement.Parse("{}"));
        var invalid = config with
        {
            Overrides = new JobSettings { Extensions = [duplicate, duplicate] },
        };
        var modified = entry.Project with
        {
            JobTemplates =
            [
                template with
                {
                    Collections =
                    [
                        collection with { Configs = [invalid, .. collection.Configs!.Value.Skip(1)] },
                        .. template.Collections!.Value.Skip(1),
                    ],
                },
            ],
        };
        var session = JobTemplateTestSupport.Standalone(modified, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        Assert.Contains("JOB018", detail.Settings.ExtensionsDiagnosticsText, StringComparison.Ordinal);
        detail.ApplyActionCommand.Execute(null);
        Assert.Contains("JOB018", detail.ErrorMessage);
        Assert.False(editor.RecoverySessionHasChanges);
        detail.Settings.ClearExtensionsCommand.Execute(null);
        detail.ApplyActionCommand.Execute(null);
        var undo = session.Document.UndoStack.Length;
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Equal(undo + 1, session.Document.UndoStack.Length);
        var committed = session.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0];
        Assert.True(committed.Overrides is null || committed.Overrides.Extensions is null);
    }

    [Fact]
    public async Task KindMismatchShowsJob015RepairClearsStagedFieldsAndBlocksApplyUntilConfigsRepair()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        var mmc = new MetropolisSimulation { Id = SimulationId.New(), Name = "MMC", TransitionIds = [] };
        var project = entry.Project with
        {
            Model = entry.Project.Model with { Simulations = [.. entry.Project.Model.Simulations, mmc] },
            JobTemplates =
            [
                template with
                {
                    Collections =
                    [
                        collection with
                        {
                            SimulationId = mmc.Id,
                            Configs =
                            [
                                config with { Overrides = new JobSettings { PreRunMcsp = 200 } },
                                .. collection.Configs!.Value.Skip(1),
                            ],
                        },
                        .. template.Collections!.Value.Skip(1),
                    ],
                },
            ],
        };
        var session = JobTemplateTestSupport.Standalone(project, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
        var collectionDetail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
        var row = Assert.Single(collectionDetail.IncompatibleConfigRows);
        Assert.Equal(config.Id, row.Id);
        Assert.Contains("preRunMcsp", row.Fields, StringComparison.Ordinal);
        collectionDetail.OpenConfigCommand.Execute(config.Id);
        var detail = Assert.IsType<JobTemplateConfigDetailViewModel>(editor.Detail);
        Assert.True(detail.Settings.HasIncompatibleFields);
        Assert.Contains("preRunMcsp", detail.Settings.IncompatibleFieldsSummary, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
        var undo = session.Document.UndoStack.Length;
        detail.ApplyActionCommand.Execute(null);
        Assert.Contains("JOB015", detail.ErrorMessage);
        Assert.False(editor.RecoverySessionHasChanges);
        detail.ClearIncompatibleFieldsCommand.Execute(null);
        Assert.False(detail.Settings.HasIncompatibleFields);
        Assert.True(detail.CanApply);
        detail.ApplyActionCommand.Execute(null);
        Assert.True(editor.RecoverySessionHasChanges);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.Equal(undo + 1, session.Document.UndoStack.Length);
        Assert.Null(session.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0].Overrides);
    }

    [Fact]
    public async Task NewFormsRevertDiscardsStagedFieldsAndClosesForm()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        editor.NewTemplateCommand.Execute(null);
        var templateForm = Assert.IsType<JobTemplateNewTemplateViewModel>(editor.Detail);
        templateForm.EditNameText = "Staged template";
        templateForm.LatticeA = "4";
        templateForm.RevertActionCommand.Execute(null);
        Assert.Null(editor.Detail);
        editor.NewTemplateCommand.Execute(null);
        var reopened = Assert.IsType<JobTemplateNewTemplateViewModel>(editor.Detail);
        Assert.NotEqual("Staged template", reopened.EditNameText);
        Assert.Equal("10", reopened.LatticeA);
        Assert.True(reopened.CanApply);

        var template = entry.Project.JobTemplates[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        editor.AddCommand.Execute(null);
        var collectionForm = Assert.IsType<JobTemplateNewCollectionViewModel>(editor.Detail);
        collectionForm.EditNameText = "Staged collection";
        collectionForm.ConfigName = "Staged config";
        collectionForm.LatticeA = "4";
        collectionForm.RevertActionCommand.Execute(null);
        Assert.Null(editor.Detail);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
        editor.AddCommand.Execute(null);
        var reopenedCollection = Assert.IsType<JobTemplateNewCollectionViewModel>(editor.Detail);
        Assert.NotEqual("Staged collection", reopenedCollection.EditNameText);
        Assert.Equal("Default", reopenedCollection.ConfigName);
        Assert.Equal("10", reopenedCollection.LatticeA);
        Assert.True(reopenedCollection.CanApply);
    }

    [Fact]
    public async Task RecoveryModeDisablesNewTemplateAndDuplicateCommands()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        var invalid = new JobTemplate(JobTemplateId.New(), "Invalid") { Collections = [] };
        var session = JobTemplateTestSupport.Standalone(entry.Project with { JobTemplates = [invalid] }, entry.Path);
        await session.ValidationCoordinator.RevalidateAsync();
        using var editor = JobTemplateTestSupport.Editor(session);
        Assert.True(editor.IsRecoveryMode);
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(invalid.Id)));
        Assert.False(editor.NewTemplateCommand.CanExecute(null));
        Assert.False(editor.DuplicateCommand.CanExecute(null));
        editor.StageRemoveInvalidCommand.Execute(null);
        await editor.ApplyRecoveryCommand.ExecuteAsync(null);
        Assert.False(editor.IsRecoveryMode);
        Assert.True(editor.NewTemplateCommand.CanExecute(null));
    }

    [Fact]
    public Task InstructionIsMultilineAndPlainEnterDoesNotSubmit() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                var collection = template.Collections!.Value[0];
                Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
                var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
                detail.Settings.Instruction = "line 1";
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var instruction = view.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Template instruction override");
                    Assert.True(instruction.AcceptsReturn);
                    var plainHandled = false;
                    instruction.AddHandler(
                        InputElement.KeyDownEvent,
                        (_, args) => plainHandled = args.Handled,
                        RoutingStrategies.Bubble);
                    instruction.Focus();
                    HeadlessSession.Pump(window);
                    var undo = entry.Session.Document.UndoStack.Length;
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.False(plainHandled);
                    Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
                    Assert.NotNull(editor.Detail);
                    Assert.Contains("\n", instruction.Text ?? string.Empty);

                    window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
                    var committedInstruction = entry.Project.JobTemplates[0].Collections!.Value[0].BaseSettings!.Instruction;
                    Assert.NotNull(committedInstruction);
                    Assert.Contains("\n", committedInstruction, StringComparison.Ordinal);
                    Assert.Contains("line 1", committedInstruction, StringComparison.Ordinal);
                }
                finally
                {
                    window.Close();
                }
            });

    private static async Task<Mocassin.App.ViewModels.Projects.ProjectSession> Revalidated(
        Mocassin.Core.Project.Project project,
        string path)
    {
        var session = JobTemplateTestSupport.Standalone(project, path);
        await session.ValidationCoordinator.RevalidateAsync();
        return session;
    }

    private static Mocassin.Core.Project.Project projectWithCollection(
        Mocassin.Core.Project.Project project,
        JobTemplate template,
        JobCollection collection)
    {
        var collections = template.Collections!.Value.ToBuilder();
        collections[0] = collection;
        return project with
        {
            JobTemplates = [template with { Collections = collections.ToImmutable() }, .. project.JobTemplates.Skip(1)],
        };
    }
}
