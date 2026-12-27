// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Navigation;
using Mocassin.App.ViewModels.Icons;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.Views.Documents;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.Tests.Editors.JobTemplates;

[Trait("Tier", "PR-fast")]
public sealed class JobTemplateAccessibilityTests
{
    [Fact]
    public Task TreeIsOneTabStopWithAccessibleDepthAndExpandedStateAndNoGenericTooltips() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                editor.SelectNode(JobTemplateNodeRef.Template(entry.Project.JobTemplates[0].Id));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var tree = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetName(list) == "Job template tree");
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(tree)));
                    var items = tree.GetVisualDescendants().OfType<ListBoxItem>().ToArray();
                    Assert.NotEmpty(items);
                    Assert.All(items, item => Assert.False(item.IsTabStop));
                    Assert.All(
                        tree.GetVisualDescendants().OfType<Button>(),
                        button =>
                        {
                            Assert.False(button.IsTabStop);
                            Assert.False(button.Focusable);
                        });
                    var tabStops = new Control[] { tree }
                        .Concat(tree.GetVisualDescendants().OfType<Control>())
                        .Where(control => control.IsTabStop && control.Focusable)
                        .ToArray();
                    Assert.Single(tabStops);
                    Assert.Same(tree, tabStops[0]);
                    var row = items[0];
                    var node = Assert.IsType<JobTemplateTreeNodeViewModel>(row.DataContext);
                    Assert.Equal(node.AccessibleName, AutomationProperties.GetName(row));
                    Assert.Equal(node.HelpText, AutomationProperties.GetHelpText(row));
                    Assert.Contains("Template", node.AccessibleName);
                    Assert.Contains("depth 0", node.AccessibleName);
                    Assert.Contains("expanded", node.AccessibleName);
                    var collectionNode = editor.TreeNodes.First(candidate => candidate.KindLabel == "Collection");
                    Assert.Contains("depth 1", collectionNode.AccessibleName);
                    Assert.Contains("collapsed", collectionNode.AccessibleName);
                    Assert.Null(ToolTip.GetTip(tree));
                    var actionButtons = view.TreeActionRow.Children.OfType<Button>().ToArray();
                    Assert.Equal(["Add", "Remove", "Duplicate", "Move up", "Move down"], actionButtons.Select(b => b.Content?.ToString()));
                    Assert.All(actionButtons, button =>
                    {
                        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)));
                        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(button)));
                        Assert.Null(ToolTip.GetTip(button));
                    });
                    var splitter = view.EditorSplitter;
                    Assert.True(splitter.Focusable);
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(splitter)));
                    Assert.Equal(4d, splitter.Width);
                }
                finally
                {
                    window.Close();
                }
            });


    [Fact]
    public async Task TreeAccessibleNamesCarryKindDepthParentAndExpandedState()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var template = entry.Project.JobTemplates[0];
        var collection = template.Collections!.Value[0];
        var config = collection.Configs!.Value[0];
        Assert.True(editor.SelectNode(JobTemplateNodeRef.Config(config.Id)));
        var templateNode = editor.TreeNodes.Single(node => node.Reference == JobTemplateNodeRef.Template(template.Id));
        var collectionNode = editor.TreeNodes.Single(node => node.Reference == JobTemplateNodeRef.Collection(collection.Id));
        var configNode = editor.TreeNodes.Single(node => node.Reference == JobTemplateNodeRef.Config(config.Id));
        Assert.Equal("Template", templateNode.KindLabel);
        Assert.Contains("depth 0", templateNode.AccessibleName);
        Assert.Contains("expanded", templateNode.AccessibleName);
        Assert.Contains("Collection", collectionNode.AccessibleName);
        Assert.Contains("depth 1 of", collectionNode.AccessibleName);
        Assert.Contains(template.Name, collectionNode.AccessibleName);
        Assert.Contains("expanded", collectionNode.AccessibleName);
        Assert.Contains("Configuration", configNode.AccessibleName);
        Assert.Contains("depth 2 of", configNode.AccessibleName);
        Assert.Contains($"{template.Name} / {collection.Name}", configNode.AccessibleName);
        Assert.Contains("Enter", configNode.HelpText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(32d, configNode.Indent);
    }

    [Fact]
    public Task EveryInteractiveControlHasNameHelpTextAndNoGenericTooltips() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                var config = template.Collections!.Value[0].Configs!.Value[0];
                editor.SelectNode(JobTemplateNodeRef.Config(config.Id));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var interactive = view.GetVisualDescendants()
                        .OfType<Control>()
                        .Where(static control => control is Button or TextBox or ComboBox or ListBox or CheckBox or GridSplitter)
                        .Where(static control => !control.Name?.StartsWith("PART_", StringComparison.Ordinal) == true)
                        .ToArray();
                    Assert.NotEmpty(interactive);
                    foreach (var control in interactive)
                    {
                        Assert.False(
                            string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)),
                            $"{control.GetType().Name} '{control.Name}' (parent {control.GetVisualParent()?.GetType().Name}) is missing an accessible name.");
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
    public Task NestedDopingAndOptimizerScopesKeepDocumentKeysFromLeaking() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                var config = template.Collections!.Value[0].Configs!.Value[0];
                editor.SelectNode(JobTemplateNodeRef.Config(config.Id));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1280, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var fraction = view.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Doping fraction");
                    Assert.True(NestedEditorScope.IsWithin(fraction));
                    fraction.Focus();
                    HeadlessSession.Pump(window);
                    fraction.Text = "0.125";
                    fraction.CaretIndex = 3;
                    var nodesBefore = editor.TreeNodes.Count;
                    var detailBefore = editor.Detail;
                    var configDetail = Assert.IsType<JobTemplateConfigDetailViewModel>(detailBefore);
                    var undoBefore = entry.Session.Document.UndoStack.Length;
                    window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(2, fraction.CaretIndex);
                    window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(3, fraction.CaretIndex);
                    window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(0, fraction.CaretIndex);
                    window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(5, fraction.CaretIndex);
                    window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                    window.KeyPress(Key.N, RawInputModifiers.Control, PhysicalKey.N, null);
                    window.KeyPress(Key.D, RawInputModifiers.Control, PhysicalKey.D, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(nodesBefore, editor.TreeNodes.Count);
                    Assert.Same(detailBefore, editor.Detail);
                    Assert.False(editor.HasPendingRemove);
                    Assert.Equal("0.125", fraction.Text);
                    Assert.True(configDetail.HasUncommittedChanges);

                    window.KeyPress(Key.Enter, RawInputModifiers.Control, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(undoBefore, entry.Session.Document.UndoStack.Length);
                    Assert.Equal(0.01, entry.Project.JobTemplates[0].Collections!.Value[0].Configs!.Value[0].Dopings!.Value[0].Fraction);
                    Assert.Same(configDetail, editor.Detail);
                    Assert.True(configDetail.HasUncommittedChanges);
                    Assert.Equal("0.125", fraction.Text);

                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    HeadlessSession.Pump(window);
                    Assert.Same(configDetail, editor.Detail);
                    Assert.True(configDetail.HasUncommittedChanges);
                    Assert.Equal("0.125", fraction.Text);
                    Assert.Equal(undoBefore, entry.Session.Document.UndoStack.Length);

                    var collection = template.Collections!.Value[0];
                    editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id));
                    HeadlessSession.Pump(window);
                    var collectionDetail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
                    collectionDetail.RngSeed = "staged-seed";
                    var optimizerList = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetName(list) == "Selection optimizers");
                    Assert.True(NestedEditorScope.IsWithin(optimizerList));
                    optimizerList.Focus();
                    HeadlessSession.Pump(window);
                    Assert.True(optimizerList.IsFocused);
                    window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                    window.KeyPress(Key.N, RawInputModifiers.Control, PhysicalKey.N, null);
                    window.KeyPress(Key.D, RawInputModifiers.Control, PhysicalKey.D, null);
                    HeadlessSession.Pump(window);
                    Assert.Same(collectionDetail, editor.Detail);
                    Assert.True(collectionDetail.HasUncommittedChanges);
                    Assert.Equal("staged-seed", collectionDetail.RngSeed);
                    Assert.False(editor.HasPendingRemove);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public async Task DocumentTabExplorerNodeAndIconMappingRealizeTheNewGlyph()
    {
        var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
        using var editor = JobTemplateTestSupport.Editor(entry);
        var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
        Assert.Equal(Mocassin.App.ViewModels.Documents.DocumentKinds.ModelJobTemplates, document.Key.Kind);
        var icon = Assert.IsType<AppIcon>(document.Icon);
        Assert.Equal(IconKeys.JobTemplates, icon.Key);
        Assert.Equal("Job templates", document.Title);
        Assert.Equal("jobTemplates", ModelEditorDomains.JobTemplatesEditor.IconKey);
        var provider = new ModelEditorExplorerNodeProvider(
            ModelEditorDomains.AllJobTemplates,
            "jobTemplates",
            "Job templates",
            IconKeys.JobTemplates,
            "Job templates.");
        var root = Assert.Single(provider.CreateNodes(new Mocassin.App.ViewModels.Projects.ProjectWorkspaceEntry(entry.Project, entry.Path)));
        Assert.Equal(IconKeys.JobTemplates, root.IconKey);
        Assert.Equal("Job templates", root.Label);
        var child = Assert.Single(root.Children!);
        Assert.Equal("jobTemplates", child.IconKey);
    }


    [Fact]
    public Task NavigationAndTreeEnterDeliverRealFocusToMappedControls() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                var collection = template.Collections!.Value[0];
                var config = collection.Configs!.Value[0];
                editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.True(editor.TryNavigate(
                        new ModelPath(ModelEditorDomains.JobTemplate, template.Id.Value, "name"),
                        NavigationIntent.FocusProperty));
                    HeadlessSession.Pump(window);
                    var focused = TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() as Control;
                    Assert.NotNull(focused);
                    Assert.Equal("name", focused!.Name);
                    Assert.IsType<TextBox>(focused);

                    Assert.True(editor.TryNavigate(
                        new ModelPath(ModelEditorDomains.JobCollection, collection.Id.Value, "baseSettings.temperatureK"),
                        NavigationIntent.FocusProperty));
                    HeadlessSession.Pump(window);
                    focused = TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() as Control;
                    Assert.NotNull(focused);
                    Assert.Equal("temperatureK", focused!.Tag);

                    Assert.True(editor.TryNavigate(
                        new ModelPath(ModelEditorDomains.JobConfig, config.Id.Value, "lattice"),
                        NavigationIntent.FocusProperty));
                    HeadlessSession.Pump(window);
                    focused = TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() as Control;
                    Assert.NotNull(focused);
                    Assert.Equal("latticeA", focused!.Name);
                    Assert.IsType<TextBox>(focused);

                    Assert.True(editor.TryNavigate(
                        new ModelPath(ModelEditorDomains.JobConfig, config.Id.Value, "dopings"),
                        NavigationIntent.FocusProperty));
                    HeadlessSession.Pump(window);
                    focused = TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() as Control;
                    Assert.NotNull(focused);
                    Assert.Equal("Configuration dopings", AutomationProperties.GetName(focused!));

                    Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
                    HeadlessSession.Pump(window);
                    var tree = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetName(list) == "Job template tree");
                    tree.Focus();
                    HeadlessSession.Pump(window);
                    editor.SelectedTreeRow = editor.TreeNodes.Single(node => node.Reference == JobTemplateNodeRef.Collection(collection.Id));
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    focused = TopLevel.GetTopLevel(view)?.FocusManager?.GetFocusedElement() as Control;
                    Assert.NotNull(focused);
                    Assert.Equal("name", focused!.Name);
                    Assert.IsType<TextBox>(focused);
                }
                finally
                {
                    window.Close();
                }
            });


    [Fact]
    public Task FocusedButtonsCheckBoxesComboBoxesAndPreviewDiagnosticsReceiveEnter() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                var collection = template.Collections!.Value[0];
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var newTemplate = view.GetVisualDescendants().OfType<Button>()
                        .Single(button => AutomationProperties.GetName(button) == "Create a new job template");
                    newTemplate.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.IsType<JobTemplateNewTemplateViewModel>(editor.Detail);

                    Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
                    HeadlessSession.Pump(window);
                    var flags = view.GetVisualDescendants().OfType<CheckBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Override execution flags");
                    var detail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
                    Assert.False(detail.Settings.OverrideFlags);
                    flags.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.True(detail.Settings.OverrideFlags);

                    var simulation = view.GetVisualDescendants().OfType<ComboBox>()
                        .Single(combo => AutomationProperties.GetName(combo) == "Job collection simulation");
                    simulation.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.True(simulation.IsDropDownOpen);

                    Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
                    await editor.CompileAsync();
                    HeadlessSession.Pump(window);
                    var diagnostics = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetName(list) == "Preview diagnostics");
                    var row = diagnostics.Items.OfType<JobTemplateDiagnosticRow>()
                        .First(candidate => candidate.IsNavigable);
                    diagnostics.SelectedItem = row;
                    diagnostics.Focus();
                    HeadlessSession.Pump(window);
                    Assert.True(diagnostics.IsFocused);
                    Mocassin.Core.Diagnostics.ModelPath? navigated = null;
                    editor.NavigationRequested += (_, path) => navigated = path;
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(row.Diagnostic.Path, navigated);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task TextBoxEditingKeysAreNotInterceptedAndTreeShortcutsRemainScoped() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                var collection = template.Collections!.Value[0];
                var config = collection.Configs!.Value[0];
                Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var nameBox = view.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => box.Name == "name");
                    nameBox.Focus();
                    HeadlessSession.Pump(window);
                    nameBox.Text = "abcdef";
                    nameBox.CaretIndex = 3;
                    var treeNodeCount = editor.TreeNodes.Count;
                    window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(2, nameBox.CaretIndex);
                    window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(3, nameBox.CaretIndex);
                    window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(0, nameBox.CaretIndex);
                    window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(6, nameBox.CaretIndex);
                    nameBox.CaretIndex = 3;
                    window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                    HeadlessSession.Pump(window);
                    Assert.NotEqual("abcdef", nameBox.Text);
                    Assert.False(editor.HasPendingRemove);
                    Assert.Equal(JobTemplateNodeRef.Template(template.Id), editor.SelectedNode);
                    Assert.Equal(treeNodeCount, editor.TreeNodes.Count);
                    var undo = entry.Session.Document.UndoStack.Length;
                    window.KeyPress(Key.N, RawInputModifiers.Control, PhysicalKey.N, null);
                    window.KeyPress(Key.D, RawInputModifiers.Control, PhysicalKey.D, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(undo, entry.Session.Document.UndoStack.Length);
                    Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);

                    Assert.True(editor.SelectNode(JobTemplateNodeRef.Collection(collection.Id)));
                    HeadlessSession.Pump(window);
                    var collectionDetail = Assert.IsType<JobTemplateCollectionDetailViewModel>(editor.Detail);
                    var instruction = view.GetVisualDescendants().OfType<TextBox>()
                        .Single(box => AutomationProperties.GetName(box) == "Template instruction override");
                    collectionDetail.Settings.Instruction = "abc";
                    instruction.Focus();
                    HeadlessSession.Pump(window);
                    instruction.CaretIndex = 1;
                    var collectionNodes = editor.TreeNodes.Count;
                    window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(0, instruction.CaretIndex);
                    window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(1, instruction.CaretIndex);
                    window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(0, instruction.CaretIndex);
                    window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(3, instruction.CaretIndex);
                    window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                    HeadlessSession.Pump(window);
                    Assert.False(editor.HasPendingRemove);
                    Assert.Equal(JobTemplateNodeRef.Collection(collection.Id), editor.SelectedNode);
                    Assert.Equal(collectionNodes, editor.TreeNodes.Count);

                    var tree = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetName(list) == "Job template tree");
                    tree.Focus();
                    HeadlessSession.Pump(window);
                    editor.SelectedTreeRow = editor.TreeNodes.First(node => node.Reference == JobTemplateNodeRef.Template(template.Id));
                    window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(JobTemplateNodeRef.Template(template.Id), editor.SelectedNode);
                    window.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(JobTemplateNodeRef.Collection(template.Collections!.Value[1].Id), editor.SelectedNode);
                    editor.SelectedTreeRow = editor.TreeNodes.First(node => node.Reference == JobTemplateNodeRef.Collection(collection.Id));
                    window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                    HeadlessSession.Pump(window);
                    editor.SelectedTreeRow = editor.TreeNodes.First(node => node.Reference == JobTemplateNodeRef.Config(config.Id));
                    window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
                    HeadlessSession.Pump(window);
                    Assert.True(editor.HasPendingRemove);
                    editor.CancelRemoveCommand.Execute(null);
                    editor.SelectedTreeRow = editor.TreeNodes.First(node => node.Reference == JobTemplateNodeRef.Template(template.Id));
                    window.KeyPress(Key.N, RawInputModifiers.Control, PhysicalKey.N, null);
                    HeadlessSession.Pump(window);
                    Assert.IsType<JobTemplateNewCollectionViewModel>(editor.Detail);
                    editor.Detail.RevertCommand.Execute(null);
                    editor.SelectedTreeRow = editor.TreeNodes.First(node => node.Reference == JobTemplateNodeRef.Collection(collection.Id));
                    var beforeDuplicate = entry.Project.JobTemplates[0].Collections!.Value.Length;
                    var duplicateUndo = entry.Session.Document.UndoStack.Length;
                    window.KeyPress(Key.D, RawInputModifiers.Control, PhysicalKey.D, null);
                    HeadlessSession.Pump(window);
                    Assert.Equal(beforeDuplicate + 1, entry.Project.JobTemplates[0].Collections!.Value.Length);
                    Assert.Equal(duplicateUndo + 1, entry.Session.Document.UndoStack.Length);
                }
                finally
                {
                    window.Close();
                }
            });

    [Fact]
    public Task CompactPreviewStripPendingApplyEmptyStateAndNoSelectionAreBound() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 900, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var noSelection = view.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => AutomationProperties.GetName(block) == "Job template no selection summary");
                    Assert.True(noSelection.IsEffectivelyVisible);
                    Assert.True(editor.SelectNode(JobTemplateNodeRef.Template(template.Id)));
                    await editor.CompileAsync();
                    HeadlessSession.Pump(window);
                    var total = view.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => AutomationProperties.GetName(block) == "Toolbar total jobs");
                    Assert.True(total.IsEffectivelyVisible);
                    Assert.Contains("6", total.Text ?? string.Empty, StringComparison.Ordinal);
                    var range = view.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => AutomationProperties.GetName(block) == "Toolbar job range");
                    Assert.Contains("1–6", range.Text ?? string.Empty, StringComparison.Ordinal);
                    var fingerprint = view.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => AutomationProperties.GetName(block) == "Toolbar short seed fingerprint");
                    Assert.Equal(12, (fingerprint.Text ?? string.Empty).Replace("Seed: ", string.Empty, StringComparison.Ordinal).Length);
                    var detail = Assert.IsType<JobTemplateTemplateDetailViewModel>(editor.Detail);
                    detail.EditNameText = "Dirty name";
                    HeadlessSession.Pump(window);
                    var pending = view.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => AutomationProperties.GetName(block) == "Toolbar pending apply indicator");
                    Assert.True(pending.IsEffectivelyVisible);
                }
                finally
                {
                    window.Close();
                }

                var emptyProject = entry.Project with { JobTemplates = [] };
                var emptySession = JobTemplateTestSupport.Standalone(emptyProject, entry.Path);
                await emptySession.ValidationCoordinator.RevalidateAsync();
                using var emptyEditor = JobTemplateTestSupport.Editor(emptySession);
                var emptyDocument = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, emptyEditor);
                var emptyView = new JobTemplateEditorDocumentView { DataContext = emptyDocument };
                var emptyWindow = new Window { Width = 1200, Height = 900, Content = emptyView };
                emptyWindow.Show();
                HeadlessSession.Pump(emptyWindow);
                try
                {
                    var emptyMessage = emptyView.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => AutomationProperties.GetName(block) == "Job template empty state message");
                    Assert.True(emptyMessage.IsEffectivelyVisible);
                    Assert.Contains("No job templates yet", emptyMessage.Text ?? string.Empty, StringComparison.Ordinal);
                }
                finally
                {
                    emptyWindow.Close();
                }
            });

    [Fact]
    public Task TreeKeyboardExpandCollapseAndEnterFocusWork() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await JobTemplateTestSupport.LoadJobSampleAsync();
                using var editor = JobTemplateTestSupport.Editor(entry);
                var template = entry.Project.JobTemplates[0];
                editor.SelectNode(JobTemplateNodeRef.Template(template.Id));
                var document = new JobTemplateEditorDocumentViewModel(ModelEditorDomains.JobTemplatesEditor, editor);
                var view = new JobTemplateEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 800, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var tree = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetName(list) == "Job template tree");
                    tree.Focus();
                    HeadlessSession.Pump(window);
                    var collection = editor.TreeNodes.First(node => node.KindLabel == "Collection");
                    editor.SelectedTreeRow = collection;
                    window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
                    HeadlessSession.Pump(window);
                    Assert.Contains(editor.TreeNodes, node => node.KindLabel == "Configuration");
                    window.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
                    HeadlessSession.Pump(window);
                    Assert.DoesNotContain(editor.TreeNodes, node => node.KindLabel == "Configuration");
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    Assert.Equal("name", editor.FocusTarget);
                }
                finally
                {
                    window.Close();
                }
            });
}
