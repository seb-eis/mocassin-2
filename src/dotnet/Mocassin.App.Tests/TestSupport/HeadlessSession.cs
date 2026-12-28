// SPDX-License-Identifier: MIT

using Avalonia.Headless;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.Views.Theming;

namespace Mocassin.App.Tests.TestSupport;

/// <summary>
/// Owns the single Avalonia headless session for the test assembly and dispatches test bodies onto its UI thread.
/// </summary>
/// <remarks>
/// The project uses xunit 2, while the Avalonia 12 <c>Avalonia.Headless.XUnit</c> package requires xunit v3. The
/// first-party <see cref="HeadlessUnitTestSession"/> from <c>Avalonia.Headless</c> provides the same UI-thread
/// dispatch without a test-framework change.
/// The session uses <see cref="AvaloniaTestIsolationLevel.PerAssembly"/> so the application and dispatcher are
/// created once for the test assembly. The default <see cref="AvaloniaTestIsolationLevel.PerTest"/> mode calls
/// <c>Dispatcher.ResetBeforeUnitTests</c> before every dispatch; concurrent test dispatches can then race on
/// claiming the UI dispatcher from the render loop and fail with "The calling thread cannot access this object
/// because a different thread owns it". Tests must still clean up any application resource, theme, or other
/// shared state they change so it does not leak into later tests.
/// </remarks>
internal static class HeadlessSession
{
    private static readonly Lazy<HeadlessUnitTestSession> session =
        new(() => HeadlessUnitTestSession.StartNew(
            typeof(TestAppBuilder),
            AvaloniaTestIsolationLevel.PerAssembly));
    private static int uiThreadId;

    /// <summary>
    /// Gets a value indicating whether the current thread is the headless session's UI thread.
    /// </summary>
    /// <remarks>
    /// Reading <c>Dispatcher.UIThread</c> from a plain xunit thread before the headless application initializes can
    /// bind the dispatcher to that thread and make the session's first setup fail with a cross-thread access error.
    /// Non-dispatched tests must check this property instead of touching the Avalonia dispatcher.
    /// </remarks>
    public static bool IsOnUiThread =>
        uiThreadId != 0 && Environment.CurrentManagedThreadId == Volatile.Read(ref uiThreadId);

    /// <summary>
    /// Dispatches an action onto the headless UI thread.
    /// </summary>
    /// <param name="action">The action to run.</param>
    /// <returns>A task that completes when the action has run.</returns>
    public static Task DispatchAsync(Action action) =>
        session.Value.Dispatch(
            () =>
            {
                MarkUiThread();
                action();
                return Task.CompletedTask;
            },
            CancellationToken.None);

    /// <summary>
    /// Dispatches an asynchronous action onto the headless UI thread and awaits its body.
    /// </summary>
    /// <param name="action">The action to run.</param>
    /// <returns>A task that completes when the action's body has completed.</returns>
    /// <remarks>
    /// The delegate must be passed to the <c>Dispatch&lt;T&gt;(Func&lt;Task&lt;T&gt;&gt;)</c> overload. Passing it
    /// to the plain <c>Dispatch(Func&lt;Task&gt;)</c> path would expose a <see cref="Task{Task}"/> as a
    /// <see cref="Task"/> and silently drop the inner task's exceptions and assertions.
    /// </remarks>
    public static Task DispatchAsync(Func<Task> action) =>
        session.Value.Dispatch(
            async () =>
            {
                MarkUiThread();
                await action().ConfigureAwait(true);
                return true;
            },
            CancellationToken.None);

    /// <summary>
    /// Runs pending dispatcher jobs and forces a layout/render pass so freshly attached controls are realized.
    /// </summary>
    /// <param name="topLevel">The window whose visual tree is pumped.</param>
    public static void Pump(Avalonia.Controls.TopLevel topLevel)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            using var frame = topLevel.CaptureRenderedFrame();
        }

        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static void MarkUiThread() =>
        Volatile.Write(ref uiThreadId, Environment.CurrentManagedThreadId);
}

/// <summary>
/// Applies theme settings to the shared headless application and restores the default appearance on disposal.
/// </summary>
/// <remarks>
/// The headless session shares one application across the assembly. A test that changes the live theme, density,
/// contrast, motion, or resource dictionaries must restore the default appearance so later tests start from the
/// same baseline the per-test application reset used to provide.
/// </remarks>
internal sealed class ApplicationAppearance : IDisposable
{
    private readonly AvaloniaThemeApplier applier = new();

    /// <summary>
    /// Applies settings to the shared headless application.
    /// </summary>
    /// <param name="settings">The settings to apply.</param>
    public void Apply(AppSettings settings) => applier.Apply(settings);

    /// <inheritdoc />
    public void Dispose() => applier.Apply(AppSettings.Default);
}
