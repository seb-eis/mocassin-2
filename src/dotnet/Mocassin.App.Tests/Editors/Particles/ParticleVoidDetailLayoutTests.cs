// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Editors;
using Mocassin.App.ViewModels.Editors.Particles;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.ViewModels.Shell;
using Mocassin.App.Views.Editors;
using Mocassin.Core.Ids;

namespace Mocassin.App.Tests.Editors.Particles;

/// <summary>
/// Pins the void-particle read-only explanation at the top of the detail card with subtitle typography.
/// </summary>
[Trait("Tier", "PR-fast")]
public sealed class ParticleVoidDetailLayoutTests
{
    [Fact]
    public Task VoidExplanationIsAtTheTopWithSubtitleTypography() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                using var appearance = new ApplicationAppearance();
                appearance.Apply(new AppSettings { Theme = ThemeSelection.Dark });
                using var editor = new ParticlesEditorViewModel(entry.Session, new ShellRegionsViewModel());
                var document = new ModelEditorDocumentViewModel(ModelEditorDomains.Particles, editor);
                var view = new ModelEditorDocumentView { DataContext = document };
                var window = new Window { Width = 1200, Height = 700, Content = view };
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    Assert.True(editor.RequestSelection(ParticleId.Void.Value));
                    HeadlessSession.Pump(window);
                    var message = window.GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => AutomationProperties.GetName(block) == "Editor selection explanation");
                    Assert.True(message.IsVisible);
                    Assert.Null(view.Detail.Content);
                    Assert.Equal(16d, message.FontSize, 3);
                    Assert.Equal(22d, message.LineHeight, 3);
                    var messageBottom = message.TranslatePoint(new Point(0, message.Bounds.Height), view)!.Value.Y;
                    var hostTop = view.Detail.TranslatePoint(new Point(0, 0), view)!.Value.Y;
                    Assert.True(
                        messageBottom <= hostTop + 0.5,
                        $"Void explanation bottom ({messageBottom:F1}) is not above the detail host ({hostTop:F1}).");
                }
                finally
                {
                    window.Close();
                }
            });
}
