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

/// <summary>Verifies the single-source HelpText to ToolTip bridge and first-slice XAML coverage.</summary>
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
    ];

    /// <summary>
    /// Controls deliberately outside the first-slice help-text sweep because Package B removes them before their
    /// replacement UI is settled. Their absence keeps Package A and Package B from conflicting on removed controls.
    /// </summary>
    private static readonly HashSet<(string File, string Name)> helpTextExemptions = new()
    {
        ("Editors/ModelEditorDocumentView.axaml", "Bulk action value"),
        ("Editors/ModelEditorDocumentView.axaml", "Apply bulk action"),
    };

    private static readonly HashSet<string> interactiveTags = new(StringComparer.Ordinal)
    {
        "Button", "TextBox", "ComboBox", "CheckBox", "Slider", "ListBox", "TreeView", "TabControl",
        "MenuItem", "GridSplitter",
    };

    [Fact]
    public Task BridgeMirrorsNonEmptyHelpTextAndSuppressesBlankHelp() =>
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
                    Assert.Equal("Helpful text.", ToolTip.GetTip(normal));
                    Assert.Null(ToolTip.GetTip(blank));
                    Assert.Equal("Local tip", ToolTip.GetTip(explicitTip));

                    AutomationProperties.SetHelpText(blank, "   ");
                    HeadlessSession.Pump(window);
                    Assert.Null(ToolTip.GetTip(blank));

                    AutomationProperties.SetHelpText(blank, "Changed");
                    HeadlessSession.Pump(window);
                    Assert.Equal("Changed", ToolTip.GetTip(blank));

                    AutomationProperties.SetHelpText(blank, " ");
                    HeadlessSession.Pump(window);
                    Assert.Null(ToolTip.GetTip(blank));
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

                var automationName = element.Attributes()
                    .FirstOrDefault(attribute => attribute.Name.LocalName.EndsWith(".Name", StringComparison.Ordinal))
                    ?.Value;
                if (helpTextExemptions.Contains((relative, automationName ?? string.Empty)))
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
                    var file = menu.Items.OfType<MenuItem>().Single(item => item.Header?.ToString() == "_File");
                    var items = file.Items.OfType<MenuItem>().ToList();
                    Assert.NotEmpty(items);
                    Assert.All(items, item =>
                    {
                        var help = AutomationProperties.GetHelpText(item);
                        Assert.False(string.IsNullOrWhiteSpace(help), $"Menu item '{item.Header}' has no help text.");
                        Assert.Equal(help, ToolTip.GetTip(item));
                    });
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task FirstSliceRealizedControlsExposeHelpTextAndMatchingTooltips() =>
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
                    AssertRealizedHelpAndTooltips(window, "overview");

                    shell.ShowPaletteCommand.Execute(null);
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndTooltips(window, "palette");
                    shell.IsPaletteOpen = false;
                    HeadlessSession.Pump(window);

                    shell.ShowShortcutsCommand.Execute(null);
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndTooltips(window, "cheat sheet");
                    shell.IsCheatSheetOpen = false;
                    HeadlessSession.Pump(window);

                    shell.Settings.Open();
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndTooltips(window, "settings");
                    shell.Settings.CloseCommand.Execute(null);
                    HeadlessSession.Pump(window);

                    host.Services.GetRequiredService<INotificationService>().Show(
                        new NotificationRequest("Sweep notification.", NotificationSeverity.Warning));
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndTooltips(window, "notification");

                    var session = host.Services
                        .GetRequiredService<Mocassin.App.ViewModels.Projects.IProjectSessionService>()
                        .ActiveSession!;
                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath("project", session.Id, "json"),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndTooltips(window, "project JSON");

                    Assert.True(await shell.Navigation.NavigateToAsync(
                        new ModelPath(ModelEditorDomains.Particle, session.Id),
                        NavigationIntent.Activate));
                    HeadlessSession.Pump(window);
                    AssertRealizedHelpAndTooltips(window, "particle editor");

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
                        item => AssertHelpAndTooltip(item, "tab context menu"));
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
                        item => AssertHelpAndTooltip(item, "list context menu"));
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
                    AssertRealizedHelpAndTooltips(filterWindow, "energy filters");
                }
                finally
                {
                    filterWindow.Close();
                }
            });

    private static void AssertRealizedHelpAndTooltips(Avalonia.Visual root, string surface)
    {
        var interactive = root.GetVisualDescendants()
            .OfType<Control>()
            .Where(control => control.IsEffectivelyVisible && interactiveTags.Contains(control.GetType().Name))
            .ToList();
        Assert.NotEmpty(interactive);
        Assert.All(interactive, control =>
        {
            if (control.FindAncestorOfType<Border>()?.Name == "ActionBarCard")
            {
                return;
            }

            AssertHelpAndTooltip(control, surface);
        });
    }

    private static void AssertHelpAndTooltip(Control control, string surface)
    {
        var help = AutomationProperties.GetHelpText(control);
        Assert.False(
            string.IsNullOrWhiteSpace(help),
            $"{surface}: {control.GetType().Name} '{AutomationProperties.GetName(control)}' has no HelpText.");
        Assert.Equal(help.Trim(), ToolTip.GetTip(control));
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
