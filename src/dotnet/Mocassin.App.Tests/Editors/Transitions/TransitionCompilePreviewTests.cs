// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Editors.Transitions.Mmc;
using Mocassin.App.ViewModels.Editors.Transitions.Preview;
using Mocassin.App.Views.Editors.Transitions.Preview;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Editing;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;
using Mocassin.Core.Project;
using Mocassin.Packages.Transitions;
using Mocassin.Symmetry.Transitions;

namespace Mocassin.App.Tests.Editors.Transitions;

/// <summary>
/// Pins the app-internal compiler-preview cache/controller and the KMC/MMC summary/panel states.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class TransitionCompilePreviewTests
{
    [Fact]
    public async Task ControllerCachesOnePreviewPerProjectReference()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var source = new CountingSource(CreatePreview(entry.Project));
        var controller = new TransitionCompilePreviewController(source);

        Assert.Same(source.Preview, controller.Create(entry.Project, CancellationToken.None));
        Assert.Same(source.Preview, controller.Create(entry.Project, CancellationToken.None));
        Assert.Equal(1, source.Calls);

        var changed = entry.Project with { Model = entry.Project.Model with { } };
        controller.MarkStale(changed);
        controller.Create(changed, CancellationToken.None);

        Assert.Equal(2, source.Calls);
        Assert.True(controller.TryGet(changed, out var cached));
        Assert.Same(source.Preview, cached);
    }

    [Fact]
    public async Task PanelFiltersTheSelectedTransitionAndShowsCmp009AndProjectCounters()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var unused = entry.Project.MetropolisTransitions.Single();
        var source = new CountingSource(CreatePreview(entry.Project));
        var panel = new TransitionCompilePreviewPanelViewModel(new TransitionCompilePreviewController(source));
        panel.Update(entry.Project, TransitionRef.From(unused.Id));

        await panel.RunCommand.ExecuteAsync(null);

        Assert.True(panel.HasPreview);
        Assert.True(panel.HasCmp009);
        Assert.Contains("CMP009", panel.Cmp009Text!, StringComparison.Ordinal);
        Assert.Single(panel.Collections);
        Assert.Single(panel.Rules);
        Assert.Contains("mass: 1", panel.ProjectCounterText!, StringComparison.Ordinal);
        Assert.Contains("charge: 2", panel.ProjectCounterText!, StringComparison.Ordinal);
        Assert.Contains("invalid state: 3", panel.ProjectCounterText!, StringComparison.Ordinal);
        Assert.Contains("inverse", panel.Rules[0].HeaderText, StringComparison.Ordinal);
        Assert.Contains("∅/∅/∅", panel.Rules[0].NodeText, StringComparison.Ordinal);
        Assert.Contains("Movement", panel.Rules[0].MovementText, StringComparison.Ordinal);
        Assert.Contains("Charge transport", panel.Rules[0].ChargeTransportText, StringComparison.Ordinal);
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task PanelReportsNoSimulationWithoutInventingCmp009()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var kinetic = entry.Project.KineticTransitions.Single();
        var source = new CountingSource(CreatePreview(entry.Project, includeCmp009: false));
        var panel = new TransitionCompilePreviewPanelViewModel(new TransitionCompilePreviewController(source));
        panel.Update(entry.Project, TransitionRef.From(kinetic.Id));

        await panel.RunCommand.ExecuteAsync(null);

        Assert.True(panel.HasNoSimulationText);
        Assert.Contains("No simulation references", panel.NoSimulationText!, StringComparison.Ordinal);
        Assert.False(panel.HasCmp009);
        Assert.DoesNotContain("CMP009", panel.Diagnostics.Select(static row => row.Code));
    }

    [Fact]
    public async Task PanelMarksAChangedProjectStaleAndReusesTheCacheOnlyForTheSameReference()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var kinetic = entry.Project.KineticTransitions.Single(transition => transition.Name == "O migration");
        var source = new CountingSource(CreatePreview(entry.Project));
        var panel = new TransitionCompilePreviewPanelViewModel(new TransitionCompilePreviewController(source));
        panel.Update(entry.Project, TransitionRef.From(kinetic.Id));
        await panel.RunCommand.ExecuteAsync(null);

        panel.Update(entry.Project, TransitionRef.From(kinetic.Id));
        Assert.True(panel.HasPreview);
        Assert.Equal(1, source.Calls);

        var changed = entry.Project with { Model = entry.Project.Model with { } };
        panel.Update(changed, TransitionRef.From(kinetic.Id));
        Assert.True(panel.HasStaleMessage);
        Assert.False(panel.HasPreview);

        await panel.RunCommand.ExecuteAsync(null);
        Assert.Equal(2, source.Calls);
    }



    [Fact]
    public async Task SummaryDoesNotClaimOkWhenTheFormIsIncomplete()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var transition = entry.Project.KineticTransitions.Single();
        using var editor = new KineticTransitionEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);

        detail.Points[0].AText = "not-an-expression";
        Assert.True(detail.HasPointError);
        Assert.DoesNotContain("OK", detail.Summary.ValidationText, StringComparison.Ordinal);
        Assert.Contains("Incomplete", detail.Summary.ValidationText, StringComparison.Ordinal);
    }


    [Fact]
    public async Task SummaryReportsValidatorErrorOnACompleteFormInsteadOfIncomplete()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var transition = entry.Project.KineticTransitions.Single();
        using var editor = new KineticTransitionEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);

        detail.Points[0].AText = "0.1";
        Assert.True(detail.HasPathError);
        Assert.Contains("TRN020", detail.PathError!, StringComparison.Ordinal);
        Assert.DoesNotContain("Incomplete", detail.Summary.ValidationText, StringComparison.Ordinal);
        Assert.Contains("error", detail.Summary.ValidationText, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    [Fact]
    public async Task MmcSummaryReportsValidatorErrorOnACompleteFormInsteadOfIncomplete()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var chain = entry.Project.Chains.Single(candidate => candidate.Pattern == TransitionPattern.Migration3);
        var site = entry.Project.Structure.Sites.Single(candidate => candidate.Name == "O").Id;
        var transition = new MetropolisTransition(
            MetropolisTransitionId.New(),
            "Invalid chain",
            chain.Id,
            site,
            site,
            null);
        var detail = new MetropolisTransitionDetailViewModel(
            transition,
            entry.Project,
            new TransitionPreviewService(),
            new TransitionPathValidator());

        Assert.True(detail.HasChainError);
        Assert.Contains("TRN015", detail.ChainError!, StringComparison.Ordinal);
        Assert.DoesNotContain("Incomplete", detail.Summary.ValidationText, StringComparison.Ordinal);
        Assert.Contains("error", detail.Summary.ValidationText, StringComparison.Ordinal);
        Assert.False(detail.CanApply);
    }

    [Fact]
    public async Task PanelExplainsNoCollectionForTheSelectedTransition()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var kinetic = entry.Project.KineticTransitions.Single(transition => transition.Name == "O migration");
        var preview = CreatePreview(entry.Project) with
        {
            Collections = [new TransitionRulePreviewCollection(
                0,
                TransitionRef.From(entry.Project.MetropolisTransitions.Single().Id),
                SimulationKind.Mmc,
                1,
                1)],
            Rules = [],
            Diagnostics = [],
        };
        var panel = new TransitionCompilePreviewPanelViewModel(
            new TransitionCompilePreviewController(new CountingSource(preview)));
        panel.Update(entry.Project, TransitionRef.From(kinetic.Id));

        await panel.RunCommand.ExecuteAsync(null);

        Assert.True(panel.HasPreview);
        Assert.True(panel.HasNoCollectionText);
        Assert.Contains("no collection", panel.NoCollectionText!, StringComparison.OrdinalIgnoreCase);
    }


    [Fact]
    public async Task CoordinatorSaveKeepsTheCacheAndEditUndoRedoMarkItStale()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var transition = entry.Project.KineticTransitions.Single(transition => transition.Name == "O migration");
        var source = new CountingSource(CreatePreview(entry.Project));
        using var editor = new KineticTransitionEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator(),
            previewScheduler: null,
            rulePreviewSource: source);
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var detail = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
        var panel = detail.CompilePreview;
        Assert.NotNull(panel);
        await panel.RunCommand.ExecuteAsync(null);
        Assert.True(panel.HasPreview);
        var calls = source.Calls;

        entry.Session.EditCoordinator.NotifySaved();
        Assert.True(panel.HasPreview);
        Assert.Equal(calls, source.Calls);

        var chain = entry.Project.Chains.Single(candidate => candidate.Id == transition.ChainId);
        var renamed = chain with { Name = "Renamed chain" };
        var edit = entry.Session.EditCoordinator.Apply(
            "Rename chain",
            (domainEditor, project) => domainEditor.UpdateTransitionChain(project, renamed));
        Assert.Equal(EditApplyOutcome.Applied, edit.Outcome);
        Assert.True(panel.HasStaleMessage);
        Assert.False(panel.HasPreview);

        Assert.True(entry.Session.EditCoordinator.Undo());
        Assert.True(panel.HasStaleMessage);

        await panel.RunCommand.ExecuteAsync(null);
        Assert.True(panel.HasPreview);
        Assert.True(entry.Session.EditCoordinator.Redo());
        Assert.True(panel.HasStaleMessage);
        Assert.False(panel.HasPreview);
    }


    [Fact]
    public async Task ReplacingTheDocumentStartsThePanelStaleRatherThanWithTheOldPreview()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var transition = entry.Project.KineticTransitions.Single(transition => transition.Name == "O migration");
        var source = new CountingSource(CreatePreview(entry.Project));
        using var editor = new KineticTransitionEditorViewModel(
            entry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator(),
            previewScheduler: null,
            rulePreviewSource: source);
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var first = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
        Assert.NotNull(first.CompilePreview);
        await first.CompilePreview.RunCommand.ExecuteAsync(null);
        Assert.True(first.CompilePreview.HasPreview);

        var changed = entry.Project with { Model = entry.Project.Model with { } };
        var document = new ProjectDocument(changed);
        entry.Session.Document = document;
        entry.Session.EditCoordinator.ReplaceDocument(document, canEdit: true);
        Assert.True(editor.RequestSelection(transition.Id.Value));
        var second = Assert.IsType<KineticTransitionDetailViewModel>(editor.Detail);
        Assert.NotNull(second.CompilePreview);
        Assert.True(second.CompilePreview.HasStaleMessage, second.CompilePreview.StatusText);
        Assert.False(second.CompilePreview.HasPreview);
    }

    [Fact]
    public async Task PanelCancellationLeavesTheProjectUnchanged()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var kinetic = entry.Project.KineticTransitions.Single(transition => transition.Name == "O migration");
        var source = new BlockingSource();
        var panel = new TransitionCompilePreviewPanelViewModel(new TransitionCompilePreviewController(source));
        panel.Update(entry.Project, TransitionRef.From(kinetic.Id));

        var run = panel.RunCommand.ExecuteAsync(null);
        Assert.True(source.Started.Wait(TimeSpan.FromSeconds(2)));
        panel.CancelCommand.Execute(null);
        await run;

        Assert.Equal("Preview cancelled.", panel.StatusText);
        Assert.Same(entry.Project, entry.Session.Project);
    }

    [Fact]
    public async Task PanelShowsFailureDiagnosticsWithoutChangingTheProject()
    {
        var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
        var kinetic = entry.Project.KineticTransitions.Single(transition => transition.Name == "O migration");
        var source = new CountingSource(CreateFailurePreview());
        var panel = new TransitionCompilePreviewPanelViewModel(new TransitionCompilePreviewController(source));
        panel.Update(entry.Project, TransitionRef.From(kinetic.Id));

        await panel.RunCommand.ExecuteAsync(null);

        Assert.False(panel.HasPreview);
        Assert.Contains("No preview", panel.StatusText, StringComparison.Ordinal);
        Assert.Contains("diagnostics", panel.StatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("compiler preview failed", panel.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(panel.Diagnostics);
        Assert.Contains("project/", panel.Diagnostics[0].Path!, StringComparison.Ordinal);
        Assert.Null(panel.ProjectCounterText);
        Assert.Same(entry.Project, entry.Session.Project);
    }

    [Fact]
    public async Task KmAndMmcDetailsExposeTheSummaryAndCompilePanel()
    {
        var kmcEntry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-kmc.mocprj");
        var kmcTransition = kmcEntry.Project.KineticTransitions.Single();
        using var kmc = new KineticTransitionEditorViewModel(
            kmcEntry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
        Assert.True(kmc.RequestSelection(kmcTransition.Id.Value));
        var kmcDetail = Assert.IsType<KineticTransitionDetailViewModel>(kmc.Detail);
        var kmcPreview = new TransitionPreviewService().TryCreatePreview(
            kmcTransition,
            kmcEntry.Project,
            1,
            1,
            1,
            out _);
        Assert.NotNull(kmcPreview);
        Assert.NotEqual("—", kmcDetail.Summary.ChainText);
        Assert.Equal(3, kmcDetail.Summary.PositionCount);
        Assert.Equal(
            kmcPreview!.ExpandedPaths.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            kmcDetail.Summary.ExpandedPathsText);
        Assert.Equal(
            kmcPreview.ExpectedRuleCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            kmcDetail.Summary.ExpectedRulesText);
        Assert.Contains("yes", kmcDetail.Summary.InverseText, StringComparison.Ordinal);
        Assert.Contains("no explicit reverse", kmcDetail.Summary.ReverseText, StringComparison.Ordinal);
        Assert.Equal("OK", kmcDetail.Summary.ValidationText);
        Assert.NotNull(kmcDetail.CompilePreview);

        var mmcEntry = await ProjectFixtures.LoadAsync("samples", "transitions", "ceria-mmc.mocprj");
        var mmcTransition = mmcEntry.Project.MetropolisTransitions.Single();
        using var mmc = new MetropolisTransitionEditorViewModel(
            mmcEntry.Session,
            new ShellRegionsViewModel(),
            new TransitionPreviewService(),
            new TransitionPathValidator());
        Assert.True(mmc.RequestSelection(mmcTransition.Id.Value));
        var mmcDetail = Assert.IsType<MetropolisTransitionDetailViewModel>(mmc.Detail);
        var mmcPreview = new TransitionPreviewService().TryCreatePreview(
            mmcTransition,
            mmcEntry.Project,
            1,
            1,
            1,
            out _);
        Assert.NotNull(mmcPreview);
        Assert.NotEqual("—", mmcDetail.Summary.ChainText);
        Assert.Equal(2, mmcDetail.Summary.PositionCount);
        Assert.Equal(
            mmcPreview!.ExpandedPaths.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            mmcDetail.Summary.ExpandedPathsText);
        Assert.Equal(
            mmcPreview.ExpectedRuleCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            mmcDetail.Summary.ExpectedRulesText);
        Assert.Equal("OK", mmcDetail.Summary.ValidationText);
        Assert.NotNull(mmcDetail.CompilePreview);
    }


    [Fact]
    public Task PanelExposesNamedRunCancelAndStatusControls() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadAsync("samples", "simulations", "ceria-kmc.mocprj");
                var kinetic = entry.Project.KineticTransitions.Single();
                var panel = new TransitionCompilePreviewPanelViewModel(
                    new TransitionCompilePreviewController(new CountingSource(CreatePreview(entry.Project))));
                panel.Update(entry.Project, TransitionRef.From(kinetic.Id));
                var view = new TransitionCompilePreviewPanelView { DataContext = panel };
                var window = new Window { Width = 900, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var buttons = view.GetVisualDescendants().OfType<Button>().ToArray();
                    Assert.Contains(buttons, button => AutomationProperties.GetName(button) == "Run compiler preview");
                    Assert.Contains(buttons, button => AutomationProperties.GetName(button) == "Cancel compiler preview");
                    Assert.All(buttons, button => Assert.True(button.Focusable));
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<TextBlock>(),
                        block => AutomationProperties.GetName(block) == "Compiler preview status");
                    Assert.Contains(
                        view.GetVisualDescendants().OfType<ProgressBar>(),
                        bar => AutomationProperties.GetName(bar) == "Compiler preview progress");
                }
                finally
                {
                    window.Close();
                }
            });

    private static TransitionRulePreview CreatePreview(Project project, bool includeCmp009 = true)
    {
        var kinetic = project.KineticTransitions.FirstOrDefault();
        var kineticRef = kinetic is null ? default : TransitionRef.From(kinetic.Id);
        var other = project.MetropolisTransitions.FirstOrDefault();
        var otherRef = other is null ? default : TransitionRef.From(other.Id);
        var collections = ImmutableArray.Create(
            new TransitionRulePreviewCollection(0, kineticRef, SimulationKind.Kmc, 3, 1),
            new TransitionRulePreviewCollection(1, otherRef, SimulationKind.Mmc, 2, 1));
        var rules = ImmutableArray.Create(
            new TransitionRulePreviewRule(
                0,
                "rule-0",
                0,
                0,
                [0],
                [new TransitionRulePreviewNode(ParticleId.Void, ParticleId.Void, ParticleId.Void)],
                [new Fractional3(0.1, 0.2, 0.3)],
                new Cartesian3(1, 2, 3),
                true),
            new TransitionRulePreviewRule(
                1,
                "rule-1",
                1,
                0,
                [0],
                [new TransitionRulePreviewNode(ParticleId.Void, ParticleId.Void, ParticleId.Void)],
                [new Fractional3(0.2, 0.3, 0.4)],
                new Cartesian3(4, 5, 6),
                true));
        var diagnostics = includeCmp009 && other is not null
            ? ImmutableArray.Create(new Diagnostic(
                "CMP009",
                DiagnosticSeverity.Warning,
                "Unused transition.",
                new ModelPath("metropolisTransition", other.Id.Value)))
            : [];
        return new TransitionRulePreview("signature", collections, rules, diagnostics, 1, 2, 3);
    }

    private static TransitionRulePreview CreateFailurePreview() =>
        new(
            null,
            [],
            [],
            [new Diagnostic(
                "CMP001",
                DiagnosticSeverity.Error,
                "Compilation failed.",
                new ModelPath("project", Guid.NewGuid(), "name"))],
            0,
            0,
            0);

    private sealed class CountingSource : ITransitionRulePreviewSource
    {
        public CountingSource(TransitionRulePreview preview)
        {
            Preview = preview;
        }

        public TransitionRulePreview Preview { get; }

        public int Calls { get; private set; }

        public TransitionRulePreview Create(Project project, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return Preview;
        }
    }

    private sealed class BlockingSource : ITransitionRulePreviewSource
    {
        public ManualResetEventSlim Started { get; } = new(false);

        public TransitionRulePreview Create(Project project, CancellationToken cancellationToken)
        {
            Started.Set();
            cancellationToken.WaitHandle.WaitOne();
            cancellationToken.ThrowIfCancellationRequested();
            return CreateFailurePreview();
        }
    }
}
