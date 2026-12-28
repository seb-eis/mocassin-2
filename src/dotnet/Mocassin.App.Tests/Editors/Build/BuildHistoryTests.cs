// SPDX-License-Identifier: MIT

using System.Text.Json;
using Mocassin.App.Composition;
using Mocassin.App.Settings;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Settings.Build;
using Mocassin.App.ViewModels.Settings.Json;
using Mocassin.Core.Diagnostics;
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

    [Fact]
    public async Task HistoryRecordsSuccessFailureCancellationAndVerificationFailureWithExactFields()
    {
        using var success = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        success.Editor.OutputPath = success.Temp.Combine("success.msl");
        await success.Editor.BuildAsync();
        var entry = Assert.Single(success.Editor.History.Entries).Entry;
        Assert.Equal(BuildHistoryOutcome.Succeeded, entry.Outcome);
        Assert.Equal(BuildHistoryVerification.Passed, entry.Verification);
        Assert.Equal(success.Temp.Combine("success.msl"), entry.PackagePath);
        Assert.Equal(success.Editor.Result.BuildResult!.Package!.JobCount, entry.JobCount);
        Assert.Equal(success.Editor.Result.BuildResult.Package.SizeBytes, entry.SizeBytes);
        Assert.NotNull(entry.DurationMs);
        Assert.Null(entry.BuildTemplateId);
        Assert.Null(entry.BuildTemplateName);

        using var failed = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        failed.Editor.OutputPath = failed.Temp.Combine("failed.msl");
        failed.Editor.JobRange = "99";
        await failed.Editor.BuildAsync();
        var failedEntry = Assert.Single(failed.Editor.History.Entries).Entry;
        Assert.Equal(BuildHistoryOutcome.Failed, failedEntry.Outcome);
        Assert.Equal(BuildHistoryVerification.Skipped, failedEntry.Verification);
        Assert.Equal(failed.Temp.Combine("failed.msl"), failedEntry.PackagePath);
        Assert.Null(failedEntry.BuildTemplateId);
        Assert.Null(failedEntry.BuildTemplateName);

        using var cancelled = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var blocking = new BlockingBuildSource(cancelled.Source);
        using var cancelHarness = BuildTestSupport.CreateHarness(cancelled, blocking);
        cancelHarness.Editor.OutputPath = cancelled.Temp.Combine("cancel.msl");
        var task = cancelHarness.Editor.BuildAsync();
        await blocking.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancelHarness.Editor.CancelBuild();
        blocking.Release.SetResult();
        await task.WaitAsync(TimeSpan.FromSeconds(10));
        var cancelledEntry = Assert.Single(cancelHarness.Editor.History.Entries).Entry;
        Assert.Equal(BuildHistoryOutcome.Cancelled, cancelledEntry.Outcome);
        Assert.Equal(BuildHistoryVerification.Skipped, cancelledEntry.Verification);
        Assert.Equal(cancelled.Temp.Combine("cancel.msl"), cancelledEntry.PackagePath);

        using var failedVerification = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var verificationSource = new FailedVerificationSource(failedVerification.Source);
        using var verificationHarness = BuildTestSupport.CreateHarness(failedVerification, verificationSource);
        verificationHarness.Editor.OutputPath = failedVerification.Temp.Combine("verify.msl");
        await verificationHarness.Editor.BuildAsync();
        Assert.Equal("Verification failed", verificationHarness.Editor.Result.OutcomeText);
        Assert.True(File.Exists(verificationHarness.Editor.Result.PackagePath));
        var verificationEntry = Assert.Single(verificationHarness.Editor.History.Entries).Entry;
        Assert.Equal(BuildHistoryOutcome.VerificationFailed, verificationEntry.Outcome);
        Assert.Equal(BuildHistoryVerification.Failed, verificationEntry.Verification);
        Assert.Equal(failedVerification.Temp.Combine("verify.msl"), verificationEntry.PackagePath);
        var failureDiagnostic = Assert.Single(
            verificationHarness.Editor.Result.DiagnosticRows,
            row => row.Code == "PKG001" && row.IsVerification);
        Assert.Equal(DiagnosticSeverity.Error, failureDiagnostic.Diagnostic.Severity);
        Assert.Contains("simulated failure", failureDiagnostic.Message, StringComparison.Ordinal);
        var failedCheck = Assert.Single(verificationHarness.Editor.Result.Checks, check => check.Code == "PKG001");
        Assert.False(failedCheck.Passed);
        Assert.Equal("Failed", failedCheck.StatusText);
        Assert.Equal("Failed", verificationHarness.Editor.Result.VerificationSummary[..6]);
    }

    [Fact]
    public async Task HistoryIsNewestFirstCappedAtTwentyAndPrunesOldestWithCanonicalProjectOrder()
    {
        var store = new InMemorySettingsStore();
        var settings = new SettingsService(store, AppSettingsLoadResult.Missing());
        var build = new BuildSettingsService(settings);
        var projectA = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e6f");
        var projectB = Guid.Parse("018f4c9a-7f6b-7c3a-9d2e-1a2b3c4d5e70");
        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        for (var index = 0; index < SettingsDefaults.MaxBuildHistoryEntries + 5; index++)
        {
            await build.AppendHistoryAsync(
                projectA,
                "/tmp/a.mocprj",
                new BuildHistoryEntry
                {
                    CompletedUtc = start.AddMinutes(index),
                    Outcome = BuildHistoryOutcome.Succeeded,
                    Verification = BuildHistoryVerification.Passed,
                    JobCount = index,
                },
                start.AddMinutes(index));
        }

        await build.UpdateDefaultAsync(projectB, "/tmp/b.mocprj", Guid.NewGuid(), start.AddHours(-1));
        var history = settings.Current.Build.Projects.Single(project => project.ProjectId == projectA).History;
        Assert.Equal(SettingsDefaults.MaxBuildHistoryEntries, history.Length);
        Assert.Equal(SettingsDefaults.MaxBuildHistoryEntries + 4, history[0].JobCount);
        Assert.Equal(5, history[^1].JobCount);
        Assert.True(history.Zip(history.Skip(1), static (newer, older) => newer.CompletedUtc > older.CompletedUtc).All(static value => value));
        Assert.Equal([projectA, projectB], settings.Current.Build.Projects.Select(static project => project.ProjectId).ToArray());
    }

    [Fact]
    public async Task HistoryPersistsAndReloadsThroughRealAppSettingsStoreAcrossHostRestart()
    {
        using var workspace = new TempWorkspace();
        var paths = new AppPaths(workspace.Combine("appdata"));
        paths.EnsureDirectories();
        var store = new AppSettingsStore(paths);
        var settings = new SettingsService(store, store.Load());
        var build = new BuildSettingsService(settings);
        var projectId = Guid.NewGuid();
        var completed = new DateTimeOffset(2026, 12, 27, 12, 34, 56, TimeSpan.Zero);
        var entry = new BuildHistoryEntry
        {
            CompletedUtc = completed,
            Outcome = BuildHistoryOutcome.Succeeded,
            PackagePath = "/tmp/out.msl",
            BuildTemplateId = Guid.NewGuid(),
            BuildTemplateName = "Persisted build",
            JobCount = 6,
            SizeBytes = 12345,
            DurationMs = 842,
            Verification = BuildHistoryVerification.Passed,
        };
        var append = await build.AppendHistoryAsync(projectId, "/tmp/project.mocprj", entry, completed);
        Assert.True(append.IsSuccess);

        var reloadedStore = new AppSettingsStore(paths);
        var load = reloadedStore.Load();
        Assert.False(load.IsFatal);
        var reloadedSettings = new SettingsService(reloadedStore, load);
        var reloadedBuild = new BuildSettingsService(reloadedSettings);
        var project = reloadedBuild.GetProject(projectId);
        Assert.Equal("/tmp/project.mocprj", project.ProjectPath);
        Assert.Equal(completed, project.LastUsedUtc);
        var reloaded = Assert.Single(project.History);
        Assert.Equal(entry.PackagePath, reloaded.PackagePath);
        Assert.Equal(entry.BuildTemplateId, reloaded.BuildTemplateId);
        Assert.Equal(entry.BuildTemplateName, reloaded.BuildTemplateName);
        Assert.Equal(entry.JobCount, reloaded.JobCount);
        Assert.Equal(entry.SizeBytes, reloaded.SizeBytes);
        Assert.Equal(entry.DurationMs, reloaded.DurationMs);
        Assert.Equal(entry.Outcome, reloaded.Outcome);
        Assert.Equal(entry.Verification, reloaded.Verification);
    }

    [Fact]
    public async Task ClearHistoryRemovesOnlyCurrentProjectEntriesAfterConfirmation()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("out.msl");
        await editor.BuildAsync();
        var otherProject = Guid.NewGuid();
        var otherEntry = new BuildHistoryEntry
        {
            CompletedUtc = DateTimeOffset.UnixEpoch,
            Outcome = BuildHistoryOutcome.Failed,
            Verification = BuildHistoryVerification.Skipped,
        };
        await new BuildSettingsService(harness.SettingsService).AppendHistoryAsync(
            otherProject,
            "/tmp/other.mocprj",
            otherEntry,
            DateTimeOffset.UnixEpoch);
        editor.History.LoadForProject(editor.Session.Id, editor.Session.Path);
        Assert.Single(editor.History.Entries);
        var hash = ProjectHasher.ComputeDocument(editor.Session.Project);

        harness.Dialogs.ConfirmResult = false;
        await editor.History.ClearHistoryCommand.ExecuteAsync(null);
        Assert.Single(harness.Dialogs.ConfirmRequests);
        Assert.Contains("this project", harness.Dialogs.ConfirmRequests[0].Message, StringComparison.OrdinalIgnoreCase);
        Assert.Single(editor.History.Entries);

        harness.Dialogs.ConfirmResult = true;
        await editor.History.ClearHistoryCommand.ExecuteAsync(null);
        Assert.Equal(2, harness.Dialogs.ConfirmRequests.Count);
        Assert.Empty(editor.History.Entries);
        Assert.Empty(new BuildSettingsService(harness.SettingsService).GetProject(editor.Session.Id).History);
        Assert.Single(new BuildSettingsService(harness.SettingsService).GetProject(otherProject).History);
        Assert.Equal(hash, ProjectHasher.ComputeDocument(editor.Session.Project));
    }

    [Fact]
    public async Task HistorySaveFailureDoesNotChangeBuildOutcomeAndReportsWarning()
    {
        using var harness = await BuildTestSupport.CreateAsync("samples/jobs/ceria-temperature-sweep.mocprj");
        var editor = harness.Editor;
        editor.OutputPath = harness.Temp.Combine("out.msl");
        harness.SettingsStore.FailSave = true;

        await editor.BuildAsync();

        Assert.Equal("Succeeded", editor.Result.OutcomeText);
        Assert.NotNull(editor.Result.BuildResult);
        Assert.NotNull(editor.Result.Verification);
        Assert.True(File.Exists(harness.Temp.Combine("out.msl")));
        Assert.Single(harness.Notifications.Notifications);
        Assert.Equal("Information", harness.Notifications.Notifications[0].Severity.ToString());
        Assert.True(editor.History.HasMessage);
        Assert.Contains("could not be saved", editor.History.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(editor.History.Entries);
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


internal sealed class FailedVerificationSource : Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource
{
    private readonly Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner;

    public FailedVerificationSource(Mocassin.App.ViewModels.Editors.Build.IBuildWorkspaceSource inner) => this.inner = inner;

    public IAsyncEnumerable<Mocassin.Packages.Build.BuildEvent> BuildAsync(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, CancellationToken cancellationToken = default) => inner.BuildAsync(project, request, cancellationToken);
    public Mocassin.Packages.Jobs.Preview.LatticePreviewCompilation CompileModel(Mocassin.Core.Project.Project project, CancellationToken cancellationToken = default) => inner.CompileModel(project, cancellationToken);
    public long EstimatePackageBytes(Mocassin.Packages.Build.BuildPreview preview) => inner.EstimatePackageBytes(preview);
    public Mocassin.Packages.Build.BuildTargetCheckResult CheckTarget(Mocassin.Core.Project.Project project, Mocassin.Packages.Build.BuildRequest request, Mocassin.Core.Model.BuildTemplate? template, bool overwrite) => inner.CheckTarget(project, request, template, overwrite);
    public Task<Mocassin.Results.Packages.PackageInspection> InspectAsync(string path, CancellationToken cancellationToken = default) => inner.InspectAsync(path, cancellationToken);
    public async Task<Mocassin.Results.Packages.PackageVerificationReport> VerifyAsync(string path, CancellationToken cancellationToken = default)
    {
        var inspection = await inner.InspectAsync(path, cancellationToken);
        return new Mocassin.Results.Packages.PackageVerificationReport(
            false,
            [new Mocassin.Results.Packages.PackageVerificationCheck("PKG001", false, "simulated failure")],
            [new Mocassin.Core.Diagnostics.Diagnostic("PKG001", Mocassin.Core.Diagnostics.DiagnosticSeverity.Error, "simulated failure")],
            inspection);
    }
    public Task<Mocassin.Results.Packages.PackageJobPage> ReadJobsAsync(string path, int offset, int count, CancellationToken cancellationToken = default) => inner.ReadJobsAsync(path, offset, count, cancellationToken);
    public Mocassin.Packages.Build.Deploy.PackageDeployValidationResult ValidateDeploy(Mocassin.Packages.Build.Deploy.PackageDeployRequest request) => inner.ValidateDeploy(request);
    public Task<Mocassin.Packages.Build.Deploy.PackageDeployResult> DeployAsync(Mocassin.Packages.Build.Deploy.PackageDeployRequest request, CancellationToken cancellationToken = default) => inner.DeployAsync(request, cancellationToken);
    public Task<Mocassin.Packages.Build.Deploy.HpcScriptResult> WriteHpcScriptsAsync(Mocassin.Packages.Build.Deploy.HpcScriptRequest request, CancellationToken cancellationToken = default) => inner.WriteHpcScriptsAsync(request, cancellationToken);
}
