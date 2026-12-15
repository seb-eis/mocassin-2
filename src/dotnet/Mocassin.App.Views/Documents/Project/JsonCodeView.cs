// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Mocassin.App.ViewModels.Documents.Project;

namespace Mocassin.App.Views.Documents.Project;

/// <summary>
/// Read-only no-wrap project JSON code view with lexical syntax colours and search-match highlighting.
/// </summary>
internal sealed class JsonCodeView : UserControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<JsonCodeView, string?>(nameof(Text));

    public static readonly StyledProperty<IReadOnlyList<JsonTextMatch>?> MatchesProperty =
        AvaloniaProperty.Register<JsonCodeView, IReadOnlyList<JsonTextMatch>?>(nameof(Matches));

    public static readonly StyledProperty<int> CurrentMatchIndexProperty =
        AvaloniaProperty.Register<JsonCodeView, int>(nameof(CurrentMatchIndex), -1);

    private readonly ScrollViewer scroll;
    private readonly SelectableTextBlock block;

    /// <summary>Initializes the code view.</summary>
    public JsonCodeView()
    {
        scroll = new ScrollViewer
        {
            Name = "JsonScroll",
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        scroll.Classes.Add("scroll-gutter-both");
        block = new SelectableTextBlock
        {
            Name = "JsonTextBlock",
            FontFamily = new FontFamily("monospace"),
            TextWrapping = TextWrapping.NoWrap,
            Focusable = true,
            IsTabStop = true,
        };
        AutomationProperties.SetName(block, "Project JSON content");
        AutomationProperties.SetHelpText(
            block,
            "Read-only canonical project JSON. Select text to copy or use Copy JSON.");
        scroll.Content = block;
        Content = scroll;
    }

    /// <summary>Gets or sets the canonical JSON text.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets the search match ranges.</summary>
    public IReadOnlyList<JsonTextMatch>? Matches
    {
        get => GetValue(MatchesProperty);
        set => SetValue(MatchesProperty, value);
    }

    /// <summary>Gets or sets the current match index.</summary>
    public int CurrentMatchIndex
    {
        get => GetValue(CurrentMatchIndexProperty);
        set => SetValue(CurrentMatchIndexProperty, value);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == MatchesProperty)
        {
            Rebuild();
        }
        else if (change.Property == CurrentMatchIndexProperty)
        {
            Rebuild();
            ScrollCurrentMatchIntoView();
        }
    }

    private void Rebuild()
    {
        var text = Text ?? string.Empty;
        var tokens = JsonSyntaxTokenizer.Tokenize(text);
        var matches = Matches ?? [];
        block.Inlines = new InlineCollection();
        if (tokens.Count == 0)
        {
            return;
        }

        var tokenStart = 0;
        foreach (var token in tokens)
        {
            var tokenEnd = tokenStart + token.Text.Length;
            var cursor = tokenStart;
            foreach (var match in matches)
            {
                var matchStart = Math.Max(match.Start, cursor);
                var matchEnd = Math.Min(match.Start + match.Length, tokenEnd);
                if (matchStart >= matchEnd || match.Start + match.Length <= cursor || match.Start >= tokenEnd)
                {
                    continue;
                }

                if (matchStart > cursor)
                {
                    AddRun(text[cursor..matchStart], RoleFor(token.Kind), null);
                }

                var isCurrent = CurrentMatchIndex >= 0
                    && CurrentMatchIndex < matches.Count
                    && matches[CurrentMatchIndex] == match;
                AddRun(
                    text[matchStart..matchEnd],
                    isCurrent ? "Mocassin.SelectedForeground" : "Mocassin.ForegroundBrush",
                    isCurrent ? "Mocassin.SelectedBackground" : "Mocassin.HoverBackground");
                cursor = matchEnd;
            }

            if (cursor < tokenEnd)
            {
                AddRun(text[cursor..tokenEnd], RoleFor(token.Kind), null);
            }

            tokenStart = tokenEnd;
        }
    }

    private void AddRun(string text, string foregroundRole, string? backgroundRole)
    {
        if (text.Length == 0)
        {
            return;
        }

        var run = new Run { Text = text };
        run[!TextElement.ForegroundProperty] =
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(foregroundRole);
        if (backgroundRole is not null)
        {
            run[!TextElement.BackgroundProperty] =
                new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(backgroundRole);
        }

        block.Inlines!.Add(run);
    }

    private static string RoleFor(JsonTokenKind kind) =>
        kind switch
        {
            JsonTokenKind.PropertyName => "Mocassin.ForegroundStrongBrush",
            JsonTokenKind.String => "Mocassin.SuccessForeground",
            JsonTokenKind.Number => "Mocassin.InfoForeground",
            JsonTokenKind.Literal => "Mocassin.WarningForeground",
            JsonTokenKind.Punctuation => "Mocassin.ForegroundMutedBrush",
            _ => "Mocassin.ForegroundBrush",
        };

    private void ScrollCurrentMatchIntoView()
    {
        Dispatcher.UIThread.Post(
            () =>
            {
                var text = Text ?? string.Empty;
                var matches = Matches;
                var index = CurrentMatchIndex;
                if (matches is null || index < 0 || index >= matches.Count)
                {
                    return;
                }

                var start = Math.Clamp(matches[index].Start, 0, text.Length);
                var lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
                var line = 0;
                for (var i = 0; i < start; i++)
                {
                    if (text[i] == '\n')
                    {
                        line++;
                    }
                }

                var column = start - lineStart;
                var lineHeight = Math.Max(16d, block.FontSize * 1.25);
                var charWidth = Math.Max(7d, block.FontSize * 0.62);
                var maxY = Math.Max(0d, scroll.Extent.Height - scroll.Viewport.Height);
                var maxX = Math.Max(0d, scroll.Extent.Width - scroll.Viewport.Width);
                scroll.Offset = new Vector(
                    Math.Clamp(Math.Max(0d, column * charWidth - 80d), 0d, maxX),
                    Math.Clamp(Math.Max(0d, line * lineHeight - (scroll.Viewport.Height / 3d)), 0d, maxY));
            },
            DispatcherPriority.Loaded);
    }
}
