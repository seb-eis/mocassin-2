// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.JobTemplates;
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
