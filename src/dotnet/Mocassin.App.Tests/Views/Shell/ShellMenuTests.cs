// SPDX-License-Identifier: MIT

using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Mocassin.App.Composition;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Shell;

namespace Mocassin.App.Tests.Views.Shell;

/// <summary>
/// Headless tests for the rendered top-level shell menu bar and its contributed command items.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ShellMenuTests
{
    [Fact]
    public Task TheShellRendersModelAndBuildMenusWithTheirCommands() =>
        HeadlessSession.DispatchAsync(
            () =>
            {
                using var workspace = new TempWorkspace();
                using var host = AppHost.Build(new AppStartupOptions { DataDirectory = workspace.Path });
                var window = host.Services.GetRequiredService<ShellWindow>();
                window.Show();
                try
                {
                    HeadlessSession.Pump(window);
                    var menu = Assert.Single(window.GetVisualDescendants().OfType<Menu>());
                    var topLevel = menu.Items.OfType<MenuItem>().ToArray();
                    Assert.Equal(
                        ["_File", "_Edit", "_View", "_Model", "_Build", "_Help"],
                        topLevel.Select(item => item.Header?.ToString()));
                    Assert.DoesNotContain(topLevel, item => item.Header?.ToString() == "_Run");

                    var model = topLevel.Single(item => item.Header?.ToString() == "_Model");
                    var modelHeaders = model.Items
                        .OfType<MenuItem>()
                        .Select(item => item.Header?.ToString())
                        .ToArray();
                    Assert.Contains("Particles", modelHeaders);
                    Assert.Contains("Particle sets", modelHeaders);
                    Assert.Contains("Structure", modelHeaders);
                    Assert.Contains("Sites", modelHeaders);
                    Assert.Contains("Simulations", modelHeaders);
                    Assert.Contains("Job templates", modelHeaders);
                    Assert.Contains("3D Viewer", modelHeaders);

                    var build = topLevel.Single(item => item.Header?.ToString() == "_Build");
                    Assert.Equal(
                        ["Build Package", "Cancel Build", "Pick Build Template…"],
                        build.Items.OfType<MenuItem>().Select(item => item.Header?.ToString()));

                    var shell = Assert.IsType<ShellViewModel>(window.DataContext);
                    var modelCommand = shell.Commands.Find("model.open.particle")!.Command;
                    Assert.Contains(
                        model.Items.OfType<MenuItem>(),
                        item => ReferenceEquals(item.Command, modelCommand));
                }
                finally
                {
                    window.Close();
                }
            });
}
