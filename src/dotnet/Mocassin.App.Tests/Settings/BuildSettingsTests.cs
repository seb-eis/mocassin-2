// SPDX-License-Identifier: MIT

using System.Text.Json;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.App.ViewModels.Settings.Json;

namespace Mocassin.App.Tests.Settings;

[Trait("Tier", "PR-fast")]
public sealed class BuildSettingsReaderValidatorAndDefaultsTests
{
    [Fact]
    public void MissingBuildBlockDefaultsEmptyAndRoundTrips()
    {
        var json = """
        {
          "format": "mocassin.settings",
          "schemaVersion": 1
        }
        """;
        var loaded = AppSettingsJsonReader.Read(json);
        Assert.False(loaded.IsFatal);
        Assert.Empty(loaded.Settings.Build.Projects);

        var written = JsonSerializer.Serialize(loaded.Settings, AppSettingsJsonContext.Default.AppSettings);
        Assert.Contains("\"build\"", written, StringComparison.Ordinal);
        Assert.Contains("\"projects\": []", written, StringComparison.Ordinal);
        var reloaded = AppSettingsJsonReader.Read(written);
        Assert.False(reloaded.IsFatal);
        Assert.Empty(reloaded.Settings.Build.Projects);
    }

    [Fact]
    public void BuildBlockReaderValidatesTypesCapsDuplicateProjectsAndMalformedEntries()
    {
        var projectId = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f");
        var json = $$"""
        {
          "format": "mocassin.settings",
          "schemaVersion": 1,
          "build": {
            "projects": [
              {
                "projectId": "{{projectId:D}}",
                "projectPath": "",
                "lastUsedUtc": "not-a-time",
                "defaultBuildTemplateId": "not-a-guid",
                "history": [
                  {
                    "completedUtc": "2026-12-27T12:00:00.0000000Z",
                    "outcome": "succeeded",
                    "packagePath": "",
                    "buildTemplateId": "bad",
                    "jobCount": -1,
                    "sizeBytes": -2,
                    "durationMs": -3,
                    "verification": "bogus"
                  },
                  { "completedUtc": "bad", "outcome": "failed" },
                  { "completedUtc": "2026-12-27T12:00:00.0000000Z", "outcome": "unknown" },
                  { "completedUtc": "2026-12-27T12:00:00.0000000Z", "outcome": "cancelled", "verification": "skipped" }
                ]
              },
              {
                "projectId": "{{projectId:D}}",
                "lastUsedUtc": "2026-12-27T12:00:00.0000000Z",
                "history": []
              },
              { "projectId": "bad" },
              "not-an-object"
            ]
          }
        }
        """;
        var result = AppSettingsJsonReader.Read(json);
        Assert.False(result.IsFatal);
        var project = Assert.Single(result.Settings.Build.Projects);
        Assert.Equal(projectId, project.ProjectId);
        Assert.Null(project.ProjectPath);
        Assert.Null(project.DefaultBuildTemplateId);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero), project.LastUsedUtc);
        Assert.Equal(2, project.History.Length);
        var first = project.History[0];
        Assert.Null(first.PackagePath);
        Assert.Null(first.BuildTemplateId);
        Assert.Null(first.JobCount);
        Assert.Null(first.SizeBytes);
        Assert.Null(first.DurationMs);
        Assert.Equal(BuildHistoryVerification.Skipped, first.Verification);
        Assert.Equal(BuildHistoryOutcome.Cancelled, project.History[1].Outcome);
        Assert.Contains(result.Warnings, static warning => warning.Contains("duplicate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Warnings, static warning => warning.Contains("lastUsedUtc", StringComparison.OrdinalIgnoreCase));
        Assert.True(result.Warnings.Count >= 6);
    }

    [Fact]
    public void BuildBlockWriterEmitsCanonicalProjectHistoryOrderAndNumericFields()
    {
        var projectA = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f");
        var projectB = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e70");
        var timestamp = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
        var settings = new AppSettings
        {
            Build = new BuildSettings
            {
                Projects =
                [
                    new BuildProjectSettings
                    {
                        ProjectId = projectB,
                        ProjectPath = "b.mocprj",
                        LastUsedUtc = timestamp,
                        History =
                        [
                            new BuildHistoryEntry
                            {
                                CompletedUtc = timestamp.AddHours(1),
                                Outcome = BuildHistoryOutcome.Succeeded,
                                JobCount = 6,
                                SizeBytes = 12345,
                                DurationMs = 842,
                                Verification = BuildHistoryVerification.Passed,
                            },
                        ],
                    },
                    new BuildProjectSettings
                    {
                        ProjectId = projectA,
                        ProjectPath = null,
                        LastUsedUtc = timestamp.AddMinutes(5),
                        DefaultBuildTemplateId = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d6b01"),
                        History =
                        [
                            new BuildHistoryEntry
                            {
                                CompletedUtc = timestamp,
                                Outcome = BuildHistoryOutcome.Cancelled,
                                Verification = BuildHistoryVerification.Skipped,
                            },
                            new BuildHistoryEntry
                            {
                                CompletedUtc = timestamp.AddDays(1),
                                Outcome = BuildHistoryOutcome.VerificationFailed,
                                Verification = BuildHistoryVerification.Failed,
                            },
                        ],
                    },
                ],
            },
        };
        var normalized = AppSettingsValidator.Normalize(settings).Settings;
        var json = JsonSerializer.Serialize(normalized, AppSettingsJsonContext.Default.AppSettings);
        Assert.True(
            json.IndexOf(projectA.ToString("D"), StringComparison.Ordinal)
            < json.IndexOf(projectB.ToString("D"), StringComparison.Ordinal),
            "Projects must be written in ascending projectId order.");
        var projectAJsonStart = json.IndexOf(projectA.ToString("D"), StringComparison.Ordinal);
        var projectBJsonStart = json.IndexOf(projectB.ToString("D"), StringComparison.Ordinal);
        var historyStart = projectAJsonStart;
        var newer = json.IndexOf("2026-12-28T12:00:00.0000000Z", historyStart, StringComparison.Ordinal);
        var older = json.IndexOf("2026-12-27T12:00:00.0000000Z", historyStart, StringComparison.Ordinal);
        Assert.True(newer >= 0 && older > newer);
        Assert.Contains("\"jobCount\": 6", json, StringComparison.Ordinal);
        Assert.Contains("\"sizeBytes\": 12345", json, StringComparison.Ordinal);
        Assert.Contains("\"durationMs\": 842", json, StringComparison.Ordinal);
        Assert.Contains("\"outcome\": \"verificationFailed\"", json, StringComparison.Ordinal);
        Assert.Contains("\"verification\": \"failed\"", json, StringComparison.Ordinal);
        Assert.Contains("\"packagePath\": null", json, StringComparison.Ordinal);
        Assert.True(projectBJsonStart > projectAJsonStart);
    }

    [Fact]
    public void BuildBlockTimestampsUseExactUtcConverterFormatAndNormalizeOffsetInputs()
    {
        var json = """
        {
          "format": "mocassin.settings",
          "schemaVersion": 1,
          "build": {
            "projects": [
              {
                "projectId": "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f",
                "lastUsedUtc": "2026-12-27T14:00:00.1234567+02:00",
                "history": [
                  {
                    "completedUtc": "2026-12-27T10:30:00.7654321+01:00",
                    "outcome": "succeeded",
                    "verification": "passed"
                  }
                ]
              }
            ]
          }
        }
        """;
        var loaded = AppSettingsJsonReader.Read(json);
        Assert.False(loaded.IsFatal);
        var project = Assert.Single(loaded.Settings.Build.Projects);
        Assert.Equal(
            new DateTimeOffset(2026, 12, 27, 12, 0, 0, 123, TimeSpan.Zero).AddTicks(4567),
            project.LastUsedUtc);
        Assert.Equal(TimeSpan.Zero, project.LastUsedUtc.Offset);
        Assert.Equal(TimeSpan.Zero, project.History[0].CompletedUtc.Offset);
        var written = JsonSerializer.Serialize(loaded.Settings, AppSettingsJsonContext.Default.AppSettings);
        Assert.Contains("\"lastUsedUtc\": \"2026-12-27T12:00:00.1234567Z\"", written, StringComparison.Ordinal);
        Assert.Contains("\"completedUtc\": \"2026-12-27T09:30:00.7654321Z\"", written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SettingsSaveAndBuildMutateUseSharedGateWithoutLostUpdates()
    {
        var store = new BlockingBuildSettingsStore();
        var settings = new SettingsService(store, AppSettingsLoadResult.Missing());
        var build = new BuildSettingsService(settings);
        var projectId = Guid.NewGuid();
        var saveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        store.BlockNext(saveStarted, releaseSave);

        var dialogSave = settings.MutateAsync(current => current with { Theme = ThemeSelection.Dark });
        await saveStarted.Task;
        var buildAppend = build.AppendHistoryAsync(
            projectId,
            "/tmp/p.mocprj",
            new BuildHistoryEntry
            {
                CompletedUtc = DateTimeOffset.UnixEpoch,
                Outcome = BuildHistoryOutcome.Succeeded,
                Verification = BuildHistoryVerification.Skipped,
            },
            DateTimeOffset.UnixEpoch);
        releaseSave.SetResult();
        await Task.WhenAll(dialogSave, buildAppend);

        Assert.Equal(ThemeSelection.Dark, settings.Current.Theme);
        Assert.Equal(projectId, settings.Current.Build.Projects.Single().ProjectId);
        Assert.Equal(ThemeSelection.Dark, store.Saved!.Theme);
        Assert.Equal(projectId, store.Saved.Build.Projects.Single().ProjectId);
    }
}

internal sealed class BlockingBuildSettingsStore : IAppSettingsStore
{
    private TaskCompletionSource? started;
    private TaskCompletionSource? release;

    public AppSettings? Saved { get; private set; }

    public void BlockNext(TaskCompletionSource startedSignal, TaskCompletionSource releaseSignal)
    {
        started = startedSignal;
        release = releaseSignal;
    }

    public AppSettingsLoadResult Load() => AppSettingsLoadResult.Missing();

    public async Task<AppSettingsSaveResult> SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var currentStarted = started;
        var currentRelease = release;
        started = null;
        release = null;
        if (currentStarted is not null && currentRelease is not null)
        {
            currentStarted.TrySetResult();
            await currentRelease.Task.ConfigureAwait(false);
        }

        Saved = settings;
        return AppSettingsSaveResult.Success;
    }
}
