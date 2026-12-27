// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors;

/// <summary>
/// Detail release lifecycle half of the shared model editor. A project change can temporarily drop the selected
/// row when a filter hides it and then restore the same open detail; releases performed during that handler are
/// deferred until the handler decides whether the detail was actually discarded.
/// </summary>
internal abstract partial class ModelEditorViewModel
{
    private ModelDetailViewModel? deferredDetailRelease;
    private int detailReleaseDeferralDepth;

    private void ReleaseDetailNow(ModelDetailViewModel detail)
    {
        if (ReferenceEquals(deferredDetailRelease, detail))
        {
            deferredDetailRelease = null;
        }

        OnDetailReleased(detail);
    }

    private void ReleaseDetailOrDefer(ModelDetailViewModel detail)
    {
        if (detailReleaseDeferralDepth <= 0)
        {
            ReleaseDetailNow(detail);
            return;
        }

        if (ReferenceEquals(deferredDetailRelease, detail))
        {
            return;
        }

        if (deferredDetailRelease is { } pending)
        {
            ReleaseDetailNow(pending);
        }

        deferredDetailRelease = detail;
    }

    private void CompleteDeferredDetailRelease()
    {
        if (deferredDetailRelease is not { } pending)
        {
            return;
        }

        deferredDetailRelease = null;
        if (!ReferenceEquals(pending, Detail))
        {
            OnDetailReleased(pending);
        }
    }
}
