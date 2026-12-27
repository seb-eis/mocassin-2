// SPDX-License-Identifier: MIT

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Mocassin.App.ViewModels.Documents;
using Mocassin.App.ViewModels.Editors.JobTemplates;

namespace Mocassin.App.Views.Editors.JobTemplates;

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
    public JobTemplateEditorDocumentView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        UpdateActionRow();
    }

    private JobTemplateEditorViewModel? Editor =>
        (DataContext as JobTemplateEditorDocumentViewModel)?.JobTemplates;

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

        switch (e.Key)
        {
            case Key.Enter:
                editor.FocusSelectedDetail();
                e.Handled = true;
                break;
            case Key.Left when editor.SelectedTreeRow is { } left:
                editor.CollapseNode(left.Reference);
                e.Handled = true;
                break;
            case Key.Right when editor.SelectedTreeRow is { } right:
                editor.ExpandNode(right.Reference);
                e.Handled = true;
                break;
            case Key.Delete:
                editor.RequestRemove();
                e.Handled = true;
                break;
            case Key.N when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                if (editor.AddCommand.CanExecute(null))
                {
                    editor.AddCommand.Execute(null);
                }

                e.Handled = true;
                break;
            case Key.D when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                if (editor.DuplicateCommand.CanExecute(null))
                {
                    editor.DuplicateCommand.Execute(null);
                }

                e.Handled = true;
                break;
            case Key.Home when editor.TreeNodes.Count > 0:
                editor.SelectedTreeRow = editor.TreeNodes[0];
                e.Handled = true;
                break;
            case Key.End when editor.TreeNodes.Count > 0:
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
