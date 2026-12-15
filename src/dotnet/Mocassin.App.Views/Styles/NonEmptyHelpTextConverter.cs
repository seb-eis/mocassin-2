// SPDX-License-Identifier: MIT

using System.Globalization;
using Avalonia.Data.Converters;

namespace Mocassin.App.Views.Styles;

/// <summary>
/// Converts accessible help text into a tooltip tip, returning null for null, empty, or whitespace input.
/// </summary>
internal sealed class NonEmptyHelpTextConverter : IValueConverter
{
    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    /// <inheritdoc />
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("Help-text tooltip conversion is one-way.");
}
