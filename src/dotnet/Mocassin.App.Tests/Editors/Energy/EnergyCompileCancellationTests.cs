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
