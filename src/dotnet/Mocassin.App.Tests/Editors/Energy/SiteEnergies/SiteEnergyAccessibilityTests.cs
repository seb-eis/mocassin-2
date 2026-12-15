// SPDX-License-Identifier: MIT

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.Matrix;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors.Matrix;

namespace Mocassin.App.Tests.Editors.Energy.SiteEnergies;

/// <summary>
/// Pins the exact site-energy matrix accessible names, the editable/selected/disabled vocabulary, the text
/// legend, and a keyboard-only cell edit.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class SiteEnergyAccessibilityTests
{
    [Fact]
    public Task MatrixExposesExactNamesAndSupportsAKeyboardOnlyEdit() =>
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
                var ceSite = entry.Project.Structure.Sites.Single(site => site.Name == "Ce");
                var oxygen = entry.Project.Particles.Single(particle => particle.Name == "O2-").Id;
                editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);

                Assert.Equal(
                    "Site O, particle O2-, -0.5 eV, editable",
                    editor.Matrix.Matrix.GetCell(editor.Matrix.Matrix.ActiveCell)!.AccessibleName);
                var ceRow = editor.Matrix.Matrix.Rows
                    .Select((row, index) => (row, index))
                    .Single(item => item.row.Label == "Ce")
                    .index;
                var oxygenColumn = editor.Matrix.Matrix.ColumnLabels
                    .Select((label, index) => (label, index))
                    .Single(item => item.label == "O2-")
                    .index;
                Assert.Equal(
                    "Site Ce, particle O2-, 0 eV, not occupiable by this site",
                    editor.Matrix.Matrix.GetCell(new MatrixCellAddress(ceRow, oxygenColumn))!.AccessibleName);
                editor.Matrix.SelectSite(oSite.Id.Value, oxygen, focus: false);

                var control = new MatrixControl { DataContext = editor.Matrix.Matrix };
                var window = new Window { Width = 700, Height = 450, Content = control };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.Equal(
                        "Site-energy matrix, 3 sites, 3 particles",
                        AutomationProperties.GetName(control));
                    Assert.True(control.Focusable);
                    Assert.DoesNotContain(
                        control.GetVisualDescendants().OfType<TextBox>(),
                        box => box.IsVisible);

                    var names = control.GetVisualDescendants()
                        .OfType<TextBlock>()
                        .Select(AutomationProperties.GetName)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .ToArray();
                    Assert.Contains("Site O, stable", names);
                    Assert.Contains("Particle O2-", names);
                    Assert.Contains("Site O, particle O2-, -0.5 eV, editable, selected", names);
                    Assert.Contains(
                        names,
                        name => name?.Contains("not occupiable by this site", StringComparison.Ordinal) == true);
                    Assert.Contains(
                        control.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.Text?.Contains("Bold = non-zero", StringComparison.Ordinal) == true
                            && text.Text.Contains("amber = unstable-site barrier", StringComparison.Ordinal));

                    control.Focus();
                    HeadlessSession.Pump(window);
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);
                    var cellEditor = Assert.Single(
                        control.GetVisualDescendants().OfType<TextBox>(),
                        box => box.IsVisible);
                    cellEditor.Text = "0.25";
                    window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                    HeadlessSession.Pump(window);

                    Assert.Equal(0.25, SiteEnergyTable.Value(editor.SelectedTemplate, oSite.Id, oxygen), 10);
                    var namesAfter = control.GetVisualDescendants()
                        .OfType<TextBlock>()
                        .Select(AutomationProperties.GetName)
                        .ToArray();
                    Assert.Contains("Site O, particle O2-, 0.25 eV, editable", namesAfter);
                }
                finally
                {
                    window.Close();
                }
            });
}
