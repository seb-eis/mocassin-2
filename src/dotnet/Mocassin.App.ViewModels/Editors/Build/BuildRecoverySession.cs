// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.Build;

/// <summary>
/// Immutable staged overlay for the atomic build-template recovery commit.
/// </summary>
internal sealed class BuildRecoverySession
{
    private readonly ProjectModel baseProject;
    private readonly Dictionary<BuildTemplateId, BuildTemplate> updates = [];
    private readonly HashSet<BuildTemplateId> removals = [];

    /// <summary>
    /// Initializes the overlay over the loaded invalid project.
    /// </summary>
    public BuildRecoverySession(ProjectModel baseProject)
    {
        this.baseProject = baseProject ?? throw new ArgumentNullException(nameof(baseProject));
    }

    public ProjectModel BaseProject => baseProject;

    public bool HasStagedChanges => updates.Count > 0 || removals.Count > 0;

    public ProjectModel Candidate => baseProject with { BuildTemplates = BuildCandidateTemplates() };

    public void StageUpdate(BuildTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        removals.Remove(template.Id);
        if (BuildEditBuilder.FindTemplate(baseProject, template.Id) is { } original && original == template)
        {
            updates.Remove(template.Id);
            return;
        }

        updates[template.Id] = template;
    }

    public void StageRemoval(BuildTemplateId id)
    {
        if (BuildEditBuilder.FindTemplate(baseProject, id) is null)
        {
            return;
        }

        updates.Remove(id);
        removals.Add(id);
    }

    public bool IsRemoved(BuildTemplateId id) => removals.Contains(id);

    public ImmutableArray<BuildTemplate> GetUpdates() => [.. updates.Values];

    public ImmutableArray<BuildTemplateId> GetRemovals() => [.. removals];

    public BuildTemplate? FindTemplate(BuildTemplateId id) =>
        removals.Contains(id)
            ? null
            : updates.TryGetValue(id, out var updated)
                ? updated
                : BuildEditBuilder.FindTemplate(baseProject, id);

    public void Discard()
    {
        updates.Clear();
        removals.Clear();
    }

    private ImmutableArray<BuildTemplate> BuildCandidateTemplates()
    {
        var templates = baseProject.BuildTemplates.IsDefault
            ? ImmutableArray<BuildTemplate>.Empty
            : baseProject.BuildTemplates;
        var builder = ImmutableArray.CreateBuilder<BuildTemplate>(templates.Length);
        foreach (var template in templates)
        {
            if (template is null)
            {
                // Preserve every untouched null entry so Core still reports PROJ002 rather than silently dropping it.
                builder.Add(template!);
                continue;
            }

            if (removals.Contains(template.Id))
            {
                continue;
            }

            builder.Add(updates.TryGetValue(template.Id, out var updated) ? updated : template);
        }

        return builder.ToImmutable();
    }
}
