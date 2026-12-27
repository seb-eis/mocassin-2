// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.App.ViewModels.Editors.JobTemplates;

/// <summary>
/// Immutable staged overlay for the atomic job-template recovery commit.
/// </summary>
internal sealed class JobTemplateRecoverySession
{
    private readonly ProjectModel baseProject;
    private readonly Dictionary<JobTemplateId, JobTemplate> updates = [];
    private readonly HashSet<JobTemplateId> removals = [];

    public JobTemplateRecoverySession(ProjectModel baseProject)
    {
        this.baseProject = baseProject ?? throw new ArgumentNullException(nameof(baseProject));
    }

    public ProjectModel BaseProject => baseProject;

    public bool HasStagedChanges => updates.Count > 0 || removals.Count > 0;

    public ProjectModel Candidate => baseProject with
    {
        JobTemplates = BuildCandidateTemplates(),
    };

    public void StageUpdate(JobTemplate template)
    {
        ArgumentNullException.ThrowIfNull(template);
        removals.Remove(template.Id);
        if (JobTemplateEditBuilder.FindTemplate(baseProject, template.Id) is { } original &&
            original == template)
        {
            updates.Remove(template.Id);
            return;
        }

        updates[template.Id] = template;
    }

    public void StageRemoval(JobTemplateId id)
    {
        if (JobTemplateEditBuilder.FindTemplate(baseProject, id) is null)
        {
            return;
        }

        updates.Remove(id);
        removals.Add(id);
    }

    public bool IsRemoved(JobTemplateId id) => removals.Contains(id);

    public ImmutableArray<JobTemplate> GetUpdates() => [.. updates.Values];

    public ImmutableArray<JobTemplateId> GetRemovals() => [.. removals];

    public JobTemplate? FindTemplate(JobTemplateId id) =>
        removals.Contains(id)
            ? null
            : updates.TryGetValue(id, out var updated)
                ? updated
                : JobTemplateEditBuilder.FindTemplate(baseProject, id);

    public void Discard()
    {
        updates.Clear();
        removals.Clear();
    }

    private ImmutableArray<JobTemplate> BuildCandidateTemplates()
    {
        var builder = ImmutableArray.CreateBuilder<JobTemplate>();
        foreach (var template in JobTemplateEditBuilder.Templates(baseProject))
        {
            if (removals.Contains(template.Id))
            {
                continue;
            }

            builder.Add(updates.TryGetValue(template.Id, out var updated) ? updated : template);
        }

        return builder.ToImmutable();
    }
}
