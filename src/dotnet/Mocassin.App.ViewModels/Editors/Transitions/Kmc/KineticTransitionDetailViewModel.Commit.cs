// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Transitions.Kmc;

/// <summary>
/// Post-commit refresh half of the KMC detail. Re-reads the committed snapshot after the base clears the dirty
/// flag, so the path stability/count preview and projection reflect the committed transition.
/// </summary>
internal sealed partial class KineticTransitionDetailViewModel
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
        var current = snapshot.Find(KineticTransitionId.Create(ObjectId));
        if (current is null)
        {
            MarkRemoved();
            return;
        }

        LoadFrom(current);
    }
}
