// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Text.Json;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.App.ViewModels.Settings.Json;
using Mocassin.Core.Project;

namespace Mocassin.App.Tests.Editors.Build;

[Trait("Tier", "PR-fast")]
public sealed class BuildHistoryTests
{
    [Fact]
    public void BuildSettingsSerializesExactFieldsCanonicalOrderNullsAndCaps()
    {
        var projectIdA = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f");
        var projectIdB = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e70");
        var templateId = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d6b01");
        var settings = new AppSettings
        {
            Build = new BuildSettings
            {
                Projects =
                [
                    new BuildProjectSettings
                    {
                        ProjectId = projectIdB,
                        ProjectPath = @"C:\work\other.mocprj",
                        LastUsedUtc = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero),
                        History = [],
                    },
                    new BuildProjectSettings
                    {
                        ProjectId = projectIdA,
                        ProjectPath = null,
                        LastUsedUtc = new DateTimeOffset(2026, 7, 27, 12, 0, 0, TimeSpan.FromHours(2)),
                        DefaultBuildTemplateId = templateId,
                        History =
                        [
                            new BuildHistoryEntry
                            {
                                CompletedUtc = new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero),
                                Outcome = BuildHistoryOutcome.Succeeded,
                                PackagePath = null,
                                BuildTemplateId = templateId,
                                BuildTemplateName = "KMC build",
                                JobCount = 6,
                                SizeBytes = 12345,
                                DurationMs = 842,
                                Verification = BuildHistoryVerification.Passed,
                            },
                            new BuildHistoryEntry
                            {
                                CompletedUtc = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero),
                                Outcome = BuildHistoryOutcome.VerificationFailed,
                                PackagePath = "C:\\work\\x.msl",
                                BuildTemplateId = null,
                                BuildTemplateName = null,
                                JobCount = null,
                                SizeBytes = null,
                                DurationMs = null,
                                Verification = BuildHistoryVerification.Failed,
                            },
                        ],
                    },
                ],
            },
        };

        var normalized = AppSettingsValidator.Normalize(settings).Settings;
        var json = JsonSerializer.Serialize(normalized, AppSettingsJsonContext.Default.AppSettings);

        Assert.Contains("\"completedUtc\": \"2026-12-27T12:00:00.0000000Z\"", json, StringComparison.Ordinal);
        Assert.Contains("\"outcome\": \"succeeded\"", json, StringComparison.Ordinal);
        Assert.Contains("\"outcome\": \"verificationFailed\"", json, StringComparison.Ordinal);
        Assert.Contains("\"verification\": \"passed\"", json, StringComparison.Ordinal);
        Assert.Contains("\"verification\": \"failed\"", json, StringComparison.Ordinal);
        Assert.Contains("\"packagePath\": null", json, StringComparison.Ordinal);
        Assert.Contains("\"lastUsedUtc\": \"2026-07-27T10:00:00.0000000Z\"", json, StringComparison.Ordinal);
        var firstProject = normalized.Build.Projects[0].ProjectId;
        Assert.Equal(projectIdA, firstProject);
        var historyStart = json.IndexOf("\"history\"", StringComparison.Ordinal);
        var newer = json.IndexOf("2026-12-27T12:00:00.0000000Z", historyStart, StringComparison.Ordinal);
        var older = json.IndexOf("2026-12-26T12:00:00.0000000Z", historyStart, StringComparison.Ordinal);
        Assert.True(newer >= 0 && older > newer);

        var roundTrip = AppSettingsJsonReader.Read(json);
        Assert.False(roundTrip.IsFatal);
        Assert.Equal(2, roundTrip.Settings.Build.Projects.Length);
        Assert.Equal(BuildHistoryOutcome.Succeeded, roundTrip.Settings.Build.Projects[0].History[0].Outcome);
        Assert.Equal(BuildHistoryVerification.Failed, roundTrip.Settings.Build.Projects[0].History[1].Verification);
    }

    [Fact]
    public void BuildBlockReaderValidatesTypesCapsDuplicateProjectsAndMalformedEntries()
    {
        var a = Guid.NewGuid().ToString("D");
        var b = Guid.NewGuid().ToString("D");
        var json = $$"""
        {
          "format": "mocassin.settings",
          "schemaVersion": 1,
          "build": {
            "projects": [
              {
                "projectId": "{{a}}",
                "lastUsedUtc": "bad",
                "defaultBuildTemplateId": "bad",
                "history": [
                  { "completedUtc": "2026-12-27T12:00:00.0000000Z", "outcome": "succeeded", "packagePath": "", "jobCount": -1, "verification": null },
                  { "completedUtc": "bad", "outcome": "failed" },
                  { "completedUtc": "2026-12-27T12:00:00.0000000Z", "outcome": "unknown" }
                ]
              },
              { "projectId": "{{a}}", "lastUsedUtc": "2026-12-27T12:00:00.0000000Z" },
              { "projectId": "not-a-guid" }
            ]
          }
        }
        """;

        var result = AppSettingsJsonReader.Read(json);

        Assert.False(result.IsFatal);
        var project = Assert.Single(result.Settings.Build.Projects);
        Assert.Equal(Guid.Parse(a), project.ProjectId);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero), project.LastUsedUtc);
        Assert.Null(project.DefaultBuildTemplateId);
        var entry = Assert.Single(project.History);
        Assert.Null(entry.PackagePath);
        Assert.Null(entry.JobCount);
        Assert.Equal(BuildHistoryVerification.Skipped, entry.Verification);
        Assert.NotEmpty(result.Warnings);
    }

    [Fact]
    public void BuildBlockReaderEnforcesCapsAndCanonicalOrder()
    {
        var projects = new System.Text.StringBuilder();
        for (var index = 0; index < 55; index++)
        {
            if (index > 0)
            {
                projects.Append(',');
            }

            var id = Guid.NewGuid().ToString("D");
            projects.Append("{\"projectId\":\"").Append(id).Append("\",\"lastUsedUtc\":\"2026-12-27T12:00:00.0000000Z\",\"history\":[]}");
        }

        var json = "{\"format\":\"mocassin.settings\",\"schemaVersion\":1,\"build\":{\"projects\":[" + projects + "]}}";
        var result = AppSettingsJsonReader.Read(json);
        Assert.False(result.IsFatal);
        Assert.Equal(SettingsDefaults.MaxBuildProjects, result.Settings.Build.Projects.Length);
        Assert.Equal(
            result.Settings.Build.Projects.Select(static project => project.ProjectId.ToString("D")).Order(StringComparer.Ordinal).ToArray(),
            result.Settings.Build.Projects.Select(static project => project.ProjectId.ToString("D")).ToArray());
        Assert.Contains(result.Warnings, static warning => warning.Contains("capped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BuildBlockTimestampsUseExactUtcConverterFormatAndNormalizeOffsetInputs()
    {
        var json = """
        {
          "format": "mocassin.settings",
          "schemaVersion": 1,
          "build": {
            "projects": [
              {
                "projectId": "018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f",
                "lastUsedUtc": "2026-12-27T14:00:00+02:00",
                "history": [
                  { "completedUtc": "2026-12-27T10:30:00+01:00", "outcome": "cancelled", "verification": "skipped" }
                ]
              }
            ]
          }
        }
        """;
        var loaded = AppSettingsJsonReader.Read(json);
        Assert.Equal(new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero), loaded.Settings.Build.Projects[0].LastUsedUtc);
        var written = JsonSerializer.Serialize(loaded.Settings, AppSettingsJsonContext.Default.AppSettings);
        Assert.Contains("\"lastUsedUtc\": \"2026-12-27T12:00:00.0000000Z\"", written, StringComparison.Ordinal);
        Assert.Contains("\"completedUtc\": \"2026-12-27T09:30:00.0000000Z\"", written, StringComparison.Ordinal);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task SettingsSaveAndBuildMutateUseSharedGateWithoutLostUpdates()
    {
        var store = new BlockingSettingsStore();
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
        Assert.Single(settings.Current.Build.Projects);
        Assert.Equal(projectId, settings.Current.Build.Projects[0].ProjectId);
        Assert.Equal(ThemeSelection.Dark, store.Saved!.Theme);
        Assert.Equal(projectId, store.Saved.Build.Projects[0].ProjectId);
    }

    [Fact]
    public async Task DefaultUpdateAndSettingsSaveThroughSharedSettingsGateDoNotLoseUpdates()
    {
        var store = new InMemorySettingsStore();
        var settings = new SettingsService(store, AppSettingsLoadResult.Missing());
        var build = new BuildSettingsService(settings);
        var projectId = Guid.NewGuid();
        var templateId = Guid.NewGuid();

        await Task.WhenAll(
            build.UpdateDefaultAsync(projectId, "/tmp/p.mocprj", templateId, DateTimeOffset.UnixEpoch),
            settings.MutateAsync(current => current with { FontScale = 1.25 }));

        Assert.Equal(1.25, settings.Current.FontScale);
        Assert.Equal(templateId, settings.Current.Build.Projects.Single().DefaultBuildTemplateId);
        Assert.Equal(1.25, store.Saved!.FontScale);
        Assert.Equal(templateId, store.Saved.Build.Projects.Single().DefaultBuildTemplateId);
    }
}

internal sealed class BlockingSettingsStore : IAppSettingsStore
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
