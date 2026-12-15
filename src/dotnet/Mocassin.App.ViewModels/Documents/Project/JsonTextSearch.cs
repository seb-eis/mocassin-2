// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Documents.Project;

/// <summary>
/// One plain-text search match in the canonical JSON view.
/// </summary>
/// <param name="Start">The zero-based start index.</param>
/// <param name="Length">The match length.</param>
internal sealed record JsonTextMatch(int Start, int Length);

/// <summary>
/// Pure ordinal-ignore-case search over canonical JSON text. It is not a JSON parser.
/// </summary>
internal static class JsonTextSearch
{
    /// <summary>
    /// Finds non-overlapping matches of <paramref name="query"/> in <paramref name="text"/>.
    /// </summary>
    /// <param name="text">The text to search.</param>
    /// <param name="query">The search text.</param>
    /// <returns>The matches in ascending order.</returns>
    public static IReadOnlyList<JsonTextMatch> FindMatches(string? text, string? query)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query))
        {
            return [];
        }

        var matches = new List<JsonTextMatch>();
        var index = 0;
        while (index <= text.Length - query.Length)
        {
            var found = text.IndexOf(query, index, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                break;
            }

            matches.Add(new JsonTextMatch(found, query.Length));
            index = found + query.Length;
        }

        return matches;
    }
}
