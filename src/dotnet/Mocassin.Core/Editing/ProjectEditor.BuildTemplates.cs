// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using Mocassin.Core.Diagnostics;
using Mocassin.Core.Ids;
using Mocassin.Core.Model;
using Mocassin.Core.Project;
using ProjectModel = Mocassin.Core.Project.Project;

namespace Mocassin.Core.Editing;

public sealed partial class ProjectEditor
{
    /// <summary>
    /// Adds a build template.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="template">The build template to add.</param>
    /// <returns>The edit result.</returns>
    public ProjectEditResult AddBuildTemplate(ProjectModel project, BuildTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        return Apply(project, "Add build template", current => current with
        {
            BuildTemplates = Append(current.BuildTemplates, template),
        });
    }

    /// <summary>
    /// Updates a build template by identifier.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="template">The replacement build template.</param>
    /// <returns>The edit result.</returns>
    public ProjectEditResult UpdateBuildTemplate(ProjectModel project, BuildTemplate template)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(template);
        if (!Contains(
                project.BuildTemplates,
                candidate => candidate is not null && candidate.Id == template.Id))
        {
            return Unknown(
                project,
                "buildTemplate",
                template.Id.Value,
                $"Build template '{template.Id:D}' does not exist.");
        }

        return Apply(project, "Update build template", current =>
        {
            return TryReplace(
                current.BuildTemplates,
                candidate => candidate is not null && candidate.Id == template.Id,
                template,
                out var templates)
                ? current with { BuildTemplates = templates }
                : current;
        });
    }

    /// <summary>
    /// Removes a build template by identifier.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="id">The build-template identifier.</param>
    /// <returns>The edit result.</returns>
    public ProjectEditResult RemoveBuildTemplate(ProjectModel project, BuildTemplateId id)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!Contains(project.BuildTemplates, candidate => candidate is not null && candidate.Id == id))
        {
            return Unknown(project, "buildTemplate", id.Value, $"Build template '{id:D}' does not exist.");
        }

        return Apply(project, "Remove build template", current => current with
        {
            BuildTemplates = RemoveWhere(
                current.BuildTemplates,
                candidate => candidate is not null && candidate.Id == id),
        });
    }

    /// <summary>
    /// Removes a batch of build templates in one final-candidate edit.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="ids">The non-empty batch of distinct build-template identifiers.</param>
    /// <returns>The edit result.</returns>
    /// <exception cref="ArgumentException"><paramref name="ids"/> is empty/default or contains duplicates.</exception>
    public ProjectEditResult RemoveBuildTemplates(
        ProjectModel project,
        ImmutableArray<BuildTemplateId> ids)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (ids.IsDefaultOrEmpty)
        {
            throw new ArgumentException("A build-template removal batch must not be empty.", nameof(ids));
        }

        var selected = new HashSet<BuildTemplateId>();
        foreach (var id in ids)
        {
            if (!selected.Add(id))
            {
                throw new ArgumentException(
                    $"Build-template removal batch contains duplicate id '{id:D}'.",
                    nameof(ids));
            }
        }

        foreach (var id in ids)
        {
            if (!Contains(project.BuildTemplates, candidate => candidate is not null && candidate.Id == id))
            {
                return Unknown(project, "buildTemplate", id.Value, $"Build template '{id:D}' does not exist.");
            }
        }

        return Apply(project, "Remove build templates", current => current with
        {
            BuildTemplates = RemoveWhere(
                current.BuildTemplates,
                candidate => candidate is not null && selected.Contains(candidate.Id)),
        });
    }

    /// <summary>
    /// Applies staged build-template updates and removals in one final-candidate recovery edit.
    /// </summary>
    /// <param name="project">The current project.</param>
    /// <param name="updatedTemplates">The replacement templates; default/empty means no updates.</param>
    /// <param name="removedTemplateIds">The template identifiers to remove; default/empty means no removals.</param>
    /// <returns>The edit result.</returns>
    /// <exception cref="ArgumentException">
    /// Both argument arrays are empty; or an array contains null/duplicate entries.
    /// </exception>
    public ProjectEditResult RecoverBuildTemplates(
        ProjectModel project,
        ImmutableArray<BuildTemplate> updatedTemplates,
        ImmutableArray<BuildTemplateId> removedTemplateIds)
    {
        ArgumentNullException.ThrowIfNull(project);
        var updates = updatedTemplates.IsDefault ? ImmutableArray<BuildTemplate>.Empty : updatedTemplates;
        var removals = removedTemplateIds.IsDefault ? ImmutableArray<BuildTemplateId>.Empty : removedTemplateIds;
        if (updates.IsEmpty && removals.IsEmpty)
        {
            throw new ArgumentException(
                "A build-template recovery batch must contain at least one update or removal.",
                nameof(updatedTemplates));
        }

        var updateById = new Dictionary<BuildTemplateId, BuildTemplate>();
        foreach (var template in updates)
        {
            if (template is null)
            {
                throw new ArgumentException(
                    "A build-template update batch must not contain null templates.",
                    nameof(updatedTemplates));
            }

            if (!updateById.TryAdd(template.Id, template))
            {
                throw new ArgumentException(
                    $"Build-template recovery batch contains duplicate update id '{template.Id:D}'.",
                    nameof(updatedTemplates));
            }
        }

        var removed = new HashSet<BuildTemplateId>();
        foreach (var id in removals)
        {
            if (!removed.Add(id))
            {
                throw new ArgumentException(
                    $"Build-template recovery batch contains duplicate removal id '{id:D}'.",
                    nameof(removedTemplateIds));
            }

            if (updateById.ContainsKey(id))
            {
                return InvalidBuildTemplateRecovery(
                    project,
                    id.Value,
                    $"Build template '{id:D}' cannot be both updated and removed in one recovery batch.");
            }
        }

        foreach (var id in updateById.Keys)
        {
            if (!Contains(project.BuildTemplates, candidate => candidate is not null && candidate.Id == id))
            {
                return Unknown(project, "buildTemplate", id.Value, $"Build template '{id:D}' does not exist.");
            }
        }

        foreach (var id in removed)
        {
            if (!Contains(project.BuildTemplates, candidate => candidate is not null && candidate.Id == id))
            {
                return Unknown(project, "buildTemplate", id.Value, $"Build template '{id:D}' does not exist.");
            }
        }

        return Apply(project, "Recover build templates", current =>
        {
            var templates = current.BuildTemplates.IsDefault
                ? ImmutableArray<BuildTemplate>.Empty
                : current.BuildTemplates;
            var builder = ImmutableArray.CreateBuilder<BuildTemplate>(templates.Length);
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

            return current with { BuildTemplates = builder.ToImmutable() };
        });
    }

    private static ProjectEditResult InvalidBuildTemplateRecovery(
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
                    new ModelPath("buildTemplate", objectId)),
            ]);
}
