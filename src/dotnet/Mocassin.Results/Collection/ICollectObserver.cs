// SPDX-License-Identifier: MIT

using Mocassin.Core.Diagnostics;

namespace Mocassin.Results.Collection;

/// <summary>
/// Internal live-progress sink used by the CLI to stream JSON-Lines collection events.
/// </summary>
internal interface ICollectObserver
{
    public void Started(int total);

    public void Progress(int completed, int total, int jobId);

    public void Diagnostic(Diagnostic diagnostic);
}
