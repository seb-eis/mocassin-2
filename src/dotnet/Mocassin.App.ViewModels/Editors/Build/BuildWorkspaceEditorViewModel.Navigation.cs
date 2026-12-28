// SPDX-License-Identifier: MIT

using Mocassin.App.ViewModels.Navigation;
using Mocassin.Core.Diagnostics;

namespace Mocassin.App.ViewModels.Editors.Build;

internal sealed partial class BuildWorkspaceEditorViewModel
{
    /// <inheritdoc />
    public override bool TryNavigate(ModelPath path, NavigationIntent intent)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!string.Equals(path.Domain, ModelEditorDomains.BuildTemplate, StringComparison.Ordinal))
        {
            return base.TryNavigate(path, intent);
        }

        if (intent == NavigationIntent.Activate)
        {
            return true;
        }

        var property = NormalizeProperty(path.Property);
        if (path.ObjectId == Guid.Empty)
        {
            if (IsBuildProperty(property))
            {
                SelectSection(BuildWorkspaceSection.Build);
                FocusIfRequested(intent, property);
                return true;
            }

            if (IsDeployProperty(property))
            {
                SelectSection(BuildWorkspaceSection.DeployAndHistory);
                FocusIfRequested(intent, property);
                return true;
            }

            ClearTemplateSelection();
            SelectSection(BuildWorkspaceSection.BuildTemplate);
            if (intent == NavigationIntent.FocusProperty)
            {
                RequestFocusTarget("templateList");
            }

            return true;
        }

        if (FindCurrentTemplate(path.ObjectId) is null)
        {
            return false;
        }

        programmaticSelectionChange = true;
        try
        {
            // Selecting the row refreshes the detail through the base model-editor path.
            Table.UpdateSelection([]);
        }
        finally
        {
            programmaticSelectionChange = false;
        }

        projectDefaultsSelected = false;
        if (!RequestSelection(path.ObjectId))
        {
            return false;
        }

        OnTemplateSelectionChanged(allowPreflightSchedule: false);
        if (property is null)
        {
            SelectSection(BuildWorkspaceSection.BuildTemplate);
            return true;
        }

        if (property is "name" or "jobTemplateId" or "parameterizationId" or "outputName")
        {
            SelectSection(BuildWorkspaceSection.BuildTemplate);
            if (intent == NavigationIntent.FocusProperty && !IsReadOnly)
            {
                RequestFocusTarget(property);
            }

            return true;
        }

        if (IsBuildProperty(property))
        {
            SelectSection(BuildWorkspaceSection.Build);
            if (intent == NavigationIntent.FocusProperty)
            {
                RequestFocusTarget(property);
            }

            return true;
        }

        if (IsDeployProperty(property))
        {
            SelectSection(BuildWorkspaceSection.DeployAndHistory);
            if (intent == NavigationIntent.FocusProperty)
            {
                RequestFocusTarget(property);
            }

            return true;
        }

        SelectSection(BuildWorkspaceSection.BuildTemplate);
        if (intent == NavigationIntent.FocusProperty)
        {
            RequestFocusTarget("general");
        }

        return true;
    }

    /// <summary>Opens the template-list section with an explanatory message (no empty picker dialog).</summary>
    public void ShowTemplateListMessage(string message)
    {
        ClearTemplateSelection();
        SelectSection(BuildWorkspaceSection.BuildTemplate);
        EditorMessage = message;
        RequestFocusTarget("add");
    }

    /// <summary>Selects one build-template row and shows its detail when present.</summary>
    public bool SelectTemplate(Guid templateId)
    {
        if (templateId == Guid.Empty || FindCurrentTemplate(templateId) is null)
        {
            return false;
        }

        projectDefaultsSelected = false;
        if (!RequestSelection(templateId))
        {
            return false;
        }

        OnTemplateSelectionChanged(allowPreflightSchedule: true);
        return true;
    }

    /// <summary>Selects the explicit project-defaults path (no build template).</summary>
    public void SelectProjectDefaults()
    {
        projectDefaultsSelected = true;
        ClearTemplateSelection();
        RefreshEffectiveSelectionCore(allowPreflightSchedule: true);
        SelectSection(BuildWorkspaceSection.Build);
    }

    /// <summary>Clears template selection and any open new-template form.</summary>
    public void ClearTemplateSelection()
    {
        programmaticSelectionChange = true;
        try
        {
            Table.UpdateSelection([]);
            ShowDetail(null);
        }
        finally
        {
            programmaticSelectionChange = false;
        }

        OnTemplateSelectionChanged(allowPreflightSchedule: false);
    }

    /// <summary>Navigates to one diagnostic path through the workspace navigation contract.</summary>
    public void NavigateToDiagnostic(ModelPath? path)
    {
        if (path is null)
        {
            return;
        }

        if (!TryNavigate(path, NavigationIntent.FocusProperty))
        {
            EditorMessage = "The diagnostic target is no longer available.";
        }
    }

    private void FocusIfRequested(NavigationIntent intent, string? property)
    {
        if (intent == NavigationIntent.FocusProperty && !string.IsNullOrWhiteSpace(property))
        {
            RequestFocusTarget(property);
        }
    }

    private void RequestFocusTarget(string property)
    {
        focusTarget = property;
        OnPropertyChanged(nameof(FocusTarget));
        RequestFocus(property);
    }

    private static string? NormalizeProperty(string? property)
    {
        if (string.IsNullOrWhiteSpace(property))
        {
            return null;
        }

        var trimmed = property.Trim();
        if (!trimmed.Contains('/', StringComparison.Ordinal))
        {
            return trimmed;
        }

        var parts = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2
            && string.Equals(parts[0], ModelEditorDomains.BuildTemplate, StringComparison.Ordinal)
            && Guid.TryParse(parts[1], out _))
        {
            return parts.Length == 2 ? null : parts[^1];
        }

        return parts.Length == 0 ? null : parts[^1];
    }

    private static bool IsBuildProperty(string? property) =>
        property is "build" or "preflight" or "outputPath" or "tasks";

    private static bool IsDeployProperty(string? property) =>
        property is "deploy" or "history";
}
