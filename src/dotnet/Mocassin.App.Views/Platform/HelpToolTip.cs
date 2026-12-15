// SPDX-License-Identifier: MIT

using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Mocassin.App.Views.Styles;

namespace Mocassin.App.Views.Platform;

/// <summary>
/// Mirrors accessible <c>AutomationProperties.HelpText</c> to <c>ToolTip.Tip</c> for controls with no explicit
/// local tooltip. Null, empty, and whitespace help text clears the tooltip instead of creating a blank tip.
/// </summary>
internal static class HelpToolTip
{
    public static readonly AttachedProperty<bool> AutoProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Auto", typeof(HelpToolTip));

    static HelpToolTip()
    {
        AutoProperty.Changed.AddClassHandler<Control>(OnAutoChanged);
    }

    /// <summary>Sets auto mirroring for a control.</summary>
    public static void SetAuto(Control control, bool value) => control.SetValue(AutoProperty, value);

    /// <summary>Gets auto mirroring for a control.</summary>
    public static bool GetAuto(Control control) => control.GetValue(AutoProperty);

    private static void OnAutoChanged(Control control, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.NewValue is not true)
        {
            return;
        }

        var existing = ToolTip.GetTip(control);
        if (existing is string explicitText && !string.IsNullOrWhiteSpace(explicitText))
        {
            return;
        }

        Apply(control, AutomationProperties.GetHelpText(control));
        control.PropertyChanged += OnControlPropertyChanged;
    }

    private static void OnControlPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (sender is Control control && args.Property == AutomationProperties.HelpTextProperty)
        {
            Apply(control, args.NewValue as string);
        }
    }

    private static void Apply(Control control, string? helpText)
    {
        ToolTip.SetTip(control, NonEmptyHelpTextConverter.Normalize(helpText));
    }
}
