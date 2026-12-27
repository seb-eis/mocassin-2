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

    private void OnProjectChanged(object? sender, ProjectChangedEventArgs args)
    {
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
            // Reload may drop the selected row when a filter hides it. Keep a released detail alive until the
            // restore branches below decide whether to re-show it; only a detail that stays replaced/cleared is
            // disposed after the handler.
            detailReleaseDeferralDepth++;
            try
            {
                if (ShouldReload(args))
                {
                    Reload(selectedId);
                }
                else
                {
                    // A local single-cell commit updates its own cell and skips the structural row/page rebuild, but
                    // the inline Diagnostics and command enablement must still follow the project change.
                    RefreshDiagnostics();
                    RefreshCommands();
                }

                RefreshOptions(current);
                if (openDetail is not null && openId is { } detailId)
                {
                    if (!RowExists(detailId))
                    {
                        if (openDetail.IsNewDetail)
                        {
                            openDetail.RefreshOptions(current);
                            ShowDetail(openDetail);
                        }
                        else
                        {
                            openDetail.MarkRemoved();
                            ShowDetail(openDetail);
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
                    else if (selectedId == detailId)
                    {
                        ShowDetail(openDetail);
                        openDetail.RefreshOptions(current);
                    }
                }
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
