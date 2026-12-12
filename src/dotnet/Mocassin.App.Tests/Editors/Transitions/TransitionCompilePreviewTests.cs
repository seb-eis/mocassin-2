// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Transitions.Kmc;
using Mocassin.App.ViewModels.Editors.Transitions.Mmc;
using Mocassin.App.ViewModels.Editors.Transitions.Preview;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;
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
        Assert.Contains("Project-wide", panel.ProjectCounterText!, StringComparison.Ordinal);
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
        Assert.Contains("failed", panel.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(panel.Diagnostics);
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
                [Fractional3.Zero],
                Cartesian3.Zero,
                false),
            new TransitionRulePreviewRule(
                1,
                "rule-1",
                1,
                0,
                [0],
                [new TransitionRulePreviewNode(ParticleId.Void, ParticleId.Void, ParticleId.Void)],
                [Fractional3.Zero],
                Cartesian3.Zero,
                false));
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
            [new Diagnostic("CMP001", DiagnosticSeverity.Error, "Compilation failed.")],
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
