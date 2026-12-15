// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// Path-list half of the KMC detail: options, add/remove/insert, and derive-from-chain.
/// </summary>
internal sealed partial class KineticTransitionDetailViewModel
{
    private void RefreshPickers()
    {
        var sites = ReferenceSites();
        foreach (var point in Points)
        {
            point.SetSites(sites);
        }

        var chains = project.Chains.IsDefault ? [] : project.Chains;
        ChainPicker.SetOptions(chains.Select(chain =>
            new ReferenceOption<TransitionChainId>(
                chain.Id,
                $"{chain.Name} ({chain.Pattern}){(KineticTransitionRules.IsKineticCompatible(chain) ? string.Empty : " — incompatible")}")));
        var transitions = project.KineticTransitions.IsDefault ? [] : project.KineticTransitions;
        ReversePicker.SetOptions(transitions
            .Where(transition => transition.Id.Value != ObjectId)
            .Select(static transition => new ReferenceOption<KineticTransitionId>(transition.Id, transition.Name)));
        ClearReverseCommand.NotifyCanExecuteChanged();
        DeriveFromChainCommand.NotifyCanExecuteChanged();
    }

    private void AddPoint() => InsertPointCore(Fractional3.Zero, Points.Count);

    private void InsertPoint() =>
        InsertPointCore(Fractional3.Zero, SelectedPoint is null ? Points.Count : Points.IndexOf(SelectedPoint));

    private void InsertPointCore(Fractional3 point, int index)
    {
        if (!CanEditForm)
        {
            return;
        }

        var sites = ReferenceSites();
        var inserted = new KineticPathPointViewModel(
            Math.Clamp(index, 0, Points.Count),
            point,
            sites,
            OnPointChanged);
        Points.Insert(inserted.Index, inserted);
        ReindexPoints();
        SelectedPoint = inserted;
        HasUncommittedChanges = true;
        RefreshValidation();
        SchedulePreview();
    }

    private void RemovePoint()
    {
        if (!CanEditForm || SelectedPoint is not { } selected)
        {
            return;
        }

        var index = Points.IndexOf(selected);
        Points.Remove(selected);
        ReindexPoints();
        SelectedPoint = Points.ElementAtOrDefault(Math.Min(index, Points.Count - 1));
        HasUncommittedChanges = true;
        RefreshValidation();
        SchedulePreview();
    }

    private void DeriveFromChain()
    {
        if (!CanEditForm || CurrentChain is not { } chain)
        {
            return;
        }

        var target = chain.GroupIds.IsDefault ? 0 : chain.GroupIds.Length;
        if (target <= 0)
        {
            return;
        }

        if (target > Points.Count)
        {
            var sites = ReferenceSites();
            for (var index = Points.Count; index < target; index++)
            {
                Points.Add(new KineticPathPointViewModel(index, Fractional3.Zero, sites, OnPointChanged));
            }
        }
        else
        {
            while (Points.Count > target)
            {
                Points.RemoveAt(Points.Count - 1);
            }
        }

        ReindexPoints();
        SelectedPoint = Points.FirstOrDefault();
        HasUncommittedChanges = true;
        RefreshValidation();
        SchedulePreview();
    }

    private void ReindexPoints()
    {
        for (var index = 0; index < Points.Count; index++)
        {
            Points[index].Index = index;
        }

        OnPropertyChanged(nameof(PathLength));
        OnCanApplyChanged();
    }
}
