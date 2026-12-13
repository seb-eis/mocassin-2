// SPDX-License-Identifier: MIT

using System.Text;

namespace Mocassin.App.ViewModels.Editors.Matrix;

/// <summary>A parsed rectangular TSV block.</summary>
internal sealed record TabSeparatedBlock(
    bool IsSuccess,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    string? Error)
{
    /// <summary>Gets the column count, or zero on failure.</summary>
    public int ColumnCount => IsSuccess && Rows.Count > 0 ? Rows[0].Count : 0;

    /// <summary>Gets the row count.</summary>
    public int RowCount => IsSuccess ? Rows.Count : 0;
}

/// <summary>
/// The pure TSV formatter/parser used by matrix copy/paste. No header, row-major, invariant text; a field is quoted
/// with double quotes when it contains a tab, CR, LF, or quote.
/// </summary>
internal static class MatrixClipboard
{
    /// <summary>Formats rows as TSV.</summary>
    /// <param name="rows">The row values.</param>
    /// <returns>The clipboard text.</returns>
    public static string Format(IEnumerable<IReadOnlyList<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var builder = new StringBuilder();
        var firstRow = true;
        foreach (var row in rows)
        {
            if (!firstRow)
            {
                builder.Append('\n');
            }

            firstRow = false;
            for (var column = 0; column < row.Count; column++)
            {
                if (column > 0)
                {
                    builder.Append('\t');
                }

                AppendField(builder, row[column] ?? string.Empty);
            }
        }

        return builder.ToString();
    }

    /// <summary>Parses a strict rectangular TSV block.</summary>
    /// <param name="text">The clipboard text.</param>
    /// <returns>The parsed block or an error.</returns>
    public static TabSeparatedBlock Parse(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new TabSeparatedBlock(false, [], "The clipboard is empty.");
        }

        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index += 2;
                        continue;
                    }

                    quoted = false;
                    index++;
                    continue;
                }

                field.Append(character);
                index++;
                continue;
            }

            switch (character)
            {
                case '"':
                    if (field.Length != 0)
                    {
                        return new TabSeparatedBlock(false, [], "A quoted field must start at the field boundary.");
                    }

                    quoted = true;
                    index++;
                    break;
                case '\t':
                    row.Add(field.ToString());
                    field.Clear();
                    index++;
                    break;
                case '\r':
                    if (index + 1 < text.Length && text[index + 1] == '\n')
                    {
                        index++;
                    }

                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row);
                    row = [];
                    index++;
                    break;
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    rows.Add(row);
                    row = [];
                    index++;
                    break;
                default:
                    field.Append(character);
                    index++;
                    break;
            }
        }

        if (quoted)
        {
            return new TabSeparatedBlock(false, [], "An unclosed quoted field was found.");
        }

        row.Add(field.ToString());
        if (row.Count != 1 || row[0].Length != 0)
        {
            rows.Add(row);
        }
        else if (rows.Count == 0)
        {
            return new TabSeparatedBlock(false, [], "The clipboard is empty.");
        }

        var columns = rows.Count == 0 ? 0 : rows[0].Count;
        if (columns == 0)
        {
            return new TabSeparatedBlock(false, [], "The clipboard block has no columns.");
        }

        if (rows.Any(candidate => candidate.Count != columns))
        {
            return new TabSeparatedBlock(false, [], "The clipboard block is not rectangular.");
        }

        return new TabSeparatedBlock(true, rows, null);
    }

    private static void AppendField(StringBuilder builder, string value)
    {
        if (value.IndexOfAny(['\t', '\r', '\n', '"']) < 0)
        {
            builder.Append(value);
            return;
        }

        builder.Append('"');
        builder.Append(value.Replace("\"", "\"\"", StringComparison.Ordinal));
        builder.Append('"');
    }
}
