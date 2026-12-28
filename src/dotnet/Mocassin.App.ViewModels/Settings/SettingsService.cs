// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Shell;

namespace Mocassin.App.ViewModels.Settings;

/// <summary>
/// Applies and persists settings changes through one shared write gate.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Process-lifetime singleton gate.")]
internal sealed class SettingsService : ISettingsService
{
    private readonly IAppSettingsStore store;
    private readonly bool ignoreCasePaths;
    private readonly IUiDispatcher? uiDispatcher;
    private readonly SemaphoreSlim writeGate = new(1, 1);

    /// <summary>
    /// Initializes a settings service from a startup load result.
    /// </summary>
    /// <param name="store">The settings store.</param>
    /// <param name="loadResult">The startup load result.</param>
    /// <param name="ignoreCasePaths">Whether recents are de-duplicated case-insensitively.</param>
    /// <param name="uiDispatcher">The UI dispatcher that receives change notifications, when hosted by a UI.</param>
    public SettingsService(
        IAppSettingsStore store,
        AppSettingsLoadResult loadResult,
        bool ignoreCasePaths = false,
        IUiDispatcher? uiDispatcher = null)
    {
        this.store = store;
        this.ignoreCasePaths = ignoreCasePaths;
        this.uiDispatcher = uiDispatcher;
        LoadResult = loadResult;
        Current = SettingsMigration.Migrate(loadResult.Settings);
    }

    /// <inheritdoc />
    public AppSettings Current { get; private set; }

    /// <inheritdoc />
    public AppSettingsLoadResult LoadResult { get; }

    /// <inheritdoc />
    public event EventHandler<AppSettings>? Changed;

    /// <inheritdoc />
    public async Task<AppSettingsSaveResult> UpdateAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ApplyAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            writeGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<AppSettingsSaveResult> MutateAsync(
        Func<AppSettings, AppSettings> mutate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        await writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var candidate = mutate(Current) ?? Current;
            return await ApplyAsync(candidate, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            writeGate.Release();
        }
    }

    /// <inheritdoc />
    public Task<AppSettingsSaveResult> AddRecentFileAsync(
        string path,
        DateTimeOffset openedUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var pathComparison = ignoreCasePaths ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return MutateAsync(
            current =>
            {
                var files = current.RecentFiles
                    .Where(file => !string.Equals(file.Path, path, pathComparison))
                    .ToList();
                files.Insert(0, new RecentFile(path, openedUtc.ToUniversalTime()));
                return current with
                {
                    RecentFiles = [.. files.Take(SettingsDefaults.MaxRecentFiles)],
                };
            },
            cancellationToken);
    }

    private async Task<AppSettingsSaveResult> ApplyAsync(
        AppSettings candidate,
        CancellationToken cancellationToken)
    {
        var (normalized, _) = AppSettingsValidator.Normalize(
            SettingsMigration.Migrate(candidate),
            ignoreCasePaths);
        if (LoadResult.IsFatal)
        {
            await PublishAsync(normalized).ConfigureAwait(false);
            return new AppSettingsSaveResult(
                false,
                "The existing settings file was rejected on load and is preserved; changes were not written.");
        }

        var saved = await store.SaveAsync(normalized, cancellationToken).ConfigureAwait(false);
        if (!saved.IsSuccess)
        {
            return saved;
        }

        await PublishAsync(normalized).ConfigureAwait(false);
        return saved;
    }

    private async Task PublishAsync(AppSettings updated)
    {
        Current = updated;
        if (uiDispatcher is null || uiDispatcher.IsOnUiThread)
        {
            Changed?.Invoke(this, updated);
            return;
        }

        await uiDispatcher.InvokeAsync(() => Changed?.Invoke(this, updated)).ConfigureAwait(false);
    }
}
