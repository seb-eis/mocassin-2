// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Settings;

/// <summary>
/// Pure light/dark theme toggle policy.
/// </summary>
internal static class ThemeToggle
{
    /// <summary>
    /// Gets the theme selection opposite to the effective current appearance.
    /// </summary>
    /// <param name="current">The configured selection, including System.</param>
    /// <param name="effective">The resolved effective theme when the selection is System.</param>
    /// <returns>The next explicit theme selection.</returns>
    public static ThemeSelection NextTheme(ThemeSelection current, ThemeSelection effective) =>
        current switch
        {
            ThemeSelection.Light => ThemeSelection.Dark,
            ThemeSelection.Dark => ThemeSelection.Light,
            _ => effective == ThemeSelection.Dark ? ThemeSelection.Light : ThemeSelection.Dark,
        };
}
