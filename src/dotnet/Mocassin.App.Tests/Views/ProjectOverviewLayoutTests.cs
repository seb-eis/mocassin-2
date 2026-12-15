// SPDX-License-Identifier: MIT

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Documents.Project;
using Mocassin.App.Views.Shell;

namespace Mocassin.App.Tests.Views;

/// <summary>Verifies the master seed renders on one line at normal width and ellipsises narrowly.</summary>
[Trait("Tier", "PR-fast")]
public sealed class ProjectOverviewLayoutTests
{
    [Fact]
    public Task MasterSeedStaysOnOneLineAtDefaultWidthAndEllipsisesAtMinimum() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                using var workspace = new TempWorkspace();
                var target = workspace.Combine("overview.mocprj");
                File.Copy(RepositoryPaths.Combine("samples", "ceria", "ceria.mocprj"), target);
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    await shell.OpenProjectPathAsync(target);
                    HeadlessSession.Pump(window);
                    var overviewView = window.GetVisualDescendants().OfType<ProjectOverviewView>().Single();
                    var block = overviewView.GetVisualDescendants().OfType<TextBlock>()
                        .Single(candidate => candidate.Name == "MasterSeedText");
                    var seed = shell.Workspace.ActiveProject!.Project.Metadata.MasterSeed;
                    Assert.Equal(seed, block.Text);
                    Assert.Equal(TextWrapping.NoWrap, block.TextWrapping);
                    Assert.Equal(TextTrimming.CharacterEllipsis, block.TextTrimming);
                    Assert.Equal(seed, ToolTip.GetTip(block)?.ToString());

                    window.Width = 1200;
                    window.Height = 800;
                    HeadlessSession.Pump(window);
                    var formatted = new FormattedText(
                        seed,
                        CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        new Typeface(block.FontFamily, block.FontStyle, block.FontWeight),
                        block.FontSize,
                        block.Foreground);
                    Assert.True(
                        block.Bounds.Width + 0.5 >= formatted.Width,
                        $"Master seed wraps/clips at 1200 px ({block.Bounds.Width:F1} < {formatted.Width:F1}).");
                    Assert.True(block.Bounds.Height <= block.FontSize * 2d, "Master seed exceeded one line.");

                    window.Width = 900;
                    window.Height = 600;
                    HeadlessSession.Pump(window);
                    Assert.True(block.Bounds.Width < formatted.Width, "Master seed did not need ellipsis at minimum width.");
                    Assert.Equal(seed, ToolTip.GetTip(block)?.ToString());
                }
                finally
                {
                    window.Close();
                }
            });
}
