// SPDX-License-Identifier: MIT

using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy;
using Mocassin.Packages.Energy;
using Project = Mocassin.Core.Project.Project;

namespace Mocassin.App.Tests.Editors.Energy;

/// <summary>
/// Pins the per-panel compile-preview CTS, independence, and completed-result cache.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class EnergyCompileCancellationTests
{
    [Fact]
    public async Task TwoPanelsCompileIndependentlyAndOneCancelLeavesTheOtherRunning()
    {
        var project = (await ProjectFixtures.LoadCeriaAsync()).Project;
        using var source = new BlockingSource();
        var controller = new EnergyPreviewController();
        var dispatcher = new InlineUiDispatcher();
        using var first = new EnergyCompilePreviewViewModel(source, controller, dispatcher, new ProjectDocumentHasher());
        using var second = new EnergyCompilePreviewViewModel(source, controller, dispatcher, new ProjectDocumentHasher());
        first.RefreshDocument(project);
        second.RefreshDocument(project);

        var firstTask = first.CompileCommand.ExecuteAsync(null);
        await source.WaitForStartedAsync(1);
        var secondTask = second.CompileCommand.ExecuteAsync(null);
        await source.WaitForStartedAsync(2);
        first.Cancel();
        Assert.True(source.Tokens[0].IsCancellationRequested);
        Assert.False(source.Tokens[1].IsCancellationRequested);
        source.Release();
        await Task.WhenAll(firstTask, secondTask);

        Assert.Equal("Cancelled.", first.StatusText);
        Assert.True(second.IsAvailable);
        Assert.Equal("Compiled.", second.StatusText);
    }

    [Fact]
    public async Task CompletedHashIsServedFromTheLruWithoutASecondSourceCall()
    {
        var project = (await ProjectFixtures.LoadCeriaAsync()).Project;
        var source = new ImmediateSource();
        var controller = new EnergyPreviewController();
        using var panel = new EnergyCompilePreviewViewModel(source, controller, new InlineUiDispatcher(), new ProjectDocumentHasher());
        panel.RefreshDocument(project);

        await panel.CompileCommand.ExecuteAsync(null);
        await panel.CompileCommand.ExecuteAsync(null);

        Assert.Equal(1, source.Calls);
        Assert.True(panel.IsAvailable);
        Assert.Equal("Compiled.", panel.StatusText);
    }


    [Fact]
    public async Task FailedCompileIsNotCached()
    {
        var project = (await ProjectFixtures.LoadCeriaAsync()).Project;
        var source = new FailedSource();
        var controller = new EnergyPreviewController();
        using var panel = new EnergyCompilePreviewViewModel(
            source,
            controller,
            new InlineUiDispatcher(),
            new ProjectDocumentHasher());
        panel.RefreshDocument(project);

        await panel.CompileCommand.ExecuteAsync(null);
        await panel.CompileCommand.ExecuteAsync(null);

        Assert.Equal(2, source.Calls);
        Assert.False(panel.IsAvailable);
    }

    [Fact]
    public void ControllerRejectsFailedOrMalformedEntries()
    {
        var controller = new EnergyPreviewController();
        var failed = new EnergyCompilePreview(null, 0, 0, 0, 0, 0, 0, 0, 0, []);
        var malformed = new EnergyCompilePreview("signature", 0, -1, 0, 0, 0, 0, 0, 0, []);
        var valid = new EnergyCompilePreview("signature", 0, 1, 1, 1, 1, 1, 1, 1, []);

        controller.Store("failed", failed);
        controller.Store("malformed", malformed);
        controller.Store("valid", valid);

        Assert.False(controller.TryGet("failed", out _));
        Assert.False(controller.TryGet("malformed", out _));
        Assert.True(controller.TryGet("valid", out _));
    }

    [Fact]
    public async Task RefreshDocumentCancelsTheInFlightRequest()
    {
        var project = (await ProjectFixtures.LoadCeriaAsync()).Project;
        using var source = new BlockingSource();
        using var panel = new EnergyCompilePreviewViewModel(
            source,
            new EnergyPreviewController(),
            new InlineUiDispatcher(),
            new ProjectDocumentHasher());
        panel.RefreshDocument(project);
        var task = panel.CompileCommand.ExecuteAsync(null);
        await source.WaitForStartedAsync(1);
        var changed = project with
        {
            Metadata = project.Metadata with { Name = "changed" },
        };

        panel.RefreshDocument(changed);
        source.Release();
        await task;

        Assert.True(source.Tokens[0].IsCancellationRequested);
        Assert.False(panel.IsAvailable);
    }


    [Fact]
    public async Task SamePanelNewRequestCannotBeClearedByALateResult()
    {
        var project = (await ProjectFixtures.LoadCeriaAsync()).Project;
        using var source = new LateSource();
        using var panel = new EnergyCompilePreviewViewModel(
            source,
            new EnergyPreviewController(),
            new InlineUiDispatcher(),
            new ProjectDocumentHasher());
        panel.RefreshDocument(project);

        var first = panel.CompileCommand.ExecuteAsync(null);
        await source.WaitForStartedAsync(1);
        var second = panel.CompileCommand.ExecuteAsync(null);
        await source.WaitForStartedAsync(2);
        source.Release();
        await Task.WhenAll(first, second);

        Assert.True(source.Tokens[0].IsCancellationRequested);
        Assert.Equal("signature-2", panel.ModelSignature);
        Assert.True(panel.IsAvailable);
    }


    [Fact]
    public async Task ClosingOnePanelLeavesTheOtherCompiling()
    {
        var project = (await ProjectFixtures.LoadCeriaAsync()).Project;
        using var firstSource = new BlockingSource();
        using var secondSource = new BlockingSource();
        var first = new EnergyCompilePreviewViewModel(
            firstSource,
            new EnergyPreviewController(),
            new InlineUiDispatcher(),
            new ProjectDocumentHasher());
        using var second = new EnergyCompilePreviewViewModel(
            secondSource,
            new EnergyPreviewController(),
            new InlineUiDispatcher(),
            new ProjectDocumentHasher());
        first.RefreshDocument(project);
        second.RefreshDocument(project);
        var firstTask = first.CompileCommand.ExecuteAsync(null);
        var secondTask = second.CompileCommand.ExecuteAsync(null);
        await firstSource.WaitForStartedAsync(1);
        await secondSource.WaitForStartedAsync(1);

        first.Dispose();
        Assert.True(firstSource.Tokens[0].IsCancellationRequested);
        Assert.False(secondSource.Tokens[0].IsCancellationRequested);
        firstSource.Release();
        secondSource.Release();
        await Task.WhenAll(firstTask, secondTask);

        Assert.True(second.IsAvailable);
    }

    private sealed class LateSource : IEnergyCompilePreviewSource, IDisposable
    {
        private readonly ManualResetEventSlim release = new(false);
        private readonly object gate = new();
        private readonly List<CancellationToken> tokens = [];
        private int calls;

        public IReadOnlyList<CancellationToken> Tokens
        {
            get
            {
                lock (gate)
                {
                    return [.. tokens];
                }
            }
        }

        public EnergyCompilePreview Create(Project project, CancellationToken cancellationToken = default)
        {
            int call;
            lock (gate)
            {
                tokens.Add(cancellationToken);
                call = ++calls;
            }

            release.Wait(CancellationToken.None);
            return new EnergyCompilePreview(
                $"signature-{call}",
                0,
                1,
                1,
                1,
                1,
                1,
                1,
                1,
                []);
        }

        public async Task WaitForStartedAsync(int count)
        {
            while (Tokens.Count < count)
            {
                await Task.Delay(10);
            }
        }

        public void Release() => release.Set();

        public void Dispose() => release.Dispose();
    }

    private sealed class FailedSource : IEnergyCompilePreviewSource
    {
        public int Calls { get; private set; }

        public EnergyCompilePreview Create(Project project, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return new EnergyCompilePreview(null, 0, 0, 0, 0, 0, 0, 0, 0, []);
        }
    }

    private sealed class BlockingSource : IEnergyCompilePreviewSource, IDisposable
    {
        private readonly ManualResetEventSlim started = new(false);
        private readonly ManualResetEventSlim release = new(false);
        private readonly object gate = new();
        private readonly List<CancellationToken> tokens = [];

        public IReadOnlyList<CancellationToken> Tokens
        {
            get
            {
                lock (gate)
                {
                    return [.. tokens];
                }
            }
        }

        public EnergyCompilePreview Create(Project project, CancellationToken cancellationToken = default)
        {
            lock (gate)
            {
                tokens.Add(cancellationToken);
            }

            started.Set();
            release.Wait(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return ImmediateSource.Preview();
        }

        public async Task WaitForStartedAsync(int count)
        {
            while (Tokens.Count < count)
            {
                await Task.Delay(10);
            }
        }

        public void Release() => release.Set();

        public void Dispose()
        {
            started.Dispose();
            release.Dispose();
        }
    }

    private sealed class ImmediateSource : IEnergyCompilePreviewSource
    {
        public int Calls { get; private set; }

        public EnergyCompilePreview Create(Project project, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return Preview();
        }

        public static EnergyCompilePreview Preview() =>
            new("signature", 1, 2, 3, 4, 5, 6, 7, 8, []);
    }
}
