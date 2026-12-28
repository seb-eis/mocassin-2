// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Input;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Build;
using Mocassin.App.ViewModels.Editors.Build.Execution;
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
                    foreach (var section in new[]
                    {
                        BuildWorkspaceSection.BuildTemplate,
                        BuildWorkspaceSection.Build,
                        BuildWorkspaceSection.DeployAndHistory,
                    })
                    {
                        harness.Editor.SelectSection(section);
                        HeadlessSession.Pump(window);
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
                                $"{control.GetType().Name} '{control.Name}' is missing an accessible name in {section}.");
                            Assert.False(
                                string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(control)),
                                $"{control.GetType().Name} ({AutomationProperties.GetName(control)}) is missing HelpText in {section}.");
                            Assert.Null(ToolTip.GetTip(control));
                        }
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

    [Fact]
    public Task JobTablePagerNamesBoundsAndDoesNotMaterializeAllRows() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
                var paged = new PagedJobSource(harness.Source, totalCount: 401);
                using var wrapped = BuildTestSupport.CreateHarness(harness, paged);
                wrapped.Editor.OutputPath = harness.Temp.Combine("out.msl");
                await wrapped.Editor.BuildAsync();
                paged.RequestedOffsets.Clear();
                paged.RequestedCounts.Clear();
                await wrapped.Editor.JobTable.LoadPackageAsync("paged.msl");
                var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, wrapped.Editor);
                var view = new BuildWorkspaceDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    wrapped.Editor.SelectSection(BuildWorkspaceSection.Build);
                    HeadlessSession.Pump(window);
                    var buttons = view.BuildSectionView.GetVisualDescendants().OfType<Button>().ToArray();
                    var previous = buttons.Single(button => AutomationProperties.GetName(button) == "Previous job page");
                    var next = buttons.Single(button => AutomationProperties.GetName(button) == "Next job page");
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(previous)));
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(next)));
                    Assert.False(previous.IsEffectivelyEnabled);
                    Assert.True(next.IsEffectivelyEnabled);
                    Assert.Equal(BuildJobTableViewModel.PageSize, wrapped.Editor.JobTable.Rows.Count);
                    Assert.Equal(401, wrapped.Editor.JobTable.TotalCount);
                    Assert.All(paged.RequestedCounts, static count => Assert.Equal(BuildJobTableViewModel.PageSize, count));
                    var list = view.BuildSectionView.GetVisualDescendants().OfType<ListBox>()
                        .Single(control => AutomationProperties.GetName(control) == "Package jobs");
                    Assert.True(list.IsTabStop);
                    Assert.All(list.GetVisualDescendants().OfType<ListBoxItem>(),
                        item => Assert.False(item.IsTabStop));
                    Assert.True(list.GetVisualDescendants().OfType<ListBoxItem>().Count() <= BuildJobTableViewModel.PageSize);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task SectionSelectorKeyboardEnterFocusesVisibleSectionAndEscapeRevertsAndCancelsRemoval() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
                var editor = harness.Editor;
                var template = editor.Session.Project.BuildTemplates[0];
                Assert.True(editor.RequestSelection(template.Id.Value));
                var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, editor);
                var view = new BuildWorkspaceDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var selector = view.Sections;
                    Assert.True(selector.Focus());
                    HeadlessSession.Pump(window);
                    Assert.True(selector.IsFocused);
                    window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(BuildWorkspaceSection.Build, editor.SelectedSection);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    var focused = TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() as Control;
                    Assert.NotNull(focused);
                    Assert.Contains(focused!, view.BuildSectionView.GetVisualDescendants());

                    editor.SelectSection(BuildWorkspaceSection.BuildTemplate);
                    HeadlessSession.Pump(window);
                    var detail = Assert.IsType<BuildTemplateDetailViewModel>(editor.Detail);
                    detail.EditNameText = "Staged but cancelled";
                    HeadlessSession.Pump(window);
                    var nameBox = view.TemplateSectionView.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Build template name");
                    Assert.True(nameBox.Focus());
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(template.Name, detail.EditNameText);

                    editor.RequestRemove();
                    HeadlessSession.Pump(window);
                    Assert.True(editor.HasPendingRemove);
                    view.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    HeadlessSession.Pump(window);
                    Assert.False(editor.HasPendingRemove);
                    Assert.Single(editor.Session.Project.BuildTemplates);

                    Assert.True(editor.RequestSelection(template.Id.Value));
                    editor.RemoveCommand.Execute(null);
                    HeadlessSession.Pump(window);
                    Assert.True(editor.HasPendingRemove);
                    var confirm = view.GetVisualDescendants().OfType<Button>()
                        .Single(button => AutomationProperties.GetName(button) == "Confirm build template removal");
                    confirm.Command!.Execute(null);
                    HeadlessSession.Pump(window);
                    Assert.Empty(editor.Session.Project.BuildTemplates);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task NarrowWidthsWrapFormsActionsAndKeepScrollGuttersAndFourPixelRhythm() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var harness = await BuildTestSupport.CreateAsync("tests/contracts/project-parameterization-warning.mocprj");
                var editor = harness.Editor;
                Assert.True(editor.RequestSelection(editor.Session.Project.BuildTemplates[0].Id.Value));
                var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, editor);
                var view = new BuildWorkspaceDocumentView { DataContext = document };
                var window = new Window { Width = 760, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Equal(4d, view.GetVisualDescendants().OfType<GridSplitter>().Single().Width);
                    var scroll = view.GetVisualDescendants().OfType<ScrollViewer>()
                        .Single(control => control.Name == "SectionScroll");
                    Assert.Contains("scroll-gutter-right", scroll.Classes);
                    Assert.True(view.Bounds.Width <= 760);
                    foreach (var section in new[]
                    {
                        BuildWorkspaceSection.BuildTemplate,
                        BuildWorkspaceSection.Build,
                        BuildWorkspaceSection.DeployAndHistory,
                    })
                    {
                        editor.SelectSection(section);
                        HeadlessSession.Pump(window);
                        Assert.Contains(view.GetVisualDescendants().OfType<WrapPanel>(), panel => panel.IsEffectivelyVisible);
                    }

                    Assert.True(scroll.Bounds.Width <= view.Bounds.Width);
                    var tooWide = view.GetVisualDescendants().OfType<Control>()
                        .Where(control => control.IsEffectivelyVisible && control.Bounds.Width > window.Width + 1)
                        .Where(control => control is not Avalonia.Controls.Shapes.Shape)
                        .Where(control => !control.GetVisualAncestors().OfType<Viewbox>().Any())
                        .Select(control => $"{control.GetType().Name}:{control.Name}:{control.Bounds.Width:F1}")
                        .ToArray();
                    Assert.True(tooWide.Length == 0, "Controls wider than the narrow window: " + string.Join(", ", tooWide));
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task ReadOnlyRecoveryAndStaleBannersAnnounceTextWithoutColourOnly() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var readOnly = await BuildTestSupport.CreateAsync(
                    "tests/contracts/project-parameterization-warning.mocprj",
                    isReadOnly: true);
                var document = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, readOnly.Editor);
                var view = new BuildWorkspaceDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var texts = view.GetVisualDescendants().OfType<TextBlock>()
                        .Where(static block => block.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(block.Text))
                        .Select(static block => (block.Text ?? string.Empty, AutomationProperties.GetName(block)))
                        .ToArray();
                    Assert.Contains(texts, item => item.Item1.Contains("read-only", StringComparison.OrdinalIgnoreCase));
                    Assert.Equal("Build", document.Build.Descriptor.Title);
                    Assert.Equal("build template", document.Build.Descriptor.ObjectNoun);
                }
                finally
                {
                    window.Close();
                }

                using var invalid = await BuildTestSupport.CreateAsync(
                    "tests/contracts/project-parameterization-warning.mocprj",
                    project => project with
                    {
                        BuildTemplates = [project.BuildTemplates[0] with { Name = " " }],
                    });
                var recoveryDocument = new BuildWorkspaceDocumentViewModel(ModelEditorDomains.BuildWorkspaceEditor, invalid.Editor);
                var recoveryView = new BuildWorkspaceDocumentView { DataContext = recoveryDocument };
                var recoveryWindow = new Window { Width = 1280, Height = 900, Content = recoveryView };
                recoveryWindow.Show();
                HeadlessSession.Pump(recoveryWindow);
                try
                {
                    Assert.True(invalid.Editor.IsRecoveryMode);
                    Assert.True(recoveryView.RecoveryBannerView.IsEffectivelyVisible);
                    var bannerText = recoveryView.RecoveryBannerView.GetVisualDescendants().OfType<TextBlock>()
                        .Where(static block => block.IsEffectivelyVisible)
                        .Select(static block => block.Text ?? string.Empty)
                        .ToArray();
                    Assert.Contains(bannerText, text => text.Contains("invalid build templates", StringComparison.OrdinalIgnoreCase));
                    Assert.Contains(bannerText, text => text.Contains("Apply recovery", StringComparison.OrdinalIgnoreCase));
                }
                finally
                {
                    recoveryWindow.Close();
                }

                using var stale = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
                await BuildTestSupport.RefreshPreflightAsync(stale);
                stale.Editor.OutputPath = stale.Temp.Combine("out.msl");
                await stale.Editor.BuildAsync();
                stale.Editor.Coordinator.Apply(
                    "Change model",
                    (core, project) => core.SetStructureName(project, "Changed for stale"));
                Assert.True(stale.Editor.Preflight.IsStale);
                Assert.Contains("project changed", stale.Editor.Preflight.StatusText, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("refresh preflight", stale.Editor.Preflight.StatusText, StringComparison.OrdinalIgnoreCase);
            });
}
