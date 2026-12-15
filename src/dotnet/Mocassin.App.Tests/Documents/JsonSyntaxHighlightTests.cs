// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.Tests.TestSupport;
using Mocassin.App.ViewModels.Documents.Project;
using Mocassin.App.ViewModels.Settings;
using Mocassin.App.Views.Documents.Project;
using Mocassin.App.Views.Theming;

namespace Mocassin.App.Tests.Documents;

/// <summary>Verifies the pure JSON lexer and the rendered syntax-colour view.</summary>
[Trait("Tier", "PR-fast")]
public sealed class JsonSyntaxHighlightTests
{
    [Fact]
    public async Task TokenizerCoversCanonicalJsonAndPreservesEveryCharacter()
    {
        var entry = await ProjectFixtures.LoadCeriaAsync();
        var text = Mocassin.Core.Project.ProjectJson.Serialize(entry.Project, indented: true);
        var tokens = JsonSyntaxTokenizer.Tokenize(text);

        Assert.Equal(text, string.Concat(tokens.Select(token => token.Text)));
        Assert.Contains(tokens, token => token.Kind == JsonTokenKind.PropertyName && token.Text == "\"name\"");
        Assert.Contains(tokens, token => token.Kind == JsonTokenKind.String && token.Text == "\"Ceria\"");
        Assert.Contains(tokens, token => token.Kind == JsonTokenKind.Number && token.Text == "1");
        Assert.Contains(tokens, token => token.Kind == JsonTokenKind.Literal && token.Text == "false");
        Assert.Contains(tokens, token => token.Kind == JsonTokenKind.Punctuation && token.Text == ":");
    }

    [Fact]
    public void TokenizerHandlesEscapesAndMalformedInputWithoutThrowing()
    {
        const string escaped = "{\"a\":\"quote \\\" slash \\\\ line \\n unicode \\u0041\"}";
        var escapedTokens = JsonSyntaxTokenizer.Tokenize(escaped);
        Assert.Equal(escaped, string.Concat(escapedTokens.Select(token => token.Text)));
        Assert.Contains(escapedTokens, token => token.Kind == JsonTokenKind.PropertyName && token.Text == "\"a\"");
        Assert.Contains(escapedTokens, token => token.Kind == JsonTokenKind.String && token.Text.StartsWith("\"quote", StringComparison.Ordinal));

        foreach (var malformed in new[]
                 {
                     "\"unterminated",
                     "{\"a\": 12e}",
                     "not json at all",
                     "{\"a\": [1, 2, ]",
                     "\\u12",
                     string.Empty,
                 })
        {
            var tokens = JsonSyntaxTokenizer.Tokenize(malformed);
            Assert.Equal(malformed, string.Concat(tokens.Select(token => token.Text)));
            if (malformed.Length > 0)
            {
                Assert.NotEmpty(tokens);
            }
        }
    }

    [Fact]
    public Task ViewRendersHighlightedRunsAndUpdatesWithTextAndTheme() =>
        HeadlessSession.DispatchAsync(
            async () =>
            {
                var entry = await ProjectFixtures.LoadCeriaAsync();
                var document = new ProjectJsonViewModel(
                    entry,
                    new RecordingClipboardService(),
                    new FakeStorageService());
                var view = new ProjectJsonView { DataContext = document };
                var window = new Window { Width = 900, Height = 600, Content = view };
                new AvaloniaThemeApplier().Apply(AppSettings.Default with { Theme = ThemeSelection.Light });
                window.Show();
                HeadlessSession.Pump(window);
                try
                {
                    var block = view.GetVisualDescendants().OfType<SelectableTextBlock>()
                        .Single(control => control.Name == "JsonTextBlock");
                    var runs = block.Inlines!.OfType<Run>().ToList();
                    Assert.NotEmpty(runs);
                    var propertyRun = Assert.Single(runs, run => run.Text == "\"name\"");
                    var light = Assert.IsAssignableFrom<ISolidColorBrush>(propertyRun.Foreground).Color;
                    Assert.Equal("#1F1F1F", $"#{light.R:X2}{light.G:X2}{light.B:X2}");
                    Assert.Equal(document.JsonText, string.Concat(runs.Select(run => run.Text)));

                    new AvaloniaThemeApplier().Apply(AppSettings.Default with { Theme = ThemeSelection.Dark });
                    HeadlessSession.Pump(window);
                    propertyRun = Assert.Single(block.Inlines!.OfType<Run>(), run => run.Text == "\"name\"");
                    var dark = Assert.IsAssignableFrom<ISolidColorBrush>(propertyRun.Foreground).Color;
                    Assert.Equal("#FFFFFF", $"#{dark.R:X2}{dark.G:X2}{dark.B:X2}");

                    document.JsonText = "{\"changed\": true}";
                    HeadlessSession.Pump(window);
                    Assert.Contains(block.Inlines!.OfType<Run>(), run => run.Text == "\"changed\"");
                }
                finally
                {
                    window.Close();
                }
            });
}
