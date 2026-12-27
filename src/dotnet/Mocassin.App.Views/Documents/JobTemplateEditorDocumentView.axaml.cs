// SPDX-License-Identifier: MIT

using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.JobTemplates;
using Mocassin.App.Views.Editors;

namespace Mocassin.App.Views.Documents;

internal sealed class BoolToChevronConverter : IValueConverter
{
    public static readonly BoolToChevronConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? "▾" : "▸";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

internal sealed partial class JobTemplateEditorDocumentView : UserControl
{
    private JobTemplateEditorViewModel? attachedEditor;

    public JobTemplateEditorDocumentView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        AttachEditor();
        UpdateActionRow();
    }

    private JobTemplateEditorViewModel? Editor =>
        (DataContext as JobTemplateEditorDocumentViewModel)?.JobTemplates;

    private void AttachEditor()
    {
        if (attachedEditor is not null)
        {
            attachedEditor.FocusRequested -= OnFocusRequested;
            attachedEditor.PropertyChanged -= OnEditorPropertyChanged;
            if (attachedEditor.Detail is not null)
            {
                attachedEditor.Detail.FocusRequested -= OnFocusRequested;
            }
        }

        attachedEditor = Editor;
        if (attachedEditor is not null)
        {
            attachedEditor.FocusRequested += OnFocusRequested;
            attachedEditor.PropertyChanged += OnEditorPropertyChanged;
            if (attachedEditor.Detail is not null)
            {
                attachedEditor.Detail.FocusRequested += OnFocusRequested;
            }
        }
    }

    private void OnEditorPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ModelEditorViewModel.Detail) || attachedEditor is null)
        {
            return;
        }

        if (attachedEditor.Detail is not null)
        {
            attachedEditor.Detail.FocusRequested -= OnFocusRequested;
            attachedEditor.Detail.FocusRequested += OnFocusRequested;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() => FocusTarget(attachedEditor.FocusTarget));
    }

    private void OnFocusRequested(object? sender, string property) => FocusTarget(property);

    private void FocusTarget(string property)
    {
        if (string.IsNullOrWhiteSpace(property))
        {
            return;
        }

        _ = TryFocusNow(property);
        Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = TryFocusNow(property));
    }

    private bool TryFocusNow(string property)
    {
        if (property is "template" or "templateList")
        {
            JobTemplateTree.Focus();
            return JobTemplateTree.IsFocused;
        }

        var root = DetailCard;
        if (string.Equals(property, "general", StringComparison.Ordinal))
        {
            var first = root.GetVisualDescendants().OfType<Control>()
                .FirstOrDefault(control => control.Focusable && control.IsEffectivelyEnabled && control.IsEffectivelyVisible
                    && control is TextBox or ComboBox or CheckBox or Button or ListBox);
            if (first is not null)
            {
                first.Focus();
                return first.IsFocused;
            }
        }

        var automationName = property switch
        {
            "simulation" => new[] { "Job collection simulation", "New job collection simulation", "New job template simulation" },
            "dopings" => new[] { "Configuration dopings" },
            "selectionOptimizers" => new[] { "Selection optimizers" },
            "baseSettings" or "overrides" => new[] { "Template temperature override" },
            _ => Array.Empty<string>(),
        };
        var target = root.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => control.Focusable
                && (string.Equals(control.Name, property, StringComparison.Ordinal)
                    || string.Equals(control.Tag as string, property, StringComparison.Ordinal)
                    || automationName.Any(name => string.Equals(AutomationProperties.GetName(control), name, StringComparison.Ordinal))));
        if (target is null)
        {
            return false;
        }

        target.Focus();
        return target.IsFocused;
    }

    private void UpdateActionRow()
    {
        if (Editor is not { } editor)
        {
            return;
        }

        TreeActionRow.Children.Clear();
        foreach (var action in editor.ListActions)
        {
            TreeActionRow.Children.Add(ListActionRow.CreateButton(action));
        }
    }

    private static bool IsWithin(Control? control, Avalonia.Visual ancestor)
    {
        if (control is null)
        {
            return false;
        }

        return ReferenceEquals(control, ancestor) || control.GetVisualAncestors().Contains(ancestor);
    }

    private void OnToggleExpanded(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: JobTemplateTreeNodeViewModel node } && Editor is { } editor)
        {
            editor.ToggleNodeExpansion(node.Reference);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (Editor is not { } editor)
        {
            return;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var source = e.Source as Control ?? focused;
        if (NestedEditorScope.IsWithin(source) || NestedEditorScope.IsWithin(focused))
        {
            return;
        }

        var isTextBox = focused is TextBox || source is TextBox;
        var inTree = IsWithin(focused, JobTemplateTree) || IsWithin(source, JobTemplateTree);
        switch (e.Key)
        {
            case Key.Enter when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                if (isTextBox && editor.TryApplyActiveDetail())
                {
                    e.Handled = true;
                }

                break;
            case Key.Enter when inTree && !isTextBox:
                editor.FocusSelectedDetail();
                e.Handled = true;
                break;
            case Key.Enter:
                break;
            case Key.Left when inTree && editor.SelectedTreeRow is { } left:
                editor.CollapseNode(left.Reference);
                e.Handled = true;
                break;
            case Key.Right when inTree && editor.SelectedTreeRow is { } right:
                editor.ExpandNode(right.Reference);
                e.Handled = true;
                break;
            case Key.Delete when inTree:
                editor.RequestRemove();
                e.Handled = true;
                break;
            case Key.N when inTree && e.KeyModifiers.HasFlag(KeyModifiers.Control):
                if (editor.AddCommand.CanExecute(null))
                {
                    editor.AddCommand.Execute(null);
                }

                e.Handled = true;
                break;
            case Key.D when inTree && e.KeyModifiers.HasFlag(KeyModifiers.Control):
                if (editor.DuplicateCommand.CanExecute(null))
                {
                    editor.DuplicateCommand.Execute(null);
                }

                e.Handled = true;
                break;
            case Key.Home when inTree && editor.TreeNodes.Count > 0:
                editor.SelectedTreeRow = editor.TreeNodes[0];
                e.Handled = true;
                break;
            case Key.End when inTree && editor.TreeNodes.Count > 0:
                editor.SelectedTreeRow = editor.TreeNodes[^1];
                e.Handled = true;
                break;
            case Key.Escape:
                if (editor.HasPendingRemove)
                {
                    editor.CancelRemoveCommand.Execute(null);
                }
                else if (editor.Detail is { HasUncommittedChanges: true } detail)
                {
                    detail.RevertCommand.Execute(null);
                }

                e.Handled = true;
                break;
        }
    }
}
