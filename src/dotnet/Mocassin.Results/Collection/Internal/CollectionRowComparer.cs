// SPDX-License-Identifier: MIT

using Mocassin.Results.Store;

namespace Mocassin.Results.Collection.Internal;

internal static class CollectionRowComparer
{
    public static bool Same(PendingRow desired, ExistingRow existing) =>
        desired.Status == ResultStatusValues.Parse(existing.Status) &&
        desired.ExitCode == existing.ExitCode &&
        desired.CompletedUtc == existing.CompletedUtc &&
        Nullable.Equals(desired.WallTimeS, existing.WallTimeS) &&
        string.Equals(desired.Stdout, existing.Stdout, StringComparison.Ordinal) &&
        string.Equals(desired.ErrorMessage, existing.ErrorMessage, StringComparison.Ordinal) &&
        desired.RunStateStorage == existing.RunStateStorage &&
        desired.RunStatePath == existing.RunStatePath &&
        string.Equals(desired.RunStateSha256, existing.RunStateSha256, StringComparison.OrdinalIgnoreCase) &&
        desired.PreRunStateStorage == existing.PreRunStateStorage &&
        desired.PreRunStatePath == existing.PreRunStatePath &&
        string.Equals(desired.PreRunStateSha256, existing.PreRunStateSha256, StringComparison.OrdinalIgnoreCase);

    internal static bool Same(ExistingRow existing, PendingRow desired) => Same(desired, existing);
}
