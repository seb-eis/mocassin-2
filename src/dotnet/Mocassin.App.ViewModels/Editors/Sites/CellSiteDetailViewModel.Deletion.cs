// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editors.Usage;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Sites;

/// <summary>
/// Usage-index dependents and energy-reference deletion for <see cref="CellSiteDetailViewModel"/>. Advisory
/// non-blocking dependents such as parameterization-template site-energy usage do not affect eligibility.
/// </summary>
internal sealed partial class CellSiteDetailViewModel
{
    private string? pendingEnergyDelete;
    private ImmutableArray<ModelUsageEntry> dependents = [];

    /// <summary>
    /// Gets the usage-index dependents of the selected site.
    /// </summary>
    public ImmutableArray<ModelUsageEntry> Dependents
    {
        get => dependents;
        private set
        {
            if (SetProperty(ref dependents, value))
            {
                OnPropertyChanged(nameof(HasDependents));
                OnPropertyChanged(nameof(CanDeleteEnergyOnly));
                OnPropertyChanged(nameof(EnergyDeleteText));
                RequestEnergyDeleteCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the site has any dependent.
    /// </summary>
    public bool HasDependents => !Dependents.IsDefaultOrEmpty;

    /// <summary>
    /// Gets a value indicating whether the site has only blocking model energy references as blocking dependents.
    /// Advisory non-blocking dependents such as parameterization-template site-energy usage do not affect eligibility.
    /// </summary>
    public bool CanDeleteEnergyOnly
    {
        get
        {
            if (IsNew || Dependents.IsDefaultOrEmpty)
            {
                return false;
            }

            var hasBlockingEnergyReference = false;
            foreach (var entry in Dependents)
            {
                if (!entry.IsBlocking)
                {
                    continue;
                }

                if (!entry.IsEnergyReference)
                {
                    return false;
                }

                hasBlockingEnergyReference = true;
            }

            return hasBlockingEnergyReference;
        }
    }

    /// <summary>
    /// Gets the confirmation text for the energy-reference-only cascade, listing only the blocking model energy
    /// references that will be removed.
    /// </summary>
    public string EnergyDeleteText => CanDeleteEnergyOnly
        ? "This removes the site and its energy references: "
            + string.Join(
                ", ",
                Dependents
                    .Where(static entry => entry.IsBlocking && entry.IsEnergyReference)
                    .Select(static entry => entry.DisplayName)) + "."
        : "The energy-reference-only action is offered only when the blocking dependents are model energy references.";

    /// <summary>
    /// Gets a value indicating whether an energy-reference delete awaits confirmation.
    /// </summary>
    public bool HasPendingEnergyDelete => !string.IsNullOrWhiteSpace(pendingEnergyDelete);

    /// <summary>
    /// Requests the energy-reference-only delete confirmation.
    /// </summary>
    public void RequestEnergyDelete()
    {
        if (CanDeleteEnergyOnly)
        {
            pendingEnergyDelete = "confirm";
            OnPropertyChanged(nameof(HasPendingEnergyDelete));
            ConfirmEnergyDeleteCommand.NotifyCanExecuteChanged();
            CancelEnergyDeleteCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// Applies the energy-reference-only delete as one undo entry.
    /// </summary>
    public void ConfirmEnergyDelete()
    {
        if (!CanDeleteEnergyOnly)
        {
            return;
        }

        pendingEnergyDelete = null;
        OnPropertyChanged(nameof(HasPendingEnergyDelete));
        ConfirmEnergyDeleteCommand.NotifyCanExecuteChanged();
        CancelEnergyDeleteCommand.NotifyCanExecuteChanged();
        CommitOperation(
            "Delete site and energy references",
            (editor, projectSnapshot) => editor.RemoveCellSiteAndEnergyReferences(
                projectSnapshot,
                CellSiteId.Create(ObjectId)));
    }

    /// <summary>
    /// Cancels the energy-reference delete confirmation.
    /// </summary>
    public void CancelEnergyDelete()
    {
        pendingEnergyDelete = null;
        OnPropertyChanged(nameof(HasPendingEnergyDelete));
        ConfirmEnergyDeleteCommand.NotifyCanExecuteChanged();
        CancelEnergyDeleteCommand.NotifyCanExecuteChanged();
    }

    private void RefreshDependents()
    {
        if (IsNew || Coordinator is null)
        {
            Dependents = [];
            StabilityWarning = null;
            return;
        }

        var index = ModelUsageIndex.Create(Coordinator.Document.Project);
        Dependents = index.GetDependents(ModelObjectRef.CellSite(CellSiteId.Create(ObjectId)));
        UpdateStabilityWarning();
    }
}
