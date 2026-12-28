// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.Packages.Projects.Templates;

namespace Mocassin.App.ViewModels.Editors.Build.Deploy;

/// <summary>
/// Read-only row wrapper of one project build-history entry with missing-package state.
/// </summary>
internal sealed class BuildHistoryEntryViewModel
{
    private readonly IProjectFileProbe probe;

    /// <summary>
    /// Initializes the row.
    /// </summary>
    public BuildHistoryEntryViewModel(BuildHistoryEntry entry, IProjectFileProbe probe)
    {
        Entry = entry ?? throw new ArgumentNullException(nameof(entry));
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
    }

    public BuildHistoryEntry Entry { get; }

    public string TimeText => Entry.CompletedUtc.ToUniversalTime().ToString(
        "yyyy-MM-dd HH:mm:ss 'UTC'",
        CultureInfo.InvariantCulture);

    public string CompletedUtcTooltip => Entry.CompletedUtc.ToUniversalTime().ToString(
        "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'",
        CultureInfo.InvariantCulture);

    public string OutcomeText => Entry.Outcome switch
    {
        BuildHistoryOutcome.Succeeded => "Succeeded",
        BuildHistoryOutcome.Failed => "Failed",
        BuildHistoryOutcome.Cancelled => "Cancelled",
        BuildHistoryOutcome.VerificationFailed => "Verification failed",
        _ => Entry.Outcome.ToString(),
    };

    public string VerificationText => Entry.Verification switch
    {
        BuildHistoryVerification.Passed => "Passed",
        BuildHistoryVerification.Failed => "Failed",
        _ => "Skipped",
    };

    public string PackagePathText => Entry.PackagePath ?? "—";

    public bool HasPackagePath => !string.IsNullOrWhiteSpace(Entry.PackagePath);

    public bool IsPackageMissing => !HasPackagePath || probe.GetTargetState(Entry.PackagePath!) != ProjectTargetState.File;

    public string PackageStateText => !HasPackagePath
        ? "No package path"
        : IsPackageMissing ? "Missing package" : string.Empty;

    public bool CanUsePackage => HasPackagePath && !IsPackageMissing;

    public string JobCountText => Entry.JobCount?.ToString(CultureInfo.InvariantCulture) ?? "—";

    public string SizeText => Entry.SizeBytes is { } size
        ? string.Create(CultureInfo.InvariantCulture, $"{size} bytes")
        : "—";

    public string DurationText => Entry.DurationMs is { } duration
        ? string.Create(CultureInfo.InvariantCulture, $"{duration} ms")
        : "—";

    public string BuildTemplateText => Entry.BuildTemplateName ?? "(deleted build template)";

    public string BuildTemplateIdText => Entry.BuildTemplateId?.ToString("D") ?? "—";

    public string AccessibleName => string.Create(
        CultureInfo.InvariantCulture,
        $"{OutcomeText} at {TimeText}, {BuildTemplateText}, package {PackagePathText}, verification {VerificationText}{(IsPackageMissing ? ", missing package" : string.Empty)}");

    public string SummaryText => string.Join(
        "\n",
        $"Completed: {CompletedUtcTooltip}",
        $"Outcome: {OutcomeText}",
        $"Package: {PackagePathText}",
        $"Build template: {BuildTemplateText} ({BuildTemplateIdText})",
        $"Jobs: {JobCountText}",
        $"Size: {SizeText}",
        $"Duration: {DurationText}",
        $"Verification: {VerificationText}");
}
