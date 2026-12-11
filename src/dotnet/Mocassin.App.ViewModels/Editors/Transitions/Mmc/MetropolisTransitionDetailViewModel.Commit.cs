// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Transitions.Mmc;

/// <summary>
/// Post-commit refresh half of the MMC detail. Re-reads the committed snapshot after the base clears the dirty
/// flag, so the exchange matrix reflects the committed transition.
/// </summary>
internal sealed partial class MetropolisTransitionDetailViewModel
{
    /// <inheritdoc />
    protected override void OnCommitted(EditApplyResult result)
    {
        if (result.Outcome != EditApplyOutcome.Applied)
        {
            return;
        }

        var snapshot = Coordinator?.Document.Project;
        if (snapshot is null)
        {
            return;
        }

        project = snapshot;
        var current = snapshot.Find(MetropolisTransitionId.Create(ObjectId));
        if (current is null)
        {
            MarkRemoved();
            return;
        }

        LoadFrom(current);
    }
}
