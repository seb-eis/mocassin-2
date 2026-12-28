// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Shell;
using Mocassin.Core.Editing;
using Mocassin.Core.Model;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Viewer.Settings;

/// <summary>
/// Session-local writer for the viewer's sole allowed project mutation path: non-undo view settings.
/// </summary>
/// <remarks>
/// Writes go through the project edit coordinator's non-undo view-settings path, are refused in read-only
/// sessions, and never change the model hash or push undo entries. Camera gestures are coalesced for 250 ms and
/// flushed through <see cref="Flush"/> before save/close or disposal; style and background updates apply
/// immediately. Requires UI-thread access when a dispatcher is supplied so posted callbacks run on the UI thread.
/// </remarks>
internal sealed class ViewSettingsWriter : IDisposable
{
    private readonly ProjectEditCoordinator coordinator;
    private readonly TimeProvider timeProvider;
    private readonly IUiDispatcher? dispatcher;
    private Func<ProjectEditor, ProjectModel, ProjectEditResult>? pendingCamera;
    private CancellationTokenSource? debounce;
    private bool disposed;

    /// <summary>
    /// Initializes the view-settings writer.
    /// </summary>
    public ViewSettingsWriter(
        ProjectEditCoordinator coordinator,
        TimeProvider? timeProvider = null,
        IUiDispatcher? dispatcher = null)
    {
        this.coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.dispatcher = dispatcher;
    }

    /// <summary>Gets the coalescing window for camera gestures.</summary>
    public TimeSpan CameraCoalesceDelay { get; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Gets a value indicating whether a coalesced camera write is pending.</summary>
    public bool HasPendingCamera => pendingCamera is not null;

    /// <summary>
    /// Coalesces one camera gesture write. A read-only session returns without staging.
    /// </summary>
    /// <param name="camera">The camera settings to write after the coalescing delay.</param>
    public void StageCamera(CameraSettings camera)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (disposed || !coordinator.CanEdit)
        {
            return;
        }

        pendingCamera = (editor, project) => editor.SetViewCamera(project, camera);
        debounce?.Cancel();
        debounce?.Dispose();
        debounce = new CancellationTokenSource();
        var token = debounce.Token;
        _ = ScheduleAsync(token);
    }

    /// <summary>
    /// Flushes a pending camera write immediately.
    /// </summary>
    /// <returns>The edit result, or <see langword="null"/> when no camera write was pending.</returns>
    public EditApplyResult? Flush()
    {
        debounce?.Cancel();
        if (pendingCamera is null)
        {
            return null;
        }

        var operation = pendingCamera;
        pendingCamera = null;
        return coordinator.ApplyViewSettings("Update view camera", operation);
    }

    /// <summary>Sets the optional project background key.</summary>
    /// <param name="background">The background key or color, or <see langword="null"/> for the theme default.</param>
    /// <returns>The coordinator edit result.</returns>
    public EditApplyResult SetBackground(string? background) =>
        coordinator.ApplyViewSettings(
            "Update view background",
            (editor, project) => editor.SetViewBackground(project, background));

    /// <summary>Adds or replaces one per-object style.</summary>
    /// <param name="style">The object style keyed by stable object identifier.</param>
    /// <returns>The coordinator edit result.</returns>
    public EditApplyResult SetObjectStyle(ObjectStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        return coordinator.ApplyViewSettings(
            "Update object style",
            (editor, project) => editor.SetObjectStyle(project, style));
    }

    /// <summary>Removes one per-object style.</summary>
    /// <param name="objectId">The stable object identifier whose style is removed.</param>
    /// <returns>The coordinator edit result.</returns>
    public EditApplyResult RemoveObjectStyle(Guid objectId) =>
        coordinator.ApplyViewSettings(
            "Remove object style",
            (editor, project) => editor.RemoveObjectStyle(project, objectId));

    /// <summary>Clears all per-object styles.</summary>
    /// <returns>The coordinator edit result.</returns>
    public EditApplyResult ResetObjectStyles() =>
        coordinator.ApplyViewSettings(
            "Reset object styles",
            (editor, project) => editor.ResetObjectStyles(project));

    /// <summary>Sets the persisted fractional render box.</summary>
    /// <param name="renderBox">The fractional render-box settings.</param>
    /// <returns>The coordinator edit result.</returns>
    public EditApplyResult SetRenderBox(RenderBoxSettings renderBox)
    {
        ArgumentNullException.ThrowIfNull(renderBox);
        return coordinator.ApplyViewSettings(
            "Update render box",
            (editor, project) => editor.SetRenderBox(project, renderBox));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        Flush();
        disposed = true;
        debounce?.Cancel();
        debounce?.Dispose();
        debounce = null;
    }

    private async Task ScheduleAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(CameraCoalesceDelay, timeProvider, token).ConfigureAwait(false);
            if (token.IsCancellationRequested || disposed)
            {
                return;
            }

            if (dispatcher is not null)
            {
                dispatcher.Post(() =>
                {
                    if (!token.IsCancellationRequested)
                    {
                        Flush();
                    }
                });
            }
            else
            {
                Flush();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
