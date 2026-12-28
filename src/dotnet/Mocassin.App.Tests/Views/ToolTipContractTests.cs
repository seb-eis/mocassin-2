// SPDX-License-Identifier: MIT

using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Views.Shell;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Diagnostics;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.Views.Editors.Matrix;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Notifications;
using Mocassin.App.Views.Editors.Energy;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Views;

/// <summary>Verifies the explicit tooltip policy and first-slice XAML accessibility coverage.</summary>
[Trait("Tier", "PR-fast")]
public sealed class ToolTipContractTests
{
    private static readonly string[] firstSliceFiles =
    [
        "Shell/ShellView.axaml",
        "Shell/ProjectsRegionView.axaml",
        "Shell/DocumentsRegionView.axaml",
        "Shell/InspectorRegionView.axaml",
        "Shell/StatusBarView.axaml",
        "Documents/WelcomeDocumentView.axaml",
        "Documents/Project/ProjectOverviewView.axaml",
        "Documents/Project/ProjectJsonView.axaml",
        "Commands/CommandPaletteView.axaml",
        "Commands/ShortcutCheatSheetView.axaml",
        "Settings/SettingsDialogView.axaml",
        "Dialogs/ConfirmDialogView.axaml",
        "Dialogs/ChoiceDialogView.axaml",
        "Dialogs/TextPromptDialogView.axaml",
        "Dialogs/ProgressDialogView.axaml",
        "Dialogs/ErrorDialogView.axaml",
        "Dialogs/CrashDialogView.axaml",
        "Dialogs/DialogHost.axaml",
        "Notifications/NotificationHostView.axaml",
        "Consoles/ConsoleView.axaml",
        "Consoles/ApplicationConsoleView.axaml",
        "Consoles/ProblemsView.axaml",
        "Editors/ModelEditorDocumentView.axaml",
        "Editors/ModelTableSurface.axaml",
        "Editors/Energy/EnergyFilterTableView.axaml",
        "Editors/Energy/SiteEnergies/SiteEnergiesSectionView.axaml",
        "Editors/Parameterization/CompletenessPanelView.axaml",
        "Editors/Parameterization/GroupEnergyEditorView.axaml",
        "Editors/Parameterization/PairEnergyEditorView.axaml",
        "Editors/Parameterization/ParameterizationTemplateDetailView.axaml",
        "Editors/Parameterization/ParameterizationWorkspaceEmptyStateView.axaml",
        "Editors/Parameterization/TransitionFrequencyEditorView.axaml",
        "Dialogs/RebaseDialogView.axaml",
        "Editors/Simulations/SimulationDetailView.axaml",
        "Documents/JobTemplateEditorDocumentView.axaml",
        "Editors/JobTemplates/JobTemplateTemplateDetailView.axaml",
        "Editors/JobTemplates/JobTemplateCollectionDetailView.axaml",
        "Editors/JobTemplates/JobTemplateConfigDetailView.axaml",
        "Editors/JobTemplates/JobTemplateNewTemplateView.axaml",
        "Editors/JobTemplates/JobTemplateNewCollectionView.axaml",
        "Editors/JobTemplates/JobTemplateExpansionPreviewView.axaml",
        "Editors/JobTemplates/JobTemplateSettingsFormView.axaml",
        "Editors/Build/BuildWorkspaceDocumentView.axaml",
        "Editors/Build/BuildTemplateDetailView.axaml",
        "Editors/Build/BuildPanelView.axaml",
        "Editors/Build/BuildDeployHistoryView.axaml",
        "Editors/Build/BuildJobTableView.axaml",
        "Editors/Build/BuildRecoveryBannerView.axaml",
    ];

    private static readonly HashSet<string> interactiveTags = new(StringComparer.Ordinal)
    {
        "Button", "TextBox", "ComboBox", "CheckBox", "Slider", "ListBox", "TreeView", "TabControl",
        "MenuItem", "GridSplitter",
    };

    [Fact]
    public Task HelpTextAloneCreatesNoTooltipAndExplicitLocalTipWins() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var normal = new Button { Content = "Normal" };
                AutomationProperties.SetHelpText(normal, "  Helpful text.  ");
                var blank = new Button { Content = "Blank" };
                AutomationProperties.SetHelpText(blank, string.Empty);
                var explicitTip = new Button { Content = "Explicit" };
                AutomationProperties.SetHelpText(explicitTip, "Ignored help");
                ToolTip.SetTip(explicitTip, "Local tip");
                var panel = new StackPanel();
                panel.Children.Add(normal);
                panel.Children.Add(blank);
                panel.Children.Add(explicitTip);
                var window = new Window { Width = 300, Height = 200, Content = panel };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Equal("  Helpful text.  ", AutomationProperties.GetHelpText(normal));
                    Assert.Null(ToolTip.GetTip(normal));
                    Assert.Null(ToolTip.GetTip(blank));
                    Assert.Equal("Local tip", ToolTip.GetTip(explicitTip));

                    AutomationProperties.SetHelpText(blank, "   ");
                    HeadlessSession.Pump(window);
                    Assert.Null(ToolTip.GetTip(blank));

                    AutomationProperties.SetHelpText(blank, "Changed");
                    HeadlessSession.Pump(window);
                    Assert.Null(ToolTip.GetTip(blank));

                    AutomationProperties.SetHelpText(blank, " ");
                    HeadlessSession.Pump(window);
                    Assert.Null(ToolTip.GetTip(blank));
                    Assert.Equal("Local tip", ToolTip.GetTip(explicitTip));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task MatrixControlClearedCellHelpProducesNoTooltip() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var matrix = new MatrixViewModel();
                matrix.EnableEditing(new PlainEditHandler());
                matrix.Set(
                    "Test",
                    "Editable matrix",
                    "Row \\ Column",
                    ["C"],
                    [new MatrixRowViewModel("R", [new MatrixCellViewModel("0", null, MatrixCellState.Normal, "R C")])]);
                var control = new MatrixControl { DataContext = matrix };
                var window = new Window { Width = 400, Height = 200, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    control.Focus();
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    var editor = Assert.Single(
                        control.GetVisualDescendants().OfType<TextBox>(),
                        box => box.IsVisible);
                    Assert.Equal(string.Empty, AutomationProperties.GetHelpText(editor));
                    Assert.Null(ToolTip.GetTip(editor));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task MatrixControlKeepsExplicitCellTooltip() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                var matrix = new MatrixViewModel();
                matrix.EnableEditing(new PlainEditHandler());
                matrix.Set(
                    "Test",
                    "Editable matrix",
                    "Row \\ Column",
                    ["C"],
                    [
                        new MatrixRowViewModel(
                            "R",
                            [
                                new MatrixCellViewModel(
                                    "2",
                                    "Position 1: A → A",
                                    MatrixCellState.Highlighted,
                                    "R C 2"),
                            ]),
                    ]);
                var control = new MatrixControl { DataContext = matrix };
                var window = new Window { Width = 400, Height = 200, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var cell = control.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => block.Text == "2");
                    Assert.Contains("R C 2", AutomationProperties.GetName(cell), StringComparison.Ordinal);
                    Assert.Equal("Position 1: A → A", ToolTip.GetTip(cell));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public void EveryFirstSliceInteractiveControlDeclaresHelpTextOrExplicitTooltip()
    {
        var views = RepositoryPaths.Combine("src", "dotnet", "Mocassin.App.Views");
        foreach (var relative in firstSliceFiles)
        {
            var path = Path.Combine(views, relative.Replace('/', Path.DirectorySeparatorChar));
            var document = XDocument.Parse(File.ReadAllText(path), LoadOptions.SetLineInfo);
            foreach (var element in document.Descendants())
            {
                if (!interactiveTags.Contains(element.Name.LocalName))
                {
                    continue;
                }

                var helpAttributes = element.Attributes().Where(attribute =>
                    attribute.Name.LocalName.EndsWith(".HelpText", StringComparison.Ordinal)
                    || attribute.Name.LocalName.EndsWith(".Tip", StringComparison.Ordinal)).ToList();
                Assert.True(
                    helpAttributes.Count > 0,
                    $"{relative}:{((System.Xml.IXmlLineInfo)element).LineNumber} {element.Name.LocalName} has no HelpText or explicit tooltip.");
                Assert.All(helpAttributes, attribute =>
                    Assert.False(
                        string.IsNullOrWhiteSpace(attribute.Value),
                        $"{relative}:{((System.Xml.IXmlLineInfo)element).LineNumber} {element.Name.LocalName} has blank {attribute.Name.LocalName}."));
            }
        }
    }

    [Fact]
    public Task MainMenuItemsUseCommandDescriptionsAsAccessibleHelpText() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var menu = window.GetVisualDescendants().OfType<Menu>()
                        .Single(control => AutomationProperties.GetName(control) == "Main menu");
                    Assert.All(
                        menu.Items.OfType<MenuItem>(),
                        topLevel => Assert.Null(ToolTip.GetTip(topLevel)));
                    var file = menu.Items.OfType<MenuItem>().Single(item => item.Header?.ToString() == "_File");
                    var items = file.Items.OfType<MenuItem>().ToList();
                    Assert.NotEmpty(items);
                    Assert.All(items, item =>
                    {
                        var help = AutomationProperties.GetHelpText(item);
                        Assert.False(string.IsNullOrWhiteSpace(help), $"Menu item '{item.Header}' has no help text.");
                        Assert.Null(ToolTip.GetTip(item));
                    });
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task KeptSpecialTooltipsRemainExplicit() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                var target = workspace.Combine("special-tooltips.mocprj");
                File.Copy(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"), target);
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    await shell.OpenProjectPathAsync(target);
                    HeadlessSession.Pump(window);

                    var seedBlock = window.GetVisualDescendants().OfType<TextBlock>()
                        .Single(candidate => candidate.Name == "MasterSeedText");
                    Assert.Equal(
                        shell.Workspace.ActiveProject!.Project.Metadata.MasterSeed,
                        ToolTip.GetTip(seedBlock));

                    var tabs = window.GetVisualDescendants().OfType<TabControl>()
                        .Single(control => AutomationProperties.GetName(control) == "Document tabs");
                    AssertTabTitleTooltip(tabs, DocumentKinds.ProjectOverview);
                    Assert.Equal(target, shell.Workspace.ActiveProject!.Path);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", shell.Workspace.ActiveProject!.Id, "json"),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    AssertTabTitleTooltip(tabs, DocumentKinds.ProjectJson);

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Particle, shell.Workspace.ActiveProject!.Id),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    AssertTabTitleTooltip(tabs, DocumentKinds.ModelParticles);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ProblemsHintTooltipIsExplicitAndBlankHintHasNoTooltip() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var problems = shell.Console.Channels.OfType<ProblemsChannelViewModel>().Single();
                    shell.Console.ActiveChannel = problems;
                    var launcher = host.Services.GetRequiredService<IShellLauncher>();
                    problems.Items.Add(
                        new DiagnosticItemViewModel(
                            new Diagnostic(
                                "TRN001",
                                DiagnosticSeverity.Error,
                                "Invalid transition.",
                                hint: "Use an authored particle ID or the implicit void particle."),
                            "validation",
                            shell.Navigation,
                            launcher));
                    problems.Items.Add(
                        new DiagnosticItemViewModel(
                            new Diagnostic("TRN002", DiagnosticSeverity.Warning, "Missing reverse link."),
                            "validation",
                            shell.Navigation,
                            launcher));
                    problems.Items.Add(
                        new DiagnosticItemViewModel(
                            new Diagnostic("TRN003", DiagnosticSeverity.Info, "Blank hint diagnostic.", hint: "   "),
                            "validation",
                            shell.Navigation,
                            launcher));
                    HeadlessSession.Pump(window);

                    var list = window.GetVisualDescendants().OfType<ListBox>()
                        .Single(control => AutomationProperties.GetName(control) == "Validation entries");
                    var items = list.GetVisualDescendants().OfType<ListBoxItem>().ToList();
                    Assert.Equal(3, items.Count);
                    foreach (var listItem in items)
                    {
                        var item = Assert.IsType<DiagnosticItemViewModel>(listItem.DataContext);
                        var row = listItem.GetVisualDescendants().OfType<Grid>()
                            .Single(grid => grid.ColumnDefinitions.Count == 5);
                        if (string.IsNullOrWhiteSpace(item.Diagnostic.Hint))
                        {
                            Assert.Null(item.Hint);
                            Assert.Null(ToolTip.GetTip(row));
                        }
                        else
                        {
                            Assert.Equal(item.Diagnostic.Hint, item.Hint);
                            Assert.Equal(item.Diagnostic.Hint, ToolTip.GetTip(row));
                        }
                    }

                    Assert.Contains(
                        items,
                        candidate => ((DiagnosticItemViewModel)candidate.DataContext!).Diagnostic.Hint is null);
                    Assert.Contains(
                        items,
                        candidate => ((DiagnosticItemViewModel)candidate.DataContext!).Diagnostic.Hint == "   ");
                    Assert.Contains(
                        items,
                        candidate => !string.IsNullOrWhiteSpace(
                            ((DiagnosticItemViewModel)candidate.DataContext!).Diagnostic.Hint));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task FirstSliceRealizedControlsExposeHelpTextAndNoGenericTooltips() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                var target = workspace.Combine("tooltips.mocprj");
                File.Copy(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"), target);
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    await shell.OpenProjectPathAsync(target);
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndNoGenericTooltips(window, "overview");
                    AssertAllControlsHaveNoTooltips(
                        window.GetVisualDescendants().OfType<ProjectsRegionView>().Single(),
                        "projects region");
                    AssertAllControlsHaveNoTooltips(
                        window.GetVisualDescendants().OfType<StatusBarView>().Single(),
                        "status bar");

                    var projectsRegion = window.GetVisualDescendants().OfType<ProjectsRegionView>().Single();
                    var explorerLabel = projectsRegion.GetVisualDescendants().OfType<TextBlock>()
                        .First(block => block.DataContext is ExplorerNode node && block.Text == node.Label);
                    Assert.Equal(
                        ((ExplorerNode)explorerLabel.DataContext!).HelpText,
                        AutomationProperties.GetHelpText(explorerLabel));

                    Assert.All(
                        window.GetVisualDescendants().OfType<GridSplitter>(),
                        splitter =>
                        {
                            Assert.Null(ToolTip.GetTip(splitter));
                            Assert.False(
                                string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(splitter)),
                                $"Splitter '{AutomationProperties.GetName(splitter)}' has no HelpText.");
                        });

                    shell.ShowPaletteCommand.Execute(null);
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndNoGenericTooltips(window, "palette");
                    var palette = window.GetVisualDescendants().OfType<Grid>()
                        .Single(control => AutomationProperties.GetName(control) == "Command palette");
                    AssertAllControlsHaveNoTooltips(palette, "command palette");
                    shell.IsPaletteOpen = false;
                    HeadlessSession.Pump(window);

                    shell.ShowShortcutsCommand.Execute(null);
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndNoGenericTooltips(window, "cheat sheet");
                    shell.IsCheatSheetOpen = false;
                    HeadlessSession.Pump(window);

                    shell.Settings.Open();
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndNoGenericTooltips(window, "settings");
                    shell.Settings.CloseCommand.Execute(null);
                    HeadlessSession.Pump(window);

                    host.Services.GetRequiredService<INotificationService>().Show(
                        new NotificationRequest("Sweep notification.", NotificationSeverity.Warning));
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndNoGenericTooltips(window, "notification");

                    var session = host.Services
                        .GetRequiredService<Mocassin.App.ViewModels.Projects.IProjectSessionService>()
                        .ActiveSession!;
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", session.Id, "json"),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndNoGenericTooltips(window, "project JSON");

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Particle, session.Id),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndNoGenericTooltips(window, "particle editor");

                    var tabs = window.GetVisualDescendants().OfType<TabControl>()
                        .Single(control => AutomationProperties.GetName(control) == "Document tabs");
                    var tabItem = tabs.GetVisualDescendants().OfType<TabItem>().First();
                    var contextTarget = tabItem.GetVisualDescendants().OfType<StackPanel>()
                        .First(panel => panel.ContextMenu is not null);
                    contextTarget.ContextMenu!.Open(contextTarget);
                    HeadlessSession.Pump(window);
                    var tabMenuItems = contextTarget.ContextMenu.Items.OfType<MenuItem>().ToList();
                    Assert.NotEmpty(tabMenuItems);
                    Assert.All(
                        tabMenuItems,
                        item => AssertHelpWithoutGenericTooltip(item, "tab context menu"));
                    contextTarget.ContextMenu.Close();

                    var rows = window.GetVisualDescendants().OfType<ListBox>()
                        .Single(control => AutomationProperties.GetName(control) == "Model table rows");
                    var firstRow = rows.GetVisualDescendants().OfType<ListBoxItem>().First();
                    var rowPoint = firstRow.TranslatePoint(
                        new Point(firstRow.Bounds.Width / 2d, firstRow.Bounds.Height / 2d),
                        window)!.Value;
                    window.MouseDown(rowPoint, MouseButton.Right, RawInputModifiers.RightMouseButton);
                    window.MouseUp(rowPoint, MouseButton.Right, RawInputModifiers.RightMouseButton);
                    HeadlessSession.Pump(window);
                    var listMenu = Assert.IsType<ContextMenu>(rows.ContextMenu);
                    var listMenuItems = listMenu.Items.OfType<MenuItem>().ToList();
                    Assert.NotEmpty(listMenuItems);
                    Assert.All(
                        listMenuItems,
                        item => AssertHelpWithoutGenericTooltip(item, "list context menu"));
                    listMenu.Close();
                }
                finally
                {
                    window.Close();
                }

                var filterWindow = new Window
                {
                    Width = 900,
                    Height = 500,
                    Content = new EnergyFilterTableView
                    {
                        DataContext = new EnergyFilterTableViewModel(true),
                    },
                };
                try
                {
                    filterWindow.Show();
                    HeadlessSession.Pump(filterWindow);
                    AssertRealizedHelpAndNoGenericTooltips(filterWindow, "energy filters");
                }
                finally
                {
                    filterWindow.Close();
                }
            });

    private static void AssertTabTitleTooltip(TabControl tabs, string kind)
    {
        var tabItem = tabs.GetVisualDescendants().OfType<TabItem>()
            .Single(tab => tab.DataContext is DocumentViewModel candidate && candidate.Key.Kind == kind);
        var document = Assert.IsAssignableFrom<DocumentViewModel>(tabItem.DataContext);
        var title = tabItem.GetVisualDescendants().OfType<TextBlock>()
            .Single(block => block.Text == document.Title);
        Assert.False(string.IsNullOrWhiteSpace(document.ToolTip));
        Assert.Equal(document.ToolTip, ToolTip.GetTip(title));
    }

    private static void AssertRealizedHelpAndNoGenericTooltips(Avalonia.Visual root, string surface)
    {
        var interactive = root.GetVisualDescendants()
            .OfType<Control>()
            .Where(control => control.IsEffectivelyVisible && interactiveTags.Contains(control.GetType().Name))
            .ToList();
        Assert.NotEmpty(interactive);
        Assert.All(interactive, control => AssertHelpWithoutGenericTooltip(control, surface));
    }

    private static void AssertHelpWithoutGenericTooltip(Control control, string surface)
    {
        var help = AutomationProperties.GetHelpText(control);
        Assert.False(
            string.IsNullOrWhiteSpace(help),
            $"{surface}: {control.GetType().Name} '{AutomationProperties.GetName(control)}' has no HelpText.");
        var tip = ToolTip.GetTip(control);
        Assert.True(
            tip is null,
            $"{surface}: {control.GetType().Name} '{AutomationProperties.GetName(control)}' has a generic tooltip '{tip}'.");
    }

    private static void AssertAllControlsHaveNoTooltips(Avalonia.Visual root, string surface)
    {
        var controls = root.GetVisualDescendants().OfType<Control>().ToList();
        Assert.NotEmpty(controls);
        Assert.All(
            controls,
            control =>
            {
                var tip = ToolTip.GetTip(control);
                Assert.True(
                    tip is null,
                    $"{surface}: {control.GetType().Name} '{AutomationProperties.GetName(control)}' has a tooltip '{tip}'.");
            });
    }

    private sealed class PlainEditHandler : IMatrixEditHandler
    {
        public bool IsCellEditable(MatrixCellAddress address) => true;

        public string? GetError(MatrixCellAddress address) => null;

        public MatrixEditResult Commit(MatrixCellAddress address, string text) => MatrixEditResult.Applied(true);

        public Task CopyAsync(MatrixSelection selection) => Task.CompletedTask;

        public Task PasteAsync(MatrixCellAddress target) => Task.CompletedTask;

        public void Clear(MatrixSelection selection)
        {
        }
    }
}
