// SPDX-License-Identifier: MIT

using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Mocassin.App.Views.Editors;

/// <summary>
/// Marks a nested editor surface whose controls own Escape/Delete/Ctrl+N/Ctrl+D before the document view handles
/// them. The document tunnel handler yields when the focused element is inside a marked scope.
/// </summary>
internal static class NestedEditorScope
{
    /// <summary>
    /// Identifies the scope marker.
    /// </summary>
    public static readonly AttachedProperty<bool> IsScopeProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>(
            "IsScope",
            typeof(NestedEditorScope),
            defaultValue: false);

    /// <summary>
    /// Marks or unmarks a control as a nested editor scope.
    /// </summary>
    /// <param name="element">The scope root.</param>
    /// <param name="value">Whether the control is a nested scope.</param>
    public static void SetIsScope(Control element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsScopeProperty, value);
    }

    /// <summary>
    /// Gets whether a control is a nested editor scope.
    /// </summary>
    /// <param name="element">The control.</param>
    /// <returns>The marker value.</returns>
    public static bool GetIsScope(Control element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(IsScopeProperty);
    }

    /// <summary>
    /// Determines whether a focused element is inside a nested editor scope.
    /// </summary>
    /// <param name="element">The focused element, or <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the element or an ancestor is a scope.</returns>
    public static bool IsWithin(Control? element)
    {
        if (element is null)
        {
            return false;
        }

        if (GetIsScope(element))
        {
            return true;
        }

        foreach (var ancestor in element.GetVisualAncestors().OfType<Control>())
        {
            if (GetIsScope(ancestor))
            {
                return true;
            }
        }

        return false;
    }
}
