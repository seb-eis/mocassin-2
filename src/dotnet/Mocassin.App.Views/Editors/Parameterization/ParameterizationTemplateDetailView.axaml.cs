// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.Views.Editors.Matrix;

namespace Mocassin.App.Views.Editors.Parameterization;

/// <summary>
/// The parameterization template detail view: summary/banners, rename form, section selector, and the hosted
/// section view resolved by the view locator.
/// </summary>
internal sealed partial class ParameterizationTemplateDetailView : UserControl
{
    private ParameterizationTemplateDetailViewModel? viewModel;
    private bool syncingSection;
    private bool committing;

    /// <summary>
    /// Initializes the view.
    /// </summary>
    public ParameterizationTemplateDetailView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => AttachModel();
        nameBox.LostFocus += OnNameLostFocus;
        nameBox.KeyDown += OnNameKeyDown;
        sections.SelectionChanged += OnSectionSelectionChanged;
        sections.AddHandler(KeyDownEvent, OnSectionKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(FocusPending, DispatcherPriority.Loaded);
    }

    private void AttachModel()
    {
        if (viewModel is not null)
        {
            viewModel.FocusRequested -= OnFocusRequested;
            viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        viewModel = DataContext as ParameterizationTemplateDetailViewModel;
        if (viewModel is not null)
        {
            viewModel.FocusRequested += OnFocusRequested;
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            SyncSectionSelection();
        }
    }

    private void FocusPending()
    {
        if (viewModel?.Workspace.PendingFocus is not { Length: > 0 } pending)
        {
            return;
        }

        if (TryFocusNow(pending))
        {
            viewModel.Workspace.ConsumePendingFocus();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ParameterizationTemplateDetailViewModel.SelectedSectionKind))
        {
            SyncSectionSelection();
        }
    }

    private void SyncSectionSelection()
    {
        if (viewModel is null)
        {
            return;
        }

        var option = viewModel.Sections.FirstOrDefault(candidate =>
            candidate.Kind == viewModel.SelectedSectionKind);
        if (ReferenceEquals(sections.SelectedItem, option))
        {
            return;
        }

        syncingSection = true;
        try
        {
            sections.SelectedItem = option;
        }
        finally
        {
            syncingSection = false;
        }
    }

    private void OnSectionKeyDown(object? sender, KeyEventArgs args)
    {
        if (viewModel is null || viewModel.Sections.Count == 0)
        {
            return;
        }

        if (args.Key is Key.Up or Key.Down)
        {
            var current = viewModel.Sections.ToList().FindIndex(option => option.Kind == viewModel.SelectedSectionKind);
            if (current < 0)
            {
                current = 0;
            }

            var next = Math.Clamp(current + (args.Key == Key.Down ? 1 : -1), 0, viewModel.Sections.Count - 1);
            var option = viewModel.Sections[next];
            viewModel.SelectSection(option.Kind);
            SyncSectionSelection();
            args.Handled = true;
            return;
        }

        if (args.Key == Key.Enter)
        {
            var target = sectionHost.GetVisualDescendants()
                .OfType<Control>()
                .FirstOrDefault(control => control.Focusable && control.IsEffectivelyEnabled && control.IsEffectivelyVisible);
            if (target is not null)
            {
                target.Focus();
                args.Handled = true;
            }
        }
    }

    private void OnSectionSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (syncingSection || viewModel is null || sections.SelectedItem is not ParameterizationSectionOption option)
        {
            return;
        }

        viewModel.SelectSection(option.Kind);
    }

    private void OnNameKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || viewModel is null || !viewModel.ApplyCommand.CanExecute(null))
        {
            return;
        }

        args.Handled = true;
        CommitName();
    }

    private void OnNameLostFocus(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (viewModel is { HasUncommittedChanges: true, CanApply: true } && !committing)
        {
            CommitName();
        }
    }

    private void CommitName()
    {
        if (viewModel is null || committing || !viewModel.ApplyCommand.CanExecute(null))
        {
            return;
        }

        committing = true;
        try
        {
            viewModel.ApplyCommand.Execute(null);
        }
        finally
        {
            committing = false;
        }
    }

    private void OnFocusRequested(object? sender, string property) => FocusField(property);

    private void FocusField(string property)
    {
        if (string.IsNullOrWhiteSpace(property))
        {
            return;
        }

        _ = TryFocusNow(property);
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(DataContext, viewModel))
            {
                return;
            }

            _ = TryFocusNow(property);
        });
    }

    private bool TryFocusNow(string property)
    {
        if (string.Equals(property, "matrix", StringComparison.Ordinal))
        {
            var matrix = this.GetVisualDescendants()
                .OfType<MatrixControl>()
                .FirstOrDefault();
            if (matrix is null || !matrix.Focusable)
            {
                return false;
            }

            matrix.FocusActiveCell();
            return matrix.IsFocused;
        }

        var target = this.GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(control => control.Focusable
                && (string.Equals(control.Name, property, StringComparison.Ordinal)
                    || string.Equals(control.Tag as string, property, StringComparison.Ordinal)));
        if (target is null)
        {
            return false;
        }

        target.Focus();
        return target.IsFocused;
    }
}
