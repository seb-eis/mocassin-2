// SPDX-License-Identifier: MIT

using System.Globalization;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Transitions.Chains;

/// <summary>
/// Builds the group-role skeleton shown when the chain has no bound transition or no matrix can be displayed.
/// </summary>
internal static class TransitionChainPositionSkeleton
{
    /// <summary>
    /// Builds one line per position with the derived role and the resolved group name.
    /// </summary>
    /// <param name="positions">The ordered position cards.</param>
    /// <param name="project">The project snapshot used for group names.</param>
    /// <returns>The skeleton lines.</returns>
    public static List<string> Build(IReadOnlyList<ChainPositionViewModel> positions, ProjectModel project)
    {
        var groups = project.StateChangeGroups.IsDefault ? [] : project.StateChangeGroups;
        var skeleton = new List<string>(positions.Count);
        for (var index = 0; index < positions.Count; index++)
        {
            var position = positions[index];
            var groupName = position.GroupPicker.Selected is { } selected
                ? groups.FirstOrDefault(group => group.Id == selected.Value)?.Name ?? "unknown group"
                : "no group selected";
            skeleton.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Position {index + 1}: {position.RoleLabel} — {groupName}"));
        }

        return skeleton;
    }
}
