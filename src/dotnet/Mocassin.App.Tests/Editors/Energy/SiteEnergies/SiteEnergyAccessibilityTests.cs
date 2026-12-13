// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Matrix;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the site-energy matrix accessibility names and the one-tab-stop/roving-cell surface.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyAccessibilityTests
{
    [Fact]
    public Task MatrixExposesRowColumnAndActiveCellNames() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var editor = new EnergySiteEnergiesEditorViewModel(
                    entry.Session,
                    new ShellRegionsViewModel(),
                    new RecordingClipboardService(),
                    new FakeStorageService());
                var oSite = entry.Project.Structure.Sites.Single(site => site.Name == "O");
                var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
                editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);
                var control = new MatrixControl { DataContext = editor.Matrix.Matrix };
                var window = new Window { Width = 700, Height = 450, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.True(control.Focusable);
                    Assert.Contains("Site-energy matrix", AutomationProperties.GetName(control) ?? string.Empty, StringComparison.Ordinal);
                    var names = control.GetVisualDescendants()
                        .OfType<TextBlock>()
                        .Select(AutomationProperties.GetName)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .ToArray();
                    Assert.Contains("Site O, stable", names);
                    Assert.Contains("Particle O2-", names);
                    Assert.Contains(names, name => name!.Contains("Site O transition, unstable", StringComparison.Ordinal));
                    Assert.DoesNotContain(
                        control.GetVisualDescendants().OfType<TextBox>(),
                        box => box.IsVisible);
                }
                finally
                {
                    window.Close();
                }
            });
}
