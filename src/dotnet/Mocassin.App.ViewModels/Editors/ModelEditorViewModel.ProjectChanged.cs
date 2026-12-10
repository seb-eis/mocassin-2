// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// Project-change refresh half of the shared model editor.
/// </summary>
internal abstract partial class ModelEditorViewModel
{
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
            }

            Detail = null;
        }

        if (args.Kind is ProjectChangeKind.Edited or ProjectChangeKind.Undo or ProjectChangeKind.Redo)
        {
            var openDetail = Detail;
            var openId = openDetail?.ObjectId;
            var changed = openId is { } id && IsValueChanged(previous, current, id);
            Reload(selectedId);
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
                }
            }

            return;
        }

        Reload(selectedId);
        RefreshOptions(current);
    }

}
