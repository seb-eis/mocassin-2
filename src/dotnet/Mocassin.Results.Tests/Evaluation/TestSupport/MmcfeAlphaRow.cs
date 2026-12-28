// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Tests.Evaluation.TestSupport;

internal sealed record MmcfeAlphaRow(
    int AlphaIndex,
    double Alpha,
    double EnergyMinEv,
    double EnergyMaxEv,
    ulong[] Histogram,
    double[] LogDos,
    ulong Underflow = 0,
    ulong Overflow = 0);
