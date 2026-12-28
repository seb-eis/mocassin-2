// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Build;

namespace Mocassin.App.Views.Editors.Build;

/// <summary>
/// The Build workspace document view: directly composes the build-template, build, and deploy/history section
/// views, the template list/actions, the section selector, and keyboard/focus routing without ViewLocator lookups.
/// </summary>
internal sealed partial class BuildWorkspaceDocumentView : UserControl
{
    private BuildWorkspaceDocumentViewModel? document;
    private BuildWorkspaceEditorViewModel? editor;
    private ModelDetailViewModel? attachedDetail;
    private bool syncingSection;

    public BuildWorkspaceDocumentView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AttachDocument();
        SectionSelector.SelectionChanged += OnSectionSelectionChanged;
        SectionSelector.AddHandler(KeyDownEvent, OnSectionKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            SyncSectionSelector();
            ApplyPendingFocus();
        });
        TemplateSectionHost.SizeChanged += (_, _) => { };
    }

    /// <summary>Gets the section selector used by headless tests.</summary>
    internal ListBox Sections => SectionSelector;

    /// <summary>Gets the template list surface used by headless tests.</summary>
    internal ModelTableSurface TemplateList => BuildTableSurface;

    /// <summary>Gets the realized action buttons used by headless tests.</summary>
    internal IReadOnlyList<Button> ActionButtons => BuildActionRow.Children.OfType<Button>().ToArray();

    /// <summary>Gets the directly composed template section view.</summary>
    internal BuildTemplateDetailView TemplateSectionView => TemplateSection;

    /// <summary>Gets the directly composed build section view.</summary>
    internal BuildPanelView BuildSectionView => BuildSection;

    /// <summary>Gets the directly composed deploy/history section view.</summary>
    internal BuildDeployHistoryView DeployHistorySectionView => DeployHistorySection;

    /// <summary>Gets the directly composed recovery banner view.</summary>
    internal BuildRecoveryBannerView RecoveryBannerView => RecoveryBanner;

    private BuildWorkspaceEditorViewModel? Editor =>
        (DataContext as BuildWorkspaceDocumentViewModel)?.Build;

    private void AttachDocument()
    {
        if (editor is not null)
        {
            editor.FocusRequested -= OnFocusRequested;
            editor.PropertyChanged -= OnEditorPropertyChanged;
        }

        if (attachedDetail is not null)
        {
            attachedDetail.FocusRequested -= OnFocusRequested;
            attachedDetail = null;
        }

        document = DataContext as BuildWorkspaceDocumentViewModel;
        editor = document?.Build;
        if (editor is not null)
        {
            editor.FocusRequested += OnFocusRequested;
            editor.PropertyChanged += OnEditorPropertyChanged;
            AttachDetail(editor.Detail);
        }

        RebuildActionRow();
        SyncSectionSelector();
        ApplyPendingFocus();
    }

    private void AttachDetail(ModelDetailViewModel? detail)
    {
        if (ReferenceEquals(attachedDetail, detail))
        {
            return;
        }

        if (attachedDetail is not null)
        {
            attachedDetail.FocusRequested -= OnFocusRequested;
        }

        attachedDetail = detail;
        if (attachedDetail is not null)
        {
            attachedDetail.FocusRequested += OnFocusRequested;
        }
    }

    private void RebuildActionRow()
    {
        BuildActionRow.Children.Clear();
        if (editor is null)
        {
            return;
        }

        foreach (var action in editor.ListActions)
        {
            BuildActionRow.Children.Add(ListActionRow.CreateButton(action));
        }
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(BuildWorkspaceEditorViewModel.Detail))
        {
            AttachDetail(editor?.Detail);
            ApplyPendingFocus();
        }
        else if (args.PropertyName == nameof(BuildWorkspaceEditorViewModel.SelectedSection))
        {
            SyncSectionSelector();
        }
        else if (args.PropertyName == nameof(BuildWorkspaceEditorViewModel.FocusTarget))
        {
            ApplyPendingFocus();
        }
    }

    private void SyncSectionSelector()
    {
        if (editor is null)
        {
            return;
        }

        var index = (int)editor.SelectedSection;
        if (SectionSelector.SelectedIndex == index)
        {
            return;
        }

        syncingSection = true;
        try
        {
            SectionSelector.SelectedIndex = index;
        }
        finally
        {
            syncingSection = false;
        }
    }

    private void OnSectionSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (syncingSection || editor is null || SectionSelector.SelectedIndex < 0)
        {
            return;
        }

        editor.SelectSection((BuildWorkspaceSection)SectionSelector.SelectedIndex);
    }

    private void OnSectionKeyDown(object? sender, KeyEventArgs args)
    {
        if (editor is null)
        {
            return;
        }

        if (args.Key == Key.Enter)
        {
            var target = VisibleSectionHost().GetVisualDescendants()
                .OfType<Control>()
                .FirstOrDefault(control => control.Focusable
                    && control.IsEffectivelyEnabled
                    && control.IsEffectivelyVisible);
            if (target is not null)
            {
                target.Focus();
                args.Handled = true;
            }

            return;
        }

        var current = SectionSelector.SelectedIndex;
        var next = args.Key switch
        {
            Key.Left or Key.Up => Math.Max(0, current - 1),
            Key.Right or Key.Down => Math.Min(SectionSelector.ItemCount - 1, current + 1),
            Key.Home => 0,
            Key.End => SectionSelector.ItemCount - 1,
            _ => -1,
        };
        if (next >= 0 && next != current)
        {
            SectionSelector.SelectedIndex = next;
            args.Handled = true;
        }
    }

    private Border VisibleSectionHost() => editor?.SelectedSection switch
    {
        BuildWorkspaceSection.Build => BuildSectionHost,
        BuildWorkspaceSection.DeployAndHistory => DeployHistorySectionHost,
        _ => TemplateSectionHost,
    };

    private void OnFocusRequested(object? sender, string property) => FocusTarget(property);

    private void ApplyPendingFocus()
    {
        if (editor?.PendingFocus is { Length: > 0 } pending)
        {
            FocusTarget(pending);
        }
    }

    private void FocusTarget(string property)
    {
        if (string.IsNullOrWhiteSpace(property))
        {
            return;
        }

        _ = TryFocusNow(property);
        Dispatcher.UIThread.Post(() => _ = TryFocusNow(property));
    }

    private bool TryFocusNow(string property)
    {
        if (property == "add")
        {
            var addButton = BuildActionRow.Children.OfType<Button>().FirstOrDefault();
            if (addButton is not null)
            {
                addButton.Focus();
                return addButton.IsFocused;
            }
        }

        if (property is "templateList" or "list")
        {
            var list = BuildTableSurface.GetVisualDescendants()
                .OfType<ListBox>()
                .FirstOrDefault(control => AutomationProperties.GetName(control) == "Model table rows");
            if (list is not null)
            {
                list.Focus();
                return list.IsFocused;
            }
        }

        if (property == "general")
        {
            var host = editor?.SelectedSection switch
            {
                BuildWorkspaceSection.Build => BuildSection,
                BuildWorkspaceSection.DeployAndHistory => DeployHistorySection,
                _ => (Control)TemplateSection,
            };
            var first = host.GetVisualDescendants()
                .OfType<Control>()
                .FirstOrDefault(control => control.Focusable
                    && control.IsEffectivelyEnabled
                    && control.IsEffectivelyVisible
                    && control is TextBox or ComboBox or CheckBox or Button or ListBox);
            if (first is not null)
            {
                first.Focus();
                return first.IsFocused;
            }
        }

        var target = this.GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(control => control.Focusable
                && control.IsEffectivelyEnabled
                && control.IsEffectivelyVisible
                && (string.Equals(control.Name, property, StringComparison.Ordinal)
                    || string.Equals(control.Tag as string, property, StringComparison.Ordinal)
                    || string.Equals(AutomationProperties.GetName(control), property, StringComparison.Ordinal)));
        if (target is null)
        {
            return false;
        }

        target.Focus();
        return target.IsFocused;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (editor is null)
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
        var inTable = IsWithin(focused, BuildTableSurface) || IsWithin(source, BuildTableSurface);
        switch (e.Key)
        {
            case Key.Enter when e.KeyModifiers.HasFlag(KeyModifiers.Control):
                if (isTextBox && editor.Detail?.ApplyCommand.CanExecute(null) == true)
                {
                    editor.Detail.ApplyCommand.Execute(null);
                    e.Handled = true;
                }

                break;
            case Key.Enter when inTable && !isTextBox:
                FocusFirstVisibleField();
                e.Handled = true;
                break;
            case Key.N when inTable && e.KeyModifiers.HasFlag(KeyModifiers.Control):
                if (editor.AddCommand.CanExecute(null))
                {
                    editor.AddCommand.Execute(null);
                }

                e.Handled = true;
                break;
            case Key.D when inTable && e.KeyModifiers.HasFlag(KeyModifiers.Control):
                if (editor.DuplicateCommand.CanExecute(null))
                {
                    editor.DuplicateCommand.Execute(null);
                }

                e.Handled = true;
                break;
            case Key.Delete when inTable:
                editor.RequestRemove();
                e.Handled = true;
                break;
            case Key.Escape:
                if (editor.HasPendingRemove)
                {
                    editor.CancelRemoveCommand.Execute(null);
                }
                else if (editor.Detail is { } detail && detail.RevertCommand.CanExecute(null))
                {
                    detail.RevertCommand.Execute(null);
                }

                e.Handled = true;
                break;
        }
    }

    private void FocusFirstVisibleField()
    {
        if (editor is null)
        {
            return;
        }

        editor.SelectSection(BuildWorkspaceSection.BuildTemplate);
        Dispatcher.UIThread.Post(() =>
        {
            var field = TemplateSection.GetVisualDescendants()
                .OfType<Control>()
                .FirstOrDefault(control => control.Focusable && control.IsEffectivelyEnabled && control.IsEffectivelyVisible);
            field?.Focus();
        });
    }

    private static bool IsWithin(Control? control, Avalonia.Visual ancestor) =>
        control is not null
        && (ReferenceEquals(control, ancestor) || control.GetVisualAncestors().Contains(ancestor));
}
