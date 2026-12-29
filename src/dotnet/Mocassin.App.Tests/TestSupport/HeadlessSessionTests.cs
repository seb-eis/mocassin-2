// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Mocassin.App.Composition;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Platform;
using Xunit.Abstractions;

namespace Mocassin.App.Tests.TestSupport;

/// <summary>
/// Orders the startup-isolation probe before every other collection so it exercises the real host before the
/// headless session initializes the application.
/// </summary>
public sealed class HeadlessSessionStartupCollectionOrderer : ITestCollectionOrderer
{
    /// <inheritdoc />
    public IEnumerable<ITestCollection> OrderTestCollections(IEnumerable<ITestCollection> testCollections) =>
        testCollections.OrderBy(
            collection => string.Equals(
                collection.DisplayName,
                HeadlessSessionStartupTests.CollectionName,
                StringComparison.Ordinal)
                ? 0
                : 1);
}

/// <summary>
/// Guards the uninitialized startup path: plain host, console, settings, and dispatcher calls must not create or
/// claim Avalonia's UI dispatcher before the first headless dispatch.
/// </summary>
[Collection(CollectionName)]
[Trait("Tier", "PR-fast")]
public sealed class HeadlessSessionStartupTests
{
    /// <summary>
    /// The xunit collection name ordered first.
    /// </summary>
    public const string CollectionName = "HeadlessSessionStartup";

    [Fact]
    public async Task PlainAppHostConsoleAndSettingsPathsBeforeSessionInitializationDoNotClaimTheUiDispatcher()
    {
        Assert.Null(Application.Current);
        Assert.Null(Dispatcher.FromThread(Thread.CurrentThread));

        var changed = false;
        using (var workspace = new TempWorkspace())
        {
            using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
            var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("startup-probe");
#pragma warning disable CA1848 // The probe verifies the console logger path before the UI session exists.
            logger.LogInformation("plain startup probe");
#pragma warning restore CA1848
            var shell = host.Services.GetRequiredService<ShellViewModel>();
            Assert.NotEmpty(shell.Commands.Commands);
            Assert.Null(Application.Current);
            Assert.Null(Dispatcher.FromThread(Thread.CurrentThread));
            var dispatcher = new AvaloniaUiDispatcher();
            Assert.False(dispatcher.IsOnUiThread);
            var posted = false;
            dispatcher.Post(() => posted = true);
            Assert.True(posted);
            var settings = host.Services.GetRequiredService<ISettingsService>();
            settings.Changed += (_, _) => changed = true;
            var result = await settings.UpdateAsync(settings.Current with { Theme = ThemeSelection.Dark });
            Assert.True(result.IsSuccess, result.Message);
            Assert.Equal(42, await dispatcher.InvokeAsync(() => 42));
        }

        Assert.True(changed);
        Assert.Null(Application.Current);
        Assert.Null(Dispatcher.FromThread(Thread.CurrentThread));

        await HeadlessSession.DispatchAsync(
            () =>
            {
                Assert.NotNull(Application.Current);
                Assert.True(new AvaloniaUiDispatcher().IsOnUiThread);
            });
    }
}

/// <summary>
/// Guards the async headless dispatch: the inner task must be awaited so assertions and exceptions surface, and
/// every dispatch reuses the per-assembly application and dispatcher.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class HeadlessSessionTests
{
    [Fact]
    public async Task IsOnUiThreadIsOnlyTrueInsideDispatch()
    {
        Assert.False(HeadlessSession.IsOnUiThread);

        var observed = false;
        await HeadlessSession.DispatchAsync(() => observed = HeadlessSession.IsOnUiThread);
        Assert.True(observed);
        Assert.False(HeadlessSession.IsOnUiThread);
    }

    [Fact]
    public async Task DispatchesShareOneApplicationAndDispatcher()
    {
        (Application Application, Dispatcher Dispatcher)? first = null;
        (Application Application, Dispatcher Dispatcher)? second = null;

        await HeadlessSession.DispatchAsync(
            () =>
            {
                Assert.NotNull(Application.Current);
                first = (Application.Current, Dispatcher.UIThread);
            });
        await HeadlessSession.DispatchAsync(
            () =>
            {
                Assert.NotNull(Application.Current);
                second = (Application.Current, Dispatcher.UIThread);
            });

        Assert.NotNull(first);
        Assert.NotNull(second);
        var firstValue = first.Value;
        var secondValue = second!.Value;
        Assert.Same(firstValue.Application, secondValue.Application);
        Assert.Same(firstValue.Dispatcher, secondValue.Dispatcher);
    }

    [Fact]
    public async Task AFailureAfterAnAwaitIsObserved()
    {
        var task = HeadlessSession.DispatchAsync(
            async () =>
            {
                await Task.Yield();
                throw new InvalidOperationException("observed after await");
            });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => task);
        Assert.Equal("observed after await", exception.Message);
    }

    [Fact]
    public async Task AnAssertionAfterAnAwaitIsObserved()
    {
        var task = HeadlessSession.DispatchAsync(
            async () =>
            {
                await Task.Yield();
                Assert.Fail("assertion after await");
            });

        await Assert.ThrowsAnyAsync<Exception>(() => task);
    }
}
