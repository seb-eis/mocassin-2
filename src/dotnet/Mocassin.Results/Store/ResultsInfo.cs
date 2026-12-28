// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Store;

/// <summary>
/// The validated header metadata of a read-only <c>.msr</c> results store.
/// </summary>
public sealed record ResultsInfo(
    string Path,
    int FormatVersion,
    string AppVersion,
    DateTimeOffset CreatedUtc,
    DateTimeOffset? LastCollectedUtc,
    string Generator,
    string PackageSignature,
    int PackageFormatVersion,
    int ResultCount);
