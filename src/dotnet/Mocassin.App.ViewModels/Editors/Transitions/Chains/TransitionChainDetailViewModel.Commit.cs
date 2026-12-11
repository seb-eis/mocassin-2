// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.Core.Ids;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// The post-commit refresh half of the chain detail. The coordinator raises <c>ProjectChanged</c> synchronously
/// before the base clears the dirty flag, so the committed snapshot is re-read here, after the flag is clear.
/// </summary>
internal sealed partial class TransitionChainDetailViewModel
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
        var current = snapshot.Find(TransitionChainId.Create(ObjectId));
        if (current is null)
        {
            MarkRemoved();
            return;
        }

        LoadFrom(current);
    }
}
