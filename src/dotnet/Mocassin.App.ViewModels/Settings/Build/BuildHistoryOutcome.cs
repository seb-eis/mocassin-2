// SPDX-License-Identifier: MIT

using System.Text.Json.Serialization;

namespace Mocassin.App.ViewModels.Settings.Build;

/// <summary>
/// The terminal outcome stored with one build-history entry.
/// </summary>
internal enum BuildHistoryOutcome
{
    /// <summary>The package was built and verified.</summary>
    [JsonStringEnumMemberName("succeeded")]
    Succeeded,

    /// <summary>The build failed before publication.</summary>
    [JsonStringEnumMemberName("failed")]
    Failed,

    /// <summary>The build was cancelled before publication.</summary>
    [JsonStringEnumMemberName("cancelled")]
    Cancelled,

    /// <summary>The package was published but post-publication verification failed.</summary>
    [JsonStringEnumMemberName("verificationFailed")]
    VerificationFailed,
}

/// <summary>
/// The verification status stored with one build-history entry.
/// </summary>
internal enum BuildHistoryVerification
{
    /// <summary>Verification ran and passed.</summary>
    [JsonStringEnumMemberName("passed")]
    Passed,

    /// <summary>Verification ran and failed.</summary>
    [JsonStringEnumMemberName("failed")]
    Failed,

    /// <summary>Verification did not complete.</summary>
    [JsonStringEnumMemberName("skipped")]
    Skipped,
}
