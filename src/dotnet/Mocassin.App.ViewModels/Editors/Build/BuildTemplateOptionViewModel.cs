// SPDX-License-Identifier: MIT

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// One picker option for a referenced job template or parameterization template.
/// </summary>
internal sealed record BuildTemplateOptionViewModel(
    Guid Id,
    string Name,
    string Description,
    bool IsMissing = false)
{
    /// <summary>Gets the display text.</summary>
    public string DisplayText => string.IsNullOrWhiteSpace(Description) ? Name : $"{Name} — {Description}";

    /// <summary>Gets the screen-reader text.</summary>
    public string AccessibleName => DisplayText;

    /// <inheritdoc />
    public override string ToString() => DisplayText;
}
