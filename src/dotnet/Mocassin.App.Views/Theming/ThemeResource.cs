// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Mocassin.App.Views.Theming;

/// <summary>
/// Theme-aware resource lookup and refresh for code-behind controls. A theme-less lookup resolves the palette's
/// default (Light) dictionary; these helpers resolve against the element's actual theme variant and refresh when
/// either the theme variant or the resource chain changes (for example a high-contrast merged dictionary).
/// </summary>
internal static class ThemeResource
{
    /// <summary>
    /// Resolves a brush with the element's actual theme variant.
    /// </summary>
    public static IBrush Brush(StyledElement element, string key, IBrush fallback) =>
        element.TryFindResource(key, element.ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : fallback;

    /// <summary>
    /// Resolves a thickness with the element's actual theme variant.
    /// </summary>
    public static Thickness Thickness(StyledElement element, string key, Thickness fallback) =>
        element.TryFindResource(key, element.ActualThemeVariant, out var value) && value is Thickness thickness
            ? thickness
            : fallback;

    /// <summary>
    /// Attaches a coalesced refresh callback to both theme-variant and resource-chain changes.
    /// </summary>
    public static void AttachRefresh(StyledElement element, Action refresh)
    {
        var pending = false;

        void Schedule()
        {
            if (pending)
            {
                return;
            }

            pending = true;
            Dispatcher.UIThread.Post(
                () =>
                {
                    pending = false;
                    refresh();
                });
        }

        element.ActualThemeVariantChanged += (_, _) => Schedule();
        element.ResourcesChanged += (_, _) => Schedule();
    }
}
