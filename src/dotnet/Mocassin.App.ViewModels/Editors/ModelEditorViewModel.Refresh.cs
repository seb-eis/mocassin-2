// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.ComponentModel;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Editors.ModelTable;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Editors;

internal abstract partial class ModelEditorViewModel
{
    private void Reload(Guid? preserveSelection)
    {
        var project = session.Project;
        Table.SetRows(BuildRows(project), preserveSelection);
        usageIndex = null;
        usageSnapshot = null;
        State = !CanEdit
            ? ModelEditorState.ReadOnly
            : Table.TotalCount == 0 ? ModelEditorState.Empty : ModelEditorState.Ready;
        RefreshDiagnostics();
        RefreshDetail();
        RefreshCommands();
    }

    private void OnEditRejected(object? sender, EditRejectedEventArgs args)
    {
        rejectedDiagnostics = args.Diagnostics.IsDefault ? [] : args.Diagnostics;
        RefreshDiagnostics();
    }

    private void OnValidationChanged(object? sender, EventArgs args)
    {
        RefreshDiagnostics();
        OnValidationStateChanged();
    }

    /// <summary>
    /// Called after the private diagnostics refresh when the validation coordinator reports a change.
    /// A detail with validation-driven notes (for example the simulation transition section) overrides this
    /// rather than re-running validation.
    /// </summary>
    protected virtual void OnValidationStateChanged()
    {
    }

    private void OnLayoutPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(IEditorPaneLayout.EditorFraction))
        {
            OnPropertyChanged(nameof(EditorFraction));
        }
    }

    private void OnTablePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(ModelTableViewModel.SelectedRow))
        {
            SelectedUsages = [];
            BlockedDeleteMessage = null;
            RefreshDetail();
            RefreshCommands();
        }
    }

    private void OnPendingRemovalChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(Removal.PendingRemovalViewModel.IsPending):
                OnPropertyChanged(nameof(HasPendingRemove));
                break;
            case nameof(Removal.PendingRemovalViewModel.Text):
                OnPropertyChanged(nameof(PendingRemoveText));
                break;
        }
    }

    private bool RowExists(Guid objectId) => Table.ContainsObject(objectId);

    private void OnDetailNavigationRequested(object? sender, ModelPath path) => RequestNavigation(path);

    private void RefreshDetail()
    {
        var selected = Table.SelectedRow;
        if (selected is null)
        {
            if (Detail is not null)
            {
                Detail.NavigationRequested -= OnDetailNavigationRequested;
                ReleaseDetailOrDefer(Detail);
            }

            Detail = null;
            DetailMessage = null;
            OnPropertyChanged(nameof(IsSelectedObjectReadOnly));
            return;
        }

        if (Detail is not null && Detail.ObjectId == selected.ObjectId)
        {
            DetailMessage = null;
            OnPropertyChanged(nameof(IsSelectedObjectReadOnly));
            return;
        }

        if (Detail is not null)
        {
            Detail.NavigationRequested -= OnDetailNavigationRequested;
            ReleaseDetailOrDefer(Detail);
        }

        var created = CreateDetail(session.Project, selected.ObjectId);
        if (created is not null)
        {
            created.Attach(Coordinator);
            created.NavigationRequested += OnDetailNavigationRequested;
            if (pendingFocus is { } focus)
            {
                created.FocusField(focus);
            }
        }

        Detail = created;
        DetailMessage = created is null ? GetDetailMessage(selected.ObjectId) : null;
        OnPropertyChanged(nameof(IsSelectedObjectReadOnly));
    }

    private void RefreshCommands()
    {
        AddCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        ShowUsagesCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(CanMutateSelection));
        OnPropertyChanged(nameof(IsSelectedObjectReadOnly));
        OnPropertyChanged(nameof(State));
    }

    private void RefreshDiagnostics()
    {
        var domains = Domains;
        var validation = session.ValidationCoordinator.Diagnostics;
        var filtered = validation
            .Where(diagnostic => diagnostic.Path is null
                || domains.Contains(diagnostic.Path.Domain, StringComparer.Ordinal))
            .Concat(rejectedDiagnostics)
            .Distinct()
            .OrderBy(static diagnostic => diagnostic.Path?.Domain, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Code, StringComparer.Ordinal);
        DiagnosticSummary.SetDiagnostics(filtered);
    }
}
