// SPDX-License-Identifier: MIT

namespace Mocassin.Results.Packages;

/// <summary>
/// The validated header metadata of an immutable <c>.msl</c> package.
/// </summary>
public sealed record PackageInfo(
    string Path,
    string Sha256,
    int FormatVersion,
    string AppVersion,
    DateTimeOffset CreatedUtc,
    Guid ProjectId,
    string Generator,
    string JobSelection,
    string SymmetryContractVersion,
    string SpaceGroupDataVersion,
    string SpaceGroupDataSha256,
    int ModelCount,
    int LatticeCount,
    int JobCount,
    int MaxJobId);
