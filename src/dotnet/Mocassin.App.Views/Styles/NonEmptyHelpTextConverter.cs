// SPDX-License-Identifier: MIT

using System.Globalization;
using Avalonia.Data.Converters;

namespace Mocassin.App.Views.Styles;

/// <summary>
/// Converts accessible help text into a tooltip tip, returning null for null, empty, or whitespace input.
/// </summary>
internal sealed class NonEmptyHelpTextConverter : IValueConverter
{
    /// <summary>Normalizes help text to a trimmed tooltip tip, or null when blank.</summary>
    /// <param name="value">The help text.</param>
    /// <returns>The tip, or null.</returns>
    public static string? Normalize(string? value) =>
        !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Normalize(value as string);

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Help-text tooltip conversion is one-way.");
}
