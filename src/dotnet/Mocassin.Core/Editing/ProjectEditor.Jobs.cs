// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model.Jobs;
using Mocassin.Core.Project;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.Core.Editing;

public sealed partial class ProjectEditor
{
    /// <summary>
    /// Adds a job template.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="template">The job template to add.</param>
    /// <returns>The edit result.</returns>
    public ProjectEditResult AddJobTemplate(ProjectModel project, JobTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        return Apply(project, "Add job template", current => current with
        {
            JobTemplates = Append(current.JobTemplates, template),
        });
    }

    /// <summary>
    /// Updates a job template by identifier.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="template">The replacement job template.</param>
    /// <returns>The edit result.</returns>
    public ProjectEditResult UpdateJobTemplate(ProjectModel project, JobTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        if (!Contains(project.JobTemplates, candidate => candidate is not null && candidate.Id == template.Id))
        {
            return Unknown(project, "jobTemplate", template.Id.Value, $"Job template '{template.Id:D}' does not exist.");
        }

        return Apply(project, "Update job template", current =>
        {
            return TryReplace(
                current.JobTemplates,
                candidate => candidate is not null && candidate.Id == template.Id,
                template,
                out var templates)
                ? current with { JobTemplates = templates }
                : current;
        });
    }

    /// <summary>
    /// Removes a job template by identifier.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="id">The job template identifier.</param>
    /// <returns>The edit result.</returns>
    public ProjectEditResult RemoveJobTemplate(ProjectModel project, JobTemplateId id)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!Contains(project.JobTemplates, candidate => candidate is not null && candidate.Id == id))
        {
            return Unknown(project, "jobTemplate", id.Value, $"Job template '{id:D}' does not exist.");
        }

        return Apply(project, "Remove job template", current => current with
        {
            JobTemplates = RemoveWhere(current.JobTemplates, candidate => candidate is not null && candidate.Id == id),
        });
    }

    /// <summary>
    /// Removes a batch of job templates in one final-candidate edit.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="ids">The non-empty batch of distinct template identifiers to remove.</param>
    /// <returns>The edit result.</returns>
    /// <exception cref="ArgumentException"><paramref name="ids"/> is empty/default or contains duplicates.</exception>
    public ProjectEditResult RemoveJobTemplates(ProjectModel project, ImmutableArray<JobTemplateId> ids)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (ids.IsDefaultOrEmpty)
        {
            throw new ArgumentException("A job-template removal batch must not be empty.", nameof(ids));
        }

        var selected = new HashSet<JobTemplateId>();
        foreach (var id in ids)
        {
            if (!selected.Add(id))
            {
                throw new ArgumentException(
                    $"Job-template removal batch contains duplicate id '{id:D}'.",
                    nameof(ids));
            }
        }

        foreach (var id in ids)
        {
            if (!Contains(project.JobTemplates, candidate => candidate is not null && candidate.Id == id))
            {
                return Unknown(project, "jobTemplate", id.Value, $"Job template '{id:D}' does not exist.");
            }
        }

        return Apply(project, "Remove job templates", current => current with
        {
            JobTemplates = RemoveWhere(
                current.JobTemplates,
                candidate => candidate is not null && selected.Contains(candidate.Id)),
        });
    }

    /// <summary>
    /// Applies staged job-template updates and removals in one final-candidate recovery edit.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="updatedTemplates">
    /// The replacement templates; default/empty means no updates. Null entries, duplicate IDs, or an ID present in both
    /// the update and removal arrays are programmer errors.
    /// </param>
    /// <param name="removedTemplateIds">The template identifiers to remove; default/empty means no removals.</param>
    /// <returns>The edit result.</returns>
    /// <exception cref="ArgumentException">Both argument arrays are empty; or an array contains null/duplicate entries.</exception>
    public ProjectEditResult RecoverJobTemplates(
        ProjectModel project,
        ImmutableArray<JobTemplate> updatedTemplates,
        ImmutableArray<JobTemplateId> removedTemplateIds)
    {
        ArgumentNullException.ThrowIfNull(project);
        var updates = updatedTemplates.IsDefault ? ImmutableArray<JobTemplate>.Empty : updatedTemplates;
        var removals = removedTemplateIds.IsDefault ? ImmutableArray<JobTemplateId>.Empty : removedTemplateIds;
        if (updates.IsEmpty && removals.IsEmpty)
        {
            throw new ArgumentException("A job-template recovery batch must contain at least one update or removal.", nameof(updatedTemplates));
        }

        var updateById = new Dictionary<JobTemplateId, JobTemplate>();
        foreach (var template in updates)
        {
            if (template is null)
            {
                throw new ArgumentException("A job-template update batch must not contain null templates.", nameof(updatedTemplates));
            }

            if (!updateById.TryAdd(template.Id, template))
            {
                throw new ArgumentException(
                    $"Job-template recovery batch contains duplicate update id '{template.Id:D}'.",
                    nameof(updatedTemplates));
            }
        }

        var removed = new HashSet<JobTemplateId>();
        foreach (var id in removals)
        {
            if (!removed.Add(id))
            {
                throw new ArgumentException(
                    $"Job-template recovery batch contains duplicate removal id '{id:D}'.",
                    nameof(removedTemplateIds));
            }

            if (updateById.ContainsKey(id))
            {
                return InvalidJobTemplateRecovery(
                    project,
                    id.Value,
                    $"Job template '{id:D}' cannot be both updated and removed in one recovery batch.");
            }
        }

        foreach (var id in updateById.Keys)
        {
            if (!Contains(project.JobTemplates, candidate => candidate is not null && candidate.Id == id))
            {
                return Unknown(project, "jobTemplate", id.Value, $"Job template '{id:D}' does not exist.");
            }
        }

        foreach (var id in removals)
        {
            if (!Contains(project.JobTemplates, candidate => candidate is not null && candidate.Id == id))
            {
                return Unknown(project, "jobTemplate", id.Value, $"Job template '{id:D}' does not exist.");
            }
        }

        return Apply(project, "Recover job templates", current =>
        {
            var templates = current.JobTemplates.IsDefault
                ? ImmutableArray<JobTemplate>.Empty
                : current.JobTemplates;
            var builder = ImmutableArray.CreateBuilder<JobTemplate>(templates.Length);
            foreach (var template in templates)
            {
                if (template is null)
                {
                    builder.Add(template!);
                    continue;
                }

                if (removed.Contains(template.Id))
                {
                    continue;
                }

                builder.Add(updateById.TryGetValue(template.Id, out var replacement) ? replacement : template);
            }

            return current with { JobTemplates = builder.ToImmutable() };
        });
    }

    private static ProjectEditResult InvalidJobTemplateRecovery(
        ProjectModel project,
        Guid objectId,
        string message) =>
        new(
            project,
            null,
            [
                new Diagnostic(
                    ProjectDiagnosticCodes.InvalidMetadata,
                    DiagnosticSeverity.Error,
                    message,
                    new ModelPath("jobTemplate", objectId)),
            ]);
}
