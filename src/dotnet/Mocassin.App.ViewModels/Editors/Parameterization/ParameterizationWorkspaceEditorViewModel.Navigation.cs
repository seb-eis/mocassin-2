// SPDX-License-Identifier: MIT

using System.Globalization;
using Mocassin.App.ViewModels.Editors.Energy.SiteEnergies;
using Mocassin.App.ViewModels.Editors.Parameterization;
using Mocassin.App.ViewModels.Navigation;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Transitions;
using Mocassin.Packages.Parameterization;

namespace Mocassin.App.ViewModels.Editors.Parameterization;

/// <summary>
/// Navigation half of the workspace: domain activation, template/sub-path resolution, sections, cells, rows, and
/// read-only reporting.
/// </summary>
internal sealed partial class ParameterizationWorkspaceEditorViewModel
{
    /// <inheritdoc />
    public override bool TryNavigate(ModelPath path, NavigationIntent intent)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!string.Equals(path.Domain, ModelEditorDomains.Parameterization, StringComparison.Ordinal))
        {
            return base.TryNavigate(path, intent);
        }

        if (intent == NavigationIntent.Activate)
        {
            return true;
        }

        if (intent == NavigationIntent.SelectObject)
        {
            if (path.ObjectId == Guid.Empty)
            {
                return true;
            }

            if (!RequestSelection(path.ObjectId))
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(path.Property) || Detail is not ParameterizationTemplateDetailViewModel selectedDetail)
            {
                return true;
            }

            return NavigateProperty(selectedDetail, path.Property, intent);
        }

        if (path.ObjectId == Guid.Empty)
        {
            return false;
        }

        if (FindTemplate(path.ObjectId) is null || !RequestSelection(path.ObjectId))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(path.Property))
        {
            return true;
        }

        if (Detail is not ParameterizationTemplateDetailViewModel detail)
        {
            return false;
        }

        return NavigateProperty(detail, path.Property, intent);
    }

    /// <summary>Selects a site from the hosted site-energy section.</summary>
    /// <param name="siteId">The site id.</param>
    public void SelectSiteFromSection(Guid siteId)
    {
        OnPropertyChanged(nameof(SelectedTemplate));
    }

    /// <summary>Navigates to one diagnostic path through the workspace navigation contract.</summary>
    /// <param name="path">The path, or null.</param>
    public void NavigateToDiagnostic(ModelPath? path)
    {
        if (path is null)
        {
            return;
        }

        if (!TryNavigate(path, NavigationIntent.FocusProperty))
        {
            SetWorkspaceMessage("The diagnostic target is no longer available.");
        }
    }

    private bool NavigateProperty(
        ParameterizationTemplateDetailViewModel detail,
        string property,
        NavigationIntent intent)
    {
        var focus = intent == NavigationIntent.FocusProperty;
        if (string.Equals(property, "name", StringComparison.Ordinal))
        {
            RequestFocus("name");
            return true;
        }

        if (string.Equals(property, "modelSignature", StringComparison.Ordinal))
        {
            RequestFocus("modelSignature");
            return true;
        }

        if (string.Equals(property, "siteEnergies", StringComparison.Ordinal))
        {
            detail.SelectSection(ParameterizationSectionKind.SiteEnergies);
            return true;
        }

        if (string.Equals(property, "groupSets", StringComparison.Ordinal))
        {
            detail.SelectSection(ParameterizationSectionKind.GroupEnergies);
            return true;
        }

        if (string.Equals(property, "stablePairSets", StringComparison.Ordinal))
        {
            detail.SelectSection(ParameterizationSectionKind.StablePairs);
            return true;
        }

        if (string.Equals(property, "unstablePairSets", StringComparison.Ordinal))
        {
            detail.SelectSection(ParameterizationSectionKind.UnstablePairs);
            return true;
        }

        if (string.Equals(property, "transitionRuleSets", StringComparison.Ordinal))
        {
            detail.SelectSection(ParameterizationSectionKind.TransitionFrequencies);
            return true;
        }

        var parts = property.Split('/', StringSplitOptions.None);
        if (parts.Length == 0)
        {
            return true;
        }

        return parts[0] switch
        {
            "siteEnergies" => NavigateSiteEnergy(detail, parts, focus),
            "stablePairSets" => NavigatePair(detail, parts, ParameterizationValueKind.StablePair, focus),
            "unstablePairSets" => NavigatePair(detail, parts, ParameterizationValueKind.UnstablePair, focus),
            "groupSets" => NavigateGroup(detail, parts, focus),
            "transitionRuleSets" => NavigateRule(detail, parts, focus),
            _ => true,
        };
    }

    private bool NavigateSiteEnergy(ParameterizationTemplateDetailViewModel detail, string[] parts, bool focus)
    {
        if (parts.Length == 1)
        {
            detail.SelectSection(ParameterizationSectionKind.SiteEnergies);
            return true;
        }

        if (parts.Length != 4 ||
            !Guid.TryParse(parts[1], out var siteGuid) ||
            siteGuid == Guid.Empty ||
            !Guid.TryParse(parts[2], out var particleGuid) ||
            particleGuid == Guid.Empty ||
            !string.Equals(parts[3], "energyEv", StringComparison.Ordinal))
        {
            return true;
        }

        detail.SelectSection(ParameterizationSectionKind.SiteEnergies);
        if (!detail.SelectSiteEnergy(siteGuid, ParticleId.Create(particleGuid), focus))
        {
            return false;
        }

        if (focus && !IsReadOnly)
        {
            RequestFocus("matrix");
        }

        return true;
    }

    private bool NavigatePair(
        ParameterizationTemplateDetailViewModel detail,
        string[] parts,
        ParameterizationValueKind kind,
        bool focus)
    {
        var section = kind == ParameterizationValueKind.StablePair
            ? ParameterizationSectionKind.StablePairs
            : ParameterizationSectionKind.UnstablePairs;
        detail.SelectSection(section);
        if (parts.Length == 1)
        {
            return true;
        }

        var energyId = parts[1];
        if (string.IsNullOrWhiteSpace(energyId))
        {
            return true;
        }

        var editor = kind == ParameterizationValueKind.StablePair ? detail.StablePairs : detail.UnstablePairs;
        if (parts.Length == 2)
        {
            return detail.SelectPairSet(kind, energyId);
        }

        if (parts.Length != 6 ||
            !string.Equals(parts[2], "entries", StringComparison.Ordinal) ||
            !string.Equals(parts[5], "energyEv", StringComparison.Ordinal) ||
            !Guid.TryParse(parts[3], out var centerGuid) ||
            centerGuid == Guid.Empty ||
            !Guid.TryParse(parts[4], out var partnerGuid) ||
            partnerGuid == Guid.Empty)
        {
            return true;
        }

        if (!detail.SelectPairSet(kind, energyId))
        {
            return false;
        }

        if (!editor.TrySelectSlot(ParticleId.Create(centerGuid), ParticleId.Create(partnerGuid), focus))
        {
            return false;
        }

        if (focus && !IsReadOnly)
        {
            RequestFocus("matrix");
        }

        return true;
    }

    private bool NavigateGroup(ParameterizationTemplateDetailViewModel detail, string[] parts, bool focus)
    {
        detail.SelectSection(ParameterizationSectionKind.GroupEnergies);
        if (parts.Length == 1)
        {
            return true;
        }

        var clusterEnergyId = parts[1];
        if (string.IsNullOrWhiteSpace(clusterEnergyId))
        {
            return true;
        }

        if (parts.Length == 2)
        {
            return detail.SelectGroupSet(clusterEnergyId);
        }

        if (parts.Length < 5 ||
            !string.Equals(parts[2], "entries", StringComparison.Ordinal) ||
            !string.Equals(parts[^1], "energyEv", StringComparison.Ordinal))
        {
            return true;
        }

        var occupation = new List<ParticleId>();
        for (var index = 3; index < parts.Length - 1; index++)
        {
            if (!Guid.TryParse(parts[index], out var guid) || guid == Guid.Empty)
            {
                return true;
            }

            occupation.Add(ParticleId.Create(guid));
        }

        if (!detail.SelectGroupSet(clusterEnergyId))
        {
            return false;
        }

        if (!detail.Groups.TrySelectOccupation(occupation, focus))
        {
            return false;
        }

        if (focus && !IsReadOnly)
        {
            RequestFocus("groupEnergy");
        }

        return true;
    }

    private bool NavigateRule(ParameterizationTemplateDetailViewModel detail, string[] parts, bool focus)
    {
        detail.SelectSection(ParameterizationSectionKind.TransitionFrequencies);
        if (parts.Length == 1)
        {
            return true;
        }

        if (parts.Length == 3)
        {
            if (!Guid.TryParse(parts[2], out var transitionGuid) || transitionGuid == Guid.Empty)
            {
                return true;
            }

            return detail.SelectTransitionRuleSet(transitionGuid);
        }

        if (parts.Length != 5 ||
            !Guid.TryParse(parts[2], out var transitionId) ||
            transitionId == Guid.Empty ||
            !string.Equals(parts[4], "frequencyHz", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(parts[3]))
        {
            return true;
        }

        if (!detail.SelectTransitionRuleSet(transitionId))
        {
            return false;
        }

        if (!detail.Frequencies.TrySelectRule(transitionId, parts[3], focus))
        {
            return false;
        }

        if (focus && !IsReadOnly)
        {
            RequestFocus("frequency");
        }

        return true;
    }
}
