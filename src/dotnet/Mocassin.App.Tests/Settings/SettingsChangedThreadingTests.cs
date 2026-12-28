// SPDX-License-Identifier: MIT

using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Projects;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Platform;
using Mocassin.App.Views.Theming;

namespace Mocassin.App.Tests.Settings;

/// <summary>
/// Verifies settings change notifications always reach UI-bound subscribers on the UI thread.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SettingsChangedThreadingTests
{
    [Fact]
    public Task ProductionSettingsChangedFromRealAsyncStoreRunsOnTheUiThread() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var settings = host.Services.GetRequiredService<ISettingsService>();
                var themeApplier = host.Services.GetRequiredService<IThemeApplier>();
                themeApplier.Apply(settings.Current);
                var changeThreadOnUi = false;
                settings.Changed += (_, updated) =>
                {
                    changeThreadOnUi = Dispatcher.UIThread.CheckAccess();
                    themeApplier.Apply(updated);
                };

                var result = await settings.AddRecentFileAsync("/tmp/ceria.mocprj", DateTimeOffset.UnixEpoch)
                    .WaitAsync(TimeSpan.FromSeconds(10));

                Assert.True(result.IsSuccess);
                Assert.True(changeThreadOnUi, "Settings.Changed ran off the UI thread.");
            });

    [Fact]
    public Task DeterministicAsyncSavePublishesCurrentAndChangedOnTheUiThreadBeforeReturning() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var store = new GatedSettingsStore();
                var settings = new SettingsService(
                    store,
                    AppSettingsLoadResult.Missing(),
                    uiDispatcher: new AvaloniaUiDispatcher());
                var observed = new List<(ThemeSelection Theme, bool OnUi, bool CurrentUpdated)>();
                settings.Changed += (_, updated) =>
                {
                    observed.Add((
                        updated.Theme,
                        Dispatcher.UIThread.CheckAccess(),
                        ReferenceEquals(updated, settings.Current)));
                };

                var update = settings.MutateAsync(current => current with { Theme = ThemeSelection.Dark });
                await store.SaveStarted.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Null(store.Saved);
                store.Release();
                var result = await update.WaitAsync(TimeSpan.FromSeconds(10));

                Assert.True(result.IsSuccess);
                var change = Assert.Single(observed);
                Assert.Equal(ThemeSelection.Dark, change.Theme);
                Assert.True(change.OnUi, "Settings.Changed ran off the UI thread.");
                Assert.True(change.CurrentUpdated, "Current was not updated before Changed.");
                Assert.Equal(ThemeSelection.Dark, settings.Current.Theme);
            });

    [Fact]
    public Task FatalLoadChangedIsMarshalledFromABackgroundCaller() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var settings = new SettingsService(
                    new InMemorySettingsStore(),
                    AppSettingsLoadResult.Fatal("rejected settings"),
                    uiDispatcher: new AvaloniaUiDispatcher());
                var themeApplier = new AvaloniaThemeApplier();
                var observedOnUi = false;
                var observedCurrent = false;
                settings.Changed += (_, updated) =>
                {
                    observedOnUi = Dispatcher.UIThread.CheckAccess();
                    observedCurrent = ReferenceEquals(updated, settings.Current);
                    themeApplier.Apply(updated);
                };

                var result = await Task.Run(
                        () => settings.UpdateAsync(settings.Current with { Theme = ThemeSelection.Dark }))
                    .WaitAsync(TimeSpan.FromSeconds(10));

                Assert.False(result.IsSuccess);
                Assert.Contains("preserved", result.Message, StringComparison.Ordinal);
                Assert.True(observedOnUi, "Fatal-load Settings.Changed ran off the UI thread.");
                Assert.True(observedCurrent, "Current was not updated before Changed.");
                Assert.Equal(ThemeSelection.Dark, settings.Current.Theme);
            });

    [Fact]
    public Task BackgroundCallerNormalSaveRaisesChangedOnTheUiThread() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var store = new GatedSettingsStore();
                var settings = new SettingsService(
                    store,
                    AppSettingsLoadResult.Missing(),
                    uiDispatcher: new AvaloniaUiDispatcher());
                var observedOnUi = false;
                settings.Changed += (_, _) => observedOnUi = Dispatcher.UIThread.CheckAccess();

                var mutation = Task.Run(
                    () => settings.MutateAsync(current => current with { Theme = ThemeSelection.Light }));
                await store.SaveStarted.WaitAsync(TimeSpan.FromSeconds(10));
                store.Release();
                var result = await mutation.WaitAsync(TimeSpan.FromSeconds(10));

                Assert.True(result.IsSuccess);
                Assert.True(observedOnUi, "Settings.Changed ran off the UI thread for a background caller.");
                Assert.Equal(ThemeSelection.Light, settings.Current.Theme);
            });

    [Fact]
    public Task ConcurrentMutationsRemainSerializedAndPublishInOrderOnTheUiThread() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var store = new DelayedSettingsStore();
                var settings = new SettingsService(
                    store,
                    AppSettingsLoadResult.Missing(),
                    uiDispatcher: new AvaloniaUiDispatcher());
                var events = new List<(bool OnUi, ThemeSelection Theme, int RecentCount)>();
                settings.Changed += (_, updated) =>
                {
                    events.Add((
                        Dispatcher.UIThread.CheckAccess(),
                        updated.Theme,
                        updated.RecentFiles.Length));
                };

                var themeUpdate = settings.MutateAsync(current => current with { Theme = ThemeSelection.Dark });
                var recentUpdate = settings.AddRecentFileAsync("/tmp/ceria.mocprj", DateTimeOffset.UnixEpoch);
                await Task.WhenAll(themeUpdate, recentUpdate).WaitAsync(TimeSpan.FromSeconds(10));

                Assert.Equal(2, events.Count);
                Assert.All(events, item => Assert.True(item.OnUi, "Settings.Changed ran off the UI thread."));
                Assert.Equal((ThemeSelection.Dark, 0), (events[0].Theme, events[0].RecentCount));
                Assert.Equal((ThemeSelection.Dark, 1), (events[1].Theme, events[1].RecentCount));
                Assert.Equal(ThemeSelection.Dark, settings.Current.Theme);
                Assert.Equal("/tmp/ceria.mocprj", Assert.Single(settings.Current.RecentFiles).Path);
                Assert.Equal(ThemeSelection.Dark, store.Saved!.Theme);
                Assert.Equal("/tmp/ceria.mocprj", Assert.Single(store.Saved.RecentFiles).Path);
            });

    [Fact]
    public Task OpeningCeriaThroughTheRealHostKeepsSettingsNotificationsAndContinuationOnTheUiThread() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var settings = host.Services.GetRequiredService<ISettingsService>();
                var themeApplier = host.Services.GetRequiredService<IThemeApplier>();
                _ = host.Services.GetRequiredService<ShellViewModel>();
                var changesOnUi = new List<bool>();
                settings.Changed += (_, updated) =>
                {
                    changesOnUi.Add(Dispatcher.UIThread.CheckAccess());
                    themeApplier.Apply(updated);
                };
                var projectPath = workspace.Combine("ceria.mocprj");
                File.Copy(
                    RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"),
                    projectPath);
                var sessions = host.Services.GetRequiredService<IProjectSessionService>();

                var result = await sessions.OpenAsync(projectPath).WaitAsync(TimeSpan.FromSeconds(10));

                Assert.True(result.IsSuccess, result.Message);
                Assert.True(Dispatcher.UIThread.CheckAccess(), "OpenAsync did not resume on the UI thread.");
                Assert.NotEmpty(changesOnUi);
                Assert.All(changesOnUi, onUi => Assert.True(onUi, "Settings.Changed ran off the UI thread."));
                Assert.Equal(Path.GetDirectoryName(projectPath), settings.Current.Paths.LastOpenDirectory);
                Assert.Contains(settings.Current.RecentFiles, file => file.Path == projectPath);
            });

    [Fact]
    public async Task ServiceWithoutADispatcherStillPublishesInlineForBackgroundCallers()
    {
        var store = new DelayedSettingsStore();
        var settings = new SettingsService(store, AppSettingsLoadResult.Missing());
        var changes = 0;
        var currentAtChange = false;
        settings.Changed += (_, updated) =>
        {
            changes++;
            currentAtChange = ReferenceEquals(updated, settings.Current);
        };

        var result = await Task.Run(
                () => settings.UpdateAsync(settings.Current with { Theme = ThemeSelection.Dark }))
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(result.IsSuccess);
        Assert.Equal(1, changes);
        Assert.True(currentAtChange);
        Assert.Equal(ThemeSelection.Dark, settings.Current.Theme);
    }
}

internal sealed class GatedSettingsStore : IAppSettingsStore
{
    private readonly TaskCompletionSource saveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource releaseSave = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task SaveStarted => saveStarted.Task;

    public AppSettings? Saved { get; private set; }

    public AppSettingsLoadResult Load() => AppSettingsLoadResult.Missing();

    public void Release() => releaseSave.TrySetResult();

    public async Task<AppSettingsSaveResult> SaveAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        saveStarted.TrySetResult();
        await releaseSave.Task.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        Saved = settings;
        return AppSettingsSaveResult.Success;
    }
}

internal sealed class DelayedSettingsStore : IAppSettingsStore
{
    public AppSettings? Saved { get; private set; }

    public AppSettingsLoadResult Load() => AppSettingsLoadResult.Missing();

    public async Task<AppSettingsSaveResult> SaveAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        Saved = settings;
        return AppSettingsSaveResult.Success;
    }
}
