// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.App.ViewModels.Editors.Usage;

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// The usage and dependent-delete half of the shared model editor: the selected usage entries, the blocked-delete
/// explanation, the usage-banner visibility used by standalone "Show usages", and the direct dependent pre-check.
/// </summary>
internal abstract partial class ModelEditorViewModel
{
    private ImmutableArray<ModelUsageEntry> selectedUsages = [];
    private string? blockedDeleteMessage;

    /// <summary>
    /// Gets the usages of the latest show-usages request or blocked delete.
    /// </summary>
    public ImmutableArray<ModelUsageEntry> SelectedUsages
    {
        get => selectedUsages;
        private set
        {
            if (SetProperty(ref selectedUsages, value))
            {
                OnPropertyChanged(nameof(HasSelectedUsages));
                OnPropertyChanged(nameof(IsUsageBannerVisible));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a standalone "Show usages" or blocked-delete request produced entries.
    /// </summary>
    public bool HasSelectedUsages => !SelectedUsages.IsDefaultOrEmpty;

    /// <summary>
    /// Gets the blocked-delete explanation, if any.
    /// </summary>
    public string? BlockedDeleteMessage
    {
        get => blockedDeleteMessage;
        private set
        {
            if (SetProperty(ref blockedDeleteMessage, value))
            {
                OnPropertyChanged(nameof(HasBlockedDelete));
                OnPropertyChanged(nameof(IsUsageBannerVisible));
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether a blocked-delete message is present.
    /// </summary>
    public bool HasBlockedDelete => !string.IsNullOrWhiteSpace(BlockedDeleteMessage);

    /// <summary>
    /// Gets a value indicating whether the usage banner is visible for either a blocked delete or a standalone
    /// "Show usages" request.
    /// </summary>
    public bool IsUsageBannerVisible => HasBlockedDelete || HasSelectedUsages;

    /// <summary>
    /// Shows the selected object's usages.
    /// </summary>
    public void ShowUsages()
    {
        if (Table.SelectedRow is not { } row)
        {
            return;
        }

        SelectedUsages = EnsureUsages().GetDependents(new ModelObjectRef(Descriptor.Domain, row.ObjectId));
    }

    private bool BlockOnDependents(IReadOnlyList<Guid> removable)
    {
        var usages = EnsureUsages();
        var allDependents = new List<ModelUsageEntry>();
        foreach (var objectId in removable)
        {
            allDependents.AddRange(usages.GetDependents(new ModelObjectRef(Descriptor.Domain, objectId)));
        }

        if (allDependents.Count == 0)
        {
            return false;
        }

        var distinct = allDependents.Distinct().ToArray();
        SelectedUsages = [.. distinct];
        var blocking = distinct.Where(static entry => entry.IsBlocking).ToArray();
        if (blocking.Length == 0)
        {
            return false;
        }

        BlockedDeleteMessage = FormatBlockedDeleteMessage(blocking);
        return true;
    }

    /// <summary>
    /// Formats the blocked-delete explanation for the blocking dependents. A domain editor appends recovery-boundary
    /// guidance when its deletion path cannot repair the dependent.
    /// </summary>
    /// <param name="blocking">The blocking dependents.</param>
    /// <returns>The message text.</returns>
    protected virtual string FormatBlockedDeleteMessage(IReadOnlyList<ModelUsageEntry> blocking) =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"The {Descriptor.ObjectNoun} is used by {blocking.Count} object(s): {string.Join(", ", blocking.Select(static entry => entry.DisplayName))}.");

}
