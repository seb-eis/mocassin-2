// SPDX-License-Identifier: MIT

namespace Mocassin.Packages.Build.Deploy;

/// <summary>
/// The scheduler script kind generated next to a package.
/// </summary>
public enum HpcScriptKind
{
    /// <summary>A SLURM array script.</summary>
    Slurm = 0,

    /// <summary>A PBS/Torque array script.</summary>
    Pbs = 1,
}
