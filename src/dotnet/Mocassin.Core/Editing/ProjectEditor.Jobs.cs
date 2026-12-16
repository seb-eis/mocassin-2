// SPDX-License-Identifier: MIT

using Mocassin.Core.Model.Jobs;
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
}
