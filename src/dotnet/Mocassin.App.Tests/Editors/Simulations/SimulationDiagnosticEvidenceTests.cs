// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Editors.Simulations;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.App.Views.Shell;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Simulations;
using Mocassin.Core.Model.Transitions;
using Microsoft.Extensions.DependencyInjection;

namespace Mocassin.App.Tests.Editors.Simulations;

/// <summary>
/// Proves loaded simulation diagnostics in the summary, row status, inline fields, and Problems navigation,
/// including the project-level SIM039 route.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SimulationDiagnosticEvidenceTests
{
    [Fact]
    public async Task LoadedSimulationDiagnosticsAppearInSummaryRowStatusAndProblemsNavigation()
    {
        var sample = await SimulationTestSupport.LoadKmcAsync();
        var transition = sample.Project.KineticTransitions[0];
        var invalid = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Invalid simulation",
            ElectricFieldDirection = Mocassin.Core.Geometry.Fractional3.Zero,
            ElectricFieldModulusVm = 1.0e7,
            NormalizationEnergyEv = -1d,
            TransitionIds =
            [
                TransitionRef.From(transition.Id),
                TransitionRef.From(MetropolisTransitionId.New()),
            ],
        };
        var empty = new KineticSimulation
        {
            Id = SimulationId.New(),
            Name = "Invalid simulation",
            TransitionIds = [],
        };
        var project = SimulationTestSupport.WithSimulations(sample.Project, [invalid, empty]);
        var session = await SimulationTestSupport.RevalidatedSessionAsync(project, sample.Path);
        using (var editor = SimulationTestSupport.Editor(session))
        {
            var detail = SimulationTestSupport.SelectSimulation(editor, invalid.Id);
            Assert.Contains("SIM007", detail.DirectionError!, StringComparison.Ordinal);
            Assert.Contains("SIM014", detail.NormalizationError!, StringComparison.Ordinal);
            Assert.Contains("SIM009", detail.NameError!, StringComparison.Ordinal);
            Assert.False(detail.ApplyCommand.CanExecute(null));
            var summary = editor.DiagnosticSummary.Diagnostics;
            Assert.Contains(summary, diagnostic => diagnostic.Code == "SIM007");
            Assert.Contains(summary, diagnostic => diagnostic.Code == "SIM014");
            Assert.Contains(summary, diagnostic => diagnostic.Code == "SIM009");
            Assert.Contains(summary, diagnostic => diagnostic.Code == "SIM002");
            Assert.Contains(summary, diagnostic => diagnostic.Code == "SIM003");
            var row = editor.Table.SelectedRow!;
            Assert.Equal("Error", row.Cells[7].Text);
            Assert.True(row.HasError);
            Assert.DoesNotContain(
                editor.DiagnosticSummary.Diagnostics,
                diagnostic => diagnostic.Code == "SIM039");
        }

        await HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var entry = new ProjectWorkspaceEntry(project, sample.Path);
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    var launcher = host.Services.GetRequiredService<IShellLauncher>();

                    var item = new DiagnosticItemViewModel(
                        new Diagnostic(
                            "SIM038",
                            DiagnosticSeverity.Warning,
                            "No mobile start particle.",
                            new ModelPath("simulation", invalid.Id.Value, "transitionIds")),
                        "validation",
                        shell.Navigation,
                        launcher);
                    await item.NavigateCommand.ExecuteAsync(null);
                    HeadlessSession.Pump(window);
                    var document = Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal(invalid.Id.Value, document.Editor.Table.SelectedRow?.ObjectId);

                    var projectItem = new DiagnosticItemViewModel(
                        new Diagnostic(
                            "SIM039",
                            DiagnosticSeverity.Warning,
                            "No KMC simulation has a mobile particle.",
                            new ModelPath("model", Guid.Empty, "simulations")),
                        "validation",
                        shell.Navigation,
                        launcher);
                    await projectItem.NavigateCommand.ExecuteAsync(null);
                    HeadlessSession.Pump(window);
                    Assert.IsType<ModelEditorDocumentViewModel>(shell.Documents.ActiveDocument);
                    Assert.Equal(invalid.Id.Value, document.Editor.Table.SelectedRow?.ObjectId);
                }
                finally
                {
                    window.Close();
                }
            });
    }

    [Fact]
    public async Task MissingMobileNotesShowProblemsHelpAndHideSim039OnMmcDetails()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var opened = false;
        using var editor = SimulationTestSupport.Editor(entry, openProblems: () => opened = true);
        var detail = SimulationTestSupport.NewForm(editor);
        detail.RefreshValidationNotes(
        [
            new Diagnostic(
                "SIM038",
                DiagnosticSeverity.Warning,
                "No mobile start particle.",
                new ModelPath("simulation", detail.ObjectId, "transitionIds")),
            new Diagnostic(
                "SIM039",
                DiagnosticSeverity.Warning,
                "No KMC simulation has a mobile particle.",
                new ModelPath("model", Guid.Empty, "simulations")),
        ]);

        Assert.True(detail.HasSim038Message);
        Assert.True(detail.HasSim039Message);
        Assert.True(detail.HasMissingMobileNote);
        Assert.Contains("Problems", detail.ProblemsNoteHelpText, StringComparison.Ordinal);
        Assert.True(detail.OpenProblemsCommand.CanExecute(null));
        detail.OpenProblemsCommand.Execute(null);
        Assert.True(opened);

        await HeadlessSession.DispatchAsync(
            () =>
            {
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.SimulationsEditor, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var help = window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>()
                        .Single(text => AutomationProperties.GetName(text) == "SIM038 SIM039 Problems help");
                    Assert.True(help.IsEffectivelyVisible);
                    Assert.Contains("Problems", help.Text!, StringComparison.Ordinal);
                    var button = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>()
                        .Single(button => AutomationProperties.GetName(button) == "Open Problems for missing mobile species");
                    Assert.True(button.IsEffectivelyVisible);
                    Assert.Contains("Problems", AutomationProperties.GetHelpText(button), StringComparison.Ordinal);
                }
                finally
                {
                    window.Close();
                }
            });

        await HeadlessSession.DispatchAsync(
            () =>
            {
                var changedProperties = new List<string?>();
                detail.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);
                detail.Kind = Mocassin.Core.Model.Simulations.SimulationKind.Mmc;
                Assert.False(detail.HasSim038Message);
                Assert.Equal(string.Empty, detail.Sim038Message);
                Assert.False(detail.HasSim039Message);
                Assert.Equal(string.Empty, detail.Sim039Message);
                Assert.False(detail.HasMissingMobileNote);
                Assert.Contains(nameof(detail.Sim038Message), changedProperties);
                Assert.Contains(nameof(detail.HasSim038Message), changedProperties);
                Assert.Contains(nameof(detail.Sim039Message), changedProperties);
                Assert.Contains(nameof(detail.HasSim039Message), changedProperties);
                Assert.Contains(nameof(detail.HasMissingMobileNote), changedProperties);
            });
    }

    [Fact]
    public Task ProductionSimulationFactoryWiresOpenProblemsAction() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var sample = await SimulationTestSupport.LoadKmcAsync();
                    var simulation = SimulationTestSupport.Kinetic(sample.Project, "Factory Problems");
                    var entry = new ProjectWorkspaceEntry(
                        SimulationTestSupport.WithSimulation(sample.Project, simulation),
                        sample.Path);
                    shell.Workspace.Add(entry);
                    HeadlessSession.Pump(window);
                    var factory = host.Services.GetServices<IModelEditorFactory>()
                        .Single(candidate => candidate.Descriptor.Domain == ModelEditorDomains.Simulation);
                    Assert.IsType<SimulationEditorViewModelFactory>(factory);
                    using var editor = Assert.IsType<SimulationEditorViewModel>(
                        factory.Create(entry.Session, host.Services.GetRequiredService<IEditorPaneLayout>()));
                    var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);
                    Assert.True(editor.DiagnosticSummary.OpenProblemsCommand.CanExecute(null));
                    Assert.True(detail.OpenProblemsCommand.CanExecute(null));

                    detail.OpenProblemsCommand.Execute(null);
                    HeadlessSession.Pump(window);

                    Assert.True(shell.Regions.IsConsoleVisible);
                    Assert.IsType<ProblemsChannelViewModel>(shell.Console.ActiveChannel);
                    Assert.Equal("problems", shell.Console.ActiveChannel?.Id);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task DiagnosticSummaryCountsSimulationDomainOnly()
    {
        var entry = await SimulationTestSupport.LoadKmcAsync();
        var simulation = SimulationTestSupport.Kinetic(entry.Project, "Domain count") with
        {
            ElectricFieldDirection = Mocassin.Core.Geometry.Fractional3.Zero,
            ElectricFieldModulusVm = 1.0e7,
        };
        var project = SimulationTestSupport.WithSimulation(entry.Project, simulation);
        var session = await SimulationTestSupport.RevalidatedSessionAsync(project, entry.Path);
        using var editor = SimulationTestSupport.Editor(session);
        var detail = SimulationTestSupport.SelectSimulation(editor, simulation.Id);

        Assert.All(
            editor.DiagnosticSummary.Diagnostics,
            diagnostic => Assert.True(
                diagnostic.Path is null || diagnostic.Path.Domain == ModelEditorDomains.Simulation));
        Assert.Contains(editor.DiagnosticSummary.Diagnostics, diagnostic => diagnostic.Code == "SIM007");
        Assert.Contains("SIM007", detail.DirectionError!, StringComparison.Ordinal);
    }
}
