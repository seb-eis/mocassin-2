// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Tests.Evaluation.TestSupport;

internal sealed record MmcfeRunSpec(
    string Variant,
    IReadOnlyList<MmcfeAlphaRow> Rows,
    double AlphaMin,
    double AlphaMax,
    int AlphaCount,
    string Status = "completed",
    string? ErrorMessage = null);
