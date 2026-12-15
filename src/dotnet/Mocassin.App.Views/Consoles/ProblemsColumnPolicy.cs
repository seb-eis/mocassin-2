// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;

namespace Mocassin.App.Views.Consoles;

/// <summary>
/// The single column policy shared by the Validation console header and every realized diagnostic row.
/// </summary>
internal static class ProblemsColumnPolicy
{
    /// <summary>The column definitions in display order: Severity, Code, Message, Path, Source.</summary>
    internal static readonly (GridLength Width, double Minimum)[] Columns =
    [
        (new GridLength(60d), 0d),
        (new GridLength(70d), 0d),
        (new GridLength(1d, GridUnitType.Star), 0d),
        (new GridLength(1d, GridUnitType.Star), 0d),
        (new GridLength(80d), 0d),
    ];

    /// <summary>Attached marker that applies the shared column policy to a Grid.</summary>
    public static readonly AttachedProperty<bool> ApplyProperty =
        AvaloniaProperty.RegisterAttached<Grid, bool>("Apply", typeof(ProblemsColumnPolicy));

    static ProblemsColumnPolicy()
    {
        ApplyProperty.Changed.AddClassHandler<Grid>((grid, args) =>
        {
            if (args.NewValue is true)
            {
                Apply(grid);
            }
        });
    }

    /// <summary>Requests that the shared column policy be applied to a grid.</summary>
    public static void SetApply(Grid grid, bool value) => grid.SetValue(ApplyProperty, value);

    /// <summary>Gets whether the shared column policy is requested for a grid.</summary>
    public static bool GetApply(Grid grid) => grid.GetValue(ApplyProperty);

    /// <summary>Applies the shared column policy once to a header or row grid.</summary>
    /// <param name="grid">The target grid.</param>
    internal static void Apply(Grid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (grid.ColumnDefinitions.Count == Columns.Length)
        {
            return;
        }

        grid.ColumnDefinitions.Clear();
        foreach (var (width, minimum) in Columns)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = width,
                MinWidth = minimum,
            });
        }
    }
}
