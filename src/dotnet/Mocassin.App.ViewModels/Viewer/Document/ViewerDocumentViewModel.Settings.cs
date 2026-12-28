// SPDX-License-Identifier: MIT

using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Mocassin.App.ViewModels.Editing;
using Mocassin.App.ViewModels.Viewer.Settings;
using Mocassin.Core.Model;

namespace Mocassin.App.ViewModels.Viewer.Document;

/// <summary>
/// Per-object style editing and validation for the project-scoped viewer document.
/// </summary>
internal sealed partial class ViewerDocumentViewModel
{
    private string selectedStyleColor = string.Empty;
    private string selectedStyleOpacity = string.Empty;
    private string selectedStyleRoughness = string.Empty;
    private bool selectedStyleVisible = true;
    private bool selectedStyleWireframe;
    private string? styleError;

    /// <summary>Gets a value indicating whether a stable object is selected for style editing.</summary>
    public bool HasSelectedObjectStyle => Viewer.SelectedTag?.ObjectId is not null;

    /// <summary>Gets the selected style target description.</summary>
    public string SelectedStyleTarget => Viewer.SelectedTag is { } tag
        ? $"{tag.Domain} {(tag.ObjectId?.ToString("D", CultureInfo.InvariantCulture) ?? tag.StableId ?? "item")}"
        : "No selection";

    /// <summary>Gets or sets the selected object's color key.</summary>
    public string SelectedStyleColor
    {
        get => selectedStyleColor;
        set => SetProperty(ref selectedStyleColor, value ?? string.Empty);
    }

    /// <summary>Gets or sets the selected object's opacity text (0..1, blank inherits).</summary>
    public string SelectedStyleOpacity
    {
        get => selectedStyleOpacity;
        set => SetProperty(ref selectedStyleOpacity, value ?? string.Empty);
    }

    /// <summary>Gets or sets the selected object's roughness text (0..1, blank inherits).</summary>
    public string SelectedStyleRoughness
    {
        get => selectedStyleRoughness;
        set => SetProperty(ref selectedStyleRoughness, value ?? string.Empty);
    }

    /// <summary>Gets or sets whether the selected object is visible.</summary>
    public bool SelectedStyleVisible
    {
        get => selectedStyleVisible;
        set => SetProperty(ref selectedStyleVisible, value);
    }

    /// <summary>Gets or sets whether the selected object is wireframe.</summary>
    public bool SelectedStyleWireframe
    {
        get => selectedStyleWireframe;
        set => SetProperty(ref selectedStyleWireframe, value);
    }

    /// <summary>Gets the last style validation message.</summary>
    public string? StyleError
    {
        get => styleError;
        private set
        {
            if (SetProperty(ref styleError, value))
            {
                OnPropertyChanged(nameof(HasStyleError));
            }
        }
    }

    /// <summary>Gets a value indicating whether a style validation message is present.</summary>
    public bool HasStyleError => !string.IsNullOrWhiteSpace(StyleError);

    /// <summary>Gets the command that applies the selected object style.</summary>
    public IRelayCommand ApplySelectedObjectStyleCommand { get; private set; } = null!;

    /// <summary>Gets the command that removes the selected object style entry.</summary>
    public IRelayCommand ResetSelectedObjectStyleCommand { get; private set; } = null!;

    private void InitializeStyleCommands()
    {
        ApplySelectedObjectStyleCommand = new RelayCommand(
            ApplySelectedObjectStyle,
            () => CanEditViewSettings && HasSelectedObjectStyle);
        ResetSelectedObjectStyleCommand = new RelayCommand(
            ResetSelectedObjectStyle,
            () => CanEditViewSettings && HasSelectedObjectStyle);
        LoadSelectedStyle();
    }

    private void RefreshSelectedStyleFields()
    {
        LoadSelectedStyle();
        OnPropertyChanged(nameof(HasSelectedObjectStyle));
        OnPropertyChanged(nameof(SelectedStyleTarget));
        ApplySelectedObjectStyleCommand.NotifyCanExecuteChanged();
        ResetSelectedObjectStyleCommand.NotifyCanExecuteChanged();
    }

    private void LoadSelectedStyle()
    {
        var existing = SelectedStyle();
        selectedStyleColor = existing?.Color ?? string.Empty;
        selectedStyleOpacity = existing?.Opacity?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty;
        selectedStyleRoughness = existing?.Roughness?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty;
        selectedStyleVisible = existing?.Visible ?? true;
        selectedStyleWireframe = existing?.Wireframe ?? false;
        StyleError = null;
        OnPropertyChanged(nameof(SelectedStyleColor));
        OnPropertyChanged(nameof(SelectedStyleOpacity));
        OnPropertyChanged(nameof(SelectedStyleRoughness));
        OnPropertyChanged(nameof(SelectedStyleVisible));
        OnPropertyChanged(nameof(SelectedStyleWireframe));
    }

    private void ApplySelectedObjectStyle()
    {
        if (!CanEditViewSettings || Viewer.SelectedTag?.ObjectId is not { } objectId)
        {
            return;
        }

        if (!TryParseOptionalRange(SelectedStyleOpacity, out var opacity) ||
            !TryParseOptionalRange(SelectedStyleRoughness, out var roughness))
        {
            return;
        }

        var color = string.IsNullOrWhiteSpace(SelectedStyleColor) ? null : SelectedStyleColor.Trim();
        if (color is not null && ViewerStyleResolver.ParseColor(color) is null)
        {
            StyleError = "Color must be #RRGGBB, #RRGGBBAA, or a named color.";
            return;
        }

        var existing = SelectedStyle();
        var style = new ObjectStyle(
            objectId,
            SelectedStyleVisible,
            color,
            existing?.Material,
            existing?.Quality,
            existing?.Scale ?? 1.0,
            SelectedStyleWireframe,
            existing?.AdditionalProperties ?? [])
        {
            Opacity = opacity,
            Roughness = roughness,
        };
        var result = writer.SetObjectStyle(style);
        if (result.Outcome != EditApplyOutcome.Applied)
        {
            StyleError = result.Message ?? "The object style could not be saved.";
            return;
        }

        StyleError = null;
        _ = RefreshFromProjectAsync(CancellationToken.None);
        RefreshSelectedStyleFields();
    }

    private void ResetSelectedObjectStyle()
    {
        if (!CanEditViewSettings || Viewer.SelectedTag?.ObjectId is not { } objectId)
        {
            return;
        }

        var result = writer.RemoveObjectStyle(objectId);
        if (result.Outcome != EditApplyOutcome.Applied)
        {
            StyleError = result.Message ?? "The object style could not be removed.";
            return;
        }

        StyleError = null;
        _ = RefreshFromProjectAsync(CancellationToken.None);
        RefreshSelectedStyleFields();
    }

    private ObjectStyle? SelectedStyle() =>
        Viewer.SelectedTag?.ObjectId is { } objectId
            ? entry.Project.ViewSettings.ObjectStyles.FirstOrDefault(style => style.ObjectId == objectId)
            : null;

    private bool TryParseOptionalRange(string text, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
            !double.IsFinite(parsed) ||
            parsed < 0.0 ||
            parsed > 1.0)
        {
            StyleError = "Opacity and roughness must be between 0 and 1, or blank to inherit.";
            return false;
        }

        value = parsed;
        return true;
    }
}
