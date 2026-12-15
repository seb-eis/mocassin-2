// SPDX-License-Identifier: MIT

namespace Mocassin.App.Views.Documents.Project;

/// <summary>Lexical token kinds used by the canonical JSON syntax view.</summary>
internal enum JsonTokenKind
{
    Whitespace,
    Punctuation,
    PropertyName,
    String,
    Number,
    Literal,
    Other,
}

/// <summary>One lexical token covering a contiguous substring of the source text.</summary>
/// <param name="Kind">The token kind.</param>
/// <param name="Text">The exact source text.</param>
internal sealed record JsonToken(JsonTokenKind Kind, string Text);

/// <summary>
/// Pure lexical scanner for canonical JSON presentation. It never parses, validates, reserializes, or throws.
/// </summary>
internal static class JsonSyntaxTokenizer
{
    /// <summary>
    /// Splits <paramref name="text"/> into coalesced lexical tokens whose concatenation equals the input.
    /// </summary>
    /// <param name="text">The source text.</param>
    /// <returns>The tokens in source order.</returns>
    public static IReadOnlyList<JsonToken> Tokenize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var tokens = new List<JsonToken>();
        var index = 0;
        while (index < text.Length)
        {
            var kind = ReadToken(text, index, out var end);
            if (end <= index)
            {
                end = index + 1;
                kind = JsonTokenKind.Other;
            }

            var value = text[index..end];
            if (tokens.Count > 0
                && tokens[^1].Kind == kind
                && kind is JsonTokenKind.Whitespace or JsonTokenKind.Punctuation)
            {
                tokens[^1] = tokens[^1] with { Text = tokens[^1].Text + value };
            }
            else
            {
                tokens.Add(new JsonToken(kind, value));
            }

            index = end;
        }

        return tokens;
    }

    private static JsonTokenKind ReadToken(string text, int start, out int end)
    {
        var c = text[start];
        if (char.IsWhiteSpace(c))
        {
            end = start + 1;
            while (end < text.Length && char.IsWhiteSpace(text[end]))
            {
                end++;
            }

            return JsonTokenKind.Whitespace;
        }

        if (c == '"')
        {
            var closed = false;
            end = start + 1;
            while (end < text.Length)
            {
                var current = text[end];
                if (current == '\\')
                {
                    end += end + 1 < text.Length ? 2 : 1;
                    continue;
                }

                if (current == '"')
                {
                    end++;
                    closed = true;
                    break;
                }

                if (current is '\r' or '\n')
                {
                    break;
                }

                end++;
            }

            if (!closed)
            {
                return JsonTokenKind.Other;
            }

            var lookahead = end;
            while (lookahead < text.Length && char.IsWhiteSpace(text[lookahead]))
            {
                lookahead++;
            }

            return lookahead < text.Length && text[lookahead] == ':'
                ? JsonTokenKind.PropertyName
                : JsonTokenKind.String;
        }

        if (c is '{' or '}' or '[' or ']' or ':' or ',')
        {
            end = start + 1;
            return JsonTokenKind.Punctuation;
        }

        if (c == '-' || char.IsAsciiDigit(c))
        {
            end = start + 1;
            while (end < text.Length && char.IsAsciiDigit(text[end]))
            {
                end++;
            }

            if (end < text.Length && text[end] == '.' && end + 1 < text.Length && char.IsAsciiDigit(text[end + 1]))
            {
                end += 2;
                while (end < text.Length && char.IsAsciiDigit(text[end]))
                {
                    end++;
                }
            }

            if (end < text.Length && text[end] is 'e' or 'E')
            {
                var exponent = end + 1;
                if (exponent < text.Length && text[exponent] is '+' or '-')
                {
                    exponent++;
                }

                if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
                {
                    end = exponent + 1;
                    while (end < text.Length && char.IsAsciiDigit(text[end]))
                    {
                        end++;
                    }
                }
            }

            return JsonTokenKind.Number;
        }

        foreach (var literal in new[] { "true", "false", "null" })
        {
            if (string.CompareOrdinal(text, start, literal, 0, literal.Length) == 0
                && (start + literal.Length == text.Length
                    || !char.IsLetterOrDigit(text[start + literal.Length])))
            {
                end = start + literal.Length;
                return JsonTokenKind.Literal;
            }
        }

        end = start + 1;
        return JsonTokenKind.Other;
    }
}
