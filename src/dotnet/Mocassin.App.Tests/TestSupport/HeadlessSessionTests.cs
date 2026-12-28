// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Threading;

namespace Mocassin.App.Tests.TestSupport;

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
