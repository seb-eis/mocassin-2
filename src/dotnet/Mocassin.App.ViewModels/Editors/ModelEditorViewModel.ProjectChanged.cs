// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// Project-change refresh half of the shared model editor.
/// </summary>
internal abstract partial class ModelEditorViewModel
{
    /// <summary>
    /// Determines whether a project change rebuilds the table/page. The default is true. A form that applies a
    /// known single-cell change in place overrides this to return false for that one change; the base handler still
    /// refreshes diagnostics and commands.
    /// </summary>
    /// <param name="args">The project-change event.</param>
    /// <returns><see langword="true"/> when the table/page should be reloaded.</returns>
    protected virtual bool ShouldReload(ProjectChangedEventArgs args) => true;

    /// <summary>
    /// Determines whether an open detail whose object disappeared from the project stays open in its removed state.
    /// The default is true; an editor whose open detail owns disposable resources (for example a preview) overrides
    /// this to release the detail instead of showing a removed form.
    /// </summary>
    protected virtual bool RetainRemovedDetail => true;

    /// <summary>
    /// Called before the shared project-change handler refreshes rows and the detail. A domain editor uses this
    /// hook to invalidate or advance domain-owned caches and session metadata against the new project snapshot.
    /// </summary>
    /// <param name="args">The project-change event.</param>
    protected virtual void BeforeProjectChanged(ProjectChangedEventArgs args)
    {
    }

    private void OnProjectChanged(object? sender, ProjectChangedEventArgs args)
    {
        BeforeProjectChanged(args);
        rejectedDiagnostics = [];
        ClearPendingRemove();
        var previous = args.Previous;
        var current = args.Current;
        var selectedId = Table.SelectedRow?.ObjectId;

        if (args.Kind == ProjectChangeKind.Saved)
        {
            RefreshDiagnostics();
            RefreshCommands();
            return;
        }

        if (args.Kind == ProjectChangeKind.Replaced)
        {
            if (Detail is not null)
            {
                Detail.NavigationRequested -= OnDetailNavigationRequested;
                ReleaseDetailNow(Detail);
            }

            Detail = null;
            CompleteDeferredDetailRelease();
        }

        if (args.Kind is ProjectChangeKind.Edited or ProjectChangeKind.Undo or ProjectChangeKind.Redo)
        {
            var openDetail = Detail;
            var openId = openDetail?.ObjectId;
            var changed = openId is { } id && IsValueChanged(previous, current, id);
            // A filtered table can leave SelectedRow null while an existing detail stays open. Preserve the open
            // detail's id as the reload selection so a row that becomes visible again is reselected and a hidden row
            // keeps its detail restored by id. Defer release until the restore branches decide whether it is kept.
            var reloadSelection = selectedId ?? (openDetail is { IsNewDetail: false } ? openId : null);
            detailReleaseDeferralDepth++;
            try
            {
                if (ShouldReload(args))
                {
                    Reload(reloadSelection);
                }
                else
                {
                    // A local single-cell commit updates its own cell and skips the structural row/page rebuild, but
                    // the inline Diagnostics and command enablement must still follow the project change.
                    RefreshDiagnostics();
                    RefreshCommands();
                }

                if (openDetail is not null && openId is { } detailId)
                {
                    if (!RowExists(detailId))
                    {
                        if (openDetail.IsNewDetail)
                        {
                            ShowDetail(openDetail);
                            openDetail.RefreshOptions(current);
                        }
                        else if (RetainRemovedDetail)
                        {
                            openDetail.MarkRemoved();
                            ShowDetail(openDetail);
                        }
                        else
                        {
                            ShowDetail(null);
                        }
                    }
                    else if (ReferenceEquals(Detail, openDetail))
                    {
                        if (changed)
                        {
                            openDetail.MarkConflict();
                        }

                        openDetail.RefreshOptions(current);
                    }
                    else if (selectedId is null || selectedId == detailId)
                    {
                        ShowDetail(openDetail);
                        openDetail.RefreshOptions(current);
                    }
                }

                // Refresh editor-level options, validation notes, dependency state, and preview staleness after any
                // restored detail is attached again.
                RefreshOptions(current);
            }
            finally
            {
                detailReleaseDeferralDepth--;
                CompleteDeferredDetailRelease();
            }

            return;
        }

        Reload(selectedId);
        RefreshOptions(current);
    }

}
