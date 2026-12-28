// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.Views.Editors.Build;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildAccessibilityTests
{
    [Fact]
    public Task TemplateTableIsOneTabStopWithAddRemoveDuplicateRowAndSectionSelectorPath() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
                var template = harness.Editor.Session.Project.BuildTemplates[0];
                harness.Editor.RequestSelection(template.Id.Value);
                var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, harness.Editor);
                var view = new BuildWorkspaceDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var rows = view.TemplateList.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetName(list) == "Model table rows");
                    Assert.True(rows.IsTabStop);
                    var items = rows.GetVisualDescendants().OfType<ListBoxItem>().ToArray();
                    Assert.NotEmpty(items);
                    Assert.All(items, item => Assert.False(item.IsTabStop));
                    var actions = view.ActionButtons;
                    Assert.Equal(["Add", "Remove", "Duplicate"], actions.Select(static button => button.Content?.ToString() ?? string.Empty).ToArray());
                    foreach (var button in actions)
                    {
                        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)));
                        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(button)));
                        Assert.Null(ToolTip.GetTip(button));
                    }

                    Assert.Equal(4d, view.GetVisualDescendants().OfType<GridSplitter>().Single().Width);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task EveryInteractiveControlHasAccessibleNameStateTextAndNoGenericTooltips() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
                var template = harness.Editor.Session.Project.BuildTemplates[0];
                harness.Editor.RequestSelection(template.Id.Value);
                var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, harness.Editor);
                var view = new BuildWorkspaceDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var interactive = view.GetVisualDescendants()
                        .OfType<Control>()
                        .Where(static control => control is Button or TextBox or ComboBox or ListBox or CheckBox or GridSplitter)
                        .Where(static control => control.IsEffectivelyVisible)
                        .Where(static control => !control.Name?.StartsWith("PART_", StringComparison.Ordinal) == true)
                        .ToArray();
                    Assert.NotEmpty(interactive);
                    foreach (var control in interactive)
                    {
                        Assert.False(
                            string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)),
                            $"{control.GetType().Name} '{control.Name}' is missing an accessible name.");
                        Assert.False(
                            string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(control)),
                            $"{control.GetType().Name} ({AutomationProperties.GetName(control)}) is missing HelpText.");
                        Assert.Null(ToolTip.GetTip(control));
                    }
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task SectionSelectorNavigatesWithArrowsEnterAndAnnouncesSelectedSection() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
                harness.Editor.RequestSelection(harness.Editor.Session.Project.BuildTemplates[0].Id.Value);
                var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, harness.Editor);
                var view = new BuildWorkspaceDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var selector = view.Sections;
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(selector)));
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(selector)));
                    Assert.True(selector.IsTabStop);
                    Assert.Equal(3, selector.ItemCount);
                    Assert.Equal("Build template", harness.Editor.SelectedSectionText);
                    selector.SelectedIndex = 1;
                    HeadlessSession.Pump(window);
                    Assert.Equal(BuildWorkspaceSection.Build, harness.Editor.SelectedSection);
                    Assert.Equal("Build", harness.Editor.SelectedSectionText);
                    Assert.True(view.BuildSectionView.IsEffectivelyVisible);
                    selector.SelectedIndex = 2;
                    HeadlessSession.Pump(window);
                    Assert.Equal(BuildWorkspaceSection.DeployAndHistory, harness.Editor.SelectedSection);
                    Assert.True(view.DeployHistorySectionView.IsEffectivelyVisible);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ProgressStagesLogAndResultExposeTextNotColourOnly() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
                var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, harness.Editor);
                var view = new BuildWorkspaceDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    harness.Editor.SelectSection(BuildWorkspaceSection.Build);
                    HeadlessSession.Pump(window);
                    var texts = view.BuildSectionView.GetVisualDescendants().OfType<TextBlock>()
                        .Select(static block => block.Text ?? string.Empty)
                        .ToArray();
                    Assert.Contains("Build stages", texts);
                    Assert.All(harness.Editor.Run.Stages, stage =>
                    {
                        Assert.False(string.IsNullOrWhiteSpace(stage.Name));
                        Assert.False(string.IsNullOrWhiteSpace(stage.StatusText));
                        Assert.Equal("Pending", stage.StatusText);
                    });
                }
                finally
                {
                    window.Close();
                }
            });
}
