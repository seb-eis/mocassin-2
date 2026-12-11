// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editors.ReferencePicker;
using Mocassin.Core.Geometry;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// Path-list half of the KMC detail: options, add/remove/insert, derive-from-chain, and auto-fill.
/// </summary>
internal sealed partial class KineticTransitionDetailViewModel
{
    private void RefreshPickers()
    {
        var sites = ReferenceSites();
        SourceSitePicker.SetOptions(sites.Select(static site =>
            new ReferenceOption<CellSiteId>(site.Id, site.Name)));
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

    private void AddSourceSite()
    {
        if (!CanEditForm || SourceSitePicker.Selected?.Value is not { } id)
        {
            return;
        }

        if (SourceSites.Any(site => site.Id == id))
        {
            return;
        }

        var site = ReferenceSites().FirstOrDefault(candidate => candidate.Id == id);
        if (site is null)
        {
            return;
        }

        SourceSites.Add(new KineticSiteChoiceViewModel(site.Id, site.Name));
        SelectedSourceSite = SourceSites[^1];
        ClearSourceSitesCommand.NotifyCanExecuteChanged();
        AutoFillFromSitesCommand.NotifyCanExecuteChanged();
    }

    private void RemoveSourceSite()
    {
        if (!CanEditForm || SelectedSourceSite is not { } selected)
        {
            return;
        }

        var index = SourceSites.IndexOf(selected);
        SourceSites.Remove(selected);
        SelectedSourceSite = SourceSites.ElementAtOrDefault(Math.Min(index, SourceSites.Count - 1));
        ClearSourceSitesCommand.NotifyCanExecuteChanged();
        AutoFillFromSitesCommand.NotifyCanExecuteChanged();
    }

    private void ClearSourceSites()
    {
        SourceSites.Clear();
        SelectedSourceSite = null;
        ClearSourceSitesCommand.NotifyCanExecuteChanged();
        AutoFillFromSitesCommand.NotifyCanExecuteChanged();
    }

    private void AutoFillFromSites()
    {
        if (!CanEditForm || SourceSites.Count == 0)
        {
            return;
        }

        var sites = ReferenceSites().ToDictionary(static site => site.Id, static site => site);
        var points = SourceSites
            .Where(site => sites.ContainsKey(site.Id))
            .Select(site => sites[site.Id].Fractional)
            .ToArray();
        Points.Clear();
        for (var index = 0; index < points.Length; index++)
        {
            Points.Add(new KineticPathPointViewModel(index, points[index], ReferenceSites(), OnPointChanged));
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
