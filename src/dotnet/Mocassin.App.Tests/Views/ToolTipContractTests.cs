// SPDX-License-Identifier: MIT

using System.Xml.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.Views.Editors.Matrix;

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

    private static readonly HashSet<string> interactiveTags = new(StringComparer.Ordinal)
    {
        "Button", "TextBox", "ComboBox", "CheckBox", "Slider", "ListBox", "TreeView", "TabControl",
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

                var hasHelp = element.Attributes().Any(attribute =>
                    attribute.Name.LocalName.EndsWith(".HelpText", StringComparison.Ordinal)
                    || attribute.Name.LocalName.EndsWith(".Tip", StringComparison.Ordinal));
                Assert.True(
                    hasHelp,
                    $"{relative}:{((System.Xml.IXmlLineInfo)element).LineNumber} {element.Name.LocalName} has no HelpText or explicit tooltip.");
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
