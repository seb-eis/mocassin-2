// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Dialogs.Requests;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.Views.Editors.Parameterization;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using Mocassin.Core.Units;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.Tests.Editors.Parameterization;

/// <summary>
/// Pins the completeness and quality panel: counts, fill-with-defaults preconditions/one undo, report export,
/// merged problems navigation, project-level/build-template filtering, compile-needed state, and compiled warnings.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParameterizationCompletenessPanelTests
{
    [Fact]
    public async Task QualityPanelCountsSetsRulesUnsetZeroFrequencyRangeChiralStatusAndSignature()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var panel = detail.Completeness;
        var summary = Assert.IsType<ParameterizationSummary>(panel.Report!.Summary);

        Assert.Contains($"Stable pairs {summary.StablePairTableCount}", panel.SetsRulesText, StringComparison.Ordinal);
        Assert.Contains($"groups {summary.GroupTableCount}", panel.SetsRulesText, StringComparison.Ordinal);
        Assert.Contains($"{summary.UnsetValueCount} unset of {summary.RequiredSlotCount} required", panel.UnsetText, StringComparison.Ordinal);
        Assert.Contains($"Pair {panel.Report.ExplicitZeroPairCount}", panel.ExplicitZeroText, StringComparison.Ordinal);
        Assert.Contains($"site {panel.Report.ExplicitZeroSiteCount}", panel.ExplicitZeroText, StringComparison.Ordinal);
        Assert.Contains("chiral pair table", panel.ChiralLinkageText, StringComparison.Ordinal);
        Assert.Contains("mirrored conflict", panel.ChiralLinkageText, StringComparison.Ordinal);
        Assert.DoesNotContain("—", panel.ChiralLinkageText, StringComparison.Ordinal);
        Assert.Equal("Current", panel.SignatureStatusText);
        Assert.True(panel.IsCompiled);
        Assert.Equal(string.Empty, panel.CompileNeededText);
        static string Frequency(double? value) => value is null ? "—" : $"{value.Value:G} Hz";
        Assert.Equal(
            $"{Frequency(summary.EffectiveFrequencyMinimumHz)} / {Frequency(summary.EffectiveFrequencyMedianHz)} / {Frequency(summary.EffectiveFrequencyMaximumHz)}",
            panel.FrequencyRangeText);
        Assert.True(panel.FillUnsetDefaultsCommand.CanExecute(null));
    }

    [Fact]
    public async Task FillUnsetWithDefaultsIsOneUndoAndRefusesStaleReadOnlyWarningsAndLimits()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var workspace = ParameterizationTestSupport.Create(entry);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var panel = detail.Completeness;
        var undo = entry.Session.Document.UndoStack.Length;

        await panel.FillUnsetDefaultsCommand.ExecuteAsync(null);
        Assert.Equal(undo + 1, entry.Session.Document.UndoStack.Length);
        var filled = workspace.FindTemplate(template.Id)!;
        var originalPairKeys = template.StablePairSets.Concat(template.UnstablePairSets)
            .SelectMany(set => set.Entries.Select(entryValue => (set.EnergyId, entryValue.CenterParticleId, entryValue.PartnerParticleId)))
            .ToHashSet();
        var originalGroupKeys = template.GroupSets
            .SelectMany(set => set.Entries.Select(entryValue => (set.ClusterEnergyId, string.Join('/', entryValue.OccupationParticleIds.Select(static id => id.Value)))))
            .ToHashSet();
        var addedPairs = filled.StablePairSets.Concat(filled.UnstablePairSets)
            .SelectMany(set => set.Entries.Select(entryValue => (set.EnergyId, entryValue)))
            .Where(item => !originalPairKeys.Contains((item.EnergyId, item.entryValue.CenterParticleId, item.entryValue.PartnerParticleId)))
            .ToArray();
        Assert.NotEmpty(addedPairs);
        Assert.All(addedPairs, item => Assert.Equal(0.0, item.entryValue.Energy.Value));
        var addedGroups = filled.GroupSets
            .SelectMany(set => set.Entries.Select(entryValue => (set.ClusterEnergyId, entryValue)))
            .Where(item => !originalGroupKeys.Contains((item.ClusterEnergyId, string.Join('/', item.entryValue.OccupationParticleIds.Select(static id => id.Value)))))
            .ToArray();
        Assert.NotEmpty(addedGroups);
        Assert.All(addedGroups, item => Assert.Equal(0.0, item.entryValue.Energy.Value));
        Assert.Equal(0, panel.Report!.Summary!.UnsetValueCount);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);

        var cell = entry.Project.Model.Structure.Cell;
        entry.Session.EditCoordinator.Apply(
            "Change model",
            (editor, project) => editor.SetCellParameters(
                project,
                cell with
                {
                    A = new LengthAngstrom(cell.A.Value + 0.05),
                    B = new LengthAngstrom(cell.B.Value + 0.05),
                    C = new LengthAngstrom(cell.C.Value + 0.05),
                }));
        await ParameterizationTestSupport.CompileAsync(workspace);
        Assert.True(detail.IsStale);
        Assert.False(panel.CanFillDefaults);
        Assert.False(panel.FillUnsetDefaultsCommand.CanExecute(null));

        var readOnlyEntry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using var readOnly = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(readOnlyEntry.Project, isReadOnly: true));
        await ParameterizationTestSupport.CompileAsync(readOnly);
        var readOnlyTemplate = Assert.Single(readOnlyEntry.Project.Parameterizations);
        var readOnlyDetail = ParameterizationTestSupport.RequireDetail(readOnly, readOnlyTemplate.Id.Value);
        Assert.False(readOnlyDetail.Completeness.CanFillDefaults);
        Assert.False(readOnlyDetail.Completeness.FillUnsetDefaultsCommand.CanExecute(null));

        var warningEntry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var warningTemplate = Assert.Single(warningEntry.Project.Parameterizations);
        var site = warningEntry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var particle = warningEntry.Project.Particles.Single(candidate => candidate.Name == "Ce4+").Id;
        var forbidden = warningTemplate with
        {
            SiteEnergies = [.. warningTemplate.SiteEnergies, new SiteEnergyValue(site.Id, particle, new EnergyEv(0.3))],
        };
        var warningProject = warningEntry.Project with { Parameterizations = [forbidden] };
        var warningStandalone = ParameterizationTestSupport.Standalone(warningProject);
        using var warningWorkspace = ParameterizationTestSupport.Create(warningStandalone);
        await ParameterizationTestSupport.CompileAsync(warningWorkspace);
        var warningDetail = ParameterizationTestSupport.RequireDetail(warningWorkspace, forbidden.Id.Value);
        var warningUndo = warningStandalone.Session.Document.UndoStack.Length;
        await warningDetail.Completeness.FillUnsetDefaultsCommand.ExecuteAsync(null);
        Assert.Equal(warningUndo, warningStandalone.Session.Document.UndoStack.Length);
        Assert.NotNull(warningDetail.Completeness.StatusMessage);
        Assert.DoesNotContain(
            "Filled",
            warningDetail.Completeness.StatusMessage!,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportReportWritesDeterministicContentAndIsAllowedReadOnly()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var storage = new FakeStorageService { SavePath = "/virtual/report.md" };
        using var workspace = ParameterizationTestSupport.Create(entry, storage: storage);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var undo = entry.Session.Document.UndoStack.Length;

        await detail.Completeness.ExportReportCommand.ExecuteAsync(null);
        var first = storage.Files[storage.SavePath];
        await detail.Completeness.ExportReportCommand.ExecuteAsync(null);
        var second = storage.Files[storage.SavePath];

        Assert.Equal(first, second);
        Assert.Contains(template.Name, first, StringComparison.Ordinal);
        Assert.Contains(template.Id.Value.ToString("D"), first, StringComparison.Ordinal);
        Assert.Contains("Signature status: Current", first, StringComparison.Ordinal);
        Assert.Contains(
            $"Compiled model signature: `{workspace.CompiledModelSignature}`",
            first,
            StringComparison.Ordinal);
        Assert.Contains("Diff summary:", first, StringComparison.Ordinal);
        Assert.Contains("matched", first, StringComparison.Ordinal);
        Assert.Contains("## Completeness", first, StringComparison.Ordinal);
        Assert.Contains("- Mirrored pair conflicts:", first, StringComparison.Ordinal);
        Assert.Contains("## Kinetic frequency distribution", first, StringComparison.Ordinal);
        Assert.Contains("- Histogram ", first, StringComparison.Ordinal);
        Assert.Contains("## Diagnostics", first, StringComparison.Ordinal);
        Assert.Equal(undo, entry.Session.Document.UndoStack.Length);

        var readOnlyEntry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var readOnlyStorage = new FakeStorageService { SavePath = "/virtual/readonly-report.md" };
        using var readOnly = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(readOnlyEntry.Project, isReadOnly: true),
            storage: readOnlyStorage);
        await ParameterizationTestSupport.CompileAsync(readOnly);
        var readOnlyTemplate = Assert.Single(readOnlyEntry.Project.Parameterizations);
        var readOnlyDetail = ParameterizationTestSupport.RequireDetail(readOnly, readOnlyTemplate.Id.Value);
        await readOnlyDetail.Completeness.ExportReportCommand.ExecuteAsync(null);
        Assert.Contains(readOnlyTemplate.Name, readOnlyStorage.Files[readOnlyStorage.SavePath], StringComparison.Ordinal);

        var frequencyEntry = await ParameterizationTestSupport.LoadCeriaKmcAsync();
        var frequencyStorage = new FakeStorageService { SavePath = "/virtual/frequency-report.md" };
        using var frequencyWorkspace = ParameterizationTestSupport.Create(frequencyEntry, storage: frequencyStorage);
        await ParameterizationTestSupport.CompileAsync(frequencyWorkspace);
        await ParameterizationTestSupport.AddAsync(frequencyWorkspace);
        var frequencyTemplate = frequencyWorkspace.SelectedTemplate!;
        var frequencyDetail = ParameterizationTestSupport.RequireDetail(frequencyWorkspace, frequencyTemplate.Id.Value);
        await frequencyDetail.Completeness.ExportReportCommand.ExecuteAsync(null);
        var frequencyReport = frequencyStorage.Files[frequencyStorage.SavePath];
        var nonEmptyBucket = frequencyDetail.Completeness.Report!.FrequencyDistribution.Histogram
            .First(candidate => candidate.Count > 0);
        Assert.Contains(
            $"Histogram {nonEmptyBucket.Label}: {nonEmptyBucket.Count}",
            frequencyReport,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowProblemsListsCompiledAndStructuralDiagnosticsAndNavigates()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
        var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
        var invalid = template with
        {
            SiteEnergies = [new SiteEnergyValue(site.Id, oxygen, new EnergyEv(101))],
        };
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(entry.Project with { Parameterizations = [invalid] }));
        await ParameterizationTestSupport.CompileAsync(workspace);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, invalid.Id.Value);
        var panel = detail.Completeness;
        Assert.False(panel.ShowProblems);

        panel.ShowProblemsCommand.Execute(null);

        Assert.True(panel.ShowProblems);
        Assert.NotEmpty(panel.Problems);
        Assert.Contains(panel.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
        var problem = panel.Problems.First(candidate => candidate.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
        panel.NavigateProblemCommand.Execute(problem);
        Assert.Equal(ParameterizationSectionKind.SiteEnergies, detail.SelectedSectionKind);
    }

    [Fact]
    public async Task ShowProblemsIncludesProjectLevelPrm010AndProj020AndDistinguishesOpenProblems()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var duplicate = template with { Id = ParameterizationId.New(), Name = "Duplicate name" };
        var sibling = template with { Id = ParameterizationId.New(), Name = "Duplicate name" };
        var unnamed = template with { Id = ParameterizationId.New(), Name = " " };
        var project = entry.Project with { Parameterizations = [duplicate, sibling, unnamed] };
        var opened = false;
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project),
            openProblems: () => opened = true);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, duplicate.Id.Value);
        var panel = detail.Completeness;

        panel.OpenProblemsCommand.Execute(null);
        Assert.True(opened);
        Assert.False(panel.ShowProblems);
        panel.ShowProblemsCommand.Execute(null);

        Assert.True(panel.ShowProblems);
        Assert.Contains(panel.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.DuplicateName);
        Assert.Contains(panel.Problems, problem => problem.Code == ProjectDiagnosticCodes.InvalidMetadata);
        Assert.Contains(panel.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.RequiredValuesUnset);
    }

    [Fact]
    public async Task RebaseConfirmRetainsPrm009InQualityProblemsUntilTemplateChanges()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var dialogs = new RecordingDialogService
        {
            RebaseHandler = request =>
            {
                var options = new ParameterizationRebaseOptions();
                return new RebaseDialogResult(options, request.Preview(options));
            },
        };
        using var workspace = ParameterizationTestSupport.Create(entry, dialogs: dialogs);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var cell = entry.Project.Model.Structure.Cell;
        entry.Session.EditCoordinator.Apply(
            "Change model",
            (editor, project) => editor.SetCellParameters(
                project,
                cell with
                {
                    A = new LengthAngstrom(cell.A.Value + 0.05),
                    B = new LengthAngstrom(cell.B.Value + 0.05),
                    C = new LengthAngstrom(cell.C.Value + 0.05),
                }));
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        Assert.True(detail.IsStale);

        await workspace.RebaseCommand.ExecuteAsync(null);

        Assert.Single(dialogs.RebaseRequests);
        Assert.True(detail.IsCurrentTemplate);
        Assert.Contains(detail.Completeness.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.RebaseReport);
        Assert.Contains("PRM009", detail.RebaseStatusText, StringComparison.Ordinal);

        detail.EditNameText = "Rebased and renamed";
        Assert.Equal(EditApplyOutcome.Applied, detail.Commit().Outcome);
        Assert.DoesNotContain(detail.Completeness.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.RebaseReport);
    }

    [Fact]
    public async Task ShowProblemsExcludesBuildTemplateReferenceDiagnosticsThatStayInSharedProblems()
    {
        var entry = await ParameterizationTestSupport.LoadBuildTemplateFixtureAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var broken = entry.Project with
        {
            BuildTemplates =
            [
                entry.Project.BuildTemplates[0] with { ParameterizationId = ParameterizationId.New() },
            ],
        };
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(broken));
        await ParameterizationTestSupport.CompileAsync(workspace);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);

        Assert.DoesNotContain(
            detail.Completeness.Problems,
            problem => problem.PathText.Contains("buildTemplate", StringComparison.Ordinal));
        Assert.DoesNotContain(
            detail.Completeness.Problems,
            problem => problem.Code == ProjectDiagnosticCodes.UnknownReference);
        Assert.DoesNotContain(
            workspace.DiagnosticSummary.Diagnostics,
            diagnostic => diagnostic.Path?.Domain == "buildTemplate");
    }

    [Fact]
    public Task QualityProblemsViewRendersSeverityMessageAndPath() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
                var template = Assert.Single(entry.Project.Parameterizations);
                var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O");
                var oxygen = entry.Project.Particles.Single(candidate => candidate.Name == "O2-").Id;
                var invalid = template with
                {
                    Id = ParameterizationId.New(),
                    SiteEnergies = [new SiteEnergyValue(site.Id, oxygen, new EnergyEv(101))],
                };
                using var workspace = ParameterizationTestSupport.Create(
                    ParameterizationTestSupport.Standalone(entry.Project with { Parameterizations = [invalid] }));
                await ParameterizationTestSupport.CompileAsync(workspace);
                var detail = ParameterizationTestSupport.RequireDetail(workspace, invalid.Id.Value);
                var panel = detail.Completeness;
                panel.ShowProblemsCommand.Execute(null);
                var view = new CompletenessPanelView { DataContext = panel };
                var window = new Window { Width = 900, Height = 600, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var blocks = view.GetVisualDescendants().OfType<TextBlock>().ToArray();
                    Assert.Contains(blocks, block => block.Text == "Chiral/symmetric linkage");
                    Assert.Contains(blocks, block =>
                        AutomationProperties.GetName(block) ==
                            "Chiral/symmetric linkage and mirrored pair conflicts status" &&
                        block.Text == panel.ChiralLinkageText);
                    var problem = panel.Problems.First(candidate =>
                        candidate.Code == ParameterizationDiagnosticCodes.InvalidEnergy);
                    Assert.Contains(blocks, block =>
                        AutomationProperties.GetName(block) == "Quality problem code" &&
                        block.Text == problem.Code);
                    Assert.Contains(blocks, block =>
                        AutomationProperties.GetName(block) == "Quality problem severity" &&
                        block.Text == problem.SeverityText);
                    Assert.Contains(blocks, block =>
                        AutomationProperties.GetName(block) == "Quality problem message" &&
                        block.Text == problem.Message);
                    Assert.Contains(blocks, block =>
                        AutomationProperties.GetName(block) == "Quality problem path" &&
                        block.Text == problem.PathText);
                    Assert.False(string.IsNullOrWhiteSpace(problem.Message));
                    Assert.False(string.IsNullOrWhiteSpace(problem.PathText));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task QualityPanelUsesAllCompiledRulesFrequencyRangeFromTheSummary()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var real = ParameterizationTestSupport.RealSource();
        var source = new ParameterizationTestSupport.ConfigurableWorkspaceSource(real)
        {
            InspectHandler = (project, compilation, template, retained) =>
            {
                var report = real.Inspect(project, compilation, template, retained);
                var summary = report.Summary! with
                {
                    EffectiveFrequencyMinimumHz = 10,
                    EffectiveFrequencyMedianHz = 20,
                    EffectiveFrequencyMaximumHz = 30,
                };
                return report with
                {
                    Summary = summary,
                    FrequencyDistribution = report.FrequencyDistribution with
                    {
                        MinimumHz = 100,
                        MedianHz = 200,
                        MaximumHz = 300,
                    },
                };
            },
        };
        using var workspace = ParameterizationTestSupport.Create(entry, source);
        await ParameterizationTestSupport.CompileAsync(workspace);
        var template = Assert.Single(entry.Project.Parameterizations);
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);

        Assert.Equal("10 Hz / 20 Hz / 30 Hz", detail.Completeness.FrequencyRangeText);
        Assert.NotEqual(
            detail.Completeness.FrequencyRangeText,
            $"{detail.Completeness.Report!.FrequencyDistribution.MinimumHz:G} Hz / "
            + $"{detail.Completeness.Report.FrequencyDistribution.MedianHz:G} Hz / "
            + $"{detail.Completeness.Report.FrequencyDistribution.MaximumHz:G} Hz");
    }

    [Fact]
    public async Task CompileModelNeededStateIsVisibleWhenNoCompiledSessionExists()
    {
        var entry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        var template = Assert.Single(entry.Project.Parameterizations);
        var duplicate = template with { Id = ParameterizationId.New(), Name = template.Name };
        var project = entry.Project with { Parameterizations = [template, duplicate] };
        using var workspace = ParameterizationTestSupport.Create(
            ParameterizationTestSupport.Standalone(project));
        var detail = ParameterizationTestSupport.RequireDetail(workspace, template.Id.Value);
        var panel = detail.Completeness;

        Assert.False(panel.IsCompiled);
        Assert.Contains("Compile model needed", panel.CompileNeededText, StringComparison.OrdinalIgnoreCase);
        Assert.False(panel.CanFillDefaults);
        Assert.False(panel.FillUnsetDefaultsCommand.CanExecute(null));
        panel.ShowProblemsCommand.Execute(null);
        Assert.True(panel.ShowProblems);
        Assert.Contains(panel.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.DuplicateName);
    }

    [Fact]
    public async Task CompiledWarningsPrm003Prm006Prm015Prm016AppearInQualityProblems()
    {
        var emptyEntry = await ParameterizationTestSupport.LoadCeriaParametersAsync();
        using (var emptyWorkspace = ParameterizationTestSupport.Create(emptyEntry))
        {
            await ParameterizationTestSupport.CompileAsync(emptyWorkspace);
            await ParameterizationTestSupport.AddAsync(emptyWorkspace);
            var empty = emptyWorkspace.SelectedTemplate!;
            var detail = ParameterizationTestSupport.RequireDetail(emptyWorkspace, empty.Id.Value);
            Assert.Contains(detail.Completeness.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.RequiredValuesUnset);
            Assert.Contains(detail.Completeness.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.NoExplicitValues);
        }

        var uniformEntry = await ProjectFixtures.LoadAsync("samples", "ceria", "ceria-sg225.mocprj");
        using (var uniformWorkspace = ParameterizationTestSupport.Create(uniformEntry))
        {
            await ParameterizationTestSupport.CompileAsync(uniformWorkspace);
            var original = Assert.Single(uniformEntry.Project.Parameterizations);
            var filled = uniformWorkspace.Source.FillUnsetDefaults(
                uniformEntry.Project,
                uniformWorkspace.Compilation!,
                original);
            Assert.True(filled.IsSuccess);
            var uniform = filled.Template with
            {
                StablePairSets =
                [
                    .. filled.Template.StablePairSets.Select(set => set with
                    {
                        Entries = [.. set.Entries.Select(entryValue => entryValue with { Energy = new EnergyEv(0.5) })],
                    }),
                ],
                UnstablePairSets =
                [
                    .. filled.Template.UnstablePairSets.Select(set => set with
                    {
                        Entries = [.. set.Entries.Select(entryValue => entryValue with { Energy = new EnergyEv(0.5) })],
                    }),
                ],
                GroupSets = [.. filled.Template.GroupSets.Select(static set => set with { Entries = [] })],
            };
            var applied = uniformWorkspace.CommitTemplateExact(uniform with { Id = original.Id }, "Uniform values");
            Assert.Equal(EditApplyOutcome.Applied, applied.Outcome);
            var detail = ParameterizationTestSupport.RequireDetail(uniformWorkspace, original.Id.Value);
            Assert.Contains(detail.Completeness.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.UniformValues);
        }

        var frequencyEntry = await ParameterizationTestSupport.LoadCeriaKmcAsync();
        using (var frequencyWorkspace = ParameterizationTestSupport.Create(frequencyEntry))
        {
            await ParameterizationTestSupport.CompileAsync(frequencyWorkspace);
            await ParameterizationTestSupport.AddAsync(frequencyWorkspace);
            var frequencyTemplate = frequencyWorkspace.SelectedTemplate!;
            var detail = ParameterizationTestSupport.RequireDetail(frequencyWorkspace, frequencyTemplate.Id.Value);
            var rule = detail.Frequencies.Rows[0];
            detail.Frequencies.SelectedTransition = detail.Frequencies.Transitions[0];
            rule = detail.Frequencies.Rows[0];
            Assert.True(detail.Frequencies.SetFrequency(rule, "1e-6"));
            Assert.Contains(detail.Completeness.Problems, problem => problem.Code == ParameterizationDiagnosticCodes.ImplausibleFrequency);
        }
    }
}
