// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Sites;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Viewer;
using Mocassin.Symmetry.Structure;


namespace Mocassin.App.Tests.Visual;

/// <summary>
/// Pins theme/fallback refresh for the embedded viewer controls that replaced the old custom 2D previews.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class CustomControlThemeTests
{
    private static readonly AppSettings lightTheme = new() { Theme = ThemeSelection.Light };
    private static readonly AppSettings darkTheme = new() { Theme = ThemeSelection.Dark };
    private static readonly AppSettings highContrastTheme = new()
    {
        Theme = ThemeSelection.Dark,
        HighContrast = true,
        Density = Density.Compact,
        ReduceMotion = true,
    };

    [Fact]
    public Task EmbeddedViewerRefreshKeepsAccessibilityAndFallbackOnHighContrastToggle() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new SitesEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new StructurePreviewService(),
                    new StructureValidator());
                var site = entry.Project.Structure.Sites.First(candidate => candidate.Name == "O");
                Assert.True(editor.RequestSelection(site.Id.Value));
                var detail = Assert.IsType<CellSiteDetailViewModel>(editor.Detail);
                Assert.NotNull(detail.EmbeddedViewer.Result);

                using var appearance = new ApplicationAppearance();
                appearance.Apply(lightTheme);
                var control = new ViewerControl { DataContext = detail.EmbeddedViewer, Width = 300d, Height = 300d };
                var window = new Window { Width = 320d, Height = 320d, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(control)));
                    Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(control)));
                    foreach (var theme in new[] { darkTheme, highContrastTheme, darkTheme, lightTheme })
                    {
                        appearance.Apply(theme);
                        HeadlessSession.Pump(window);
                        Assert.NotNull(detail.EmbeddedViewer.SummaryText);
                        Assert.True(detail.EmbeddedViewer.HasScene);
                    }
                }
                finally
                {
                    window.Close();
                }
            });
}
